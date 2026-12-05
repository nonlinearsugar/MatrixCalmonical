using System.Drawing;
using System.Windows.Forms;

namespace MatrixCanonical;

public sealed class MiniPreviewHost : Form
{
    private const string GlyphSet = "ﾊﾐﾋｰｳｼﾅﾓﾆｻﾜﾂｵﾘｱﾎﾃﾏｹﾒｴｶｷﾑﾕﾗｾﾈｽﾀﾇﾍ012345789Z";

    private readonly IntPtr _parentHwnd;
    private readonly System.Windows.Forms.Timer _renderTimer;
    private readonly System.Windows.Forms.Timer _parentWatchTimer;
    private readonly Random _rng = new();
    private readonly Color _headColor;
    private readonly Color _tailColor;

    private float[] _drops = [];
    private float[] _speeds = [];
    private int _colCount;

    private MiniPreviewHost(IntPtr parentHwnd, Color headColor, Color tailColor)
    {
        _parentHwnd = parentHwnd;
        _headColor = headColor;
        _tailColor = tailColor;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        BackColor = Color.Black;

        _renderTimer = new System.Windows.Forms.Timer { Interval = 33 };
        _renderTimer.Tick += (_, _) =>
        {
            StepRain();
            Invalidate();
        };

        _parentWatchTimer = new System.Windows.Forms.Timer { Interval = 250 };
        _parentWatchTimer.Tick += (_, _) =>
        {
            if (!NativeWin32.IsWindow(_parentHwnd))
            {
                Close();
                return;
            }
            SyncSizeToParent();
        };
    }

    public static int Run(IntPtr parentHwnd)
    {
        if (parentHwnd == IntPtr.Zero || !NativeWin32.IsWindow(parentHwnd))
        {
            return 0;
        }

        var cfg = SaverConfig.Load();
        var (head, tail) = ResolvePreviewColors(cfg);
        using var host = new MiniPreviewHost(parentHwnd, head, tail);
        Application.Run(host);
        return 0;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        long style = NativeWin32.GetWindowLongPtr(Handle, NativeWin32.GWL_STYLE).ToInt64();
        style &= ~NativeWin32.WS_POPUP;
        style |= NativeWin32.WS_CHILD | NativeWin32.WS_VISIBLE;
        NativeWin32.SetWindowLongPtr(Handle, NativeWin32.GWL_STYLE, new IntPtr(style));
        NativeWin32.SetParent(Handle, _parentHwnd);

        SyncSizeToParent();
        InitColumns();
        _renderTimer.Start();
        _parentWatchTimer.Start();
    }

    private void SyncSizeToParent()
    {
        if (NativeWin32.GetClientRect(_parentHwnd, out var rc))
        {
            int w = Math.Max(1, rc.Width);
            int h = Math.Max(1, rc.Height);
            if (Width != w || Height != h)
            {
                NativeWin32.MoveWindow(Handle, 0, 0, w, h, true);
                InitColumns();
            }
        }
    }

    private void InitColumns()
    {
        const int colWidth = 8;
        _colCount = Math.Max(8, Width / colWidth);
        _drops = new float[_colCount];
        _speeds = new float[_colCount];
        for (int i = 0; i < _colCount; i++)
        {
            _drops[i] = (float)(_rng.NextDouble() * Math.Max(12, Height / 9.0));
            _speeds[i] = 0.18f + (float)_rng.NextDouble() * 0.32f;
        }
    }

    private void StepRain()
    {
        int maxRows = Math.Max(14, Height / 9 + 10);
        for (int i = 0; i < _colCount; i++)
        {
            _drops[i] += _speeds[i];
            if (_drops[i] > maxRows && _rng.NextDouble() > 0.90)
            {
                _drops[i] = -_rng.Next(2, 8);
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Color.Black);
        if (_colCount <= 0)
        {
            return;
        }

        using var font = new Font("Consolas", 7f, FontStyle.Bold);
        const int colWidth = 8;
        const int rowHeight = 9;
        const int trailLen = 9;

        for (int col = 0; col < _colCount; col++)
        {
            int headRow = (int)_drops[col];
            int x = col * colWidth;
            for (int t = 0; t < trailLen; t++)
            {
                int row = headRow - t;
                int y = row * rowHeight;
                if (y < -rowHeight || y > Height)
                {
                    continue;
                }

                char ch = GlyphSet[(col * 31 + row * 17 + Environment.TickCount / 280) & 0x1F];
                Color c = t == 0
                    ? _headColor
                    : Color.FromArgb(Math.Max(20, 235 - t * 24), _tailColor);

                using var brush = new SolidBrush(c);
                e.Graphics.DrawString(ch.ToString(), font, brush, x, y);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _renderTimer.Dispose();
            _parentWatchTimer.Dispose();
        }
        base.Dispose(disposing);
    }

    private static (Color Head, Color Tail) ResolvePreviewColors(SaverConfig cfg)
    {
        if (cfg.UseCustomColor)
        {
            Color tail = HslToColor(cfg.CustomHueDegrees / 360.0, cfg.CustomSaturation, 0.52);
            Color head = HslToColor(cfg.CustomHueDegrees / 360.0, cfg.CustomSaturation, 0.85);
            return (head, tail);
        }

        return cfg.Preset.ToLowerInvariant() switch
        {
            "nightmare" => (Color.FromArgb(255, 210, 120), Color.FromArgb(220, 40, 20)),
            "paradise" => (Color.FromArgb(255, 225, 130), Color.FromArgb(230, 140, 35)),
            "operator" => (Color.FromArgb(190, 255, 215), Color.FromArgb(0, 220, 95)),
            "resurrections" => (Color.FromArgb(200, 255, 225), Color.FromArgb(20, 215, 120)),
            _ => (Color.FromArgb(200, 255, 205), Color.FromArgb(30, 215, 65))
        };
    }

    private static Color HslToColor(double h, double s, double l)
    {
        double a = s * Math.Min(l, 1.0 - l);
        double F(double n)
        {
            double k = (n + h * 12.0) % 12.0;
            return l - a * Math.Max(-1.0, Math.Min(Math.Min(k - 3.0, 9.0 - k), 1.0));
        }
        int r = Math.Clamp((int)Math.Round(F(0) * 255.0), 0, 255);
        int g = Math.Clamp((int)Math.Round(F(8) * 255.0), 0, 255);
        int b = Math.Clamp((int)Math.Round(F(4) * 255.0), 0, 255);
        return Color.FromArgb(r, g, b);
    }
}
