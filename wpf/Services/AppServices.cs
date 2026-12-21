using System;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Laplaya.Core;
using System.Collections.Generic;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // what popup windows need from the bar (implemented by
    // MainWindow). keeps windows from referencing each other.
    public interface IAppHost
    {
        void ToggleBar();
        void ShowSearch();
        void ShowQueue();
        void ShowLibrary();
        void ShowPlaylists();
        void ShowPond();
        void ShowEq();
        void ShowLogs();
        void ToggleCheatSheet();
        void ShowPalette();
        void ShowOptions(bool focusAuth = false,
            bool focusFonts = false,
            bool focusDebug = false,
            bool focusPet = false);
        Task ApplyAnchorAsync(string anchor);
        Task ApplyAppbarAsync(bool on);
        bool AppbarOn { get; }
        Task<string> RebindHotkeysAsync();
        // keybind capture editor (oz dec 16 2026): while the
        // palette window listens for actual key presses, the
        // global hotkeys (and double-tap hook) stand down so
        // capturing ctrl+alt+win+c does not fire the palette;
        // resume re-registers from ini
        void SuspendHotkeys();
        Task ResumeHotkeysAsync();
        void ApplyAccent(string accentHex);
        void ShowThemePicker();
        // paletteId null = restore remembered palette
        Task ApplyThemeAsync(string themeId,
            string? paletteId);
        // live font swap ([ui] font / font_emphasis
        // chains): DynamicResource surfaces repaint
        void ApplyFonts(string bodyChain,
            string emphasisChain);
        void RefreshFromConfig();
        // live command registry: code commands + manifest-
        // generated commands, swapped whole on hot reload
        CommandRegistry Registry { get; }
        // hot-swap tier 2 module management (options
        // debug section): state rows + reload/rollback
        System.Collections.Generic.IReadOnlyList<
            Laplaya.Core.Hub.Modules.ModuleHost.ModuleState>
            ModuleStates();
        bool ModulesEnabled { get; }
        void ReloadModule(string id = "la.pet");
        void RollbackModule(string id = "la.pet");
        void ShowError(string message);
        void ShowInfo(string message);
        // update/download progress: toast + app-bar
        // subtitle under the now-playing title (oz
        // dec 19), cleared at apply end
        void ShowUpdateProgress(string message);
        void ClearUpdateProgress();
        void Quit();
    }

    // composition root: one of each service, shared eq state.
    public sealed class AppServices
    {
        public string ExeDir { get; }
        public Log Log { get; }
        public IniStore Ini { get; }
        public ProtocolClient Protocol { get; }
        public DaemonService Daemon { get; }
        public LibraryService Library { get; }
        public AuthService Auth { get; }
        public UpdateService Update { get; }
        // host audio bands for modules (pet audio
        // reactivity); poller runs only while a
        // module subscribes
        public AudioBandPublisher Audio { get; }
        // host keycap observer for modules (pet
        // keyboard transform, opt-in); raw input
        // registers only while a module subscribes,
        // ceremony/password gates inside
        public KeycapObserver Keycaps { get; }
        // screenshot indexer shell seam (contract
        // v11): token provisioning + authenticated
        // http + share parking; la.screenshots
        // owns watcher/queue/search behind it.
        public ScreenshotIndexerService
            ScreenshotIndexer { get; }

        // live eq state, loaded from [audio] eq_json, edited by
        // the eq popup / options, sent to the daemon on change
        public EqState Eq { get; set; } = new EqState();

        // share-image upload (oz dec 17 14:31 cst): shell
        // wires this to the screenshot indexer; returns
        // public url or "" when unprovisioned/failed
        public Func<byte[], string, string,
            Task<string>>? ShareUpload;

        public AppConfig Config => Ini.Current;

        // resolved registry binds, set by the shell on every
        // (re)bind; popup windows derive tooltip shortcuts
        // from this so they never hardcode a chord
        public IReadOnlyList<KeybindDef> Binds { get; set; } =
            new List<KeybindDef>();

        public AppServices()
        {
            ExeDir = AppContext.BaseDirectory.TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (ExeDir == "") ExeDir = Directory.GetCurrentDirectory();
            var baseDir = Environment.GetEnvironmentVariable("LAPLAYA_DIR");
            if (string.IsNullOrWhiteSpace(baseDir)) baseDir = ExeDir;

            Log = new Log(ExeDir);
            Ini = new IniStore(baseDir, Log);
            Protocol = new ProtocolClient(() => Ini.Current.ControlPort, Log);
            Daemon = new DaemonService(Ini, Protocol, Log);
            Library = new LibraryService(Ini, Daemon, Log);
            Auth = new AuthService(Log);
            Update = new UpdateService(ExeDir, Daemon, Log,
                () => Ini.Current, Protocol);
            Audio = new AudioBandPublisher(this);
            Keycaps = new KeycapObserver(Log);
            ScreenshotIndexer =
                new ScreenshotIndexerService(Ini, Log);
        }

        public async Task InitializeAsync()
        {
            var cfg = await Ini.LoadAsync().ConfigureAwait(false);
            Eq = EqState.Parse(cfg.EqJson);
            Log.Write("casu-deck starting; ini=" + Ini.IniPath +
                " api=" + cfg.Api + " port=" + cfg.ControlPort +
                " anchor=" + cfg.Anchor +
                " token=" + (cfg.Token == "" ? "missing" : "present"));
        }

        // send a protocol verb; on failure try to (re)start the
        // daemon once and retry, so transport keys work after the
        // daemon died. returns "" on success, error text otherwise.
        public async Task<string> SendAsync(string cmd, JsonObject? args = null,
            bool ensureDaemon = true)
        {
            var resp = await Protocol.SendAsync(cmd, args).ConfigureAwait(false);
            if (resp.Ok) return "";
            if (!ensureDaemon) return resp.Error;
            // only a truly unreachable daemon earns a respawn
            // attempt: busy/timeout/protocol errors mean it is
            // alive, and spawning then just makes a duplicate
            // that exits port-busy (oz dec 14 restart audit).
            if (!resp.Error.Contains("unreachable")) return resp.Error;
            if (await Daemon.EnsureRunningAsync(
                    reason: "wpf-command-retry").ConfigureAwait(false))
            {
                resp = await Protocol.SendAsync(cmd, args).ConfigureAwait(false);
                if (resp.Ok) return "";
            }
            return resp.Error;
        }
    }
}
