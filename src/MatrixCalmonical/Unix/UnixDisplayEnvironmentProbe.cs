using System.Buffers.Binary;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MatrixCalmonical;

internal sealed record MacEdidRecord(
    ushort VendorId,
    ushort ProductId,
    uint SerialNumber,
    string? MonitorName,
    byte[] RawEdid);

internal sealed record ParsedUnixDisplay(
    string ConnectorName,
    string FriendlyName,
    Rectangle Bounds,
    double DpiScale,
    bool IsPrimary,
    double RefreshRateHz,
    bool HdrActive,
    byte[]? Edid);

/// <summary>
/// Cross-platform hardware monitor, refresh-rate, HiDPI, and raw EDID/DisplayID 2.x probe for Linux (kernel DRM sysfs
/// /sys/class/drm/card*-*/edid + xrandr/wlr-randr) and macOS (AppKit NSScreen telemetry + system_profiler fallback).
/// Feeds directly into PanelDetector.DetectAll so OLED burn-in protection (Lissajous orbit, 3D drift, luminance caps)
/// and Mini-LED exclusions behave identically across Windows, Linux, and macOS.
/// </summary>
internal sealed class UnixDisplayEnvironmentProbe : IDisplayEnvironmentProbe
{
    public static UnixDisplayEnvironmentProbe Instance { get; } = new();

    private readonly object _sync = new();
    private IReadOnlyList<ParsedUnixDisplay>? _nativeHostOverride;

    private UnixDisplayEnvironmentProbe()
    {
    }

    public void SetNativeHostDisplays(IReadOnlyList<ParsedUnixDisplay>? displays)
    {
        lock (_sync)
        {
            _nativeHostOverride = displays;
        }
    }

    private IReadOnlyList<ParsedUnixDisplay> SnapshotDisplays()
    {
        lock (_sync)
        {
            if (_nativeHostOverride is { Count: > 0 })
            {
                return _nativeHostOverride;
            }
        }

        List<ParsedUnixDisplay> probed = OperatingSystem.IsMacOS()
            ? ProbeMacDisplays()
            : OperatingSystem.IsLinux()
                ? ProbeLinuxDisplays()
                : [];

        if (probed.Count > 0)
        {
            return probed;
        }

        // Headless CI / Xvfb / SSH fallback so --self-test always has a deterministic 1080p60 primary viewport
        return
        [
            new ParsedUnixDisplay(
                ConnectorName: "DISPLAY-0",
                FriendlyName: OperatingSystem.IsMacOS() ? "macOS Virtual Display" : "Linux Virtual Display",
                Bounds: new Rectangle(0, 0, 1920, 1080),
                DpiScale: 1.0,
                IsPrimary: true,
                RefreshRateHz: 60.0,
                HdrActive: false,
                Edid: null)
        ];
    }

