using System.IO;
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
            }

            return new InstallResult(
                true,
                $"Registered MatrixCalmonical as current-user screensaver: {regPath}",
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
}
