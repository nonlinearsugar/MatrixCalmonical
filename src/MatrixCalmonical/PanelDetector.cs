using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
#if WINDOWS
using Microsoft.Win32;
#endif

namespace MatrixCalmonical;

public enum PanelTech
{
    LCD,
    OLED
}

public sealed record DisplayDescriptor(
    IntPtr MonitorHandle,
    string DeviceName,
    string MonitorKey,
    string FriendlyName,
    string DevicePath,
    Rectangle PhysicalBounds,
    double DpiScale,
    bool IsPrimary,
    double RefreshRateHz,
    bool HdrActive,
    double SdrWhiteNits,
    uint BitsPerColor,
    int DxgiColorSpace,
    float MinLuminance,
    float MaxLuminance,
    float MaxFullFrameLuminance,
    PanelTech PanelTech,
    string ClassificationSource);

internal sealed record RawMonitorInfo(
    IntPtr Handle,
    string DeviceName,
    Rectangle Bounds,
    bool IsPrimary);

internal sealed record DisplayConfigPathDetail(
    string SourceGdiName,
    string FriendlyName,
    string DevicePath,
    double TargetHz,
    bool AdvancedColorSupported,
    bool AdvancedColorEnabled,
    bool WideColorEnforced,
    uint SdrWhiteRaw);

internal interface IDisplayEnvironmentProbe
{
    IReadOnlyList<RawMonitorInfo> EnumerateMonitors();
    IReadOnlyDictionary<string, IReadOnlyList<DisplayConfigPathDetail>> QueryActiveDisplayConfigPaths();
    IReadOnlyList<DxgiOutputInfo> ProbeDxgiOutputs();
    double GetMonitorHz(string gdiDeviceName, double displayConfigHz);
    double GetMonitorDpiScale(IntPtr hMonitor);
    byte[]? ReadEdid(string monitorDevicePath);
}

#if WINDOWS
internal sealed class Win32DisplayEnvironmentProbe : IDisplayEnvironmentProbe
{
    public static Win32DisplayEnvironmentProbe Instance { get; } = new();

    private Win32DisplayEnvironmentProbe()
    {
    }

    public IReadOnlyList<RawMonitorInfo> EnumerateMonitors() =>
        PanelDetector.EnumerateMonitors();

    public IReadOnlyDictionary<string, IReadOnlyList<DisplayConfigPathDetail>> QueryActiveDisplayConfigPaths() =>
        PanelDetector.QueryActiveDisplayConfigPaths();

    public IReadOnlyList<DxgiOutputInfo> ProbeDxgiOutputs() =>
        DxgiProbe.ProbeAllOutputs();

    public double GetMonitorHz(string gdiDeviceName, double displayConfigHz) =>
        PanelDetector.GetMonitorHz(gdiDeviceName, displayConfigHz);

    public double GetMonitorDpiScale(IntPtr hMonitor) =>
        PanelDetector.GetMonitorDpiScale(hMonitor);

    public byte[]? ReadEdid(string monitorDevicePath) =>
        PanelDetector.ReadEdidFromRegistry(monitorDevicePath);
}
#endif

public static unsafe class PanelDetector
{
    private static readonly string[] MiniLedExclusionTokens =
    [
        "NEO G7", "NEO G8", "NEO G9", "G95NC", "G85NB", "G75NB",
        "MINILED", "MINI-LED", "PA32UCG", "PG32UQX", "XV275K", "INZONE M9", "GP27U",
        "342CQR", "342CQPV", "342CQ", "AW2725QF", "AW2725DM"
    ];

    private static readonly string[] OledKeywordTokens =
    [
        "OLED", "QD-OLED", "WOLED"
    ];