    public IReadOnlyList<RawMonitorInfo> EnumerateMonitors()
    {
        var list = SnapshotDisplays();
        var raw = new List<RawMonitorInfo>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            var d = list[i];
            raw.Add(new RawMonitorInfo(
                Handle: new IntPtr(i + 1),
                DeviceName: d.ConnectorName,
                Bounds: d.Bounds,
                IsPrimary: d.IsPrimary));
        }
        return raw;
    }

    public IReadOnlyDictionary<string, IReadOnlyList<DisplayConfigPathDetail>> QueryActiveDisplayConfigPaths()
    {
        var list = SnapshotDisplays();
        var map = new Dictionary<string, IReadOnlyList<DisplayConfigPathDetail>>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in list)
        {
            map[d.ConnectorName] =
            [
                new DisplayConfigPathDetail(
                    SourceGdiName: d.ConnectorName,
                    FriendlyName: d.FriendlyName,
                    DevicePath: $"UNIX#{d.ConnectorName}#{SanitizeToken(d.FriendlyName)}",
                    TargetHz: d.RefreshRateHz,
                    AdvancedColorSupported: d.HdrActive,
                    AdvancedColorEnabled: d.HdrActive,
                    WideColorEnforced: false,
                    SdrWhiteRaw: d.HdrActive ? 2000u : 1000u)
            ];
        }
        return map;
    }

    public IReadOnlyList<DxgiOutputInfo> ProbeDxgiOutputs()
    {
        var list = SnapshotDisplays();
        var outputs = new List<DxgiOutputInfo>(list.Count);
        for (int i = 0; i < list.Count; i++)
        {
            var d = list[i];
            if (!d.HdrActive)
            {
                continue;
            }
            outputs.Add(new DxgiOutputInfo(
                MonitorHandle: new IntPtr(i + 1),
                DeviceName: d.ConnectorName,
                BitsPerColor: 10,
                ColorSpace: DxgiProbe.DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020,
                MinLuminance: 0.0f,
                MaxLuminance: 1000.0f,
                MaxFullFrameLuminance: 250.0f));
        }
        return outputs;
    }

    public double GetMonitorHz(string gdiDeviceName, double displayConfigHz) =>
        double.IsFinite(displayConfigHz) && displayConfigHz > 1.0 ? Math.Round(displayConfigHz, 2) : 60.0;

    public double GetMonitorDpiScale(IntPtr hMonitor)
    {
        var list = SnapshotDisplays();
        int idx = (int)hMonitor.ToInt64() - 1;
        if (idx >= 0 && idx < list.Count)
        {
            double s = list[idx].DpiScale;
            return double.IsFinite(s) && s > 0.0 ? s : 1.0;
        }
        return 1.0;
    }

    public byte[]? ReadEdid(string monitorDevicePath)
    {
        if (string.IsNullOrWhiteSpace(monitorDevicePath))
        {
            return null;
        }
        string[] parts = monitorDevicePath.Split('#', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2)
        {
            return null;
        }
        string connector = parts[1];
        var match = SnapshotDisplays().FirstOrDefault(d =>
            string.Equals(d.ConnectorName, connector, StringComparison.OrdinalIgnoreCase));
        return match?.Edid;
    }

    // -------------------------------------------------------------------------
    // Linux Hardware Probing (/sys/class/drm/card*-*/edid + xrandr / wlr-randr)
    // -------------------------------------------------------------------------

    private static List<ParsedUnixDisplay> ProbeLinuxDisplays()
    {
        var drmEdids = ReadLinuxDrmConnectedEdids();
        double envScale = DetectLinuxDesktopScale();

        string? xrandrText = RunQuickCommand("xrandr", "--query", timeoutMs: 1200);
        if (!string.IsNullOrWhiteSpace(xrandrText))
        {
            var parsed = ParseXrandrOutput(xrandrText, drmEdids, envScale);
            if (parsed.Count > 0)
            {
                return parsed;
            }
        }

        string? wlrText = RunQuickCommand("wlr-randr", "", timeoutMs: 1200);
        if (!string.IsNullOrWhiteSpace(wlrText))
        {
            var parsedWlr = ParseWlrRandrOutput(wlrText, drmEdids, envScale);
            if (parsedWlr.Count > 0)
            {
                return parsedWlr;
            }
        }

        // Pure sysfs DRM fallback (Wayland compositors without xrandr/wlr-randr CLI)
        if (drmEdids.Count > 0)
        {
            var fromDrm = new List<ParsedUnixDisplay>();
            int xOffset = 0;
            bool first = true;
            foreach (var (conn, info) in drmEdids)
            {
                int w = info.Width > 0 ? info.Width : 1920;
                int h = info.Height > 0 ? info.Height : 1080;
                string? edidName = PanelDetector.ParseEdidMonitorName(info.Edid);
                string friendly = !string.IsNullOrWhiteSpace(edidName) ? edidName! : conn;
                fromDrm.Add(new ParsedUnixDisplay(
                    ConnectorName: conn,
                    FriendlyName: friendly,
                    Bounds: new Rectangle(xOffset, 0, w, h),
                    DpiScale: envScale,
                    IsPrimary: first,
                    RefreshRateHz: 60.0,
                    HdrActive: false,
                    Edid: info.Edid));
                xOffset += w;
                first = false;
            }
            return fromDrm;
        }

        return [];
    }

    internal static List<ParsedUnixDisplay> ParseXrandrOutput(
        string xrandrText,
        IReadOnlyDictionary<string, (byte[]? Edid, int Width, int Height)>? drmEdids = null,
        double defaultScale = 1.0)
    {
        var results = new List<ParsedUnixDisplay>();
        if (string.IsNullOrWhiteSpace(xrandrText))
        {
            return results;
        }

        // Example header: "DP-1 connected primary 3840x2160+0+0 (normal left inverted right x axis y axis) 698mm x 393mm"
        var headerRx = new Regex(
            @"^(?<name>\S+)\s+connected(?<primary>\s+primary)?\s+(?<w>\d+)x(?<h>\d+)\+(?<x>-?\d+)\+(?<y>-?\d+)",
            RegexOptions.Compiled);
        // Example mode line: "   3840x2160     60.00 + 239.99*+ 120.00  "
        var activeHzRx = new Regex(@"(?<hz>\d+(?:\.\d+)?)\*", RegexOptions.Compiled);

        string[] lines = xrandrText.Replace("\r\n", "\n").Split('\n');
        string? curName = null;
        bool curPrimary = false;
        Rectangle curBounds = default;
        double curHz = 60.0;
        bool foundActiveHz = false;

        void FlushCurrent()
        {
            if (curName is null || curBounds.Width <= 0 || curBounds.Height <= 0)
            {
                return;
            }

            byte[]? edid = MatchConnectorEdid(curName, drmEdids);
            string? edidModel = PanelDetector.ParseEdidMonitorName(edid);
            string friendly = !string.IsNullOrWhiteSpace(edidModel) ? $"{edidModel} ({curName})" : curName;

            results.Add(new ParsedUnixDisplay(
                ConnectorName: curName,
                FriendlyName: friendly,
                Bounds: curBounds,
                DpiScale: defaultScale,
                IsPrimary: curPrimary,
                RefreshRateHz: curHz,
                HdrActive: false,
                Edid: edid));
        }

        foreach (string rawLine in lines)
        {
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            if (!char.IsWhiteSpace(rawLine[0]))
            {
                FlushCurrent();
                curName = null;
                foundActiveHz = false;

                var m = headerRx.Match(rawLine);
                if (m.Success)
                {
                    curName = m.Groups["name"].Value;
                    curPrimary = m.Groups["primary"].Success;
                    int w = int.Parse(m.Groups["w"].Value, CultureInfo.InvariantCulture);
                    int h = int.Parse(m.Groups["h"].Value, CultureInfo.InvariantCulture);
                    int x = int.Parse(m.Groups["x"].Value, CultureInfo.InvariantCulture);
                    int y = int.Parse(m.Groups["y"].Value, CultureInfo.InvariantCulture);
                    curBounds = new Rectangle(x, y, w, h);
                    curHz = 60.0;
                }
            }
            else if (curName is not null && !foundActiveHz)
            {
                var hm = activeHzRx.Match(rawLine);
                if (hm.Success &&
                    double.TryParse(hm.Groups["hz"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double hz) &&
                    hz is >= 24.0 and <= 1000.0)
                {
                    curHz = Math.Round(hz, 2);
                    foundActiveHz = true;
                }
            }
        }

        FlushCurrent();

        if (results.Count > 0 && !results.Any(r => r.IsPrimary))
        {
            results[0] = results[0] with { IsPrimary = true };
        }

        return results;
    }

    private static List<ParsedUnixDisplay> ParseWlrRandrOutput(
        string wlrText,
        IReadOnlyDictionary<string, (byte[]? Edid, int Width, int Height)>? drmEdids,
        double defaultScale)
    {
        var list = new List<ParsedUnixDisplay>();
        string[] lines = wlrText.Replace("\r\n", "\n").Split('\n');
        string? name = null;
        string friendly = "";
        int w = 1920, h = 1080, x = 0, y = 0;
        double hz = 60.0;
        double scale = defaultScale;
        bool enabled = true;

        var modeRx = new Regex(@"(?<w>\d+)x(?<h>\d+)\s+px,\s+(?<hz>\d+(?:\.\d+)?)\s+Hz.*current", RegexOptions.Compiled);
        var posRx = new Regex(@"Position:\s*(?<x>-?\d+),(?<y>-?\d+)", RegexOptions.Compiled);
        var scaleRx = new Regex(@"Scale:\s*(?<s>\d+(?:\.\d+)?)", RegexOptions.Compiled);

        void Flush()
        {
            if (name is not null && enabled && w > 0 && h > 0)
            {
                byte[]? edid = MatchConnectorEdid(name, drmEdids);
                string? edidName = PanelDetector.ParseEdidMonitorName(edid);
                string effFriendly = !string.IsNullOrWhiteSpace(friendly) ? friendly : (edidName ?? name);
                list.Add(new ParsedUnixDisplay(
                    name,
                    effFriendly,
                    new Rectangle(x, y, w, h),
                    scale,
                    list.Count == 0,
                    hz,
                    false,
                    edid));
            }
        }

        foreach (string line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            if (!char.IsWhiteSpace(line[0]))
            {
                Flush();
                int sp = line.IndexOf(' ');
                name = sp > 0 ? line[..sp].Trim() : line.Trim();
                int q1 = line.IndexOf('"');
                int q2 = line.LastIndexOf('"');
                friendly = (q1 >= 0 && q2 > q1) ? line[(q1 + 1)..q2].Trim() : name;
                w = 1920; h = 1080; x = 0; y = 0; hz = 60.0; scale = defaultScale; enabled = true;
            }
            else if (name is not null)
            {
                string t = line.Trim();
                if (t.StartsWith("Enabled:", StringComparison.OrdinalIgnoreCase))
                {
                    enabled = t.Contains("yes", StringComparison.OrdinalIgnoreCase);
                }
                else if (modeRx.Match(t) is { Success: true } mm)
                {
                    w = int.Parse(mm.Groups["w"].Value, CultureInfo.InvariantCulture);
                    h = int.Parse(mm.Groups["h"].Value, CultureInfo.InvariantCulture);
                    hz = Math.Round(double.Parse(mm.Groups["hz"].Value, CultureInfo.InvariantCulture), 2);
                }
                else if (posRx.Match(t) is { Success: true } pm)
                {
                    x = int.Parse(pm.Groups["x"].Value, CultureInfo.InvariantCulture);
                    y = int.Parse(pm.Groups["y"].Value, CultureInfo.InvariantCulture);
                }
                else if (scaleRx.Match(t) is { Success: true } sm &&
                         double.TryParse(sm.Groups["s"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double sc) &&
                         sc is >= 0.5 and <= 4.0)
                {
                    scale = sc;
                }
            }
        }
        Flush();
        return list;
    }

    private static byte[]? MatchConnectorEdid(
        string connector,
        IReadOnlyDictionary<string, (byte[]? Edid, int Width, int Height)>? drmEdids)
    {
        if (drmEdids is null || drmEdids.Count == 0)
        {
            return null;
        }
        if (drmEdids.TryGetValue(connector, out var exact))
        {
            return exact.Edid;
        }
        // XRandR often names "HDMI-1" while kernel DRM names "HDMI-A-1"
        string normalized = connector.Replace("HDMI-A-", "HDMI-", StringComparison.OrdinalIgnoreCase);
        foreach (var (k, v) in drmEdids)
        {
            string nk = k.Replace("HDMI-A-", "HDMI-", StringComparison.OrdinalIgnoreCase);
            if (string.Equals(nk, normalized, StringComparison.OrdinalIgnoreCase))
            {
                return v.Edid;
            }
        }
        return null;
    }

    private static Dictionary<string, (byte[]? Edid, int Width, int Height)> ReadLinuxDrmConnectedEdids()
    {
        var map = new Dictionary<string, (byte[]? Edid, int Width, int Height)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!Directory.Exists("/sys/class/drm"))
            {
                return map;
            }

            foreach (string dir in Directory.EnumerateDirectories("/sys/class/drm", "card*-*"))
            {
                string statusPath = Path.Combine(dir, "status");
                if (!File.Exists(statusPath))
                {
                    continue;
                }
                string status = File.ReadAllText(statusPath).Trim();
                if (!status.Equals("connected", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string folder = Path.GetFileName(dir);
                int dash = folder.IndexOf('-');
                string connName = dash >= 0 ? folder[(dash + 1)..] : folder;

                byte[]? edid = null;
                string edidPath = Path.Combine(dir, "edid");
                if (File.Exists(edidPath))
                {
                    try
                    {
                        byte[] raw = File.ReadAllBytes(edidPath);
                        if (raw.Length >= 128)
                        {
                            edid = raw;
                        }
                    }
                    catch { }
                }

                int w = 0, h = 0;
                string modesPath = Path.Combine(dir, "modes");
                if (File.Exists(modesPath))
                {
                    string? firstMode = File.ReadLines(modesPath).FirstOrDefault();
                    if (!string.IsNullOrWhiteSpace(firstMode))
                    {
                        string[] dims = firstMode.Trim().Split('x');
                        if (dims.Length == 2 &&
                            int.TryParse(dims[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pw) &&
                            int.TryParse(dims[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ph))
                        {
                            w = pw;
                            h = ph;
                        }
                    }
                }

                map[connName] = (edid, w, h);
            }
        }
        catch { }
        return map;
    }

    private static double DetectLinuxDesktopScale()
    {
        foreach (string envVar in new[] { "GDK_SCALE", "QT_SCALE_FACTOR" })
        {
            string? raw = Environment.GetEnvironmentVariable(envVar);
            if (!string.IsNullOrWhiteSpace(raw) &&
                double.TryParse(raw.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double sc) &&
                sc is >= 0.5 and <= 4.0)
            {
                return sc;
            }
        }
        return 1.0;
    }

    // -------------------------------------------------------------------------
    // macOS Hardware Probing (IOKit ioreg raw EDID/DisplayID 2.x + SPDisplaysDataType)
    // -------------------------------------------------------------------------

    private static List<ParsedUnixDisplay> ProbeMacDisplays()
    {
        var edids = ProbeMacIoregEdids();
        string? json = RunQuickCommand("system_profiler", "SPDisplaysDataType -json", timeoutMs: 2500);
        return string.IsNullOrWhiteSpace(json) ? [] : ParseMacSystemProfilerJson(json, edids);
    }

    internal static List<MacEdidRecord> ProbeMacIoregEdids()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return [];
        }

        // Apple Silicon exposes raw EDID on AppleCLCD2 / DCPAVServiceProxy; Intel & TB bridges expose IODisplayConnect
        var sb = new StringBuilder();
        string? clcd = RunQuickCommand("ioreg", "-lw0 -r -c AppleCLCD2", timeoutMs: 1800);
        if (!string.IsNullOrWhiteSpace(clcd)) sb.AppendLine(clcd);

        string? iod = RunQuickCommand("ioreg", "-lw0 -r -c IODisplayConnect", timeoutMs: 1800);
        if (!string.IsNullOrWhiteSpace(iod)) sb.AppendLine(iod);

        return ParseMacIoregEdidOutput(sb.ToString());
    }

    internal static List<MacEdidRecord> ParseMacIoregEdidOutput(string? ioregText)
    {
        var records = new List<MacEdidRecord>();
        if (string.IsNullOrWhiteSpace(ioregText))
        {
            return records;
        }

        var seenHex = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rx = new Regex("\"(?:IODisplayEDID|EDID)\"\\s*=\\s*<(?<hex>[0-9a-fA-F\\s]+)>", RegexOptions.Compiled);
        foreach (Match m in rx.Matches(ioregText))
        {
            string cleanHex = Regex.Replace(m.Groups["hex"].Value, "\\s+", "");
            if (cleanHex.Length < 256 || (cleanHex.Length % 2) != 0)
            {
                continue;
            }
            if (!cleanHex.StartsWith("00ffffffffffff00", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if (!seenHex.Add(cleanHex))
            {
                continue;
            }

            byte[] raw;
            try
            {
                raw = Convert.FromHexString(cleanHex);
            }
            catch
            {
                continue;
            }

            if (raw.Length < 128)
            {
                continue;
            }

            ushort vendorId = BinaryPrimitives.ReadUInt16BigEndian(raw.AsSpan(8, 2));
            ushort productId = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(10, 2));
            uint serial = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan(12, 4));
            string? monName = PanelDetector.ParseEdidMonitorName(raw);
            records.Add(new MacEdidRecord(vendorId, productId, serial, monName, raw));
        }

        return records;
    }

    internal static byte[]? MatchMacEdidRecord(
        IReadOnlyList<MacEdidRecord>? edids,
        uint? vendorId,
        uint? productId,
        uint? serialNumber,
        string? displayName,
        bool isBuiltin = false)
    {
        if (edids is null || edids.Count == 0 || isBuiltin)
        {
            return null;
        }

        if (vendorId is > 0 && productId is > 0)
        {
            if (serialNumber is > 0)
            {
                var exactSerial = edids.FirstOrDefault(e =>
                    e.VendorId == (ushort)vendorId.Value &&
                    e.ProductId == (ushort)productId.Value &&
                    e.SerialNumber == serialNumber.Value);
                if (exactSerial is not null)
                {
                    return exactSerial.RawEdid;
                }
            }

            var exactModel = edids.FirstOrDefault(e =>
                e.VendorId == (ushort)vendorId.Value &&
                e.ProductId == (ushort)productId.Value);
            if (exactModel is not null)
            {
                return exactModel.RawEdid;
            }
        }

        if (!string.IsNullOrWhiteSpace(displayName))
        {
            var byName = edids.FirstOrDefault(e =>
                !string.IsNullOrWhiteSpace(e.MonitorName) &&
                (displayName.Contains(e.MonitorName, StringComparison.OrdinalIgnoreCase) ||
                 e.MonitorName.Contains(displayName, StringComparison.OrdinalIgnoreCase)));
            if (byName is not null)
            {
                return byName.RawEdid;
            }
        }

        if (edids.Count == 1 &&
            (string.IsNullOrWhiteSpace(displayName) ||
             (!displayName.Contains("Built-in", StringComparison.OrdinalIgnoreCase) &&
              !displayName.Contains("Color LCD", StringComparison.OrdinalIgnoreCase) &&
              !displayName.Contains("Liquid Retina", StringComparison.OrdinalIgnoreCase))))
        {
            return edids[0].RawEdid;
        }

        return null;
    }

    private static uint? TryParseHexOrDecUInt(JsonElement parent, string propName)
    {
        if (!parent.TryGetProperty(propName, out var el) || el.ValueKind != JsonValueKind.String)
        {
            return null;
        }
        string raw = (el.GetString() ?? "").Trim();
        if (raw.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            return uint.TryParse(raw[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint hv) ? hv : null;
        }
        return uint.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out uint dv) ? dv : null;
    }

    internal static List<ParsedUnixDisplay> ParseMacSystemProfilerJson(
        string json,
        IReadOnlyList<MacEdidRecord>? ioregEdids = null)
    {
        var results = new List<ParsedUnixDisplay>();
        if (string.IsNullOrWhiteSpace(json))
        {
            return results;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("SPDisplaysDataType", out var gpus) ||
                gpus.ValueKind != JsonValueKind.Array)
            {
                return results;
            }

            var resRx = new Regex(@"(?<w>\d+)\s*x\s*(?<h>\d+)(?:.*?@\s*(?<hz>\d+(?:\.\d+)?)\s*Hz)?", RegexOptions.Compiled | RegexOptions.IgnoreCase);
            int xCursor = 0;

            foreach (var gpu in gpus.EnumerateArray())
            {
                if (!gpu.TryGetProperty("spdisplays_ndrvs", out var displays) ||
                    displays.ValueKind != JsonValueKind.Array)
                {
                    continue;
                }

                foreach (var d in displays.EnumerateArray())
                {
                    string name = d.TryGetProperty("_name", out var nProp) && nProp.ValueKind == JsonValueKind.String
                        ? nProp.GetString() ?? "macOS Display"
                        : "macOS Display";

                    string resStr = "";
                    if (d.TryGetProperty("_spdisplays_pixels", out var pxProp) && pxProp.ValueKind == JsonValueKind.String)
                    {
                        resStr = pxProp.GetString() ?? "";
                    }
                    string uiResStr = "";
                    if (d.TryGetProperty("spdisplays_resolution", out var uiProp) && uiProp.ValueKind == JsonValueKind.String)
                    {
                        uiResStr = uiProp.GetString() ?? "";
                    }

                    int physW = 2560, physH = 1440;
                    double hz = 60.0;
                    var pm = resRx.Match(string.IsNullOrEmpty(resStr) ? uiResStr : resStr);
                    if (pm.Success)
                    {
                        physW = int.Parse(pm.Groups["w"].Value, CultureInfo.InvariantCulture);
                        physH = int.Parse(pm.Groups["h"].Value, CultureInfo.InvariantCulture);
                        if (pm.Groups["hz"].Success)
                        {
                            hz = double.Parse(pm.Groups["hz"].Value, CultureInfo.InvariantCulture);
                        }
                    }

                    var um = resRx.Match(uiResStr);
                    if (um.Success && um.Groups["hz"].Success)
                    {
                        hz = double.Parse(um.Groups["hz"].Value, CultureInfo.InvariantCulture);
                    }
                    else if (name.Contains("Liquid Retina XDR", StringComparison.OrdinalIgnoreCase) ||
                             name.Contains("ProMotion", StringComparison.OrdinalIgnoreCase))
                    {
                        hz = 120.0;
                    }

                    bool isRetina = uiResStr.Contains("Retina", StringComparison.OrdinalIgnoreCase) ||
                                    (d.TryGetProperty("spdisplays_retina", out var retProp) &&
                                     retProp.GetString()?.Contains("spdisplays_yes", StringComparison.OrdinalIgnoreCase) == true);
                    double scale = isRetina ? 2.0 : 1.0;
                    if (um.Success && !string.IsNullOrEmpty(resStr))
                    {
                        int uiW = int.Parse(um.Groups["w"].Value, CultureInfo.InvariantCulture);
                        if (uiW > 0 && physW > uiW)
                        {
                            scale = Math.Clamp(Math.Round((double)physW / uiW, 2), 1.0, 3.0);
                        }
                    }

                    bool isMain = d.TryGetProperty("spdisplays_main", out var mainProp) &&
                                  mainProp.GetString()?.Contains("spdisplays_yes", StringComparison.OrdinalIgnoreCase) == true;
                    bool hdr = d.TryGetProperty("spdisplays_hdr", out var hdrProp) &&
                               hdrProp.GetString()?.Contains("spdisplays_on", StringComparison.OrdinalIgnoreCase) == true;

                    uint? spVendor = TryParseHexOrDecUInt(d, "_spdisplays_display-vendor-id");
                    uint? spProd = TryParseHexOrDecUInt(d, "_spdisplays_display-product-id");
                    uint? spSerial = TryParseHexOrDecUInt(d, "_spdisplays_display-serial-number");
                    bool isBuiltin = d.TryGetProperty("spdisplays_connection_type", out var ctProp) &&
                                     ctProp.GetString()?.Contains("internal", StringComparison.OrdinalIgnoreCase) == true;
                    byte[]? matchedEdid = MatchMacEdidRecord(ioregEdids, spVendor, spProd, spSerial, name, isBuiltin);
                    string? edidName = PanelDetector.ParseEdidMonitorName(matchedEdid);

                    // Apple Liquid Retina XDR panels are Mini-LED (not OLED); keep canonical full brightness unless user overrides
                    string friendly = name.Contains("Liquid Retina XDR", StringComparison.OrdinalIgnoreCase)
                        ? $"{name} Mini-LED"
                        : (!string.IsNullOrWhiteSpace(edidName) && !name.Contains(edidName, StringComparison.OrdinalIgnoreCase)
                            ? $"{name} ({edidName})"
                            : name);

                    int idx = results.Count + 1;
                    results.Add(new ParsedUnixDisplay(
                        ConnectorName: $"DISPLAY-{idx}",
                        FriendlyName: friendly,
                        Bounds: new Rectangle(xCursor, 0, physW, physH),
                        DpiScale: scale,
                        IsPrimary: isMain,
                        RefreshRateHz: Math.Round(hz, 2),
                        HdrActive: hdr,
                        Edid: matchedEdid));
                    xCursor += physW;
                }
            }
        }
        catch { }

        if (results.Count > 0 && !results.Any(r => r.IsPrimary))
        {
            results[0] = results[0] with { IsPrimary = true };
        }
        return results;
    }

    private static string SanitizeToken(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "GENERIC";
        var chars = raw.Trim().Select(c => char.IsLetterOrDigit(c) ? char.ToUpperInvariant(c) : '_').ToArray();
        return new string(chars);
    }

    private static string? RunQuickCommand(string fileName, string arguments, int timeoutMs)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS() && !OperatingSystem.IsWindows())
        {
            return null;
        }
        try
        {
            var psi = new ProcessStartInfo(fileName, arguments)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = Process.Start(psi);
            if (proc is null)
            {
                return null;
            }
            string output = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(timeoutMs))
            {
                try { proc.Kill(); } catch { }
                return null;
            }
            return proc.ExitCode == 0 ? output : null;
        }
        catch
        {
            return null;
        }
    }
}
