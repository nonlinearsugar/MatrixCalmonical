using System.Drawing;
using System.Windows.Forms;

namespace MatrixCalmonical;

public sealed class MiniPreviewHost : Form
{
    private const string GlyphSet = "ﾊﾐﾋｰｳｼﾅﾓﾆｻﾜﾂｵﾘｱﾎﾃﾏｹﾒｴｶｷﾑﾕﾗｾﾈｽﾀﾇﾍ012345789Z";
    private const int TrailLen = 9;
    private static readonly string[] GlyphStrings = [.. GlyphSet.Select(static c => c.ToString())];

    private readonly IntPtr _parentHwnd;
    private readonly Action _exitSession;
    private readonly System.Windows.Forms.Timer _renderTimer;
    private readonly System.Windows.Forms.Timer _parentWatchTimer;
    private readonly Random _rng = new();
    private readonly Font _glyphFont;
    private readonly SolidBrush[] _trailBrushes;

    private float[] _drops = [];
    private float[] _speeds = [];
    private int _colCount;
    private int _exitingFlag;

    private MiniPreviewHost(IntPtr parentHwnd, Color headColor, Color tailColor, Action exitSession)
    {
        _parentHwnd = parentHwnd;
        _exitSession = exitSession;
        _glyphFont = new Font("Consolas", 7f, FontStyle.Bold);
        _trailBrushes = new SolidBrush[TrailLen];
        _trailBrushes[0] = new SolidBrush(headColor);
        for (int t = 1; t < TrailLen; t++)
        {
            _trailBrushes[t] = new SolidBrush(Color.FromArgb(Math.Max(20, 235 - t * 24), tailColor));
        }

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
            if (!NativeWin32.IsWindow(_parentHwnd) || !IsHandleCreated || IsDisposed)
            {
                RequestExit();
                return;
            }
            SyncSizeToParent();
        };
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.Style &= unchecked((int)~NativeWin32.WS_POPUP);
            cp.Style |= unchecked((int)(NativeWin32.WS_CHILD | NativeWin32.WS_VISIBLE));
            cp.ExStyle |= unchecked((int)NativeWin32.WS_EX_NOPARENTNOTIFY);
            if (_parentHwnd != IntPtr.Zero && NativeWin32.IsWindow(_parentHwnd))
            {
                cp.Parent = _parentHwnd;
            }
            return cp;
        }
    }

    private bool IsExiting => Volatile.Read(ref _exitingFlag) != 0;

    private void RequestExit()
    {
        if (Interlocked.Exchange(ref _exitingFlag, 1) != 0)
        {
            return;
        }
        try { _renderTimer.Stop(); } catch { }
        try { _parentWatchTimer.Stop(); } catch { }
        try { _exitSession(); } catch { }
    }

    public static int Run(IntPtr parentHwnd)
    {
        if (parentHwnd == IntPtr.Zero || !NativeWin32.IsWindow(parentHwnd))
        {
            return 0;
        }

        var cfg = SaverConfig.Load();
        var (head, tail) = ResolvePreviewColors(cfg);
        using var context = new ApplicationContext();
        using var host = new MiniPreviewHost(parentHwnd, head, tail, () => context.ExitThread());
        if (!NativeWin32.IsWindow(parentHwnd))
        {
            return 0;
        }
        host.Show();
        if (host.IsExiting || host.IsDisposed || !NativeWin32.IsWindow(parentHwnd))
        {
            return 0;
        }
        Application.Run(context);
        return 0;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        if (_parentHwnd == IntPtr.Zero || !NativeWin32.IsWindow(_parentHwnd))
        {
            RequestExit();
            return;
        }

        long exStyle = NativeWin32.GetWindowLongPtr(Handle, NativeWin32.GWL_EXSTYLE).ToInt64();
        exStyle |= NativeWin32.WS_EX_NOPARENTNOTIFY;
        NativeWin32.SetWindowLongPtr(Handle, NativeWin32.GWL_EXSTYLE, new IntPtr(exStyle));

        long style = NativeWin32.GetWindowLongPtr(Handle, NativeWin32.GWL_STYLE).ToInt64();
        style &= ~NativeWin32.WS_POPUP;
        style |= NativeWin32.WS_CHILD | NativeWin32.WS_VISIBLE;
        NativeWin32.SetWindowLongPtr(Handle, NativeWin32.GWL_STYLE, new IntPtr(style));

        IntPtr prevParent = NativeWin32.SetParent(Handle, _parentHwnd);
        if (prevParent == IntPtr.Zero && NativeWin32.SetParent(Handle, _parentHwnd) != _parentHwnd)
        {
            RequestExit();
            return;
        }

        SyncSizeToParent();
        InitColumns();
        _renderTimer.Start();
        _parentWatchTimer.Start();
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        InitColumns();
        Invalidate();
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        base.OnHandleDestroyed(e);
        if (!RecreatingHandle)
        {
            RequestExit();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg is NativeWin32.WM_CLOSE or NativeWin32.WM_DESTROY or NativeWin32.WM_NCDESTROY)
        {
            RequestExit();
        }
        base.WndProc(ref m);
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

    private (int ColWidth, int RowHeight) GetScaledCellSize()
    {
        double scale = Math.Max(1.0, DeviceDpi / 96.0);
        int colW = Math.Max(4, (int)Math.Round(8.0 * scale));
        int rowH = Math.Max(5, (int)Math.Round(9.0 * scale));
        return (colW, rowH);
    }

    private void InitColumns()
    {
        var (colWidth, rowHeight) = GetScaledCellSize();
        _colCount = Math.Max(8, Width / colWidth);
        _drops = new float[_colCount];
        _speeds = new float[_colCount];
        for (int i = 0; i < _colCount; i++)
        {
            _drops[i] = (float)(_rng.NextDouble() * Math.Max(12, (double)Height / rowHeight));
            _speeds[i] = 0.18f + (float)_rng.NextDouble() * 0.32f;
        }
    }

    private void StepRain()
    {
        var (_, rowHeight) = GetScaledCellSize();
        int maxRows = Math.Max(14, Height / rowHeight + 10);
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

        var (colWidth, rowHeight) = GetScaledCellSize();
        long tickBucket = Environment.TickCount64 / 280L;

        for (int col = 0; col < _colCount; col++)
        {
            int headRow = (int)_drops[col];
            int x = col * colWidth;
            for (int t = 0; t < TrailLen; t++)
            {
                int row = headRow - t;
                int y = row * rowHeight;
                if (y < -rowHeight || y > Height)
                {
                    continue;
                }

                // Rows go negative while a drop re-enters from above; keep the index non-negative across all glyphs.
                long raw = col * 31L + row * 17L + tickBucket;
                int glyphIndex = (int)(((raw % GlyphStrings.Length) + GlyphStrings.Length) % GlyphStrings.Length);
                string ch = GlyphStrings[glyphIndex];
                e.Graphics.DrawString(ch, _glyphFont, _trailBrushes[t], x, y);
            }
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _renderTimer.Dispose();
            _parentWatchTimer.Dispose();
            _glyphFont.Dispose();
            foreach (var brush in _trailBrushes)
            {
                brush.Dispose();
            }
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
            "paradise" or "second_renaissance" => (Color.FromArgb(255, 232, 150), Color.FromArgb(230, 145, 38)),
            "beyond" => (Color.FromArgb(220, 250, 255), Color.FromArgb(95, 195, 235)),
            "detective_noir" => (Color.FromArgb(248, 250, 252), Color.FromArgb(145, 160, 172)),
            "morpheus" => (Color.FromArgb(215, 255, 225), Color.FromArgb(215, 55, 95)),
            "bugs" => (Color.FromArgb(140, 235, 255), Color.FromArgb(230, 175, 45)),
            "palimpsest" => (Color.FromArgb(245, 238, 210), Color.FromArgb(65, 125, 225)),
            "twilight" => (Color.FromArgb(255, 230, 150), Color.FromArgb(190, 75, 215)),
            "neomatrixology" => (Color.FromArgb(245, 255, 170), Color.FromArgb(175, 225, 40)),
            "operator" => (Color.FromArgb(190, 255, 215), Color.FromArgb(0, 220, 95)),
            "resurrections" or "trinity" => (Color.FromArgb(200, 255, 225), Color.FromArgb(20, 215, 120)),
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