    private static readonly string[] OledModelTokens =
    [
        "AW3423DW", "AW3423DWF", "AW3423", "AW3225QF", "AW2725DF", "AW2725Q", "AW2725D",
        "PG32UCDM", "PG32UCDP", "PG27AQDM", "PG27AQDP", "PG27UCDM",
        "PG34WCDM", "PG39WCDM", "PG42UQ", "PG48UQ", "XG27AQDMG", "XG27ACDNG",
        "321URX", "321UPX", "321UP", "271QRX", "271QPX", "341CQP", "341CQPX", "MEG 342C", "MEG342C",
        "FO32U2", "FO32U2P", "FO27Q2", "FO27Q3", "MO34WQC", "MO34WQC2", "CO49DQ",
        "27GS95QE", "27GR95QE", "32GS95UE", "34GS95QE", "39GS95QE", "45GS95QE", "45GR95QE", "48GQ900", "LG TV SSCR",
        "G80SD", "G60SD", "G85SD", "G93SC", "G95SC",
        "27QHD240", "45WQHD240", "TRANSCEND 32", "INZONE M10S"
    ];

    public static IReadOnlyList<DisplayDescriptor> DetectAll(SaverConfig config, bool simulateOled = false) =>
#if WINDOWS
        DetectAll(config, simulateOled, Win32DisplayEnvironmentProbe.Instance);
#else
        DetectAll(config, simulateOled, UnixDisplayEnvironmentProbe.Instance);
#endif

    internal static IReadOnlyList<DisplayDescriptor> DetectAll(
        SaverConfig config,
        bool simulateOled,
        IDisplayEnvironmentProbe probe)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(probe);

        var monitors = probe.EnumerateMonitors() ?? [];
        var configByGdiName = probe.QueryActiveDisplayConfigPaths()
            ?? new Dictionary<string, IReadOnlyList<DisplayConfigPathDetail>>(StringComparer.OrdinalIgnoreCase);
        var dxgiOutputs = DxgiProbe.NormalizeOutputs(probe.ProbeDxgiOutputs());

