using System.Collections.Concurrent;
using System.Windows.Forms;
using Microsoft.Win32;

namespace MatrixCalmonical;

public static class ScreensaverRunner
{
    private const string MutexName = @"Local\MatrixCalmonical_ActiveSaver";
    private static readonly ConcurrentDictionary<string, byte> InProcessLeases = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Non-reentrant, async-safe lease over a named Win32 Mutex. Acquires and releases the OS Mutex on a dedicated
    /// background owner thread so async continuations (e.g. TestFullscreen_Click or ThreadPool work-stealing) never
    /// hit same-thread Mutex re-entrancy or cross-thread ReleaseMutex failures.
    /// </summary>
    private sealed class ActiveSaverLease : IDisposable
    {
        private readonly string _mutexName;
        private readonly ManualResetEventSlim _releaseSignal = new(false);
        private readonly ManualResetEventSlim _releasedAck = new(false);
        private int _disposed;

        private ActiveSaverLease(string mutexName) => _mutexName = mutexName;

        public static ActiveSaverLease? TryAcquire(string mutexName)
        {
            if (!InProcessLeases.TryAdd(mutexName, 0))
            {
                return null;
            }

            var lease = new ActiveSaverLease(mutexName);
            using var acquiredSignal = new ManualResetEventSlim(false);
            bool acquired = false;

            var ownerThread = new Thread(() =>
            {
                var mutex = new Mutex(initiallyOwned: false, name: mutexName);
                try
                {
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
                        acquired = false;
                    }

                    acquiredSignal.Set();
                    if (!acquired)
                    {
                        return;
                    }

                    lease._releaseSignal.Wait();
                    try { mutex.ReleaseMutex(); } catch { }
                }
                finally
                {
                    mutex.Dispose();
                    lease._releasedAck.Set();
                }
            })
            {
                IsBackground = true,
                Name = "MatrixCalmonical_ActiveSaverMutexOwner"
            };

            ownerThread.Start();
            acquiredSignal.Wait();

            if (!acquired)
            {
                lease._releasedAck.Wait(500);
                lease._releaseSignal.Dispose();
                lease._releasedAck.Dispose();
                InProcessLeases.TryRemove(mutexName, out _);
                return null;
            }

            return lease;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }

