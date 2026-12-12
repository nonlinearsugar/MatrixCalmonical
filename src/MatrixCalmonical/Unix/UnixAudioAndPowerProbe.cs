using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace MatrixCalmonical;

/// <summary>
/// Zero-daemon native OS active-audio, read-only Now Playing metadata, and display-sleep power state detectors for
/// Linux (ALSA/PipeWire procfs, DRM DPMS sysfs, MPRIS read-only) and macOS (CoreAudio DeviceIsRunningSomewhere &amp;
/// CoreGraphics CGDisplayIsAsleep).
/// </summary>
internal static class UnixAudioAndPowerProbe
{
    private const string MacCoreAudioLib = "/System/Library/Frameworks/CoreAudio.framework/CoreAudio";
    private const string MacCoreGraphicsLib = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";

    // FourCC constants in big-endian numeric value on macOS CoreAudio:
    // kAudioObjectSystemObject = 1
    // kAudioHardwarePropertyDefaultOutputDevice = 'dOut' (0x644F7574)
    // kAudioDevicePropertyDeviceIsRunningSomewhere = 'gone' (0x676F6E65)
    // kAudioObjectPropertyScopeGlobal = 'glob' (0x676C6F62)
    private const uint KAudioObjectSystemObject = 1;
    private const uint KPropDefaultOutputDevice = 0x644F7574;
    private const uint KPropDeviceIsRunningSomewhere = 0x676F6E65;
    private const uint KScopeGlobal = 0x676C6F62;

    [StructLayout(LayoutKind.Sequential)]
    private struct AudioObjectPropertyAddress
    {
        public uint Selector;
        public uint Scope;
        public uint Element;
    }