        var results = new List<DisplayDescriptor>(monitors.Count);
        foreach (var mon in monitors)
        {
            if (mon is null || mon.Bounds.Width <= 0 || mon.Bounds.Height <= 0)
            {
                continue;
            }

            IReadOnlyList<DisplayConfigPathDetail> paths =
                (!string.IsNullOrWhiteSpace(mon.DeviceName) &&
                 configByGdiName.TryGetValue(mon.DeviceName, out var foundPaths) &&
                 foundPaths is not null)
                    ? foundPaths
                    : [];

            var dxgi = (mon.Handle != IntPtr.Zero
                    ? dxgiOutputs.FirstOrDefault(o => o.MonitorHandle == mon.Handle)
                    : null)
                ?? dxgiOutputs.FirstOrDefault(o =>
                    !string.IsNullOrWhiteSpace(mon.DeviceName) &&
                    string.Equals(o.DeviceName, mon.DeviceName, StringComparison.OrdinalIgnoreCase));

            double dpiScale = probe.GetMonitorDpiScale(mon.Handle);
            if (!double.IsFinite(dpiScale) || dpiScale <= 0.0)
            {
                dpiScale = 1.0;
            }

            uint bpc = dxgi?.BitsPerColor ?? 8;
            int colorSpace = dxgi?.ColorSpace ?? -1;
            float minLum = dxgi?.MinLuminance ?? 0f;
            float maxLum = dxgi?.MaxLuminance ?? 0f;
            float maxFfLum = dxgi?.MaxFullFrameLuminance ?? 0f;

            var evaluatedTargets = new List<(
                DisplayConfigPathDetail? Detail,
                string DevicePath,
                string FriendlyName,
                string MonitorKey,
                bool HdrActive,
                double SdrWhiteNits,
                PanelTech PanelTech,
                string Source)>(Math.Max(1, paths.Count));

            if (paths.Count == 0)
            {
                string friendlyName = mon.DeviceName;
                string monitorKey = BuildMonitorKey(string.Empty, mon.DeviceName, friendlyName);
                var (panelTech, source) = ClassifyPanel(
                    config,
                    simulateOled,
                    monitorKey,
                    friendlyName,
                    null,
                    null,
                    false,
                    dxgi);
                evaluatedTargets.Add((null, string.Empty, friendlyName, monitorKey, false, 80.0, panelTech, source));
            }
            else
            {
                foreach (var dc in paths)
                {
                    if (dc is null)
                    {
                        continue;
                    }

                    string devicePath = dc.DevicePath ?? string.Empty;
                    byte[]? edid = string.IsNullOrWhiteSpace(devicePath) ? null : probe.ReadEdid(devicePath);
                    string? edidMonitorName = ParseEdidMonitorName(edid);
                    string friendlyName = !string.IsNullOrWhiteSpace(dc.FriendlyName)
                        ? dc.FriendlyName
                        : (!string.IsNullOrWhiteSpace(edidMonitorName) ? edidMonitorName! : mon.DeviceName);
                    string monitorKey = BuildMonitorKey(devicePath, mon.DeviceName, friendlyName);

                    // Win11 Auto Color Management (ACM) sets AdvancedColorEnabled=true AND WideColorEnforced=true
                    // on SDR displays. When DXGI output telemetry is unavailable, do NOT misclassify ACM SDR as HDR.
                    bool hdrActive = dxgi is not null
                        ? dc.AdvancedColorEnabled && dxgi.ColorSpace == DxgiProbe.DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020
                        : dc.AdvancedColorEnabled && !dc.WideColorEnforced;

                    double sdrWhiteNits = dc.SdrWhiteRaw > 0
                        ? (dc.SdrWhiteRaw / 1000.0) * 80.0
                        : 80.0;

                    var (panelTech, source) = ClassifyPanel(
                        config,
                        simulateOled,
                        monitorKey,
                        friendlyName,
                        edid,
                        edidMonitorName,
                        hdrActive,
                        dxgi);

                    evaluatedTargets.Add((dc, devicePath, friendlyName, monitorKey, hdrActive, sdrWhiteNits, panelTech, source));
                }

                if (evaluatedTargets.Count == 0)
                {
                    string friendlyName = mon.DeviceName;
                    string monitorKey = BuildMonitorKey(string.Empty, mon.DeviceName, friendlyName);
                    var (panelTech, source) = ClassifyPanel(
                        config,
                        simulateOled,
                        monitorKey,
                        friendlyName,
                        null,
                        null,
                        false,
                        dxgi);
                    evaluatedTargets.Add((null, string.Empty, friendlyName, monitorKey, false, 80.0, panelTech, source));
                }
            }

            // In Clone / Duplicate mode, multiple physical targets share one GDI source; protect as OLED if ANY
            // cloned target on that source classifies as OLED.
            var chosen = evaluatedTargets[0];
            foreach (var candidate in evaluatedTargets)
            {
                if (candidate.PanelTech == PanelTech.OLED)
                {
                    chosen = candidate;
                    break;
                }
            }

            double configHz = chosen.Detail?.TargetHz ?? paths.FirstOrDefault(p => p is not null)?.TargetHz ?? 0;
            double hz = probe.GetMonitorHz(mon.DeviceName, configHz);
            if (!double.IsFinite(hz) || hz <= 1.0)
            {
                hz = 60.0;
            }

            results.Add(new DisplayDescriptor(
                mon.Handle,
                mon.DeviceName,
                chosen.MonitorKey,
                chosen.FriendlyName,
                chosen.DevicePath,
                mon.Bounds,
                dpiScale,
                mon.IsPrimary,
                hz,
                chosen.HdrActive,
                chosen.SdrWhiteNits,
                bpc,
                colorSpace,
                minLum,
                maxLum,
                maxFfLum,
                chosen.PanelTech,
                chosen.Source));
        }

