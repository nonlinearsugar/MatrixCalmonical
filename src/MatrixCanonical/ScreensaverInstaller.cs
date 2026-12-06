using System.IO;
using Microsoft.Win32;

namespace MatrixCanonical;

public sealed record InstallResult(bool Success, string Message, string? RegisteredPath);

public static class ScreensaverInstaller
{
    private const string DesktopSubKey = @"Control Panel\Desktop";

    public static string CanonicalInstallPath =>
        Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "MatrixCanonical",
            "MatrixCanonical.scr");

    public static InstallResult InstallCurrentUser()
    {
        try
        {
            string? currentExe = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentExe) || !File.Exists(currentExe))
            {
                return new InstallResult(false, "Unable to locate running MatrixCanonical executable path.", null);
            }

            string targetPath = CanonicalInstallPath;
            string targetDir = Path.GetDirectoryName(targetPath)!;
            Directory.CreateDirectory(targetDir);

            string currentFull = Path.GetFullPath(currentExe);
            string targetFull = Path.GetFullPath(targetPath);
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
                    return new InstallResult(false, $"Failed to copy MatrixCanonical.scr: {ex.Message}", null);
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
                            $"Cannot overwrite MatrixCanonical.scr because it is currently in use (close Windows Screen Saver Settings and retry). {ex.Message}",
                            null);
                    }
                }
            }

            string regPath = ResolveRegistrationPath(targetFull);
            using var key = Registry.CurrentUser.CreateSubKey(DesktopSubKey, writable: true);
            if (key is null)
            {
                return new InstallResult(false, @"Failed to open HKCU\Control Panel\Desktop for writing.", null);
            }

            key.SetValue("SCRNSAVE.EXE", regPath, RegistryValueKind.String);
            key.SetValue("ScreenSaveActive", "1", RegistryValueKind.String);

            string? timeoutRaw = key.GetValue("ScreenSaveTimeOut")?.ToString();
            if (!int.TryParse(timeoutRaw, out int timeoutSec) || timeoutSec <= 0)
            {
                key.SetValue("ScreenSaveTimeOut", "600", RegistryValueKind.String);
            }

            NativeWin32.SystemParametersInfoW(
                NativeWin32.SPI_SETSCREENSAVEACTIVE,
                1,
                IntPtr.Zero,
                NativeWin32.SPIF_UPDATEINIFILE | NativeWin32.SPIF_SENDCHANGE);

            return new InstallResult(
                true,
                $"Registered MatrixCanonical as current-user screensaver: {regPath}",
                regPath);
        }
        catch (Exception ex)
        {
            return new InstallResult(false, $"Failed to register screensaver: {ex.Message}", null);
        }
    }

    public static InstallResult UninstallCurrentUser()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(DesktopSubKey, writable: true);
            bool unregistered = false;
            if (key is not null)
            {
                string? current = key.GetValue("SCRNSAVE.EXE")?.ToString();
                if (IsMatrixCanonicalPath(current))
                {
                    key.DeleteValue("SCRNSAVE.EXE", throwOnMissingValue: false);
                    key.SetValue("ScreenSaveActive", "0", RegistryValueKind.String);
                    NativeWin32.SystemParametersInfoW(
                        NativeWin32.SPI_SETSCREENSAVEACTIVE,
                        0,
                        IntPtr.Zero,
                        NativeWin32.SPIF_UPDATEINIFILE | NativeWin32.SPIF_SENDCHANGE);
                    unregistered = true;
                }
            }

            string targetPath = CanonicalInstallPath;
            bool deletedCopy = false;
            if (File.Exists(targetPath))
            {
                string? currentExe = Environment.ProcessPath;
                bool isSelf = !string.IsNullOrWhiteSpace(currentExe) &&
                              string.Equals(Path.GetFullPath(currentExe), Path.GetFullPath(targetPath), StringComparison.OrdinalIgnoreCase);
                if (!isSelf)
                {
                    try
                    {
                        File.Delete(targetPath);
                        deletedCopy = true;
                    }
                    catch { }
                }
            }

            string msg = unregistered
                ? (deletedCopy
                    ? $"Unregistered MatrixCanonical and removed {targetPath}."
                    : "Unregistered MatrixCanonical from Windows Screen Saver settings.")
                : "MatrixCanonical was not the active current-user screensaver.";
            return new InstallResult(true, msg, null);
        }
        catch (Exception ex)
        {
            return new InstallResult(false, $"Failed to uninstall screensaver registration: {ex.Message}", null);
        }
    }

    public static bool IsInstalledForCurrentUser()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(DesktopSubKey, writable: false);
            if (key is null)
            {
                return false;
            }

            string? active = key.GetValue("ScreenSaveActive")?.ToString();
            string? scrPath = key.GetValue("SCRNSAVE.EXE")?.ToString();
            return string.Equals(active, "1", StringComparison.Ordinal) &&
                   IsMatrixCanonicalPath(scrPath) &&
                   File.Exists(scrPath);
        }
        catch
        {
            return false;
        }
    }

    internal static bool IsMatrixCanonicalPath(string? path)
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
        if (string.IsNullOrWhiteSpace(path) || !path.Any(char.IsWhiteSpace))
        {
            return path;
        }

        try
        {
            char[] buffer = new char[1024];
            uint len = NativeWin32.GetShortPathNameW(path, buffer, (uint)buffer.Length);
            if (len > 0 && len < buffer.Length)
            {
                return new string(buffer, 0, (int)len);
            }
        }
        catch { }

        return path;
    }
}
