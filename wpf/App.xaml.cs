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
                    case "--show": case "show": return "show";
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
            var intent = ParseIntent(e.Args);
            try
            {
                _mutex = new Mutex(true, "Local\\laplaya-wpf-single-instance",
                    out bool createdNew);
                if (!createdNew)
                {
                    // shell handoff (update in place, oz
                    // dec 17 2026 15:42 cst): the old shell
                    // launched us and quits next, releasing
                    // the mutex. wait for ownership instead
                    // of forwarding an intent and exiting.
                    // WaitOne on this (ui) thread: mutex
                    // ownership is thread-affine and OnExit
                    // releases from here. abandoned = old
                    // shell died holding it; ownership is
                    // ours either way.
                    int handoffPid = Laplaya.Core.UpdateHandoff
                        .ParseShellHandoffPid(e.Args);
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
                        Environment.ProcessPath ?? ""));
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
                // last good (core ThemeTokens decides,
                // MainWindow owns the DynamicResource
                // brush/font swaps)
                var lastAccent = _services.Config.Accent;
                var lastFont = _services.Config.UiFont;
                var lastFontEmphasis =
                    _services.Config.UiFontEmphasis;
                _services.Ini.ConfigExternallyReloaded +=
                    cfg =>
                    {
                        var accent = Laplaya.Core.Hub
                            .ThemeTokens.AccentToApply(
                                lastAccent, cfg.Accent);
                        bool fontsChanged =
                            cfg.UiFont != lastFont ||
                            cfg.UiFontEmphasis !=
                                lastFontEmphasis;
                        if (accent == null && !fontsChanged)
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
                _main.HandleIntent(intent);
                // ui state restore (oz dec 16 2026 21:32
                // cst): reopen what was open before the
                // restart/update; the launch intent wins
                // over the snapshot for its own window
                _main.RestoreUiState(intent);

                _ = Task.Run(() => PipeServerLoopAsync(_pipeCts.Token));
                _ = _main.PostLaunchAsync();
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
                _main?.ShowError(args.Exception.Message);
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