        // Primary monitor first, then left-to-right, top-to-bottom
        return results
            .OrderByDescending(d => d.IsPrimary)
            .ThenBy(d => d.PhysicalBounds.Left)
            .ThenBy(d => d.PhysicalBounds.Top)
            .ToList();
    }

    internal static (PanelTech Tech, string Source) ClassifyPanel(
        SaverConfig config,
        bool simulateOled,
        string monitorKey,
        string friendlyName,
        byte[]? edid,
        string? edidMonitorName,
        bool hdrActive,
        DxgiOutputInfo? dxgi)
    {
        // Priority 1: CLI / User Override
        if (simulateOled)
        {
            return (PanelTech.OLED, "SimulateOledFlag");
        }

        if (config.MonitorOverrides.TryGetValue(monitorKey, out var userOverride) &&
            userOverride != MonitorPanelOverride.Auto)
        {
            return userOverride == MonitorPanelOverride.ForceOLED
                ? (PanelTech.OLED, "UserOverride_ForceOLED")
                : (PanelTech.LCD, "UserOverride_ForceLCD");
        }

        // Priority 2: DisplayID 2.x Hardware Truth (Extension 0x70 -> Data Block 0x21 -> payload byte 27 [block offset 30] bits [6:4])
        if (TryClassifyDisplayId2(edid, out PanelTech didTech, out string didSource))
        {
            return (didTech, didSource);
        }

        // Priority 3: EDID 0xFC / Model Signature (Mini-LED & LCD exclusions BEFORE OLED keyword / bounded-model match)
        string combinedNames = $"{friendlyName} {edidMonitorName}".ToUpperInvariant();
        foreach (string excl in MiniLedExclusionTokens)
        {
            if (combinedNames.Contains(excl, StringComparison.Ordinal))
            {
                return (PanelTech.LCD, $"EdidModel_MiniLedExclusion:{excl}");
            }
        }

        foreach (string kw in OledKeywordTokens)
        {
            if (combinedNames.Contains(kw, StringComparison.Ordinal))
            {
                return (PanelTech.OLED, $"EdidModel_OledSignature:{kw}");
            }
        }

        foreach (string model in OledModelTokens)
        {
            if (ContainsBoundedModelToken(combinedNames, model))
            {
                return (PanelTech.OLED, $"EdidModel_OledSignature:{model}");
            }
        }

        // Priority 4: Guarded DXGI HDR ABL Heuristic (requires >= 450 nits peak and >= 1.75x peak/full-frame ABL ratio
        // so DisplayHDR 400 VA LCDs with 0-minLuminance EDID metadata are never misclassified as OLED)
        if (hdrActive &&
            dxgi is not null &&
            dxgi.MaxFullFrameLuminance > 0f &&
            dxgi.MinLuminance <= 0.0005f &&
            dxgi.MaxLuminance >= 450f &&
            dxgi.MaxFullFrameLuminance <= 310f &&
            (dxgi.MaxLuminance / dxgi.MaxFullFrameLuminance) >= 1.75f)
        {
            return (PanelTech.OLED, "DxgiHdrAblHeuristic");
        }

        return (PanelTech.LCD, "DefaultLcd");
    }

    internal static bool ContainsBoundedModelToken(string upperHaystack, string upperToken)
    {
        if (string.IsNullOrEmpty(upperHaystack) || string.IsNullOrEmpty(upperToken))
        {
            return false;
        }

        int searchFrom = 0;
        while (searchFrom <= upperHaystack.Length - upperToken.Length)
        {
            int idx = upperHaystack.IndexOf(upperToken, searchFrom, StringComparison.Ordinal);
            if (idx < 0)
            {
                return false;
            }

            bool leftOk = char.IsDigit(upperToken[0])
                ? (idx == 0 || !char.IsDigit(upperHaystack[idx - 1]))
                : (idx == 0 || !char.IsLetterOrDigit(upperHaystack[idx - 1]));

            int end = idx + upperToken.Length;
            bool rightOk = end == upperHaystack.Length || !char.IsLetterOrDigit(upperHaystack[end]);

            if (leftOk && rightOk)
            {
                return true;
            }

            searchFrom = idx + 1;
        }

        return false;
    }

    internal static bool TryClassifyDisplayId2(byte[]? edid, out PanelTech tech, out string source)
    {
        tech = PanelTech.LCD;
        source = string.Empty;
        if (edid is null || edid.Length < 256)
        {
            return false;
        }

        int blockCount = Math.Min(edid.Length / 128, 256);
        for (int blk = 1; blk < blockCount; blk++)
        {
            int ext = blk * 128;
            if (ext + 128 > edid.Length)
            {
                break;
            }
            if (edid[ext] != 0x70)
            {
                continue;
            }

            // DisplayID 2.x has version major nibble >= 2 (e.g., 0x20)
            int majorVersion = (edid[ext + 1] >> 4) & 0x0F;
            if (majorVersion < 2)
            {
                continue;
            }

            int sectionLen = edid[ext + 2];
            int dataEnd = Math.Min(ext + 127, ext + 5 + sectionLen);
            int pos = ext + 5;

            while (pos + 3 <= dataEnd && pos + 3 <= edid.Length)
            {
                byte tag = edid[pos];
                byte payloadLen = edid[pos + 2];
                if (tag == 0 && payloadLen == 0)
                {
                    break;
                }
                if (pos + 3 + payloadLen > dataEnd || pos + 3 + payloadLen > edid.Length)
                {
                    break;
                }

                // Tag 0x21 = Display Parameters Data Block; payload byte 27 is block offset 30
                if (tag == 0x21 && payloadLen >= 28 && pos + 30 < dataEnd && pos + 30 < edid.Length)
                {
                    int displayTechBits = (edid[pos + 30] >> 4) & 0x07;
                    if (displayTechBits == 0x02)
                    {
                        tech = PanelTech.OLED;
                        source = "DisplayId2_Tag21_Oled";
                        return true;
                    }
                    if (displayTechBits == 0x01)
                    {
                        tech = PanelTech.LCD;
                        source = "DisplayId2_Tag21_Lcd";
                        return true;
                    }
                }

                pos += 3 + payloadLen;
            }
        }

        return false;
    }

