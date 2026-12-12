using System.Diagnostics;
using System.Runtime.InteropServices;

namespace MatrixCalmonical;

public sealed class InputExitHook : IDisposable
{
    private const int GracePeriodMs = 1500;
    private const double MouseMoveThresholdPx = 18.0;

    private readonly object _sync = new();
    private readonly NativeWin32.LowLevelHookProc _keyboardProc;
    private readonly NativeWin32.LowLevelHookProc _mouseProc;
    private readonly Stopwatch _uptime = new();
    private readonly Func<bool>? _allowMediaKeysPredicate;

    private Thread? _hookThread;
    private uint _hookThreadId;
    private IntPtr _keyboardHook = IntPtr.Zero;
    private IntPtr _mouseHook = IntPtr.Zero;
    private bool _hasAnchor;
    private NativeWin32.POINT _anchor;
    private int _triggeredFlag;
    private int _disposeFlag;
    private volatile bool _disposed;

    public event Action? ExitRequested;

    public InputExitHook(Func<bool>? allowMediaKeysPredicate = null)
    {
        _allowMediaKeysPredicate = allowMediaKeysPredicate;
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
    }

    internal static bool IsMediaOrVolumeVirtualKey(uint vkCode) =>
        vkCode is >= NativeWin32.VK_VOLUME_MUTE and <= NativeWin32.VK_MEDIA_PLAY_PAUSE;

    internal static bool ShouldTriggerKeyboardExit(
        uint vkCode,
        uint flags,
        long elapsedMs,
        bool allowMediaKeys)
    {
        if ((flags & NativeWin32.LLKHF_INJECTED) != 0)
        {
            return false;
        }
        if (allowMediaKeys && IsMediaOrVolumeVirtualKey(vkCode))
        {
            return false;
        }
        return vkCode == NativeWin32.VK_ESCAPE || elapsedMs >= GracePeriodMs;
    }

    public void Install()
    {
        Thread? threadToStart;
        var ready = new ManualResetEventSlim(false);
        lock (_sync)
        {
            if (_disposed || _hookThread is not null)
            {
                ready.Dispose();
                return;
            }

            _uptime.Restart();

            threadToStart = new Thread(() =>
            {
                uint tid = NativeWin32.GetCurrentThreadId();
                bool canPump;
                lock (_sync)
                {
                    Volatile.Write(ref _hookThreadId, tid);
                    if (_disposed)
                    {
                        canPump = false;
                    }
                    else
                    {
                        IntPtr hMod = NativeWin32.GetModuleHandleW(null);
                        _keyboardHook = NativeWin32.SetWindowsHookExW(NativeWin32.WH_KEYBOARD_LL, _keyboardProc, hMod, 0);
                        _mouseHook = NativeWin32.SetWindowsHookExW(NativeWin32.WH_MOUSE_LL, _mouseProc, hMod, 0);
                        canPump = _keyboardHook != IntPtr.Zero || _mouseHook != IntPtr.Zero;
                    }
                    try { ready.Set(); } catch (ObjectDisposedException) { }
                }

                try
                {
                    if (canPump)
                    {
                        while (!_disposed && NativeWin32.GetMessageW(out var msg, IntPtr.Zero, 0, 0) > 0)
                        {
                            NativeWin32.TranslateMessage(ref msg);
                            NativeWin32.DispatchMessageW(ref msg);
                        }
                    }
                }
                finally
                {
                    if (_keyboardHook != IntPtr.Zero)
                    {
                        NativeWin32.UnhookWindowsHookEx(_keyboardHook);
                        _keyboardHook = IntPtr.Zero;
                    }
                    if (_mouseHook != IntPtr.Zero)
                    {
                        NativeWin32.UnhookWindowsHookEx(_mouseHook);
                        _mouseHook = IntPtr.Zero;
                    }
                }
            })
            {
                IsBackground = true,
                Name = "MatrixCalmonical_InputHook",
                Priority = ThreadPriority.Highest
            };

            _hookThread = threadToStart;
        }

        try
        {
            threadToStart.Start();
            ready.Wait(1000);
        }
        finally
        {
            ready.Dispose();
        }
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && Volatile.Read(ref _triggeredFlag) == 0)
        {
            int msg = wParam.ToInt32();
            if (msg == NativeWin32.WM_KEYDOWN || msg == NativeWin32.WM_SYSKEYDOWN)
            {
                var kb = Marshal.PtrToStructure<NativeWin32.KBDLLHOOKSTRUCT>(lParam);
                bool allowMedia = false;
                try { allowMedia = _allowMediaKeysPredicate?.Invoke() == true; } catch { }
                if (ShouldTriggerKeyboardExit(kb.vkCode, kb.flags, _uptime.ElapsedMilliseconds, allowMedia))
                {
                    TriggerExit();
                }
            }
        }

        return NativeWin32.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && Volatile.Read(ref _triggeredFlag) == 0 && _uptime.ElapsedMilliseconds >= GracePeriodMs)
        {
            int msg = wParam.ToInt32();
            var info = Marshal.PtrToStructure<NativeWin32.MSLLHOOKSTRUCT>(lParam);
            if ((info.flags & NativeWin32.LLMHF_INJECTED) != 0)
            {
                return NativeWin32.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
            }

            if (msg is NativeWin32.WM_LBUTTONDOWN
                or NativeWin32.WM_RBUTTONDOWN
                or NativeWin32.WM_MBUTTONDOWN
                or NativeWin32.WM_XBUTTONDOWN
                or NativeWin32.WM_MOUSEWHEEL
                or NativeWin32.WM_MOUSEHWHEEL)
            {
                TriggerExit();
            }
            else if (msg == NativeWin32.WM_MOUSEMOVE)
            {
                if (!_hasAnchor)
                {
                    if (!NativeWin32.GetCursorPos(out _anchor))
                    {
                        _anchor = info.pt;
                    }
                    _hasAnchor = true;
                }
                else
                {
                    double dx = info.pt.X - _anchor.X;
                    double dy = info.pt.Y - _anchor.Y;
                    if (Math.Sqrt(dx * dx + dy * dy) > MouseMoveThresholdPx)
                    {
                        TriggerExit();
                    }
                }
            }
        }

        return NativeWin32.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void TriggerExit()
    {
        if (Interlocked.Exchange(ref _triggeredFlag, 1) != 0)
        {
            return;
        }

        var handler = ExitRequested;
        if (handler is not null)
        {
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { handler(); } catch { }
            });
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposeFlag, 1) != 0)
        {
            return;
        }

        Thread? thread;
        uint tid;
        lock (_sync)
        {
            _disposed = true;
            thread = _hookThread;
            tid = Volatile.Read(ref _hookThreadId);
        }

        if (thread is null)
        {
            return;
        }

        // If Dispose raced with thread startup before GetCurrentThreadId/GetMessageW, wait briefly for tid and retry
        // PostThreadMessageW until the hook thread's Win32 message queue exists or the thread exits.
        var sw = Stopwatch.StartNew();
        while (thread.IsAlive && sw.ElapsedMilliseconds < 500)
        {
            if (tid == 0)
            {
                tid = Volatile.Read(ref _hookThreadId);
            }
            if (tid != 0 && NativeWin32.PostThreadMessageW(tid, NativeWin32.WM_QUIT, UIntPtr.Zero, IntPtr.Zero))
            {
                break;
            }
            if (thread.Join(10))
            {
                break;
            }
        }

        try { thread.Join(250); } catch { }
        lock (_sync)
        {
            _hookThread = null;
        }
    }
}
