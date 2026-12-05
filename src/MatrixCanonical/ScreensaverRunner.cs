using System.Windows.Forms;
using Microsoft.Win32;

namespace MatrixCanonical;

public static class ScreensaverRunner
{
    private const string MutexName = @"Local\MatrixCanonical_ActiveSaver";

    public static int Run(bool simulateOled)
    {
        using var singleInstance = new Mutex(initiallyOwned: true, name: MutexName, createdNew: out bool acquired);
        if (!acquired)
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

        var forms = pool.Forms.ToList();
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var exitHook = new InputExitHook();
        System.Windows.Forms.Timer? blankTimer = null;

        bool exiting = false;
        bool cursorHidden = false;

        Action? inputHandler = null;

        void Shutdown()
        {
            if (exiting)
            {
                return;
            }
            exiting = true;

            try { blankTimer?.Stop(); blankTimer?.Dispose(); } catch { }
            try { exitHook.Dispose(); } catch { }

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
            if (exiting)
            {
                return;
            }
            if (forms.Count > 0 && !forms[0].IsDisposed && forms[0].IsHandleCreated)
            {
                try { forms[0].BeginInvoke(new Action(Shutdown)); } catch { }
            }
            else
            {
                Shutdown();
            }
        };

        foreach (var f in forms)
        {
            f.UserInputDetected += inputHandler;
        }

        Cursor.Hide();
        cursorHidden = true;

        exitHook.ExitRequested += inputHandler;
        exitHook.Install();

        if (config.BlankAfterMinutes > 0)
        {
            blankTimer = new System.Windows.Forms.Timer
            {
                Interval = checked(config.BlankAfterMinutes * 60 * 1000)
            };
            blankTimer.Tick += (_, _) =>
            {
                blankTimer.Stop();
                if (exiting)
                {
                    return;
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
        var currentPower = ShaderProfileBuilder.ResolvePowerProfile(config);
        var forms = new List<SaverForm>(displays.Count);
        var exitHook = new InputExitHook();
        System.Windows.Forms.Timer? blankTimer = null;

        bool exiting = false;
        bool cursorHidden = false;
        bool powerHooked = false;

        void Shutdown()
        {
            if (exiting)
            {
                return;
            }
            exiting = true;

            try { blankTimer?.Stop(); blankTimer?.Dispose(); } catch { }
            try { exitHook.Dispose(); } catch { }

            if (powerHooked)
            {
                try { SystemEvents.PowerModeChanged -= OnPowerModeChanged; } catch { }
                powerHooked = false;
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
                if (exiting)
                {
                    return;
                }

                var attachTasks = new List<Task>(forms.Count);
                foreach (var form in forms)
                {
                    if (exiting || form.IsDisposed)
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
            if (exiting || config.PowerMode != PowerProfileMode.Auto || e.Mode != PowerModes.StatusChange)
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

        foreach (var display in displays)
        {
            var initialProfile = ShaderProfileBuilder.Build(config, display, currentPower);
            var form = new SaverForm(engineDir, initialProfile);
            form.UserInputDetected += () =>
            {
                if (!exiting && forms.Count > 0 && !forms[0].IsDisposed && forms[0].IsHandleCreated)
                {
                    try { forms[0].BeginInvoke(new Action(Shutdown)); } catch { }
                }
                else
                {
                    Shutdown();
                }
            };
            forms.Add(form);
            form.Show();
        }

        Cursor.Hide();
        cursorHidden = true;

        exitHook.ExitRequested += () =>
        {
            if (exiting)
            {
                return;
            }
            if (forms.Count > 0 && !forms[0].IsDisposed && forms[0].IsHandleCreated)
            {
                try { forms[0].BeginInvoke(new Action(Shutdown)); } catch { }
            }
            else
            {
                Shutdown();
            }
        };
        exitHook.Install();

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
                if (exiting)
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