#if WINDOWS
    internal static List<RawMonitorInfo> EnumerateMonitors()
    {
        var list = new List<RawMonitorInfo>();
        NativeWin32.MonitorEnumProc callback = (IntPtr hMon, IntPtr _, ref NativeWin32.RECT _, IntPtr _) =>
        {
            var mi = new NativeWin32.MONITORINFOEXW { cbSize = (uint)sizeof(NativeWin32.MONITORINFOEXW) };
            if (NativeWin32.GetMonitorInfoW(hMon, ref mi))
            {
                string dev = NativeWin32.ReadFixedUshortString(mi.szDevice, NativeWin32.CCHDEVICENAME);
                var rc = mi.rcMonitor;
                var bounds = Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom);
                if (bounds.Width > 0 && bounds.Height > 0)
                {
                    list.Add(new RawMonitorInfo(
                        hMon,
                        dev,
                        bounds,
                        (mi.dwFlags & 1) != 0));
                }
            }
            return true;
        };

        NativeWin32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return list;
    }

    internal static IReadOnlyDictionary<string, IReadOnlyList<DisplayConfigPathDetail>> QueryActiveDisplayConfigPaths()
    {
        const int ERROR_INSUFFICIENT_BUFFER = 122;
        var map = new Dictionary<string, IReadOnlyList<DisplayConfigPathDetail>>(StringComparer.OrdinalIgnoreCase);

        NativeWin32.DISPLAYCONFIG_PATH_INFO[] paths = [];
        uint pathCount = 0;
        bool queried = false;

        // The topology can change between GetDisplayConfigBufferSizes and QueryDisplayConfig (hot-plug, DPMS wake);
        // QueryDisplayConfig then returns ERROR_INSUFFICIENT_BUFFER and must be retried with fresh sizes.
        for (int attempt = 0; attempt < 3 && !queried; attempt++)
        {
            if (NativeWin32.GetDisplayConfigBufferSizes(
                NativeWin32.QDC_ONLY_ACTIVE_PATHS,
                out pathCount,
                out uint modeCount) != 0 || pathCount == 0)
            {
                return map;
            }

            paths = new NativeWin32.DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new NativeWin32.DISPLAYCONFIG_MODE_INFO[modeCount];
            int rc = NativeWin32.QueryDisplayConfig(
                NativeWin32.QDC_ONLY_ACTIVE_PATHS,
                ref pathCount,
                paths,
                ref modeCount,
                modes,
                IntPtr.Zero);
            if (rc == 0)
            {
                queried = true;
            }
            else if (rc != ERROR_INSUFFICIENT_BUFFER)
            {
                return map;
            }
        }

        if (!queried)
        {
            return map;
        }

        int count = (int)Math.Min(pathCount, (uint)paths.Length);
        for (int i = 0; i < count; i++)
        {
            ref readonly var path = ref paths[i];

            var srcName = new NativeWin32.DISPLAYCONFIG_SOURCE_DEVICE_NAME
            {
                header = new NativeWin32.DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = NativeWin32.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                    size = (uint)sizeof(NativeWin32.DISPLAYCONFIG_SOURCE_DEVICE_NAME),
                    adapterId = path.sourceInfo.adapterId,
                    id = path.sourceInfo.id
                }
            };
            if (NativeWin32.DisplayConfigGetDeviceInfo((IntPtr)(&srcName)) != 0)
            {
                continue;
            }

            string gdiName = NativeWin32.ReadFixedUshortString(srcName.viewGdiDeviceName, 32);
            if (string.IsNullOrWhiteSpace(gdiName))
            {
                continue;
            }

            string friendlyName = string.Empty;
            string devicePath = string.Empty;
            var tgtName = new NativeWin32.DISPLAYCONFIG_TARGET_DEVICE_NAME
            {
                header = new NativeWin32.DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = NativeWin32.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                    size = (uint)sizeof(NativeWin32.DISPLAYCONFIG_TARGET_DEVICE_NAME),
                    adapterId = path.targetInfo.adapterId,
                    id = path.targetInfo.id
                }
            };
            if (NativeWin32.DisplayConfigGetDeviceInfo((IntPtr)(&tgtName)) == 0)
            {
                friendlyName = NativeWin32.ReadFixedUshortString(tgtName.monitorFriendlyDeviceName, 64);
                devicePath = NativeWin32.ReadFixedUshortString(tgtName.monitorDevicePath, 128);
            }

            bool advSupported = false;
            bool advEnabled = false;
            bool wideColorEnforced = false;
            var advColor = new NativeWin32.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO
            {
                header = new NativeWin32.DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = NativeWin32.DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO,
                    size = (uint)sizeof(NativeWin32.DISPLAYCONFIG_GET_ADVANCED_COLOR_INFO),
                    adapterId = path.targetInfo.adapterId,
                    id = path.targetInfo.id
                }
            };
            if (NativeWin32.DisplayConfigGetDeviceInfo((IntPtr)(&advColor)) == 0)
            {
                advSupported = advColor.AdvancedColorSupported;
                advEnabled = advColor.AdvancedColorEnabled;
                wideColorEnforced = advColor.WideColorEnforced;
            }

            uint sdrRaw = 1000;
            var sdrWhite = new NativeWin32.DISPLAYCONFIG_SDR_WHITE_LEVEL
            {
                header = new NativeWin32.DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    type = NativeWin32.DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL,
                    size = (uint)sizeof(NativeWin32.DISPLAYCONFIG_SDR_WHITE_LEVEL),
                    adapterId = path.targetInfo.adapterId,
                    id = path.targetInfo.id
                }
            };
            if (NativeWin32.DisplayConfigGetDeviceInfo((IntPtr)(&sdrWhite)) == 0 && sdrWhite.SDRWhiteLevel > 0)
            {
                sdrRaw = sdrWhite.SDRWhiteLevel;
            }

            if (!map.TryGetValue(gdiName, out var existing))
            {
                var list = new List<DisplayConfigPathDetail>();
                map[gdiName] = list;
                existing = list;
            }

            ((List<DisplayConfigPathDetail>)existing).Add(new DisplayConfigPathDetail(
                gdiName,
                friendlyName,
                devicePath,
                path.targetInfo.refreshRate.ToHz(),
                advSupported,
                advEnabled,
                wideColorEnforced,
                sdrRaw));
        }

        return map;
    }

    internal static double GetMonitorDpiScale(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero)
        {
            return 1.0;
        }

        try
        {
            if (NativeWin32.GetDpiForMonitor(hMonitor, NativeWin32.MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 &&
                dpiX >= 48 && dpiX <= 480)
            {
                return Math.Round(dpiX / 96.0, 4);
            }
        }
        catch { }

        return 1.0;
    }

    internal static double GetMonitorHz(string gdiDeviceName, double displayConfigHz)
    {
        if (!string.IsNullOrWhiteSpace(gdiDeviceName))
        {
            var dm = new NativeWin32.DEVMODEW { dmSize = (ushort)sizeof(NativeWin32.DEVMODEW) };
            if (NativeWin32.EnumDisplaySettingsExW(gdiDeviceName, NativeWin32.ENUM_CURRENT_SETTINGS, ref dm, 0) &&
                dm.dmDisplayFrequency > 1)
            {
                if (double.IsFinite(displayConfigHz) &&
                    displayConfigHz > 1 &&
                    Math.Abs(displayConfigHz - dm.dmDisplayFrequency) < 2.0)
                {
                    return Math.Round(displayConfigHz, 2);
                }
                return dm.dmDisplayFrequency;
            }
        }

        return double.IsFinite(displayConfigHz) && displayConfigHz > 1
            ? Math.Round(displayConfigHz, 2)
            : 60.0;
    }

    internal static byte[]? ReadEdidFromRegistry(string monitorDevicePath)
    {
        if (string.IsNullOrWhiteSpace(monitorDevicePath))
        {
            return null;
        }

        // Example: \\?\DISPLAY#SAM7476#7&36b48320&0&UID512#{e6f07b5f-ee97-4a90-b076-33f57bf4eaa7}
        string[] parts = monitorDevicePath.Split('#', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3)
        {
            return null;
        }

        string hwId = parts[1];
        string instanceId = parts[2];
        if (string.IsNullOrWhiteSpace(hwId) ||
            string.IsNullOrWhiteSpace(instanceId) ||
            hwId.Contains('\\') ||
            instanceId.Contains('\\'))
        {
            return null;
        }

        string subKey = $@"SYSTEM\CurrentControlSet\Enum\DISPLAY\{hwId}\{instanceId}\Device Parameters";

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(subKey, writable: false);
            return key?.GetValue("EDID") as byte[];
        }
        catch
        {
            return null;
        }
    }
#endif

    internal static string? ParseEdidMonitorName(byte[]? edid)
    {
        if (edid is null || edid.Length < 128)
        {
            return null;
        }

        for (int offset = 54; offset <= 108; offset += 18)
        {
            if (edid[offset] == 0x00 &&
                edid[offset + 1] == 0x00 &&
                edid[offset + 3] == 0xFC)
            {
                var sb = new StringBuilder(13);
                for (int i = 0; i < 13; i++)
                {
                    byte b = edid[offset + 5 + i];
                    if (b == 0x00 || b == 0x0A || b == 0x0D)
                    {
                        break;
                    }
                    if (b >= 0x20 && b <= 0x7E)
                    {
                        sb.Append((char)b);
                    }
                }

                string cleaned = sb.ToString().Trim();
                if (!string.IsNullOrEmpty(cleaned))
                {
                    return cleaned;
                }
            }
        }

        return null;
    }

    private static string BuildMonitorKey(string devicePath, string deviceName, string friendlyName)
    {
        if (!string.IsNullOrWhiteSpace(devicePath))
        {
            string[] parts = devicePath.Split('#', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 3)
            {
                return $"{parts[1]}\\{parts[2]}";
            }
        }

        return $"{deviceName}|{friendlyName}";
    }
}
