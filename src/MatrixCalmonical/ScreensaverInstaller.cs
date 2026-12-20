using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace MatrixCalmonical;

public sealed record InstallResult(bool Success, string Message, string? RegisteredPath);

internal interface IScreensaverRegistryStore
{
    string? GetString(string name);
    void SetString(string name, string value);
    void DeleteValue(string name);
}

public static class ScreensaverInstaller
{
    private const string DesktopSubKey = @"Control Panel\Desktop";

    private sealed class LiveDesktopRegistryStore : IScreensaverRegistryStore
    {
        public string? GetString(string name)
        {
            using var key = Registry.CurrentUser.OpenSubKey(DesktopSubKey, writable: false);
            return key?.GetValue(name)?.ToString();
        }

        public void SetString(string name, string value)
        {
            using var key = Registry.CurrentUser.CreateSubKey(DesktopSubKey, writable: true)
                ?? throw new InvalidOperationException(@"Failed to open HKCU\Control Panel\Desktop for writing.");
            key.SetValue(name, value, RegistryValueKind.String);
        }

        public void DeleteValue(string name)
        {
            using var key = Registry.CurrentUser.OpenSubKey(DesktopSubKey, writable: true);
            key?.DeleteValue(name, throwOnMissingValue: false);
        }
    }

