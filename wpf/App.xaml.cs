using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LaplayaWpf.Services;

namespace LaplayaWpf
{
    // single instance: a second launch (ahk driver runs
    // laplaya-wpf.exe --search / --cheatsheet / --options)
    // forwards its intent over a named pipe to the running bar
    // and exits, instead of spawning a duplicate.
    public partial class App : Application
    {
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
                    await ForwardIntentAsync(intent).ConfigureAwait(true);
                    Shutdown(0);
                    return;
                }

                _services = new AppServices();
                HookGlobalExceptions(_services);
                await _services.InitializeAsync().ConfigureAwait(true);

                _main = new MainWindow(_services);
                await _main.InitializeAsync().ConfigureAwait(true);
                _main.Show();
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
                MessageBox.Show("laplaya-wpf failed to start:\n" + ex.Message +
                    "\n\nlog: laplaya-wpf.log beside the exe",
                    "la.playa", MessageBoxButton.OK, MessageBoxImage.Error);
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
            try { _pipeCts.Cancel(); } catch { }
            try { _services?.Log.Write("laplaya-wpf exiting"); } catch { }
            try { _services?.Log.Dispose(); } catch { }
            try { _mutex?.ReleaseMutex(); } catch { }
            try { _mutex?.Dispose(); } catch { }
            base.OnExit(e);
        }
    }
}
