using System.Windows.Forms;
using Microsoft.Win32;

namespace MatrixCanonical;

public static class ScreensaverRunner
{
    private const string MutexName = @"Local\MatrixCanonical_ActiveSaver";

    private sealed class ActiveSaverLease(Mutex mutex) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }
            try { mutex.ReleaseMutex(); } catch { }
            mutex.Dispose();
        }
    }

    internal static IDisposable? TryAcquireActiveSaverMutex()
    {
        var mutex = new Mutex(initiallyOwned: false, name: MutexName);
        bool acquired;
        try
        {
            acquired = mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            acquired = true;
        }
        catch
        {
            mutex.Dispose();
            return null;
        }

        if (!acquired)
        {
            mutex.Dispose();
            return null;
        }

        return new ActiveSaverLease(mutex);
    }

    public static int Run(bool simulateOled)
    {
        using var singleInstance = TryAcquireActiveSaverMutex();
        if (singleInstance is null)
        {
            return 0;
        }

        string engineDir = EngineExtractor.EnsureExtracted();
        var config = SaverConfig.Load();
        var displays = PanelDetector.DetectAll(config, simulateOled);
        if (displays.Count == 0)
        {
            return 0;
        }

        using var context = new ApplicationContext();
        var shutdown = StartSession(config, engineDir, displays, () => context.ExitThread());
        try
        {
            Application.Run(context);
        }
        finally
        {
            shutdown();
        }
        return 0;
    }

    public static Task RunInProcessAsync(
        SaverConfig config,
        string engineDir,
        IReadOnlyList<DisplayDescriptor> displays)
    {
        if (displays.Count == 0)
        {
            return Task.CompletedTask;
        }

        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        StartSession(config, engineDir, displays, () => tcs.TrySetResult());
        return tcs.Task;
    }

    public static Task RunWarmPoolInProcessAsync(
        SaverConfig config,
        IReadOnlyList<DisplayDescriptor> displays,
        FullscreenTestPool pool)
    {
        if (!pool.CanServe(config, displays))
        {
            return Task.CompletedTask;
        }

        var uiContext = SynchronizationContext.Current;
        var forms = pool.Forms.ToList();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exitHook = new InputExitHook();
        System.Windows.Forms.Timer? blankTimer = null;

        int exitingFlag = 0;
        bool cursorHidden = false;
        bool eventsHooked = false;

        Action? inputHandler = null;
        EventHandler? displayChangedHandler = null;
        SessionSwitchEventHandler? sessionSwitchHandler = null;

        void Shutdown()
        {
            if (Interlocked.Exchange(ref exitingFlag, 1) != 0)
            {
                return;
            }

            try { blankTimer?.Stop(); blankTimer?.Dispose(); } catch { }
            try { exitHook.Dispose(); } catch { }

            if (eventsHooked)
            {
                try
                {
                    if (displayChangedHandler is not null) SystemEvents.DisplaySettingsChanged -= displayChangedHandler;
                    if (sessionSwitchHandler is not null) SystemEvents.SessionSwitch -= sessionSwitchHandler;
                }
                catch { }
                eventsHooked = false;
            }

            foreach (var f in forms)
            {
                try
                {
                    if (inputHandler is not null)
                    {
                        f.UserInputDetected -= inputHandler;
                    }
                    f.DeactivateToStandby();
                }
                catch { }
            }

            if (cursorHidden)
            {
                try { Cursor.Show(); } catch { }
                cursorHidden = false;
            }

            tcs.TrySetResult();
        }

        inputHandler = () =>
        {
            if (Volatile.Read(ref exitingFlag) != 0)
            {
                return;
            }
            if (uiContext is not null)
            {
                uiContext.Post(_ => Shutdown(), null);
                return;
            }
            if (forms.Count > 0 && !forms[0].IsDisposed && forms[0].IsHandleCreated)
            {
                try
                {
                    forms[0].BeginInvoke(new Action(Shutdown));
                    return;
                }
                catch { }
            }
            Shutdown();
        };

        foreach (var f in forms)
        {
            f.SessionConfig = config;
            f.UserInputDetected += inputHandler;
        }

        Cursor.Hide();
        cursorHidden = true;

        exitHook.ExitRequested += inputHandler;
        exitHook.Install();

        displayChangedHandler = (_, _) => inputHandler();
        sessionSwitchHandler = (_, args) =>
        {
            if (args.Reason is SessionSwitchReason.SessionLock
                or SessionSwitchReason.SessionUnlock
                or SessionSwitchReason.ConsoleDisconnect
                or SessionSwitchReason.RemoteDisconnect
                or SessionSwitchReason.SessionLogoff)
            {
                inputHandler();
            }
        };
        SystemEvents.DisplaySettingsChanged += displayChangedHandler;
        SystemEvents.SessionSwitch += sessionSwitchHandler;
        eventsHooked = true;

        if (config.BlankAfterMinutes > 0)
        {
            blankTimer = new System.Windows.Forms.Timer
            {
                Interval = checked(config.BlankAfterMinutes * 60 * 1000)
            };
            blankTimer.Tick += (_, _) =>
            {
                blankTimer.Stop();
                if (Volatile.Read(ref exitingFlag) != 0)
                {
                    return;
                }

                foreach (var f in forms)
                {
                    f.PauseForDisplaySleep();
                }

                if (forms.Count > 0 && !forms[0].IsDisposed && forms[0].IsHandleCreated)
                {
                    NativeWin32.PostMessageW(
                        forms[0].Handle,
                        NativeWin32.WM_SYSCOMMAND,
                        new IntPtr(NativeWin32.SC_MONITORPOWER),
                        new IntPtr(2));
                }
            };
            blankTimer.Start();
        }

        var activateTasks = forms.Select(f =>
        {
            var profile = ShaderProfileBuilder.Build(config, f.Display, EffectivePowerProfile.HighPerf);
            return f.ActivateWarmProfileAsync(profile);
        }).ToList();

        _ = Task.WhenAll(activateTasks);
        return tcs.Task;
    }

    private static Action StartSession(
        SaverConfig config,
        string engineDir,
        IReadOnlyList<DisplayDescriptor> displays,
        Action onSessionEnded)
    {
        // WinForms installs WindowsFormsSynchronizationContext when the first Control is created; in the /s path this
        // method runs before Application.Run, so the context is captured after the forms exist (see below).
        SynchronizationContext? uiContext = SynchronizationContext.Current;
        var currentPower = ShaderProfileBuilder.ResolvePowerProfile(config);
        var forms = new List<SaverForm>(displays.Count);
        var exitHook = new InputExitHook();
        System.Windows.Forms.Timer? blankTimer = null;

        int exitingFlag = 0;
        bool cursorHidden = false;
        bool powerHooked = false;
        bool displayEventsHooked = false;

        EventHandler? displayChangedHandler = null;
        SessionSwitchEventHandler? sessionSwitchHandler = null;

        void Shutdown()
        {
            if (Interlocked.Exchange(ref exitingFlag, 1) != 0)
            {
                return;
            }

            try { blankTimer?.Stop(); blankTimer?.Dispose(); } catch { }
            try { exitHook.Dispose(); } catch { }

            if (powerHooked)
            {
                try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
                powerHooked = false;
            }

            if (displayEventsHooked)
            {
                try
                {
                    if (displayChangedHandler is not null) SystemEvents.DisplaySettingsChanged -= displayChangedHandler;
                    if (sessionSwitchHandler is not null) SystemEvents.SessionSwitch -= sessionSwitchHandler;
                }
                catch { }
                displayEventsHooked = false;
            }

            foreach (var f in forms)
            {
                try
                {
                    f.DisposeWebViewOnly();
                    if (!f.IsDisposed)
                    {
                        f.Close();
                        f.Dispose();
                    }
                }
                catch { }
            }

            if (cursorHidden)
            {
                try { Cursor.Show(); } catch { }
                cursorHidden = false;
            }

            onSessionEnded();
        }

        async void InitializeAllForms(EffectivePowerProfile power)
        {
            try
            {
                var sharedEnv = await WebViewEnvironmentHost.GetSharedEnvironmentAsync(power);
                if (Volatile.Read(ref exitingFlag) != 0)
                {
                    return;
                }

                var attachTasks = new List<Task>(forms.Count);
                foreach (var form in forms)
                {
                    if (Volatile.Read(ref exitingFlag) != 0 || form.IsDisposed)
                    {
                        return;
                    }

                    var profile = ShaderProfileBuilder.Build(config, form.Display, power);
                    attachTasks.Add(form.AttachWebViewAsync(sharedEnv, profile));
                }

                await Task.WhenAll(attachTasks);
            }
            catch
            {
                // Fail safe: keep forms black rather than crashing
            }
        }

        void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
        {
            if (Volatile.Read(ref exitingFlag) != 0 || config.PowerMode != PowerProfileMode.Auto || e.Mode != PowerModes.StatusChange)
            {
                return;
            }

            var nextPower = ShaderProfileBuilder.ResolvePowerProfile(config);
            if (nextPower == currentPower || forms.Count == 0 || forms[0].IsDisposed)
            {
                return;
            }

            currentPower = nextPower;
            try
            {
                forms[0].BeginInvoke(new Action(() => InitializeAllForms(nextPower)));
            }
            catch { }
        }

        Action requestExit = () =>
        {
            if (Volatile.Read(ref exitingFlag) != 0)
            {
                return;
            }
            if (uiContext is not null)
            {
                uiContext.Post(_ => Shutdown(), null);
                return;
            }
            if (forms.Count > 0 && !forms[0].IsDisposed && forms[0].IsHandleCreated)
            {
                try
                {
                    forms[0].BeginInvoke(new Action(Shutdown));
                    return;
                }
                catch { }
            }
            Shutdown();
        };

        foreach (var display in displays)
        {
            var initialProfile = ShaderProfileBuilder.Build(config, display, currentPower);
            var form = new SaverForm(engineDir, initialProfile) { SessionConfig = config };
            form.UserInputDetected += requestExit;
            forms.Add(form);
            form.Show();
        }

        uiContext ??= SynchronizationContext.Current;

        Cursor.Hide();
        cursorHidden = true;

        exitHook.ExitRequested += requestExit;
        exitHook.Install();

        displayChangedHandler = (_, _) => requestExit();
        sessionSwitchHandler = (_, args) =>
        {
            if (args.Reason is SessionSwitchReason.SessionLock
                or SessionSwitchReason.SessionUnlock
                or SessionSwitchReason.ConsoleDisconnect
                or SessionSwitchReason.RemoteDisconnect
                or SessionSwitchReason.SessionLogoff)
            {
                requestExit();
            }
        };
        SystemEvents.DisplaySettingsChanged += displayChangedHandler;
        SystemEvents.SessionSwitch += sessionSwitchHandler;
        displayEventsHooked = true;

        if (config.PowerMode == PowerProfileMode.Auto)
        {
            SystemEvents.PowerModeChanged += OnPowerModeChanged;
            powerHooked = true;
        }

        if (config.BlankAfterMinutes > 0)
        {
            blankTimer = new System.Windows.Forms.Timer
            {
                Interval = checked(config.BlankAfterMinutes * 60 * 1000)
            };
            blankTimer.Tick += (_, _) =>
            {
                blankTimer.Stop();
                if (Volatile.Read(ref exitingFlag) != 0)
                {
                    return;
                }

                foreach (var f in forms)
                {
                    f.DisposeWebViewOnly();
                }

                if (forms.Count > 0 && !forms[0].IsDisposed && forms[0].IsHandleCreated)
                {
                    NativeWin32.PostMessageW(
                        forms[0].Handle,
                        NativeWin32.WM_SYSCOMMAND,
                        new IntPtr(NativeWin32.SC_MONITORPOWER),
                        new IntPtr(2));
                }
            };
            blankTimer.Start();
        }

        if (forms.Count > 0)
        {
            forms[0].BeginInvoke(new Action(() => InitializeAllForms(currentPower)));
        }

        return Shutdown;
    }
}
