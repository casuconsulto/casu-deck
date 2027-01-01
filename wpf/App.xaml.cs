using System;
using System.IO;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LaplayaWpf.Services;

namespace LaplayaWpf
{
    // single instance: a second launch (ahk driver runs
    // casu-deck.exe --search (laplaya-wpf.exe alias forwards) / --cheatsheet / --options)
    // forwards its intent over a named pipe to the running bar
    // and exits, instead of spawning a duplicate.
    public partial class App : Application
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int
            SetCurrentProcessExplicitAppUserModelID(string appId);

        private Mutex? _mutex;
        private AppServices? _services;
        private MainWindow? _main;
        private readonly CancellationTokenSource _pipeCts =
            new CancellationTokenSource();

        private static string PipeName
        {
            get
            {
                var user = Environment.UserName ?? "user";
                // pipe/mutex keep legacy internal names through the
                // transition so old+new builds can never both run;
                // user-visible identity is casu-deck.
                var sb = new StringBuilder("laplaya-wpf-");
                foreach (var c in user)
                    sb.Append(char.IsLetterOrDigit(c) ? c : '_');
                return sb.ToString();
            }
        }

        internal static string ParseIntent(string[] args)
        {
            foreach (var arg in args)
            {
                switch (arg.Trim().ToLowerInvariant())
                {
                    case "--search": case "search": return "search";
                    case "--queue": case "queue": return "queue";
                    case "--library": case "library": return "library";
                    case "--pond": case "pond": return "pond";
                    case "--cheatsheet": case "--cheat": case "--keybinds":
                    case "cheatsheet": return "cheatsheet";
                    case "--options": case "options": return "options";
                    case "--eq": case "eq": return "eq";
                    case "--logs": case "logs": return "logs";
                    case "--audit": case "audit": return "audit";
                    case "--toggle": case "toggle": return "toggle";
                    case "--kill": case "kill": return "kill";
                    case "--quit": case "quit": return "quit";
                    case "--show": case "show": return "show";
                    // supervisor adoption pipe intent
                    // (cutover dec 28 2026): not a launch
                    // arg, but the pipe server parses
                    // through here, so it must survive.
                    case "--adopt-supervised":
                    case "adopt-supervised":
                        return "adopt-supervised";
                }
            }
            return "show";
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            // taskbar/notification identity: casu-deck, stable
            // across the laplaya-wpf alias transition.
            try
            {
                SetCurrentProcessExplicitAppUserModelID(
                    Laplaya.Core.AppIdentity.AppUserModelId);
            }
            catch { }
            // legacy alias: launched as laplaya-wpf.exe (old
            // shortcut / old updater relaunch) with casu-deck.exe
            // beside it -> forward and exit, so the running
            // identity is always casu-deck. --apply-update is
            // exempt: the staged alias must do the swap itself.
            try
            {
                var self = Environment.ProcessPath ?? "";
                var dir = Path.GetDirectoryName(self) ?? "";
                var deck = Path.Combine(dir,
                    Laplaya.Core.AppIdentity.ExeName);
                bool applyUpdate = false;
                foreach (var a in e.Args)
                    if (a == "--apply-update") applyUpdate = true;
                if (!applyUpdate &&
                    Laplaya.Core.AppIdentity.IsLegacyExeName(
                        Path.GetFileName(self)) &&
                    File.Exists(deck))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = deck,
                        Arguments = string.Join(" ",
                            Array.ConvertAll(e.Args,
                                a => "\"" + a.Replace("\"", "") + "\"")),
                        WorkingDirectory = dir,
                        UseShellExecute = false,
                    });
                    Shutdown(0);
                    return;
                }
            }
            catch { /* fall through: run as ourselves */ }
            // staged self-update: the NEW exe launched from temp
            // swaps files + relaunches the install. must run
            // before the single-instance mutex (old ui may still
            // hold it while exiting).
            foreach (var arg in e.Args)
            {
                if (arg == "--apply-update")
                {
                    Shutdown(UpdateService.ApplyUpdateMain(e.Args));
                    return;
                }
            }
            // hub.restart relauncher (oz dec 25
            // 2026): wait for the old shell pid to
            // exit, then launch the installed exe
            // plain and exit. before the mutex: the
            // old shell still holds it. bounded
            // wait; on timeout launch anyway (single
            // instance forwards show, never dupes).
            int restartAfter = Laplaya.Core
                .UpdateHandoff.ParseRestartAfterPid(
                    e.Args);
            if (restartAfter > 0)
            {
                try
                {
                    var old = Process.GetProcessById(
                        restartAfter);
                    old.WaitForExit(60000);
                }
                catch { /* already gone */ }
                try
                {
                    var self = Environment.ProcessPath
                        ?? "";
                    // relaunch through the bootstrapper
                    // when present (cutover dec 28
                    // 2026): with supervisor_enabled it
                    // delegates to casu-supervisor or
                    // launches the successor supervised;
                    // flag off it is today's plain shell
                    // launch. env inherits either way.
                    var dir = Path.GetDirectoryName(
                        self) ?? "";
                    var launcher = Laplaya.Core
                        .AppIdentity.LauncherPath(dir,
                            self, File.Exists);
                    var target = launcher != ""
                        ? launcher : self;
                    if (target != "")
                        Process.Start(
                            new ProcessStartInfo
                            {
                                FileName = target,
                                WorkingDirectory = dir,
                                UseShellExecute = false,
                            });
                }
                catch { }
                Shutdown(0);
                return;
            }
            var intent = ParseIntent(e.Args);
            try
            {
                _mutex = new Mutex(true, "Local\\laplaya-wpf-single-instance",
                    out bool createdNew);
                int handoffPid = Laplaya.Core.UpdateHandoff
                    .ParseShellHandoffPid(e.Args);
                string handoffReady = Laplaya.Core
                    .UpdateHandoff.ParseShellHandoffReady(e.Args);
                bool overlapHandoff = !createdNew &&
                    handoffPid > 0 && handoffReady != "";
                if (!createdNew && !overlapHandoff)
                {
                    // shell handoff without a ready file
                    // (older build launched us, update in
                    // place oz dec 17 2026): old shell
                    // quits next, releasing the mutex.
                    // wait for ownership instead of
                    // forwarding an intent and exiting.
                    bool acquired = false;
                    if (handoffPid > 0)
                    {
                        try
                        {
                            acquired = _mutex.WaitOne(
                                TimeSpan.FromSeconds(60));
                        }
                        catch (AbandonedMutexException)
                        {
                            acquired = true;
                        }
                    }
                    if (!acquired)
                    {
                        await ForwardIntentAsync(intent).ConfigureAwait(true);
                        Shutdown(0);
                        return;
                    }
                }
                // overlap handoff (oz dec 18 2026 13:19
                // cst): do NOT wait for the mutex -- start
                // beside the old shell, restore + show
                // windows at the same geometry, signal
                // ready, old shell quits into already-
                // painted windows. mutex ownership and
                // hotkey re-registration happen after the
                // old pid exits (below); until then the
                // old shell still owns hotkeys/tray/pipe,
                // which is exactly the point: no gap.

                _services = new AppServices();
                HookGlobalExceptions(_services);
                // native crash evidence + staging sweep
                // (oz dec 16 23:40/23:43 cst): fault log
                // line + minidump if we die natively, and
                // old %TEMP% update staging dirs / crash
                // dumps do not pile up build over build.
                CrashHook.Install(_services.Log.FilePath,
                    _services.ExeDir);
                await _services.InitializeAsync().ConfigureAwait(true);
                // start on login (oz dec 17 2026): reconcile
                // the HKCU Run key from config; staged
                // updater copies never register (core guard)
                _services.Log.Write(StartOnLoginService
                    .Reconcile(_services.Config.StartOnLogin,
                        Laplaya.Core.AppIdentity.LauncherPath(
                            _services.ExeDir,
                            Environment.ProcessPath ?? "",
                            System.IO.File.Exists)));
                _ = Task.Run(() =>
                {
                    try { _services.Update.SweepStaging(); }
                    catch { /* housekeeping */ }
                });

                _main = new MainWindow(_services);
                await _main.InitializeAsync().ConfigureAwait(true);
                _main.Show();
                // theme/token live reload (hot-swap slice
                // 1): an external ini edit re-applies the
                // [ui] accent + font tokens without a
                // restart; invalid/removed accent keeps
                // last good. theme keys are la.themes'
                // partial [ui] claim (step 6): shell
                // reads them raw from the reloaded ini
                // doc, accent decision via
                // themes.catalogue + shell seam
                // fallback, MainWindow owns the
                // DynamicResource brush/font swaps.
                string RawUi(string key,
                    string fallback) =>
                    ThemesSeam.RawUi(
                        _services.Ini
                            .SectionValuesCached("ui"),
                        key, fallback);
                var lastAccent = RawUi("accent", "");
                var lastTheme = RawUi("theme", "hub");
                var lastPalette = RawUi("palette", "");
                var lastFont = _services.Config.UiFont;
                var lastFontEmphasis =
                    _services.Config.UiFontEmphasis;
                var lastFontLock = RawUi("font_lock",
                    "");
                var lastMotion = RawUi("motion", "");
                _services.Ini.ConfigExternallyReloaded +=
                    cfg =>
                    {
                        var theme = RawUi("theme",
                            "hub");
                        var palette = RawUi("palette",
                            "");
                        var fontLock = RawUi(
                            "font_lock", "");
                        var motion = RawUi("motion",
                            "");
                        var accent = ThemesSeam
                            .AccentToApply(
                                _main?.ShellBroker(),
                                lastAccent,
                                RawUi("accent", ""));
                        bool themeChanged =
                            theme != lastTheme ||
                            palette != lastPalette;
                        bool fontsChanged =
                            cfg.UiFont != lastFont ||
                            cfg.UiFontEmphasis !=
                                lastFontEmphasis;
                        // font_lock/motion flips re-apply
                        // the theme (font follow + motion
                        // gate) without a theme change
                        if (fontLock != lastFontLock ||
                            motion != lastMotion)
                        {
                            lastFontLock = fontLock;
                            lastMotion = motion;
                            themeChanged = true;
                        }
                        if (accent == null && !fontsChanged &&
                            !themeChanged)
                            return;
                        Dispatcher.BeginInvoke(new Action(
                            () =>
                            {
                                try
                                {
                                    if (accent != null)
                                    {
                                        _main?.ApplyAccent(
                                            accent);
                                        lastAccent = accent;
                                        _services?.Log.Write(
                                            "accent live-" +
                                            "reloaded from " +
                                            "ini: " + accent);
                                    }
                                    if (themeChanged)
                                    {
                                        // la.themes owns
                                        // apply; absent =
                                        // named failure,
                                        // current theme
                                        // keeps rendering
                                        _main?.ExecuteThemesAction(
                                            "themes-apply-ini");
                                        lastTheme = theme;
                                        lastPalette =
                                            palette;
                                    }
                                    if (fontsChanged)
                                    {
                                        _main?.ApplyFonts(
                                            cfg.UiFont,
                                            cfg.UiFontEmphasis);
                                        lastFont = cfg.UiFont;
                                        lastFontEmphasis =
                                            cfg.UiFontEmphasis;
                                        _services?.Log.Write(
                                            "fonts live-" +
                                            "reloaded from ini");
                                    }
                                }
                                catch (Exception ex)
                                {
                                    _services?.Log.Error(
                                        "theme token live " +
                                        "reload", ex);
                                }
                            }));
                    };
                if (overlapHandoff)
                    _main.HandoffOverlap = true;
                _main.HandleIntent(intent);
                // ui state restore (oz dec 16 2026 21:32
                // cst): reopen what was open before the
                // restart/update; the launch intent wins
                // over the snapshot for its own window
                _main.RestoreUiState(intent);

                _ = Task.Run(() => PipeServerLoopAsync(_pipeCts.Token));
                _ = _main.PostLaunchAsync();
                if (overlapHandoff)
                {
                    // windows restored + shown; let one
                    // render pass land, then signal the
                    // old shell it may quit. signalling
                    // before paint would reopen the blink
                    // this slice exists to close.
                    await Dispatcher.InvokeAsync(
                        () => { },
                        DispatcherPriority.Render);
                    try
                    {
                        File.WriteAllText(handoffReady,
                            Environment.ProcessId.ToString());
                        _services.Log.Write(
                            "overlap handoff: windows " +
                            "painted, ready signaled to " +
                            "old shell pid " + handoffPid);
                    }
                    catch (Exception ex)
                    {
                        _services.Log.Write(
                            "overlap handoff: ready " +
                            "signal failed: " + ex.Message +
                            " (old shell quits on its " +
                            "45s fallback)");
                    }
                    _ = Task.Run(() =>
                        CompleteOverlapHandoffAsync(
                            handoffPid));
                }
            }
            catch (Exception ex)
            {
                try { _services?.Log.Error("startup", ex); } catch { }
                MessageBox.Show("casu-deck failed to start:\n" + ex.Message +
                    "\n\nlog: casu-deck.log beside the exe",
                    "casu-deck", MessageBoxButton.OK, MessageBoxImage.Error);
                Shutdown(1);
            }
        }

        // after the old shell exits: take the single-
        // instance mutex (background thread holds it for
        // the process lifetime; OnExit's ReleaseMutex
        // from the ui thread is caught if thread-affine)
        // and re-register hotkeys, which the old shell
        // owned throughout the overlap -- registering
        // during overlap would fail every chord and
        // never retry.
        private async Task CompleteOverlapHandoffAsync(
            int oldPid)
        {
            try
            {
                using var old = Process.GetProcessById(oldPid);
                if (!old.WaitForExit(60000))
                {
                    _services?.Log.Write(
                        "overlap handoff: old shell pid " +
                        oldPid + " still alive after 60s; " +
                        "hotkeys stay with it");
                    return;
                }
            }
            catch { /* already gone */ }
            var mutexThread = new Thread(() =>
            {
                try
                {
                    _mutex?.WaitOne(
                        TimeSpan.FromSeconds(60));
                }
                catch (AbandonedMutexException) { }
                catch { }
                // hold ownership until process exit
                Thread.Sleep(Timeout.Infinite);
            })
            { IsBackground = true, Name = "handoff-mutex" };
            mutexThread.Start();
            if (_main != null)
            {
                await Dispatcher.InvokeAsync(async () =>
                {
                    try
                    {
                        var result = await _main
                            .RebindHotkeysAsync();
                        _main.ReassertAppbar();
                        _main.HandoffOverlap = false;
                        _services?.Log.Write(
                            "overlap handoff complete: " +
                            "old shell gone, " + result);
                        if (_main.HotkeyFailureCount > 0)
                            _main.ShowError(
                                "some hotkeys could not " +
                                "register after update " +
                                "handoff");
                    }
                    catch (Exception ex)
                    {
                        _services?.Log.Error(
                            "overlap handoff rebind", ex);
                    }
                });
            }
        }

        private async Task ForwardIntentAsync(string intent)
        {
            try
            {
                using var client = new NamedPipeClientStream(".",
                    PipeName, PipeDirection.Out, PipeOptions.Asynchronous);
                await client.ConnectAsync(1500).ConfigureAwait(false);
                var bytes = Encoding.UTF8.GetBytes(intent + "\n");
                await client.WriteAsync(bytes, 0, bytes.Length)
                    .ConfigureAwait(false);
                await client.FlushAsync().ConfigureAwait(false);
            }
            catch
            {
                // running instance is starting up or wedged; exiting
                // quietly beats a duplicate bar
            }
        }

        private async Task PipeServerLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    using var server = new NamedPipeServerStream(PipeName,
                        PipeDirection.In, 1, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(ct).ConfigureAwait(false);
                    using var reader = new StreamReader(server, Encoding.UTF8);
                    var line = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                    var intent = ParseIntent(new[] { "--" + (line ?? "show").Trim() });
                    if (_main != null)
                    {
                        await Dispatcher.InvokeAsync(() =>
                        {
                            try { _main.HandleIntent(intent); }
                            catch (Exception ex)
                            {
                                _services?.Log.Error("pipe intent " + intent, ex);
                            }
                        });
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _services?.Log.Error("named pipe server", ex);
                    try { await Task.Delay(500, ct).ConfigureAwait(false); }
                    catch (OperationCanceledException) { return; }
                }
            }
        }

        private void HookGlobalExceptions(AppServices services)
        {
            DispatcherUnhandledException += (_, args) =>
            {
                services.Log.Error("ui exception (handled)", args.Exception);
                // some exceptions carry an empty
                // Message (TypeLoadException dec 21
                // 03:45 cst): name the type instead
                // of raising an empty error toast.
                var msg = args.Exception.Message;
                _main?.ShowError(
                    string.IsNullOrWhiteSpace(msg)
                        ? "ui exception: " +
                          args.Exception.GetType().Name +
                          " (details in logs)"
                        : msg);
                args.Handled = true; // non-fatal: bar stays alive
            };
            TaskScheduler.UnobservedTaskException += (_, args) =>
            {
                services.Log.Error("unobserved task exception", args.Exception);
                args.SetObserved();
            };
            AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            {
                services.Log.Error("unhandled exception",
                    args.ExceptionObject as Exception);
            };
        }

        protected override void OnExit(ExitEventArgs e)
        {
            // clean-exit marker first: daemon shell
            // watchdog must not resurrect a deliberate
            // quit / update handoff. second-instance and
            // staged-updater exits have no _main and never
            // touch the running shell's marker.
            try { _main?.MarkShellExiting(); } catch { }
            try { _pipeCts.Cancel(); } catch { }
            try { _services?.Log.Write("casu-deck exiting"); } catch { }
            try { _services?.Log.Dispose(); } catch { }
            try { _mutex?.ReleaseMutex(); } catch { }
            try { _mutex?.Dispose(); } catch { }
            base.OnExit(e);
        }
    }
}
