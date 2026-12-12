using System.Diagnostics;
using System.IO;
using System.Text;

namespace MatrixCalmonical;

public sealed record UnixInstallResult(bool Success, string Message, string? InstalledPath);

/// <summary>
/// Non-elevated per-user installer for Linux (~/.local/bin/matrixcalmonical + Freedesktop .desktop entries) and
/// macOS (~/Applications/MatrixCalmonical.app bundle + ~/.local/bin/matrixcalmonical CLI link).
/// </summary>
internal static class UnixDesktopInstaller
{
    public static string GetUserHomeDirectory()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrWhiteSpace(home))
        {
            return home;
        }
        return Environment.GetEnvironmentVariable("HOME") ?? Path.GetTempPath();
    }

    public static string GetCanonicalCliPath(string? homeOverride = null) =>
        Path.Combine(homeOverride ?? GetUserHomeDirectory(), ".local", "bin", "matrixcalmonical");

    public static string GetMacAppBundlePath(string? homeOverride = null) =>
        Path.Combine(homeOverride ?? GetUserHomeDirectory(), "Applications", "MatrixCalmonical.app");

    public static string GetMacIdleLaunchAgentPath(string? homeOverride = null) =>
        Path.Combine(homeOverride ?? GetUserHomeDirectory(), "Library", "LaunchAgents", "io.github.nonlinearsugar.matrixcalmonical.idle.plist");

    public static string GetLinuxSystemdUserDir(string? homeOverride = null) =>
        Path.Combine(homeOverride ?? GetUserHomeDirectory(), ".config", "systemd", "user");

    public static string GetLinuxIdleServicePath(string? homeOverride = null) =>
        Path.Combine(GetLinuxSystemdUserDir(homeOverride), "matrixcalmonical-idle.service");

    public static string GetLinuxIdleTimerPath(string? homeOverride = null) =>
        Path.Combine(GetLinuxSystemdUserDir(homeOverride), "matrixcalmonical-idle.timer");

    public static bool IsInstalledForCurrentUser(string? homeOverride = null, bool? forceMacOs = null)
    {
        bool isMac = forceMacOs ?? OperatingSystem.IsMacOS();
        if (isMac)
        {
            string macBin = Path.Combine(GetMacAppBundlePath(homeOverride), "Contents", "MacOS", "matrixcalmonical");
            return File.Exists(macBin) || File.Exists(GetCanonicalCliPath(homeOverride));
        }
        return File.Exists(GetCanonicalCliPath(homeOverride));
    }

    public static UnixInstallResult InstallCurrentUser(
        string? sourceExeOverride = null,
        string? homeOverride = null,
        bool? forceMacOs = null)
    {
        try
        {
            string? src = sourceExeOverride ?? Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(src) || !File.Exists(src))
            {
                return new UnixInstallResult(false, "Unable to locate running matrixcalmonical executable.", null);
            }

            string home = homeOverride ?? GetUserHomeDirectory();
            bool isMac = forceMacOs ?? OperatingSystem.IsMacOS();
            string cliTarget = GetCanonicalCliPath(home);
            Directory.CreateDirectory(Path.GetDirectoryName(cliTarget)!);

            CopyExecutableAtomic(src, cliTarget);

            if (isMac)
            {
                UninstallMacIdleLaunchAgent(home);
                string appDir = GetMacAppBundlePath(home);
                string contentsDir = Path.Combine(appDir, "Contents");
                string macOsDir = Path.Combine(contentsDir, "MacOS");
                Directory.CreateDirectory(macOsDir);

                string bundleExe = Path.Combine(macOsDir, "matrixcalmonical");
                CopyExecutableAtomic(src, bundleExe);

                string version = BuildInfo.Current.Version;
                File.WriteAllText(
                    Path.Combine(contentsDir, "Info.plist"),
                    BuildMacInfoPlist(version),
                    new UTF8Encoding(false));

                if (OperatingSystem.IsMacOS())
                {
                    TryAdHocCodesignMacBundle(appDir);
                }

                return new UnixInstallResult(
                    true,
                    $"Installed MatrixCalmonical.app to {appDir} and CLI to {cliTarget}",
                    appDir);
            }

            // Linux Freedesktop .desktop launchers
            string appsDir = Path.Combine(home, ".local", "share", "applications");
            Directory.CreateDirectory(appsDir);

            File.WriteAllText(
                Path.Combine(appsDir, "matrixcalmonical.desktop"),
                BuildLinuxDesktopEntry(cliTarget, screensaverMode: false),
                new UTF8Encoding(false));

            File.WriteAllText(
                Path.Combine(appsDir, "matrixcalmonical-screensaver.desktop"),
                BuildLinuxDesktopEntry(cliTarget, screensaverMode: true),
                new UTF8Encoding(false));

            return new UnixInstallResult(
                true,
                $"Installed matrixcalmonical to {cliTarget} with Freedesktop application & screensaver entries.",
                cliTarget);
        }
        catch (Exception ex)
        {
            return new UnixInstallResult(false, $"Failed to install MatrixCalmonical: {ex.Message}", null);
        }
    }

    public static UnixInstallResult UninstallCurrentUser(string? homeOverride = null, bool? forceMacOs = null)
    {
        try
        {
            string home = homeOverride ?? GetUserHomeDirectory();
            bool isMac = forceMacOs ?? OperatingSystem.IsMacOS();
            string cliTarget = GetCanonicalCliPath(home);

            string? selfPath = Environment.ProcessPath;
            if (File.Exists(cliTarget) &&
                (string.IsNullOrEmpty(selfPath) || !string.Equals(Path.GetFullPath(selfPath), Path.GetFullPath(cliTarget), StringComparison.Ordinal)))
            {
                try { File.Delete(cliTarget); } catch { }
            }

            if (isMac)
            {
                UninstallMacIdleLaunchAgent(home);
                string appDir = GetMacAppBundlePath(home);
                if (Directory.Exists(appDir))
                {
                    try { Directory.Delete(appDir, recursive: true); } catch { }
                }
                return new UnixInstallResult(true, $"Removed {appDir} and CLI launcher.", null);
            }

            UninstallLinuxIdleSystemdTimer(home);

            string appsDir = Path.Combine(home, ".local", "share", "applications");
            foreach (string f in new[] { "matrixcalmonical.desktop", "matrixcalmonical-screensaver.desktop" })
            {
                string p = Path.Combine(appsDir, f);
                if (File.Exists(p))
                {
                    try { File.Delete(p); } catch { }
                }
            }

            return new UnixInstallResult(true, "Removed matrixcalmonical, systemd idle timer, and Freedesktop .desktop entries.", null);
        }
        catch (Exception ex)
        {
            return new UnixInstallResult(false, $"Failed to uninstall MatrixCalmonical: {ex.Message}", null);
        }
    }

    internal static string BuildMacInfoPlist(string version) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>CFBundleName</key>
            <string>MatrixCalmonical</string>
            <key>CFBundleDisplayName</key>
            <string>MatrixCalmonical</string>
            <key>CFBundleIdentifier</key>
            <string>io.github.nonlinearsugar.MatrixCalmonical</string>
            <key>CFBundleVersion</key>
            <string>{version}</string>
            <key>CFBundleShortVersionString</key>
            <string>{version}</string>
            <key>CFBundlePackageType</key>
            <string>APPL</string>
            <key>CFBundleExecutable</key>
            <string>matrixcalmonical</string>
            <key>LSMinimumSystemVersion</key>
            <string>13.0</string>
            <key>NSHighResolutionCapable</key>
            <true/>
            <key>NSSupportsAutomaticGraphicsSwitching</key>
            <true/>
        </dict>
        </plist>
        """;

    internal static string BuildLinuxDesktopEntry(string cliPath, bool screensaverMode)
    {
        string escaped = cliPath.Contains(' ') ? $"\"{cliPath}\"" : cliPath;
        if (screensaverMode)
        {
            return $"""
                [Desktop Entry]
                Type=Application
                Name=MatrixCalmonical (Start Screensaver)
                Comment=Launch 120Hz+ GPU Matrix & Animatrix digital-rain screensaver across all monitors
                Exec={escaped} --screensaver
                Terminal=false
                Categories=Utility;DesktopSettings;Screensaver;
                Keywords=Matrix;Screensaver;OLED;WebGL;
                """;
        }

        return $"""
            [Desktop Entry]
            Type=Application
            Name=MatrixCalmonical Settings
            Comment=Configure MatrixCalmonical presets, 7-step Demo Wizard, OLED protection, and local soundtrack pairing
            Exec={escaped} --config
            Terminal=false
            Categories=Settings;DesktopSettings;Utility;
            Keywords=Matrix;Screensaver;OLED;Settings;
            """;
    }

    public static UnixInstallResult InstallIdleAgent(
        int idleMinutes,
        string? homeOverride = null,
        string? cliExeOverride = null,
        bool? forceMacOs = null)
    {
        bool isMac = forceMacOs ?? OperatingSystem.IsMacOS();
        return isMac
            ? InstallMacIdleLaunchAgent(idleMinutes, homeOverride, cliExeOverride)
            : InstallLinuxIdleSystemdTimer(idleMinutes, homeOverride, cliExeOverride);
    }

    public static UnixInstallResult UninstallIdleAgent(
        string? homeOverride = null,
        bool? forceMacOs = null)
    {
        bool isMac = forceMacOs ?? OperatingSystem.IsMacOS();
        return isMac
            ? UninstallMacIdleLaunchAgent(homeOverride)
            : UninstallLinuxIdleSystemdTimer(homeOverride);
    }

    public static UnixInstallResult InstallLinuxIdleSystemdTimer(
        int idleMinutes,
        string? homeOverride = null,
        string? cliExeOverride = null)
    {
        try
        {
            int clampedMin = Math.Clamp(idleMinutes, 1, 240);
            string home = homeOverride ?? GetUserHomeDirectory();
            string cliPath = !string.IsNullOrWhiteSpace(cliExeOverride)
                ? cliExeOverride
                : GetCanonicalCliPath(home);

            if (!File.Exists(cliPath))
            {
                var baseRes = InstallCurrentUser(homeOverride: home, forceMacOs: false);
                if (!baseRes.Success)
                {
                    return baseRes;
                }
            }

            string systemdDir = GetLinuxSystemdUserDir(home);
            Directory.CreateDirectory(systemdDir);

            string servicePath = GetLinuxIdleServicePath(home);
            string timerPath = GetLinuxIdleTimerPath(home);
            var utf8NoBom = new UTF8Encoding(false);

            File.WriteAllText(servicePath, BuildLinuxIdleSystemdService(cliPath, clampedMin), utf8NoBom);
            File.WriteAllText(timerPath, BuildLinuxIdleSystemdTimer(), utf8NoBom);

            if (OperatingSystem.IsLinux())
            {
                TryRunSystemCtlUser("daemon-reload");
                TryRunSystemCtlUser("enable --now matrixcalmonical-idle.timer");
            }

            return new UnixInstallResult(
                true,
                $"Installed Linux systemd --user idle timer ({clampedMin} min) at {timerPath}",
                timerPath);
        }
        catch (Exception ex)
        {
            return new UnixInstallResult(false, $"Failed to install Linux systemd --user idle timer: {ex.Message}", null);
        }
    }

    public static UnixInstallResult UninstallLinuxIdleSystemdTimer(string? homeOverride = null)
    {
        try
        {
            string servicePath = GetLinuxIdleServicePath(homeOverride);
            string timerPath = GetLinuxIdleTimerPath(homeOverride);

            if (File.Exists(timerPath) || File.Exists(servicePath))
            {
                if (OperatingSystem.IsLinux())
                {
                    TryRunSystemCtlUser("disable --now matrixcalmonical-idle.timer");
                }
                if (File.Exists(timerPath))
                {
                    try { File.Delete(timerPath); } catch { }
                }
                if (File.Exists(servicePath))
                {
                    try { File.Delete(servicePath); } catch { }
                }
                if (OperatingSystem.IsLinux())
                {
                    TryRunSystemCtlUser("daemon-reload");
                }
            }

            return new UnixInstallResult(true, "Removed Linux systemd --user idle timer.", null);
        }
        catch (Exception ex)
        {
            return new UnixInstallResult(false, $"Failed to remove Linux systemd --user idle timer: {ex.Message}", null);
        }
    }

    internal static string BuildLinuxIdleSystemdService(string cliPath, int idleMinutes)
    {
        string escaped = cliPath.Contains(' ') ? $"\"{cliPath}\"" : cliPath;
        return $"""
            [Unit]
            Description=MatrixCalmonical Zero-Daemon Idle Screensaver Check
            After=graphical-session.target
            PartOf=graphical-session.target

            [Service]
            Type=oneshot
            ExecStart={escaped} --idle-check {idleMinutes}
            """;
    }

    internal static string BuildLinuxIdleSystemdTimer() => """
        [Unit]
        Description=MatrixCalmonical Zero-Daemon Idle Check Timer

        [Timer]
        OnStartupSec=30s
        OnUnitActiveSec=30s
        AccuracySec=5s
        Unit=matrixcalmonical-idle.service

        [Install]
        WantedBy=timers.target
        """;

    private static void TryRunSystemCtlUser(string arguments)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }
        try
        {
            var psi = new ProcessStartInfo("systemctl", $"--user {arguments}")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(2000);
        }
        catch { }
    }

    public static UnixInstallResult InstallMacIdleLaunchAgent(
        int idleMinutes,
        string? homeOverride = null,
        string? cliExeOverride = null)
    {
        try
        {
            int clampedMin = Math.Clamp(idleMinutes, 1, 240);
            string home = homeOverride ?? GetUserHomeDirectory();
            string cliPath = !string.IsNullOrWhiteSpace(cliExeOverride)
                ? cliExeOverride
                : GetCanonicalCliPath(home);

            if (!File.Exists(cliPath))
            {
                var baseRes = InstallCurrentUser(homeOverride: home, forceMacOs: true);
                if (!baseRes.Success)
                {
                    return baseRes;
                }
            }

            string plistPath = GetMacIdleLaunchAgentPath(home);
            Directory.CreateDirectory(Path.GetDirectoryName(plistPath)!);
            File.WriteAllText(plistPath, BuildMacIdleLaunchAgentPlist(cliPath, clampedMin), new UTF8Encoding(false));

            if (OperatingSystem.IsMacOS())
            {
                TryRunLaunchCtl($"unload \"{plistPath}\"");
                TryRunLaunchCtl($"load -w \"{plistPath}\"");
            }

            return new UnixInstallResult(
                true,
                $"Installed macOS idle LaunchAgent ({clampedMin} min) at {plistPath}",
                plistPath);
        }
        catch (Exception ex)
        {
            return new UnixInstallResult(false, $"Failed to install macOS idle LaunchAgent: {ex.Message}", null);
        }
    }

    public static UnixInstallResult UninstallMacIdleLaunchAgent(string? homeOverride = null)
    {
        try
        {
            string plistPath = GetMacIdleLaunchAgentPath(homeOverride);
            if (File.Exists(plistPath))
            {
                if (OperatingSystem.IsMacOS())
                {
                    TryRunLaunchCtl($"unload \"{plistPath}\"");
                }
                try { File.Delete(plistPath); } catch { }
            }
            return new UnixInstallResult(true, "Removed macOS idle LaunchAgent.", null);
        }
        catch (Exception ex)
        {
            return new UnixInstallResult(false, $"Failed to remove macOS idle LaunchAgent: {ex.Message}", null);
        }
    }

    internal static string BuildMacIdleLaunchAgentPlist(string cliPath, int idleMinutes) => $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
        <plist version="1.0">
        <dict>
            <key>Label</key>
            <string>io.github.nonlinearsugar.matrixcalmonical.idle</string>
            <key>ProgramArguments</key>
            <array>
                <string>{System.Security.SecurityElement.Escape(cliPath)}</string>
                <string>--idle-check</string>
                <string>{idleMinutes}</string>
            </array>
            <key>StartInterval</key>
            <integer>30</integer>
            <key>LimitLoadToSessionType</key>
            <string>Aqua</string>
            <key>ProcessType</key>
            <string>Interactive</string>
        </dict>
        </plist>
        """;

    private static void TryRunLaunchCtl(string arguments)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        try
        {
            var psi = new ProcessStartInfo("launchctl", arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(2000);
        }
        catch { }
    }

    private static void CopyExecutableAtomic(string sourcePath, string targetPath)
    {
        string fullSrc = Path.GetFullPath(sourcePath);
        string fullDst = Path.GetFullPath(targetPath);
        if (!string.Equals(fullSrc, fullDst, StringComparison.Ordinal))
        {
            string tmp = $"{fullDst}.{Environment.ProcessId}.tmp";
            File.Copy(fullSrc, tmp, overwrite: true);
            EnsureExecutableModeBestEffort(tmp);
            File.Move(tmp, fullDst, overwrite: true);
        }
        EnsureExecutableModeBestEffort(fullDst);
    }

    private static void EnsureExecutableModeBestEffort(string path)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        try
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
        catch { }
    }

    private static void TryAdHocCodesignMacBundle(string appBundlePath)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }
        try
        {
            var psi = new ProcessStartInfo("codesign", $"--force --deep --sign - \"{appBundlePath}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            p?.WaitForExit(4000);
        }
        catch { }
    }
}