    private static string GetLocalAppDataRoot()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            return localAppData;
        }

        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(userProfile))
        {
            return Path.Combine(userProfile, "AppData", "Local");
        }

        return Path.GetTempPath();
    }

    public static string CanonicalInstallPath =>
        Path.Combine(
            GetLocalAppDataRoot(),
            "MatrixCalmonical",
            "MatrixCalmonical.scr");

    public static string PerUserProgramsInstallDir =>
        Path.Combine(
            GetLocalAppDataRoot(),
            "Programs",
            "MatrixCalmonical");

    /// <summary>
    /// Returns true when the executable resides alongside unbundled native runtime libraries
    /// (IncludeNativeLibrariesForSelfExtract=false, used by the zero-%TEMP% Windows MSI package for ThreatLocker/WDAC).
    /// Such installations must be registered in-place rather than copying the .scr away from its sibling DLLs.
    /// </summary>
    internal static bool IsZeroTempUnbundledLayout(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
        {
            return false;
        }

        try
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(exePath));
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return false;
            }

            return File.Exists(Path.Combine(dir, "wpfgfx_cor3.dll")) ||
                   File.Exists(Path.Combine(dir, "WebView2Loader.dll"));
        }
        catch
        {
            return false;
        }
    }

    public static InstallResult InstallCurrentUser() =>
        InstallCurrentUser(Environment.ProcessPath, CanonicalInstallPath, new LiveDesktopRegistryStore());

    internal static InstallResult InstallCurrentUser(
        string? exePathOverride,
        string targetPathOverride,
        IScreensaverRegistryStore store)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(exePathOverride) || !File.Exists(exePathOverride))
            {
                return new InstallResult(false, "Unable to locate running MatrixCalmonical executable path.", null);
            }

            if (string.IsNullOrWhiteSpace(targetPathOverride))
            {
                return new InstallResult(false, "Target installation path is empty.", null);
            }

            string currentFull = Path.GetFullPath(exePathOverride);
            bool inPlaceUnbundled = IsZeroTempUnbundledLayout(currentFull) &&
                                    currentFull.EndsWith(".scr", StringComparison.OrdinalIgnoreCase);
            string targetFull = inPlaceUnbundled ? currentFull : Path.GetFullPath(targetPathOverride);
            string? targetDir = Path.GetDirectoryName(targetFull);
            if (!string.IsNullOrEmpty(targetDir))
            {
                Directory.CreateDirectory(targetDir);
            }

            if (inPlaceUnbundled)
            {
                // Clean up any older standalone portable .scr copy at CanonicalInstallPath so only the MSI copy remains active.
                string legacyPortable = Path.GetFullPath(targetPathOverride);
                if (!string.Equals(legacyPortable, currentFull, StringComparison.OrdinalIgnoreCase) &&
                    !IsZeroTempUnbundledLayout(legacyPortable))
                {
                    SweepStaleInstallArtifacts(legacyPortable);
                    TryDelete(legacyPortable);
                }
            }

            SweepStaleInstallArtifacts(targetFull);
            if (!string.Equals(currentFull, targetFull, StringComparison.OrdinalIgnoreCase))
            {
                // Stage next to the target and move into place so an interrupted copy never leaves a truncated .scr.
                string stagedPath = $"{targetFull}.{Environment.ProcessId}.tmp";
                try
                {
                    File.Copy(currentFull, stagedPath, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    TryDelete(stagedPath);
                    return new InstallResult(false, $"Failed to copy MatrixCalmonical.scr: {ex.Message}", null);
                }

                try
                {
                    File.Move(stagedPath, targetFull, overwrite: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Target is mapped by a running instance: a mapped image can be renamed but not overwritten.
                    string oldPath = $"{targetFull}.old.{Environment.ProcessId}";
                    try
                    {
                        File.Move(targetFull, oldPath, overwrite: true);
                        File.Move(stagedPath, targetFull, overwrite: false);
                        TryDelete(oldPath);
                    }
                    catch
                    {
                        TryDelete(stagedPath);
                        if (!File.Exists(targetFull) && File.Exists(oldPath))
                        {
                            try { File.Move(oldPath, targetFull); } catch { }
                        }
                        return new InstallResult(
                            false,
                            $"Cannot overwrite MatrixCalmonical.scr because it is currently in use (close Windows Screen Saver Settings and retry). {ex.Message}",
                            null);
                    }
                }
            }

            string regPath = ResolveRegistrationPath(targetFull);
            bool neutralizedDisplayFusion = false;
            if (store is LiveDesktopRegistryStore)
            {
                neutralizedDisplayFusion = NeutralizeLiveDisplayFusionScreensaverOverride(regPath);
            }

            store.SetString("SCRNSAVE.EXE", regPath);
            store.SetString("ScreenSaveActive", "1");

            string? timeoutRaw = store.GetString("ScreenSaveTimeOut");
            if (!int.TryParse(timeoutRaw, out int timeoutSec) || timeoutSec <= 0)
            {
                store.SetString("ScreenSaveTimeOut", "600");
            }

            if (store is LiveDesktopRegistryStore)
            {
                NativeWin32.SystemParametersInfoW(
                    NativeWin32.SPI_SETSCREENSAVEACTIVE,
                    1,
                    IntPtr.Zero,
                    NativeWin32.SPIF_UPDATEINIFILE | NativeWin32.SPIF_SENDCHANGE);
                TrySyncActiveUserWindowsTheme(regPath);
            }

            string suffix = neutralizedDisplayFusion
                ? " (disabled conflicting DisplayFusion Screen Saver override)"
                : string.Empty;

            return new InstallResult(
                true,
                $"Registered MatrixCalmonical as current-user screensaver: {regPath}{suffix}",
                regPath);
        }
        catch (Exception ex)
        {
            return new InstallResult(false, $"Failed to register screensaver: {ex.Message}", null);
        }
    }

    public static InstallResult UninstallCurrentUser() =>
        UninstallCurrentUser(CanonicalInstallPath, new LiveDesktopRegistryStore());

    internal static InstallResult UninstallCurrentUser(
        string targetPathOverride,
        IScreensaverRegistryStore store,
        string? currentExeOverride = null)
    {
        try
        {
            bool unregistered = false;
            string? current = store.GetString("SCRNSAVE.EXE");
            if (IsMatrixCalmonicalPath(current) || IsLegacyMatrixCanonicalPath(current))
            {
                store.DeleteValue("SCRNSAVE.EXE");
                store.SetString("ScreenSaveActive", "0");
                if (store is LiveDesktopRegistryStore)
                {
                    NativeWin32.SystemParametersInfoW(
                        NativeWin32.SPI_SETSCREENSAVEACTIVE,
                        0,
                        IntPtr.Zero,
                        NativeWin32.SPIF_UPDATEINIFILE | NativeWin32.SPIF_SENDCHANGE);
                    TrySyncActiveUserWindowsTheme(null);
                }
                unregistered = true;
            }

            bool deletedCopy = false;
            if (!string.IsNullOrWhiteSpace(targetPathOverride))
            {
                string targetFull = Path.GetFullPath(targetPathOverride);
                SweepStaleInstallArtifacts(targetFull);
                if (File.Exists(targetFull) && !IsZeroTempUnbundledLayout(targetFull))
                {
                    string? currentExe = currentExeOverride ?? Environment.ProcessPath;
                    bool isSelf = !string.IsNullOrWhiteSpace(currentExe) &&
                                  string.Equals(Path.GetFullPath(currentExe), targetFull, StringComparison.OrdinalIgnoreCase);
                    if (!isSelf)
                    {
                        try
                        {
                            File.Delete(targetFull);
                            deletedCopy = true;
                        }
                        catch { }
                    }
                }
            }

            string msg = unregistered
                ? (deletedCopy
                    ? $"Unregistered MatrixCalmonical and removed {targetPathOverride}."
                    : "Unregistered MatrixCalmonical from Windows Screen Saver settings.")
                : "MatrixCalmonical was not the active current-user screensaver.";
            return new InstallResult(true, msg, null);
        }
        catch (Exception ex)
        {
            return new InstallResult(false, $"Failed to uninstall screensaver registration: {ex.Message}", null);
        }
    }

    public static bool IsInstalledForCurrentUser() =>
        IsInstalledForCurrentUser(new LiveDesktopRegistryStore());

    internal static bool IsInstalledForCurrentUser(IScreensaverRegistryStore store)
    {
        try
        {
            string? active = store.GetString("ScreenSaveActive")?.Trim();
            string? rawScrPath = store.GetString("SCRNSAVE.EXE");
            if (!string.Equals(active, "1", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(rawScrPath))
            {
                return false;
            }

            string trimmedPath = rawScrPath.Trim().Trim('"');
            return !string.IsNullOrWhiteSpace(trimmedPath) &&
                   IsMatrixCalmonicalPath(trimmedPath) &&
                   File.Exists(trimmedPath);
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsMatrixCalmonicalPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            string trimmed = path.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                return false;
            }

            string canonical = CanonicalInstallPath;
            if (string.Equals(trimmed, canonical, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(trimmed, ResolveRegistrationPath(canonical), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            string expanded = ExpandLongPath(trimmed);
            string name = Path.GetFileNameWithoutExtension(expanded);
            return name.Equals("MatrixCalmonical", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("MatrixCalmonical-", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsLegacyMatrixCanonicalPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            string trimmed = path.Trim().Trim('"');
            if (string.IsNullOrWhiteSpace(trimmed))
            {
                return false;
            }
            string expanded = ExpandLongPath(trimmed);
            string name = Path.GetFileNameWithoutExtension(expanded);
            return name.Equals("MatrixCanonical", StringComparison.OrdinalIgnoreCase) ||
                   name.StartsWith("MatrixCanonical-", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch { }
    }

    private static void SweepStaleInstallArtifacts(string targetFull)
    {
        // Best-effort cleanup of rename-swap leftovers (".old.<pid>") and interrupted staging copies (".<pid>.tmp")
        // from earlier installs; files still mapped by a running instance simply fail to delete.
        try
        {
            string? dir = Path.GetDirectoryName(targetFull);
            string name = Path.GetFileName(targetFull);
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
            {
                return;
            }

            foreach (string pattern in new[] { $"{name}.old.*", $"{name}.*.tmp" })
            {
                foreach (string file in Directory.EnumerateFiles(dir, pattern))
                {
                    TryDelete(file);
                }
            }
        }
        catch { }
    }

    internal static string ExpandLongPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !path.Contains('~'))
        {
            return path;
        }

        try
        {
            char[] buffer = new char[1024];
            uint len = NativeWin32.GetLongPathNameW(path, buffer, (uint)buffer.Length);
            if (len > buffer.Length)
            {
                buffer = new char[(int)len];
                len = NativeWin32.GetLongPathNameW(path, buffer, (uint)buffer.Length);
            }
            if (len > 0 && len < buffer.Length)
            {
                return new string(buffer, 0, (int)len);
            }
        }
        catch { }

        return path;
    }

    internal static string ResolveRegistrationPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        string trimmed = path.Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed) || !trimmed.Any(char.IsWhiteSpace))
        {
            return trimmed;
        }

        try
        {
            char[] buffer = new char[1024];
            uint len = NativeWin32.GetShortPathNameW(trimmed, buffer, (uint)buffer.Length);
            if (len > buffer.Length)
            {
                buffer = new char[(int)len];
                len = NativeWin32.GetShortPathNameW(trimmed, buffer, (uint)buffer.Length);
            }
            if (len > 0 && len < buffer.Length)
            {
                string shortPath = new string(buffer, 0, (int)len);
                if (File.Exists(shortPath))
                {
                    return shortPath;
                }
            }
        }
        catch { }

        return trimmed;
    }

    private const string DisplayFusionScreenSaversSubKey = @"Software\Binary Fortress Software\DisplayFusion\ScreenSavers";

    /// <summary>
    /// Updates an in-memory representation of DisplayFusion's HKCU ScreenSavers key so DisplayFusion does not
    /// overwrite HKCU\Control Panel\Desktop\SCRNSAVE.EXE back to a legacy screensaver (e.g., C:\WINDOWS\matrix.scr)
    /// on login or monitor profile events. Returns true if an active hijack or stale path was neutralized.
    /// </summary>
    internal static bool ApplyDisplayFusionScreensaverNeutralization(
        IDictionary<string, string> values,
        string registeredScrPath)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (string.IsNullOrWhiteSpace(registeredScrPath))
        {
            return false;
        }

        bool wasEnabled = values.TryGetValue("ScreenSaversEnabled", out string? enabledVal) &&
                          string.Equals(enabledVal?.Trim(), "1", StringComparison.Ordinal);

        bool hadStaleSlot = false;
        foreach (string key in values.Keys.ToArray())
        {
            if (key.StartsWith("ScreenSaver_", StringComparison.OrdinalIgnoreCase) &&
                key.EndsWith("_File", StringComparison.OrdinalIgnoreCase))
            {
                string existing = (values[key] ?? string.Empty).Trim();
                if (key.Equals("ScreenSaver_0_File", StringComparison.OrdinalIgnoreCase))
                {
                    if (!string.Equals(existing, registeredScrPath, StringComparison.OrdinalIgnoreCase))
                    {
                        values[key] = registeredScrPath;
                        hadStaleSlot = true;
                    }
                }
                else if (!string.IsNullOrEmpty(existing))
                {
                    values[key] = string.Empty;
                    hadStaleSlot = true;
                }
            }
        }

        if (wasEnabled)
        {
            values["ScreenSaversEnabled"] = "0";
            if (values.ContainsKey("ScreenSaversSpan"))
            {
                values["ScreenSaversSpan"] = "0";
            }
        }

        return wasEnabled || hadStaleSlot;
    }

    private static bool NeutralizeLiveDisplayFusionScreensaverOverride(string registeredScrPath)
    {
        try
        {
            using var probeKey = Registry.CurrentUser.OpenSubKey(DisplayFusionScreenSaversSubKey, writable: false);
            if (probeKey is null)
            {
                return false;
            }

            var snapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in probeKey.GetValueNames())
            {
                snapshot[name] = probeKey.GetValue(name)?.ToString() ?? string.Empty;
            }

            bool wasEnabled = snapshot.TryGetValue("ScreenSaversEnabled", out string? en) &&
                              string.Equals(en.Trim(), "1", StringComparison.Ordinal);

            if (!ApplyDisplayFusionScreensaverNeutralization(snapshot, registeredScrPath))
            {
                return false;
            }

            string? runningDfUiExe = null;
            if (wasEnabled)
            {
                int currentSessionId = Process.GetCurrentProcess().SessionId;
                foreach (var proc in Process.GetProcessesByName("DisplayFusion.ui"))
                {
                    using (proc)
                    {
                        try
                        {
                            if (proc.SessionId != currentSessionId)
                            {
                                continue;
                            }
                            runningDfUiExe ??= proc.MainModule?.FileName;
                            proc.Kill();
                            proc.WaitForExit(3000);
                        }
                        catch { }
                    }
                }
            }

            using (var writeKey = Registry.CurrentUser.OpenSubKey(DisplayFusionScreenSaversSubKey, writable: true))
            {
                if (writeKey is not null)
                {
                    foreach (var kvp in snapshot)
                    {
                        RegistryValueKind kind = RegistryValueKind.String;
                        try
                        {
                            if (writeKey.GetValue(kvp.Key) is not null)
                            {
                                kind = writeKey.GetValueKind(kvp.Key);
                            }
                        }
                        catch { }

                        if (kind == RegistryValueKind.DWord && int.TryParse(kvp.Value, out int dwordVal))
                        {
                            writeKey.SetValue(kvp.Key, dwordVal, RegistryValueKind.DWord);
                        }
                        else
                        {
                            writeKey.SetValue(kvp.Key, kvp.Value, RegistryValueKind.String);
                        }
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(runningDfUiExe) && File.Exists(runningDfUiExe))
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = runningDfUiExe,
                        Arguments = "-StartedWithWindows",
                        UseShellExecute = true
                    });
                }
                catch { }
            }

            return wasEnabled;
        }
        catch
        {
            return false;
        }
    }

    internal static bool SyncWindowsThemeFileScreensaver(string? themeFilePath, string? registeredScrPath)
    {
        if (string.IsNullOrWhiteSpace(themeFilePath) || !File.Exists(themeFilePath))
        {
            return false;
        }

        string raw = File.ReadAllText(themeFilePath, Encoding.Latin1);
        var match = Regex.Match(raw, @"(?m)^SCRNSAVE\.EXE=([^\r\n]*)");
        if (!match.Success)
        {
            return false;
        }

        string existingVal = match.Groups[1].Value.Trim();
        if (registeredScrPath is null)
        {
            if (!IsMatrixCalmonicalPath(existingVal) && !IsLegacyMatrixCanonicalPath(existingVal))
            {
                return false;
            }
        }

        string targetVal = registeredScrPath ?? string.Empty;
        string updated = Regex.Replace(raw, @"(?m)^SCRNSAVE\.EXE=[^\r\n]*", $"SCRNSAVE.EXE={targetVal}");
        if (string.Equals(updated, raw, StringComparison.Ordinal))
        {
            return false;
        }

        File.WriteAllText(themeFilePath, updated, Encoding.Latin1);
        return true;
    }

    private static void TrySyncActiveUserWindowsTheme(string? registeredScrPath)
    {
        try
        {
            using var themesKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes", writable: false);
            string? currentTheme = themesKey?.GetValue("CurrentTheme")?.ToString();
            if (string.IsNullOrWhiteSpace(currentTheme) || !File.Exists(currentTheme))
            {
                return;
            }

            string localRoot = Path.GetFullPath(GetLocalAppDataRoot())
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;
            string fullThemePath = Path.GetFullPath(currentTheme);
            if (!fullThemePath.StartsWith(localRoot, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            SyncWindowsThemeFileScreensaver(fullThemePath, registeredScrPath);
        }
        catch { }
    }
}