            try
            {
                _releaseSignal.Set();
                _releasedAck.Wait(1000);
            }
            finally
            {
                _releaseSignal.Dispose();
                _releasedAck.Dispose();
                InProcessLeases.TryRemove(_mutexName, out _);
            }
        }
    }

    internal static IDisposable? TryAcquireActiveSaverMutex(string mutexName = MutexName) =>
        ActiveSaverLease.TryAcquire(mutexName);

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

    internal static bool ShouldIgnoreDisplaySettingsChanged(bool isDpmsBlanked) => isDpmsBlanked;

    private static void DisposeSemaphoreWhenIdle(SemaphoreSlim gate)
    {
        _ = Task.Run(async () =>
        {
            try
            {
                await gate.WaitAsync().ConfigureAwait(false);
            }
            catch
            {
                return;
            }
            try { gate.Dispose(); } catch { }
        });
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
        var audioCoordinator = new AudioSessionCoordinator(config, forms);
        var exitHook = new InputExitHook(() => audioCoordinator.AllowMediaKeyPassthrough);
        var initGate = new SemaphoreSlim(1, 1);
        System.Windows.Forms.Timer? blankTimer = null;

        EffectivePowerProfile currentPower = ShaderProfileBuilder.ResolvePowerProfile(config);
        int exitingFlag = 0;
        int dpmsBlanked = 0;
        int initGeneration = 0;
        bool cursorHidden = false;
        bool eventsHooked = false;

        Action? inputHandler = null;
        Action? displayOffHandler = null;
        EventHandler? displayChangedHandler = null;
        SessionSwitchEventHandler? sessionSwitchHandler = null;
        PowerModeChangedEventHandler? powerModeHandler = null;
        SessionEndingEventHandler? sessionEndingHandler = null;

        void Shutdown()
        {
            if (Interlocked.Exchange(ref exitingFlag, 1) != 0)
            {
                return;
            }

            Interlocked.Increment(ref initGeneration);
            try { blankTimer?.Stop(); blankTimer?.Dispose(); } catch { }
            try { exitHook.Dispose(); } catch { }
            try { audioCoordinator.Dispose(); } catch { }

            if (eventsHooked)
            {
                if (displayChangedHandler is not null)
                {
                    try { SystemEvents.DisplaySettingsChanged -= displayChangedHandler; } catch { }
                }
                if (sessionSwitchHandler is not null)
                {
                    try { SystemEvents.SessionSwitch -= sessionSwitchHandler; } catch { }
                }
                if (powerModeHandler is not null)
                {
                    try { SystemEvents.PowerModeChanged -= powerModeHandler; } catch { }
                }
                if (sessionEndingHandler is not null)
                {
                    try { SystemEvents.SessionEnding -= sessionEndingHandler; } catch { }
                }
                eventsHooked = false;
            }

            foreach (var f in forms)
            {
                if (inputHandler is not null)
                {
                    try { f.UserInputDetected -= inputHandler; } catch { }
                    try { f.DisplayPowerWakeDetected -= inputHandler; } catch { }
                }
                if (displayOffHandler is not null)
                {
                    try { f.DisplayPowerOffDetected -= displayOffHandler; } catch { }
                }
                f.AllowMediaKeysPredicate = null;
                f.SessionConfig = null;
                try { f.DeactivateToStandby(); } catch { }
            }

            if (cursorHidden)
            {
                try { Cursor.Show(); } catch { }
                cursorHidden = false;
            }

            DisposeSemaphoreWhenIdle(initGate);
            tcs.TrySetResult();
        }

        async Task ReattachAllFormsAsync(EffectivePowerProfile power, int gen)
        {
            await initGate.WaitAsync();
            try
            {
                if (Volatile.Read(ref exitingFlag) != 0 || Volatile.Read(ref initGeneration) != gen)
                {
                    return;
                }

                var sharedEnv = await WebViewEnvironmentHost.GetSharedEnvironmentAsync(power);
                if (Volatile.Read(ref exitingFlag) != 0 || Volatile.Read(ref initGeneration) != gen)
                {
                    return;
                }

                var attachTasks = new List<Task>(forms.Count);
                for (int i = 0; i < forms.Count && i < displays.Count; i++)
                {
                    var form = forms[i];
                    if (Volatile.Read(ref exitingFlag) != 0 || Volatile.Read(ref initGeneration) != gen || form.IsDisposed)
                    {
                        return;
                    }

                    var profile = ShaderProfileBuilder.Build(config, displays[i], power);
                    attachTasks.Add(form.AttachWebViewAsync(sharedEnv, profile));
                }

                await Task.WhenAll(attachTasks);
                audioCoordinator.ApplyInitialMutePolicy();
            }
            catch
            {
                // Fail safe: keep forms black rather than crashing
            }
            finally
            {
                initGate.Release();
            }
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

        void DispatchOnUi(Action action)
        {
            if (uiContext is not null)
            {
                uiContext.Post(_ => action(), null);
                return;
            }
            if (forms.Count > 0 && !forms[0].IsDisposed && forms[0].IsHandleCreated)
            {
                try
                {
                    forms[0].BeginInvoke(action);
                }
                catch { }
            }
        }

        displayOffHandler = () =>
        {
            if (Volatile.Read(ref exitingFlag) != 0)
            {
                return;
            }
            Volatile.Write(ref dpmsBlanked, 1);
            try { audioCoordinator.PauseForDisplaySleep(); } catch { }
            DispatchOnUi(() =>
            {
                foreach (var f in forms)
                {
                    try
                    {
                        f.ResetAudioEffectsOnStandby();
                        f.PauseForDisplaySleep();
                    }
                    catch { }
                }
            });
        };

        foreach (var f in forms)
        {
            f.SessionConfig = config;
            f.AllowMediaKeysPredicate = () => audioCoordinator.AllowMediaKeyPassthrough;
            f.UserInputDetected += inputHandler;
            f.DisplayPowerOffDetected += displayOffHandler;
            f.DisplayPowerWakeDetected += inputHandler;
        }

        Cursor.Hide();
        cursorHidden = true;

        _ = audioCoordinator.StartAsync();

        exitHook.ExitRequested += inputHandler;
        exitHook.Install();

        displayChangedHandler = (_, _) =>
        {
            if (ShouldIgnoreDisplaySettingsChanged(Volatile.Read(ref dpmsBlanked) != 0))
            {
                return;
            }
            inputHandler();
        };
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
        powerModeHandler = (_, args) =>
        {
            if (Volatile.Read(ref exitingFlag) != 0)
            {
                return;
            }
            if (args.Mode == PowerModes.Suspend)
            {
                inputHandler();
                return;
            }
            if (config.PowerMode == PowerProfileMode.Auto && args.Mode == PowerModes.StatusChange)
            {
                DispatchOnUi(() =>
                {
                    if (Volatile.Read(ref exitingFlag) != 0)
                    {
                        return;
                    }
                    var nextPower = ShaderProfileBuilder.ResolvePowerProfile(config);
                    if (nextPower == currentPower)
                    {
                        return;
                    }
                    currentPower = nextPower;
                    int gen = Interlocked.Increment(ref initGeneration);
                    _ = ReattachAllFormsAsync(nextPower, gen);
                });
            }
        };
        sessionEndingHandler = (_, _) => inputHandler();

        SystemEvents.DisplaySettingsChanged += displayChangedHandler;
        SystemEvents.SessionSwitch += sessionSwitchHandler;
        SystemEvents.PowerModeChanged += powerModeHandler;
        SystemEvents.SessionEnding += sessionEndingHandler;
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

                Volatile.Write(ref dpmsBlanked, 1);
                try { audioCoordinator.PauseForDisplaySleep(); } catch { }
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

        var activateTasks = new List<Task>(forms.Count);
        for (int i = 0; i < forms.Count && i < displays.Count; i++)
        {
            var profile = ShaderProfileBuilder.Build(config, displays[i], EffectivePowerProfile.HighPerf);
            activateTasks.Add(forms[i].ActivateWarmProfileAsync(profile));
        }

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
        AudioSessionCoordinator? audioCoordinator = null;
        var exitHook = new InputExitHook(() => audioCoordinator?.AllowMediaKeyPassthrough == true);
        var initGate = new SemaphoreSlim(1, 1);
        System.Windows.Forms.Timer? blankTimer = null;

        int exitingFlag = 0;
        int dpmsBlanked = 0;
        int initGeneration = 0;
        bool cursorHidden = false;
        bool eventsHooked = false;

        EventHandler? displayChangedHandler = null;
        SessionSwitchEventHandler? sessionSwitchHandler = null;
        PowerModeChangedEventHandler? powerModeHandler = null;
        SessionEndingEventHandler? sessionEndingHandler = null;

        void Shutdown()
        {
            if (Interlocked.Exchange(ref exitingFlag, 1) != 0)
            {
                return;
            }

            Interlocked.Increment(ref initGeneration);
            try { blankTimer?.Stop(); blankTimer?.Dispose(); } catch { }
            try { exitHook.Dispose(); } catch { }
            try { audioCoordinator?.Dispose(); } catch { }

            if (eventsHooked)
            {
                if (powerModeHandler is not null)
                {
                    try { SystemEvents.PowerModeChanged -= powerModeHandler; } catch { }
                }
                if (displayChangedHandler is not null)
                {
                    try { SystemEvents.DisplaySettingsChanged -= displayChangedHandler; } catch { }
                }
                if (sessionSwitchHandler is not null)
                {
                    try { SystemEvents.SessionSwitch -= sessionSwitchHandler; } catch { }
                }
                if (sessionEndingHandler is not null)
                {
                    try { SystemEvents.SessionEnding -= sessionEndingHandler; } catch { }
                }
                eventsHooked = false;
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

            DisposeSemaphoreWhenIdle(initGate);
            onSessionEnded();
        }

        async Task InitializeAllFormsAsync(EffectivePowerProfile power, int gen)
        {
            await initGate.WaitAsync();
            try
            {
                if (Volatile.Read(ref exitingFlag) != 0 || Volatile.Read(ref initGeneration) != gen)
                {
                    return;
                }

                var sharedEnv = await WebViewEnvironmentHost.GetSharedEnvironmentAsync(power);
                if (Volatile.Read(ref exitingFlag) != 0 || Volatile.Read(ref initGeneration) != gen)
                {
                    return;
                }

                var attachTasks = new List<Task>(forms.Count);
                foreach (var form in forms)
                {
                    if (Volatile.Read(ref exitingFlag) != 0 || Volatile.Read(ref initGeneration) != gen || form.IsDisposed)
                    {
                        return;
                    }

                    var profile = ShaderProfileBuilder.Build(config, form.Display, power);
                    attachTasks.Add(form.AttachWebViewAsync(sharedEnv, profile));
                }

                await Task.WhenAll(attachTasks);
                audioCoordinator?.ApplyInitialMutePolicy();
            }
            catch
            {
                // Fail safe: keep forms black rather than crashing
            }
            finally
            {
                initGate.Release();
            }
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

        Action handleDisplayPowerOff = () =>
        {
            if (Volatile.Read(ref exitingFlag) != 0)
            {
                return;
            }
            Volatile.Write(ref dpmsBlanked, 1);
            try { audioCoordinator?.PauseForDisplaySleep(); } catch { }
            void DisposeGpuSurfaces()
            {
                foreach (var f in forms)
                {
                    try
                    {
                        f.ResetAudioEffectsOnStandby();
                        f.DisposeWebViewOnly();
                    }
                    catch { }
                }
            }
            if (uiContext is not null)
            {
                uiContext.Post(_ => DisposeGpuSurfaces(), null);
            }
            else if (forms.Count > 0 && !forms[0].IsDisposed && forms[0].IsHandleCreated)
            {
                try { forms[0].BeginInvoke(new Action(DisposeGpuSurfaces)); } catch { }
            }
        };

        foreach (var display in displays)
        {
            var initialProfile = ShaderProfileBuilder.Build(config, display, currentPower);
            var form = new SaverForm(engineDir, initialProfile)
            {
                SessionConfig = config,
                AllowMediaKeysPredicate = () => audioCoordinator?.AllowMediaKeyPassthrough == true
            };
            form.UserInputDetected += requestExit;
            form.DisplayPowerOffDetected += handleDisplayPowerOff;
            form.DisplayPowerWakeDetected += requestExit;
            forms.Add(form);
            form.Show();
        }

        uiContext ??= SynchronizationContext.Current;
        audioCoordinator = new AudioSessionCoordinator(config, forms);

        Cursor.Hide();
        cursorHidden = true;

        _ = audioCoordinator.StartAsync();

        exitHook.ExitRequested += requestExit;
        exitHook.Install();

        displayChangedHandler = (_, _) =>
        {
            if (ShouldIgnoreDisplaySettingsChanged(Volatile.Read(ref dpmsBlanked) != 0))
            {
                return;
            }
            requestExit();
        };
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
        powerModeHandler = (_, args) =>
        {
            if (Volatile.Read(ref exitingFlag) != 0)
            {
                return;
            }
            if (args.Mode == PowerModes.Suspend)
            {
                requestExit();
                return;
            }
            if (config.PowerMode == PowerProfileMode.Auto && args.Mode == PowerModes.StatusChange)
            {
                if (forms.Count == 0 || forms[0].IsDisposed)
                {
                    return;
                }
                try
                {
                    forms[0].BeginInvoke(new Action(() =>
                    {
                        if (Volatile.Read(ref exitingFlag) != 0)
                        {
                            return;
                        }
                        var nextPower = ShaderProfileBuilder.ResolvePowerProfile(config);
                        if (nextPower == currentPower)
                        {
                            return;
                        }
                        currentPower = nextPower;
                        int gen = Interlocked.Increment(ref initGeneration);
                        _ = InitializeAllFormsAsync(nextPower, gen);
                    }));
                }
                catch { }
            }
        };
        sessionEndingHandler = (_, _) => requestExit();

        SystemEvents.DisplaySettingsChanged += displayChangedHandler;
        SystemEvents.SessionSwitch += sessionSwitchHandler;
        SystemEvents.PowerModeChanged += powerModeHandler;
        SystemEvents.SessionEnding += sessionEndingHandler;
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

                Volatile.Write(ref dpmsBlanked, 1);
                try { audioCoordinator?.PauseForDisplaySleep(); } catch { }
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
            int initialGen = Interlocked.Increment(ref initGeneration);
            forms[0].BeginInvoke(new Action(() => _ = InitializeAllFormsAsync(currentPower, initialGen)));
        }

        return Shutdown;
    }
}