    public static bool IsExternalAudioPlaying()
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                return IsLinuxAudioPlaying();
            }
            if (OperatingSystem.IsMacOS())
            {
                return IsMacCoreAudioPlaying();
            }
        }
        catch { }
        return false;
    }

    public static bool AreDisplaysAsleep()
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                return AreLinuxDisplaysAsleep();
            }
            if (OperatingSystem.IsMacOS())
            {
                return IsMacMainDisplayAsleep();
            }
        }
        catch { }
        return false;
    }

    public static string? TryReadExternalNowPlayingLine()
    {
        try
        {
            if (OperatingSystem.IsLinux())
            {
                // Strictly read-only MPRIS query via playerctl (never invokes play/pause)
                var psi = new ProcessStartInfo("playerctl", "metadata --format \"{{status}}|{{artist}}|{{title}}|{{playerName}}\"")
                {
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using var p = Process.Start(psi);
                if (p is null) return null;
                string line = p.StandardOutput.ReadToEnd().Trim();
                if (!p.WaitForExit(450) || p.ExitCode != 0 || string.IsNullOrEmpty(line))
                {
                    return null;
                }

                string[] parts = line.Split('|');
                if (parts.Length >= 3 && parts[0].Equals("Playing", StringComparison.OrdinalIgnoreCase))
                {
                    string artist = parts[1].Trim();
                    string title = parts[2].Trim();
                    string player = parts.Length >= 4 ? parts[3].Trim().ToUpperInvariant() : "";
                    if (!string.IsNullOrEmpty(title))
                    {
                        string prefix = string.IsNullOrEmpty(artist) ? "" : $"{artist} — ";
                        string suffix = string.IsNullOrEmpty(player) ? "" : $" [{player}]";
                        return $"> EXTERNAL // {prefix}{title}{suffix}";
                    }
                }
            }
        }
        catch { }
        return null;
    }

    private static bool IsLinuxAudioPlaying()
    {
        if (!OperatingSystem.IsLinux())
        {
            return false;
        }
        // 1. Fast zero-subprocess kernel ALSA/PipeWire playback substream check
        if (Directory.Exists("/proc/asound"))
        {
            bool sawCard = false;
            foreach (string cardDir in Directory.EnumerateDirectories("/proc/asound", "card*"))
            {
                foreach (string pcmDir in Directory.EnumerateDirectories(cardDir, "pcm*p"))
                {
                    sawCard = true;
                    foreach (string subDir in Directory.EnumerateDirectories(pcmDir, "sub*"))
                    {
                        string statusFile = Path.Combine(subDir, "status");
                        if (File.Exists(statusFile))
                        {
                            string text = File.ReadAllText(statusFile);
                            if (text.Contains("state: RUNNING", StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }
                    }
                }
            }
            if (sawCard)
            {
                return false;
            }
        }

        // 2. Container / sandboxed PipeWire-Pulse fallback
        var psi = new ProcessStartInfo("pactl", "list sink-inputs")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi);
        if (proc is not null)
        {
            string outText = proc.StandardOutput.ReadToEnd();
            if (proc.WaitForExit(500) && proc.ExitCode == 0)
            {
                return outText.Contains("Corked: no", StringComparison.OrdinalIgnoreCase);
            }
        }
        return false;
    }

    private static unsafe bool IsMacCoreAudioPlaying()
    {
        if (!NativeLibrary.TryLoad(MacCoreAudioLib, out IntPtr lib))
        {
            return false;
        }
        if (!NativeLibrary.TryGetExport(lib, "AudioObjectGetPropertyData", out IntPtr fnPtr))
        {
            return false;
        }

        var getProp = (delegate* unmanaged[Cdecl]<uint, AudioObjectPropertyAddress*, uint, IntPtr, uint*, void*, int>)fnPtr;
        var addrDev = new AudioObjectPropertyAddress
        {
            Selector = KPropDefaultOutputDevice,
            Scope = KScopeGlobal,
            Element = 0
        };
        uint deviceId = 0;
        uint size = sizeof(uint);
        if (getProp(KAudioObjectSystemObject, &addrDev, 0, IntPtr.Zero, &size, &deviceId) != 0 || deviceId == 0)
        {
            return false;
        }

        var addrRun = new AudioObjectPropertyAddress
        {
            Selector = KPropDeviceIsRunningSomewhere,
            Scope = KScopeGlobal,
            Element = 0
        };
        uint isRunning = 0;
        size = sizeof(uint);
        if (getProp(deviceId, &addrRun, 0, IntPtr.Zero, &size, &isRunning) != 0)
        {
            return false;
        }
        return isRunning != 0;
    }

    private static bool AreLinuxDisplaysAsleep()
    {
        if (Directory.Exists("/sys/class/drm"))
        {
            int connectedCount = 0;
            int asleepCount = 0;
            foreach (string dir in Directory.EnumerateDirectories("/sys/class/drm", "card*-*"))
            {
                string statusPath = Path.Combine(dir, "status");
                string dpmsPath = Path.Combine(dir, "dpms");
                if (!File.Exists(statusPath) || !File.Exists(dpmsPath))
                {
                    continue;
                }
                if (!File.ReadAllText(statusPath).Trim().Equals("connected", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                connectedCount++;
                string dpms = File.ReadAllText(dpmsPath).Trim();
                if (!dpms.Equals("On", StringComparison.OrdinalIgnoreCase))
                {
                    asleepCount++;
                }
            }
            if (connectedCount > 0)
            {
                return asleepCount == connectedCount;
            }
        }
        return false;
    }

    private static unsafe bool IsMacMainDisplayAsleep()
    {
        if (!NativeLibrary.TryLoad(MacCoreGraphicsLib, out IntPtr lib))
        {
            return false;
        }
        if (!NativeLibrary.TryGetExport(lib, "CGMainDisplayID", out IntPtr mainFn) ||
            !NativeLibrary.TryGetExport(lib, "CGDisplayIsAsleep", out IntPtr asleepFn))
        {
            return false;
        }

        var getMain = (delegate* unmanaged[Cdecl]<uint>)mainFn;
        var isAsleep = (delegate* unmanaged[Cdecl]<uint, int>)asleepFn;
        uint displayId = getMain();
        return displayId != 0 && isAsleep(displayId) != 0;
    }

    public static double GetSystemIdleSeconds()
    {
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                return GetMacCoreGraphicsIdleSeconds();
            }
            if (OperatingSystem.IsLinux())
            {
                return GetLinuxX11IdleSeconds();
            }
        }
        catch { }
        return 0.0;
    }

    private static unsafe double GetMacCoreGraphicsIdleSeconds()
    {
        if (!NativeLibrary.TryLoad(MacCoreGraphicsLib, out IntPtr lib))
        {
            return 0.0;
        }
        if (!NativeLibrary.TryGetExport(lib, "CGEventSourceSecondsSinceLastEventType", out IntPtr idleFn))
        {
            return 0.0;
        }

        // kCGEventSourceStateHIDSystemState = 1, kCGAnyInputEventType = ~0u (0xFFFFFFFF)
        var fn = (delegate* unmanaged[Cdecl]<int, uint, double>)idleFn;
        double sec = fn(1, 0xFFFFFFFFu);
        return double.IsFinite(sec) && sec > 0.0 ? sec : 0.0;
    }

    private static double GetLinuxX11IdleSeconds()
    {
        if (!OperatingSystem.IsLinux())
        {
            return 0.0;
        }
        var psi = new ProcessStartInfo("xprintidle")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        using var proc = Process.Start(psi);
        if (proc is not null)
        {
            string raw = proc.StandardOutput.ReadToEnd().Trim();
            if (proc.WaitForExit(400) && proc.ExitCode == 0 &&
                long.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out long ms) &&
                ms >= 0)
            {
                return ms / 1000.0;
            }
        }
        return 0.0;
    }
}
