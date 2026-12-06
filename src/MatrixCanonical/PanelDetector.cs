using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace MatrixCanonical;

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

    private sealed record DisplayConfigPathDetail(
        string SourceGdiName,
        string FriendlyName,
        string DevicePath,
        double TargetHz,
        bool AdvancedColorSupported,
        bool AdvancedColorEnabled,
        uint SdrWhiteRaw);

    public static IReadOnlyList<DisplayDescriptor> DetectAll(SaverConfig config, bool simulateOled = false)
    {
        var monitors = EnumerateMonitors();
        var configByGdiName = QueryActiveDisplayConfigPaths();
        var dxgiOutputs = DxgiProbe.ProbeAllOutputs();

        var results = new List<DisplayDescriptor>(monitors.Count);
        foreach (var mon in monitors)
        {
            configByGdiName.TryGetValue(mon.DeviceName, out var dc);
            var dxgi = dxgiOutputs.FirstOrDefault(o => o.MonitorHandle == mon.Handle)
                ?? dxgiOutputs.FirstOrDefault(o => string.Equals(o.DeviceName, mon.DeviceName, StringComparison.OrdinalIgnoreCase));

            double hz = GetMonitorHz(mon.DeviceName, dc?.TargetHz ?? 0);
            double dpiScale = GetMonitorDpiScale(mon.Handle);
            string devicePath = dc?.DevicePath ?? string.Empty;
            string friendlyName = !string.IsNullOrWhiteSpace(dc?.FriendlyName) ? dc!.FriendlyName : mon.DeviceName;
            string monitorKey = BuildMonitorKey(devicePath, mon.DeviceName, friendlyName);

            byte[]? edid = ReadEdidFromRegistry(devicePath);
            string? edidMonitorName = ParseEdidMonitorName(edid);
            if (string.IsNullOrWhiteSpace(dc?.FriendlyName) && !string.IsNullOrWhiteSpace(edidMonitorName))
            {
                friendlyName = edidMonitorName!;
            }

            bool advColorEnabled = dc?.AdvancedColorEnabled ?? false;
            bool hdrActive = dxgi is not null
                ? advColorEnabled && dxgi.ColorSpace == DxgiProbe.DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020
                : advColorEnabled;

            double sdrWhiteNits = (dc is not null && dc.SdrWhiteRaw > 0)
                ? (dc.SdrWhiteRaw / 1000.0) * 80.0
                : 80.0;

            uint bpc = dxgi?.BitsPerColor ?? 8;
            int colorSpace = dxgi?.ColorSpace ?? -1;
            float minLum = dxgi?.MinLuminance ?? 0f;
            float maxLum = dxgi?.MaxLuminance ?? 0f;
            float maxFfLum = dxgi?.MaxFullFrameLuminance ?? 0f;

            var (panelTech, source) = ClassifyPanel(
                config,
                simulateOled,
                monitorKey,
                friendlyName,
                edid,
                edidMonitorName,
                hdrActive,
                dxgi);

            results.Add(new DisplayDescriptor(
                mon.Handle,
                mon.DeviceName,
                monitorKey,
                friendlyName,
                devicePath,
                mon.Bounds,
                dpiScale,
                mon.IsPrimary,
                hz,
                hdrActive,
                sdrWhiteNits,
                bpc,
                colorSpace,
                minLum,
                maxLum,
                maxFfLum,
                panelTech,
                source));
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

        int blockCount = edid.Length / 128;
        for (int blk = 1; blk < blockCount; blk++)
        {
            int ext = blk * 128;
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

            while (pos + 3 <= dataEnd)
            {
                byte tag = edid[pos];
                byte payloadLen = edid[pos + 2];
                if (tag == 0 && payloadLen == 0)
                {
                    break;
                }
                if (pos + 3 + payloadLen > dataEnd)
                {
                    break;
                }

                // Tag 0x21 = Display Parameters Data Block; payload byte 27 is block offset 30
                if (tag == 0x21 && payloadLen >= 28 && pos + 30 < dataEnd)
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

    private sealed record RawMonitor(IntPtr Handle, string DeviceName, Rectangle Bounds, bool IsPrimary);

    private static List<RawMonitor> EnumerateMonitors()
    {
        var list = new List<RawMonitor>();
        NativeWin32.MonitorEnumProc callback = (IntPtr hMon, IntPtr _, ref NativeWin32.RECT _, IntPtr _) =>
        {
            var mi = new NativeWin32.MONITORINFOEXW { cbSize = (uint)sizeof(NativeWin32.MONITORINFOEXW) };
            if (NativeWin32.GetMonitorInfoW(hMon, ref mi))
            {
                string dev = NativeWin32.ReadFixedUshortString(mi.szDevice, NativeWin32.CCHDEVICENAME);
                var rc = mi.rcMonitor;
                list.Add(new RawMonitor(
                    hMon,
                    dev,
                    Rectangle.FromLTRB(rc.Left, rc.Top, rc.Right, rc.Bottom),
                    (mi.dwFlags & 1) != 0));
            }
            return true;
        };

        NativeWin32.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return list;
    }

    private static Dictionary<string, DisplayConfigPathDetail> QueryActiveDisplayConfigPaths()
    {
        const int ERROR_INSUFFICIENT_BUFFER = 122;
        var map = new Dictionary<string, DisplayConfigPathDetail>(StringComparer.OrdinalIgnoreCase);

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

        for (int i = 0; i < pathCount; i++)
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

            if (!map.ContainsKey(gdiName))
            {
                map[gdiName] = new DisplayConfigPathDetail(
                    gdiName,
                    friendlyName,
                    devicePath,
                    path.targetInfo.refreshRate.ToHz(),
                    advSupported,
                    advEnabled,
                    sdrRaw);
            }
        }

        return map;
    }

    private static double GetMonitorDpiScale(IntPtr hMonitor)
    {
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

    private static double GetMonitorHz(string gdiDeviceName, double displayConfigHz)
    {
        var dm = new NativeWin32.DEVMODEW { dmSize = (ushort)sizeof(NativeWin32.DEVMODEW) };
        if (NativeWin32.EnumDisplaySettingsExW(gdiDeviceName, NativeWin32.ENUM_CURRENT_SETTINGS, ref dm, 0) &&
            dm.dmDisplayFrequency > 1)
        {
            if (displayConfigHz > 1 && Math.Abs(displayConfigHz - dm.dmDisplayFrequency) < 2.0)
            {
                return Math.Round(displayConfigHz, 2);
            }
            return dm.dmDisplayFrequency;
        }

        return displayConfigHz > 1 ? Math.Round(displayConfigHz, 2) : 60.0;
    }

    private static byte[]? ReadEdidFromRegistry(string monitorDevicePath)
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

    private static string? ParseEdidMonitorName(byte[]? edid)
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
                string raw = Encoding.ASCII.GetString(edid, offset + 5, 13);
                return raw.TrimEnd('\n', '\r', ' ', '\0');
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
