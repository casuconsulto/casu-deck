using System;
using System.Collections.Generic;
using System.IO;

namespace Laplaya.Core
{
    // resolved view of laplaya-remote.ini + env, same keys and
    // precedence as the go daemon (env wins, then ini, then
    // default), so an existing ini just works for both processes.
    public sealed class AppConfig
    {
        public string BaseDir { get; set; } = "";
        public string IniPath { get; set; } = "";
        public string ApiBaseRaw { get; set; } = "";     // [config] api_base_url as written
        public string PlayerBaseRaw { get; set; } = "";  // [config] player_base_url as written
        public string Api { get; set; } = "";            // resolved api root, no trailing /
        public string Web { get; set; } = "";            // resolved web base (data.json)
        public string Token { get; set; } = "";
        public int ControlPort { get; set; } = Protocol.DefaultControlPort;
        public string CacheDir { get; set; } = "";
        public string DaemonPathRaw { get; set; } = "";  // [config] daemon_path
        public string Anchor { get; set; } = AnchorMath.Default;
        // [ui] appbar=1: side anchor becomes a full-height strip
        // reserving screen space (windows appbar)
        public bool Appbar { get; set; }
        // [ui] strip_width: vertical strip width in dips
        public double StripWidth { get; set; } = AnchorMath.DefaultStripWidth;
        public string Accent { get; set; } = "#7cfc9a";
        // [ui] theme/palette/font_lock (themes slice,
        // dec 20 2026): named theme from the site
        // catalogue, palette sub-theme, font lock wins
        // over theme font preference.
        public string Theme { get; set; } = "hub";
        public string ThemePalette { get; set; } = "";
        // [ui] palettes: per-theme palette memory,
        // cookie-shape (theme=palette,...); picker
        // restores a theme's palette on return.
        public string ThemePalettes { get; set; } = "";
        public bool FontLock { get; set; }
        // [ui] motion=auto|on|off: theme motion
        // material; auto = system animation setting
        // (reduced-motion), off = stillness.
        public string Motion { get; set; } = "auto";
        public bool AlwaysOnTop { get; set; } = false;
        // [cast] layout: opt-in ordered cast popout
        // elements (CastLayout.Parse); "" = all.
        public string CastLayout { get; set; } = "";
        public bool Fade { get; set; } = true;
        public int IdleOpacity { get; set; } = 205;
        public int UiPollMs { get; set; } = 1000;
        public bool AutolaunchDaemon { get; set; } = true;
        // [player] sort_default (oz dec 17 14:01 cst):
        // library/queue/playlist sort spec
        // "<key>:<asc|desc>", env LAPLAYA_SORT_DEFAULT
        public string SortDefault { get; set; } = "none:asc";
        public string EqJson { get; set; } = "";
        public bool CrossfadeOn { get; set; }
        public double CrossfadeSecs { get; set; } =
            ConfigResolver.DefaultCrossfadeSecs;
        public Dictionary<string, string> KeybindOverrides { get; set; } =
            new Dictionary<string, string>();
        // [keys] double_tap_ms: double-tap gesture window
        // (release -> second press), env LAPLAYA_DOUBLE_TAP_MS.
        // lives in [keys] beside the binds it times; it is
        // not a slug, Resolve ignores it as an override.
        public int DoubleTapMs { get; set; } =
            Hub.DoubleTapDetector.DefaultWindowMs;
        // [hub] manifest_dir: interface-manifest override
        // directory (point at a checkout for hot-reload
        // iteration). "" = bundled manifests/ beside the exe.
        // env LAPLAYA_MANIFEST_DIR wins.
        public string ManifestDirRaw { get; set; } = "";
        // [hub] modules_enabled: tier 2 kill switch.
        // false = no module loads (modules absent, named
        // in log/options), shell otherwise unchanged.
        public bool ModulesEnabled { get; set; } = true;
        // [hub] module_unload_timeout_secs: weakref
        // unload verify budget per generation; past it
        // the generation is a named zombie.
        public int ModuleUnloadTimeoutSecs { get; set; } = 10;
        // [ui] spectrum_mode: silhouette | heat (FL-style
        // full-height color columns), eq background + viz
        public string SpectrumMode { get; set; } =
            Player.SpectrumDisplay.Silhouette;
        // ---- endpoints / identity (config-ification dec 16
        // 2026: nothing instance-specific hardcoded outside
        // ConfigResolver defaults; a replicator points every
        // one of these at their own setup) ----
        // [hub] update_url / LAPLAYA_UPDATE_URL: version.json
        // the updater checks. present-but-empty (ini
        // update_url= or env set empty) disables updates
        // entirely -- a replicator must never self-update
        // into someone else's build.
        public string UpdateUrl { get; set; } =
            ConfigResolver.DefaultUpdateUrl;
        public bool UpdatesEnabled => UpdateUrl != "";
        // [hub] update_staging_keep / env
        // LAPLAYA_UPDATE_STAGING_KEEP: how many
        // %TEMP%\casu-deck-update-<build> staging dirs the
        // startup sweep retains. 0 (default) = none, the
        // rollback copy is the install dir .bak set; 1
        // keeps the newest package for manual rollback.
        public int UpdateStagingKeep { get; set; }
        // [hub] update_in_place / LAPLAYA_UPDATE_IN_PLACE:
        // when the holder process split is live, updates
        // swap brain generation + shell handoff instead
        // of restarting the whole deck (oz dec 17 2026
        // 15:42 cst). default true; false forces the
        // restart-shaped staged updater. no split = the
        // restart path regardless.
        public bool UpdateInPlace { get; set; } = true;
        // [hub] update_component_feed / env
        // LAPLAYA_UPDATE_COMPONENT_FEED: manifest v2
        // per-component hash-diff apply (docs/
        // module-feed.md). default true; false forces the
        // v1 whole-zip path even when the feed carries
        // components.
        public bool UpdateComponentFeed { get; set; } = true;
        // [hub] modules_dir / LAPLAYA_MODULES_DIR: the
        // one module tree, shared by the tier 2 host
        // (loads <modules_dir>/<id>/module.json + dll,
        // sha256-verified) and the component feed
        // (installs/stages module:<id> there). relative
        // to the exe dir (absolute honored), default
        // "modules" -- which is also the bundled
        // fallback tree the whole zip ships, so the
        // default layout is one candidate, not two.
        public string ModulesDir { get; set; } = "modules";
        // [hub] shell_watchdog / shell_watchdog_stale_secs:
        // daemon relaunches the shell when its heartbeat
        // goes stale (crash/hang, no tray). daemon reads
        // the same keys; mirrored here so options/ini
        // parity sees them. defaults on / 75s.
        // [hub] start_on_login (oz dec 17 2026): HKCU Run
        // key reconciled on shell start + options toggle.
        // default true -- oz asked for it; replicators who
        // do not want it set false / toggle in options.
        public bool StartOnLogin { get; set; } = true;
        public bool ShellWatchdog { get; set; } = true;
        public int ShellWatchdogStaleSecs { get; set; } = 75;
        // [viz343] origin / LAPLAYA_VIZ343_ORIGIN
        public string Viz343Origin { get; set; } =
            ConfigResolver.DefaultViz343Origin;
        // [trackist] url / LAPLAYA_TRACKIST_URL
        // (la.trackist embed, oz dec 21 2026)
        public string TrackistUrl { get; set; } =
            ConfigResolver.DefaultTrackistUrl;
        // [midi] port/channel/velocity/mode/
        // root/octave (la.midi typing keyboard,
        // oz dec 21 2026). port "" = auto-pick
        // virtual-style only; mode/root are raw
        // ini text la.midi validates in-module
        // (step 5), defaults chromatic/C.
        public string MidiPort { get; set; } = "";
        public int MidiChannel { get; set; } = 1;
        public int MidiVelocity { get; set; } = 100;
        public string MidiMode { get; set; } =
            "chromatic";
        public string MidiRoot { get; set; } = "C";
        public int MidiOctave { get; set; } = 4;
        // [bouncer] base_url / upload_token_url / user.
        // upload-token derives from the base host when unset,
        // so setting base alone never mints at the default
        // host. user is the mention-match fallback nick
        // before hello/status land; "" = no fallback match.
        public string BouncerBaseUrl { get; set; } =
            ConfigResolver.DefaultBouncerBaseUrl;
        public string BouncerUploadTokenUrl { get; set; } = "";
        public string BouncerUser { get; set; } = "";
        // ---- behavior knobs (defaults = historic values) ----
        public int ApprovalDefaultVetoSecs { get; set; } = 120;
        // [approval] presentation (oz dec 16 22:37 cst):
        // card tier pops a modal card; respect_fullscreen
        // defers the pop (toast+badge instead) while a
        // fullscreen app owns the screen, popping when it
        // clears. escalation re-toasts at half-life and
        // the final minute. daemon owns tier resolution
        // ([approval] presentation_default there).
        public bool ApprovalCardRespectFullscreen
            { get; set; } = true;
        public bool ApprovalEscalation { get; set; } = true;
        public int ApprovalEscalationFinalSecs
            { get; set; } = 60;
        // [approval] relay_url: local-agent proposal relay
        // for native deck yes/no passkey signing (oz dec 17
        // 01:30 cst). empty = default casu relay.
        public string ApprovalRelayUrl { get; set; } = "";
        public double BouncerNotifyCoalesceSecs { get; set; } = 10;
        // [bouncer] notify.tacitus / env
        // LAPLAYA_BOUNCER_NOTIFY_TACITUS: opt-in toasts
        // for tacitus-instance conversations. default
        // false -- they are not oz's messages and the
        // tacitus view is not switchable (oz dec 16
        // 21:54 cst).
        public bool BouncerNotifyTacitus { get; set; }
        // deck fonts (oz dec 16 23:03 cst): [ui] font /
        // font_emphasis fallback chains; defaults are the
        // bundled shuretechmono (body, whole deck + la.irc)
        // and bigblueterm (bold/emphasis). env
        // LAPLAYA_FONT / LAPLAYA_FONT_EMPHASIS win.
        public string UiFont { get; set; } =
            Hub.DeckFonts.DefaultBody;
        public string UiFontEmphasis { get; set; } =
            Hub.DeckFonts.DefaultEmphasis;
        // la.irc terminal composer (oz dec 16 22:51 cst):
        // prompt glyph, font fallback chain (defaults to
        // [ui] font), history depth; caret style/blink
        // are [ui] because the prompt window shares them.
        public string ComposerPrompt { get; set; } = "❯ ";
        public string ComposerFont { get; set; } =
            Hub.DeckFonts.DefaultBody;
        public int ComposerHistoryMax { get; set; } = 500;
        // enter sends, shift+enter newline; the send
        // button is opt-in (oz dec 16 23:06 cst: tiny
        // next to the input, never used)
        public bool ComposerShowSendButton { get; set; }
        public string CaretStyle { get; set; } = "halfblock";
        // gap between last glyph and the custom caret
        // block (oz dec 16 23:07 cst: caret too close
        // to the letters); small terminal-like default
        public double CaretGapPx { get; set; } = 2;
        // 0 = system caret blink (and no blink when the
        // system says so / reduce-motion); >0 overrides
        public int CaretBlinkMs { get; set; }
        // editor mode (oz dec 16 23:10 cst): plain |
        // readline | vim, composer + prompt. plain keeps
        // native ctrl+a select-all; readline/vim ctrl+a
        // is line-start and double ctrl+a selects all
        // (select_all_double_ctrl_a, documented in
        // ini.example + cheatsheet).
        public Hub.EditorMode EditorMode { get; set; } =
            Hub.EditorMode.Readline;
        public bool VimNormalEnterSends { get; set; } = true;
        // vim :! shell (oz dec 17): default wsl,
        // values wsl|powershell|cmd|<exe path>
        public string VimShell { get; set; } = "wsl";
        public bool SelectAllDoubleCtrlA { get; set; } = true;
        // [ui] show_debug (oz dec 16 23:37 cst): daemon/
        // debug info in options is hidden unless
        // requested -- toggle in options or palette
        // hub.debug. default false.
        public bool ShowDebug { get; set; }
        // [ui] palette_group_by_owner (oz dec 20 2026
        // 14:53 cst): palette results grouped by owner,
        // groups ordered by best match. default true;
        // off = pure relevance order.
        public bool PaletteGroupByOwner { get; set; } = true;
        public int BouncerMaxMessages { get; set; } = 1000;
        public double UploadImageCapMb { get; set; } = 10;
        public double UploadMediaCapMb { get; set; } = 50;
        public double UploadTextCapMb { get; set; } = 5;
        public int BouncerReconnectMaxSecs { get; set; } = 30;
        public double AnsiFontCap { get; set; } = 20;
        public double AnsiFontFloor { get; set; } = 8;
        public int ApiTimeoutSecs { get; set; } = 15;
        public int StreamTimeoutSecs { get; set; } = 10;
        public int RespawnBaseSecs { get; set; } = 15;
        public int RespawnMaxSecs { get; set; } = 300;
        public int RespawnStableSecs { get; set; } = 60;
        public int BalloonSecs { get; set; } = 4;
        public int BalloonClickableSecs { get; set; } = 6;
        public int BalloonThrottleSecs { get; set; } = 20;
        // toast durations (oz dec 17 13:52 cst):
        // [hub] toast_secs generic + toast_<kind>_secs
        // per kind (approval/proposal/irc/screenshot/
        // info/error). 0 = persistent until dismissed/
        // clicked (approvals also clear on resolve);
        // per-kind -1 inherits toast_secs. persistent
        // is the default. legacy balloon_clickable_secs,
        // when explicitly set and toast_secs absent,
        // seeds toast_secs so old inis keep their timing.
        public int ToastSecs { get; set; }
        public int ToastApprovalSecs { get; set; } = -1;
        public int ToastProposalSecs { get; set; } = -1;
        public int ToastIrcSecs { get; set; } = -1;
        public int ToastScreenshotSecs { get; set; } = -1;
        public int ToastInfoSecs { get; set; } = -1;
        public int ToastErrorSecs { get; set; } = -1;
        // [hub] toast_max_secs (oz dec 25 2026):
        // max lifetime bounding any/all toasts,
        // persistent kinds included. 0 = unlimited.
        public int ToastMaxSecs { get; set; }
        public int ToastStackMax { get; set; } = 8;
        // [hub] toast_queue_fullscreen (oz dec 25
        // 2026): non-urgent toasts queue in
        // fullscreen/dnd, flush after.
        public bool ToastQueueFullscreen { get; set; }
            = true;
        // [hub] restore_state / LAPLAYA_RESTORE_STATE:
        // remember open windows + drafts across restarts
        // (oz dec 16 2026 21:32 cst). false = no snapshot
        // written, none restored.
        public bool RestoreState { get; set; } = true;
        // [bar] buttons: csv of registry command ids for
        // the bar action cluster (oz dec 16 22:53 cst).
        // resolved ids only; unknown ids warned + dropped.
        public List<string> BarButtonIds { get; set; } =
            new List<string>(Hub.BarButtons.Defaults);
        // [bar] segment_order: csv of surface ids in
        // user ctrl+drag order (surfaces slice 2).
        // user order beats declared priority inside a
        // zone; unknown/absent ids are kept so a
        // returning segment re-enters where the user
        // left it. empty = declared order.
        public List<string> BarSegmentOrder { get; set; } =
            new List<string>();
        // [tray] item_order / hidden_items /
        // pinned_items: csv of tray-item surface ids
        // (oz dec 28 2026, tray customizable like the
        // bar). user order beats declared priority,
        // hidden withdraws, pinned block sits first.
        // absent ids kept in all three, so prefs
        // survive module absence. quit/lifecycle/
        // badge items ignore hidden. empty = declared
        // menu. one pref set feeds both tray
        // renderers (shell + supervisor).
        public Hub.TrayPrefs Tray { get; set; } =
            new Hub.TrayPrefs();
        // [context-menu] same order/hidden/pinned
        // csvs over context-menu-item surface ids
        // (jan 1 2027): menus customizable like
        // the appbar, each menu its own prefs.
        public Hub.TrayPrefs ContextMenu
            { get; set; } = new Hub.TrayPrefs();
        // [state] volume: initial volume before/without a
        // daemon snapshot (daemon reads the same key).
        public double Volume { get; set; } = 0.8;
        // [prompt] dispatch -> 343-harness
        // (docs/prompt-harness.md). invalid values do NOT
        // fall back: Prompt.Error names them and dispatch
        // disables; empty endpoint = outbox-only by choice.
        public Hub.PromptConfig Prompt { get; set; } =
            new Hub.PromptConfig();
        // [screenshots] indexer (oz dec 16 2026): folder
        // watcher -> up indexer upload -> url; box does
        // ocr/describe/index. see Hub/Screenshots.cs.
        public Hub.ScreenshotConfig Screenshots { get; set; } =
            new Hub.ScreenshotConfig();
        // [pet] is la.pet's own section: the module
        // resolves it (core-extraction step 2, oz dec
        // 27 2026); the shell reads [pet] enabled from
        // ini for the tray checkmark and nothing else.
        // invalid config values that fell back to defaults,
        // for the log (honest, never silent).
        public List<string> Warnings { get; set; } =
            new List<string>();
    }

    public static class ConfigResolver
    {
        // the ONLY instance-specific literals in the shell:
        // documented defaults, every one overridable (ini /
        // env). grep test keeps it that way.
        public const string DefaultApi = "https://api.casuconsulto.click/player";
        public const string DefaultWeb = "https://tunes.casuconsulto.click";
        // github primary (oz dec 26 2026: mirror egress
        // metered; downloads github-first, box mirror
        // fallback only). mirror version.json is the
        // check fallback.
        public const string DefaultUpdateUrl =
            "https://github.com/casuconsulto/casu-deck/releases/" +
            "download/edge/version.json";
        public const string FallbackUpdateUrl =
            "https://up.casuconsulto.click/deck/version.json";
        public const string DefaultViz343Origin =
            "https://343.casuconsulto.click";
        public const string DefaultTrackistUrl =
            "https://trackist.casuconsulto.click/";
        public const string DefaultBouncerBaseUrl =
            "https://api.casuconsulto.click/bownser";
        // unified crossfade default (go daemon mirrors this)
        public const double DefaultCrossfadeSecs = 4;
        public const double DefaultVolume = 0.8;

        // upload-token mint endpoint derived from the bouncer
        // base: same scheme+host(+port), relay path. setting
        // [bouncer] base_url alone must not mint tokens at
        // the default host.
        public static string DeriveUploadTokenUrl(string baseUrl)
        {
            if (Uri.TryCreate((baseUrl ?? "").Trim(),
                    UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps ||
                 uri.Scheme == Uri.UriSchemeHttp))
                return uri.GetLeftPart(UriPartial.Authority) +
                    "/api/bouncer/upload-token";
            return "";
        }

        // origin = scheme://host[:port], no path. invalid ->
        // "" (caller falls back + warns).
        public static string NormalizeOrigin(string? raw)
        {
            var v = (raw ?? "").Trim().TrimEnd('/');
            if (Uri.TryCreate(v, UriKind.Absolute, out var uri) &&
                (uri.Scheme == Uri.UriSchemeHttps ||
                 uri.Scheme == Uri.UriSchemeHttp) &&
                uri.Host != "")
                return uri.GetLeftPart(UriPartial.Authority);
            return "";
        }

        // identical semantics to go config.DeriveBases: api_base_url
        // accepts origin, origin/api, origin/api/player, or an
        // api-host root like https://api.example/player.
        public static (string Web, string Api) DeriveBases(string? apiBase, string? playerBase)
        {
            var api0 = (apiBase ?? "").Trim().TrimEnd('/');
            var player0 = (playerBase ?? "").Trim().TrimEnd('/');
            if (api0 != "")
            {
                string api;
                if (api0.EndsWith("/player", StringComparison.OrdinalIgnoreCase))
                    api = api0;
                else if (api0.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
                    api = api0 + "/player";
                else
                    api = api0 + "/api/player";
                var web = player0;
                if (web == "")
                {
                    web = api;
                    if (web.EndsWith("/api/player", StringComparison.OrdinalIgnoreCase))
                        web = web.Substring(0, web.Length - "/api/player".Length);
                    else if (web.EndsWith("/player", StringComparison.OrdinalIgnoreCase))
                        web = web.Substring(0, web.Length - "/player".Length);
                }
                return (web, api);
            }
            if (player0 == "") return (DefaultWeb, DefaultApi);
            return (player0, player0 + "/api/player");
        }

        private static Dictionary<string, string>
            MergeKeySections(IniDocument ini)
        {
            var merged = new Dictionary<string, string>(
                ini.SectionValues("keybinds"),
                StringComparer.OrdinalIgnoreCase);
            foreach (var kv in ini.SectionValues("keys"))
                merged[kv.Key] = kv.Value;
            return merged;
        }

        public static AppConfig Resolve(IniDocument ini, string baseDir,
            Func<string, string?>? env = null)
        {
            env ??= Environment.GetEnvironmentVariable;
            string Get(string envName, string section, string key, string fallback = "")
            {
                var e = env(envName);
                if (!string.IsNullOrEmpty(e)) return e;
                var v = ini.Get(section, key, "");
                return v != "" ? v : fallback;
            }

            var apiRaw = Get("LAPLAYA_API_BASE", "config", "api_base_url");
            var playerRaw = Get("LAPLAYA_BASE", "config", "player_base_url");
            var (web, api) = DeriveBases(apiRaw, playerRaw);

            var cfg = new AppConfig
            {
                BaseDir = baseDir,
                IniPath = Path.Combine(baseDir, "laplaya-remote.ini"),
                ApiBaseRaw = apiRaw,
                PlayerBaseRaw = playerRaw,
                Api = api,
                Web = web,
                Token = Get("LAPLAYA_TOKEN", "auth", "token"),
                DaemonPathRaw = ini.Get("config", "daemon_path", ""),
                Anchor = AnchorMath.Normalize(ini.Get("ui", "anchor", AnchorMath.Default)),
                Appbar = IniValues.Bool(
                    Get("LAPLAYA_APPBAR", "ui", "appbar"), false),
                Accent = ini.Get("ui", "accent", ""),
                Theme = ini.Get("ui", "theme", "hub"),
                ThemePalette = ini.Get("ui", "palette", ""),
                ThemePalettes = ini.Get("ui", "palettes", ""),
                FontLock = IniValues.Bool(
                    ini.Get("ui", "font_lock", ""), false),
                Motion = Hub.ThemeMaterial.NormalizeMotion(
                    ini.Get("ui", "motion", "")),
                AlwaysOnTop = IniValues.Bool(ini.Get("ui", "always_on_top", ""), false),
                CastLayout = ini.Get("cast", "layout", ""),
                Fade = IniValues.Bool(ini.Get("ui", "fade", ""), true),
                AutolaunchDaemon = IniValues.Bool(ini.Get("player", "autolaunch", ""), true),
                EqJson = ini.Get("audio", "eq_json", ""),
                CrossfadeOn = IniValues.Bool(ini.Get("audio", "crossfade_on", ""), false),
                // [keys] canonical (la.keys rename dec 25
                // 2026); legacy [keybinds] merged under it
                // for unmigrated files, [keys] wins.
                KeybindOverrides = MergeKeySections(ini),
                ManifestDirRaw = Get("LAPLAYA_MANIFEST_DIR",
                    "hub", "manifest_dir"),
                SpectrumMode = Player.SpectrumDisplay.Normalize(
                    Get("LAPLAYA_SPECTRUM_MODE", "ui",
                        "spectrum_mode")),
            };

            if (IniValues.TryInt(Get("LAPLAYA_CONTROL_PORT", "config", "control_port"), out var port)
                && port > 0 && port <= 65535)
                cfg.ControlPort = port;

            var cacheRaw = Get("LAPLAYA_CACHE_DIR", "config", "cache_dir");
            cfg.CacheDir = cacheRaw == ""
                ? baseDir
                : Path.IsPathRooted(cacheRaw) ? cacheRaw : Path.Combine(baseDir, cacheRaw);

            if (IniValues.TryDouble(ini.Get("ui", "strip_width", ""), out var strip))
                cfg.StripWidth = AnchorMath.ClampStripWidth(strip);

            if (IniValues.TryInt(ini.Get("ui", "idle_opacity", ""), out var idle))
                cfg.IdleOpacity = Math.Min(255, Math.Max(0, idle));

            // ui_poll_ms has lived in both [ui] and [config]; check both
            var pollRaw = ini.Get("ui", "ui_poll_ms", "");
            if (pollRaw == "") pollRaw = ini.Get("config", "ui_poll_ms", "");
            if (IniValues.TryInt(pollRaw, out var poll) && poll >= 100)
                cfg.UiPollMs = Math.Min(10000, poll);

            if (IniValues.TryDouble(ini.Get("audio", "crossfade_secs", ""), out var secs))
                cfg.CrossfadeSecs = Math.Min(12, Math.Max(0, secs));

            var dtRaw = Get("LAPLAYA_DOUBLE_TAP_MS",
                "keys", "double_tap_ms");
            if (string.IsNullOrEmpty(dtRaw))
                dtRaw = ini.Get("keybinds",
                    "double_tap_ms", "");
            if (IniValues.TryInt(dtRaw, out var dtMs))
                cfg.DoubleTapMs =
                    Hub.DoubleTapDetector.ClampWindowMs(dtMs);

            ResolveEndpointsAndKnobs(cfg, ini, env);
            cfg.Prompt = Hub.PromptConfigResolver.Resolve(
                ini, baseDir, env);
            if (cfg.Prompt.Error != "")
                cfg.Warnings.Add(cfg.Prompt.Error);
            cfg.Screenshots =
                Hub.ScreenshotConfigResolver.Resolve(
                    ini, env);
            cfg.Warnings.AddRange(cfg.Screenshots.Warnings);
            // [bar] buttons csv (env wins). sentinel tells
            // absent (defaults) from explicitly empty (none).
            var barRaw = env("LAPLAYA_BAR_BUTTONS");
            if (barRaw == null)
            {
                var v = ini.Get("bar", "buttons", "\0absent");
                barRaw = v == "\0absent" ? null : v;
            }
            // declared module commands (step 3):
            // seed the persisted descriptor table
            // before bar-button parse so custom
            // buttons keep module ids module-down.
            // first run has no table yet; defaults
            // bypass the known-id check and the
            // table exists from the first cutover.
            try
            {
                Hub.DeclaredCommands.SeedFromFile(
                    Hub.DeclaredCommands.PathFor(
                        baseDir));
            }
            catch (Exception ex)
            {
                cfg.Warnings.Add(
                    "declared commands: " +
                    ex.Message);
            }
            // declared module config sections
            // (step 8): seed the persisted
            // declared-settings table so claimed
            // sections resolve in options +
            // config-set before modules load and
            // while a generation is down.
            try
            {
                Hub.DeclaredSettings.SeedFromFile(
                    Hub.DeclaredSettings.PathFor(
                        baseDir));
            }
            catch (Exception ex)
            {
                cfg.Warnings.Add(
                    "declared settings: " +
                    ex.Message);
            }
            var knownIds = new List<string>();
            foreach (var c in Hub.HubCommands.All)
                knownIds.Add(c.Id);
            foreach (var c in Player.PlayerCommands.All)
                knownIds.Add(c.Id);
            // declared module commands (la.pet, la.irc,
            // la.cast since extraction):
            // bar buttons keep their meaning across a
            // module failure, dispatch names the dead
            // module instead of dropping the button
            foreach (var c in Hub.CommandRegistry
                         .DeclaredModuleCommands)
                knownIds.Add(c.Id);
            foreach (var c in Hub.ModuleCommands.All)
                knownIds.Add(c.Id);
            // hub.prompt arrives via the declared
            // table (la.prompt) above; bar button
            // survives module-down, dispatch names
            // the failure
            var bar = Hub.BarButtons.Parse(barRaw, knownIds);
            cfg.BarButtonIds = bar.Ids;
            cfg.Warnings.AddRange(bar.Warnings);
            // [bar] segment_order (surfaces slice 2):
            // user ctrl+drag order by surface id;
            // absent ids kept (order survives module
            // absence), no env override
            cfg.BarSegmentOrder =
                Hub.BarAllocator.ParseOrder(
                    ini.Get("bar", "segment_order", ""));
            // [tray] customization csvs, same rules:
            // absent ids kept, no env override
            cfg.Tray = Hub.TrayPrefs.Parse(
                ini.Get("tray", "item_order", ""),
                ini.Get("tray", "hidden_items", ""),
                ini.Get("tray", "pinned_items", ""));
            cfg.ContextMenu = Hub.TrayPrefs.Parse(
                ini.Get("context-menu",
                    "item_order", ""),
                ini.Get("context-menu",
                    "hidden_items", ""),
                ini.Get("context-menu",
                    "pinned_items", ""));
            return cfg;
        }

        // endpoints/identity + behavior knobs. every value:
        // env (where a pattern exists) > ini > historic
        // default. invalid -> default + a Warnings entry the
        // ini store logs; never a crash, never silent.
        private static void ResolveEndpointsAndKnobs(
            AppConfig cfg, IniDocument ini,
            Func<string, string?> env)
        {
            string Raw(string envName, string section, string key)
            {
                var e = envName == "" ? null : env(envName);
                if (!string.IsNullOrEmpty(e)) return e.Trim();
                return ini.Get(section, key, "").Trim();
            }
            bool Present(string envName, string section, string key) =>
                (envName != "" && env(envName) != null) ||
                ini.Has(section, key);
            void Warn(string what, string raw, string fallback) =>
                cfg.Warnings.Add("config: invalid " + what +
                    " '" + raw + "', using " + fallback);
            int IntKnob(string envName, string section, string key,
                int fallback, int min, int max)
            {
                var raw = Raw(envName, section, key);
                if (raw == "") return fallback;
                if (IniValues.TryInt(raw, out var n) &&
                    n >= min && n <= max) return n;
                Warn("[" + section + "] " + key, raw,
                    fallback.ToString());
                return fallback;
            }
            double DoubleKnob(string envName, string section,
                string key, double fallback, double min, double max)
            {
                var raw = Raw(envName, section, key);
                if (raw == "") return fallback;
                if (IniValues.TryDouble(raw, out var n) &&
                    double.IsFinite(n) && n >= min && n <= max)
                    return n;
                Warn("[" + section + "] " + key, raw,
                    fallback.ToString(
                        System.Globalization.CultureInfo.InvariantCulture));
                return fallback;
            }
            bool BoolKnob(string envName, string section,
                string key, bool fallback)
            {
                var raw = Raw(envName, section, key);
                if (raw == "") return fallback;
                // first token, same forgiveness as
                // IniValues.Bool ("0 ; off for now" reads 0)
                var parts = raw.Split(
                    new[] { ' ', '\t', ';', '#' },
                    StringSplitOptions.RemoveEmptyEntries);
                var tok = parts.Length > 0
                    ? parts[0].ToLowerInvariant() : "";
                switch (tok)
                {
                    case "1": case "true": case "yes":
                    case "on": return true;
                    case "0": case "false": case "no":
                    case "off": return false;
                    default:
                        Warn("[" + section + "] " + key, raw,
                            fallback ? "true" : "false");
                        return fallback;
                }
            }

            // [hub] update_url: present-but-empty disables.
            if (Present("LAPLAYA_UPDATE_URL", "hub", "update_url"))
            {
                // env present-but-empty wins over ini:
                // LAPLAYA_UPDATE_URL= disables too
                var envRaw = env("LAPLAYA_UPDATE_URL");
                var raw = envRaw != null ? envRaw.Trim()
                    : ini.Get("hub", "update_url", "").Trim();
                if (raw == "") cfg.UpdateUrl = "";
                else if (NormalizeOrigin(raw) != "" ||
                         Uri.TryCreate(raw, UriKind.Absolute,
                             out _))
                    cfg.UpdateUrl = raw;
                else
                {
                    Warn("[hub] update_url", raw,
                        "default update url");
                    cfg.UpdateUrl = DefaultUpdateUrl;
                }
            }

            var vizRaw = Raw("LAPLAYA_VIZ343_ORIGIN", "viz343",
                "origin");
            if (vizRaw != "")
            {
                var origin = NormalizeOrigin(vizRaw);
                if (origin != "") cfg.Viz343Origin = origin;
                else Warn("[viz343] origin", vizRaw,
                    DefaultViz343Origin);
            }

            var baseRaw = Raw("LAPLAYA_BOUNCER_BASE", "bouncer",
                "base_url");
            if (baseRaw != "")
            {
                if (NormalizeOrigin(baseRaw) != "")
                    cfg.BouncerBaseUrl = baseRaw.TrimEnd('/');
                else Warn("[bouncer] base_url", baseRaw,
                    DefaultBouncerBaseUrl);
            }
            var upRaw = Raw("LAPLAYA_BOUNCER_UPLOAD_TOKEN_URL",
                "bouncer", "upload_token_url");
            if (upRaw != "" && NormalizeOrigin(upRaw) != "")
                cfg.BouncerUploadTokenUrl = upRaw;
            else
            {
                if (upRaw != "")
                    Warn("[bouncer] upload_token_url", upRaw,
                        "derived from base_url");
                cfg.BouncerUploadTokenUrl =
                    DeriveUploadTokenUrl(cfg.BouncerBaseUrl);
            }
            cfg.BouncerUser = Raw("LAPLAYA_BOUNCER_USER",
                "bouncer", "user");

            cfg.ApprovalDefaultVetoSecs = IntKnob(
                "LAPLAYA_APPROVAL_DEFAULT_VETO_SECS", "approval",
                "default_veto_secs", 120, 1, 3600);
            cfg.ApprovalCardRespectFullscreen = BoolKnob(
                "LAPLAYA_APPROVAL_CARD_RESPECT_FULLSCREEN",
                "approval", "card_respect_fullscreen", true);
            cfg.ApprovalEscalation = BoolKnob(
                "LAPLAYA_APPROVAL_ESCALATION", "approval",
                "escalation", true);
            cfg.ApprovalEscalationFinalSecs = IntKnob(
                "LAPLAYA_APPROVAL_ESCALATION_FINAL_SECS",
                "approval", "escalation_final_secs",
                60, 5, 3600);
            cfg.ApprovalRelayUrl = Raw(
                "LAPLAYA_APPROVAL_RELAY_URL", "approval",
                "relay_url");
            cfg.BouncerNotifyCoalesceSecs = DoubleKnob("",
                "bouncer", "notify_coalesce_secs", 10, 0, 3600);
            cfg.BouncerNotifyTacitus = BoolKnob(
                "LAPLAYA_BOUNCER_NOTIFY_TACITUS", "bouncer",
                "notify.tacitus", false);
            var promptRaw = Raw(
                "LAPLAYA_BOUNCER_COMPOSER_PROMPT", "bouncer",
                "composer_prompt");
            if (promptRaw != "") cfg.ComposerPrompt = promptRaw;
            var uiFontRaw = Raw("LAPLAYA_FONT", "ui",
                "font");
            if (uiFontRaw != "") cfg.UiFont = uiFontRaw;
            var uiEmphRaw = Raw("LAPLAYA_FONT_EMPHASIS",
                "ui", "font_emphasis");
            if (uiEmphRaw != "")
                cfg.UiFontEmphasis = uiEmphRaw;
            var fontRaw = Raw(
                "LAPLAYA_BOUNCER_COMPOSER_FONT", "bouncer",
                "composer_font");
            cfg.ComposerFont = fontRaw != ""
                ? fontRaw : cfg.UiFont;
            cfg.ComposerHistoryMax = IntKnob("",
                "bouncer", "composer_history_max", 500,
                1, 100000);
            cfg.ComposerShowSendButton = BoolKnob(
                "LAPLAYA_BOUNCER_SHOW_SEND_BUTTON",
                "bouncer", "show_send_button", false);
            var caretRaw = Raw("LAPLAYA_CARET_STYLE",
                "ui", "caret_style");
            if (caretRaw != "")
            {
                cfg.CaretStyle =
                    Hub.ReadlineEditor.NormalizeCaretStyle(
                        caretRaw);
                if (cfg.CaretStyle !=
                    caretRaw.Trim().ToLowerInvariant())
                    Warn("[ui] caret_style", caretRaw,
                        "halfblock");
            }
            cfg.CaretBlinkMs = IntKnob(
                "LAPLAYA_CARET_BLINK_MS", "ui",
                "caret_blink_ms", 0, 0, 10000);
            cfg.CaretGapPx = DoubleKnob(
                "LAPLAYA_CARET_GAP_PX", "ui",
                "caret_gap_px", 2, 0, 24);
            var editorRaw = Raw("LAPLAYA_EDITOR_MODE",
                "ui", "editor_mode");
            if (editorRaw != "")
            {
                cfg.EditorMode =
                    Hub.EditorModes.Normalize(editorRaw);
                if (Hub.EditorModes.Name(cfg.EditorMode) !=
                    editorRaw.Trim().ToLowerInvariant())
                    Warn("[ui] editor_mode", editorRaw,
                        "readline");
            }
            var vimShellRaw = Raw("LAPLAYA_VIM_SHELL",
                "ui", "vim_shell");
            if (vimShellRaw != "")
                cfg.VimShell = vimShellRaw.Trim();
            var sortRaw = Raw("LAPLAYA_SORT_DEFAULT",
                "player", "sort_default");
            if (sortRaw != "")
            {
                cfg.SortDefault =
                    Player.TrackSort.Normalize(sortRaw);
                if (cfg.SortDefault !=
                    sortRaw.Trim().ToLowerInvariant())
                    Warn("[player] sort_default", sortRaw,
                        "none:asc");
            }
            cfg.VimNormalEnterSends = BoolKnob(
                "LAPLAYA_VIM_NORMAL_ENTER_SENDS", "ui",
                "vim_normal_enter_send", true);
            cfg.SelectAllDoubleCtrlA = BoolKnob(
                "LAPLAYA_SELECT_ALL_DOUBLE_CTRL_A", "ui",
                "select_all_double_ctrl_a", true);
            cfg.ShowDebug = BoolKnob(
                "LAPLAYA_SHOW_DEBUG", "ui",
                "show_debug", false);
            cfg.PaletteGroupByOwner = BoolKnob(
                "LAPLAYA_PALETTE_GROUP_BY_OWNER", "ui",
                "palette_group_by_owner", true);
            cfg.BouncerMaxMessages = IntKnob("", "bouncer",
                "max_messages", 1000, 10, 100000);
            cfg.UploadImageCapMb = DoubleKnob("", "bouncer",
                "upload_image_cap_mb", 10, 0.01, 10000);
            cfg.UploadMediaCapMb = DoubleKnob("", "bouncer",
                "upload_media_cap_mb", 50, 0.01, 10000);
            cfg.UploadTextCapMb = DoubleKnob("", "bouncer",
                "upload_text_cap_mb", 5, 0.01, 10000);
            cfg.BouncerReconnectMaxSecs = IntKnob("", "bouncer",
                "reconnect_max_secs", 30, 1, 3600);
            cfg.AnsiFontCap = DoubleKnob("", "bouncer",
                "ansi_font_cap", 20, 4, 200);
            cfg.AnsiFontFloor = DoubleKnob("", "bouncer",
                "ansi_font_floor", 8, 2, 200);
            if (cfg.AnsiFontFloor > cfg.AnsiFontCap)
            {
                Warn("[bouncer] ansi_font_floor",
                    cfg.AnsiFontFloor.ToString(), "ansi_font_cap");
                cfg.AnsiFontFloor = cfg.AnsiFontCap;
            }
            cfg.ApiTimeoutSecs = IntKnob(
                "LAPLAYA_API_TIMEOUT_SECS", "config",
                "api_timeout_secs", 15, 1, 600);
            cfg.StreamTimeoutSecs = IntKnob(
                "LAPLAYA_STREAM_TIMEOUT_SECS", "config",
                "stream_timeout_secs", 10, 1, 600);
            cfg.RespawnBaseSecs = IntKnob("", "hub",
                "respawn_base_secs", 15, 1, 3600);
            cfg.RespawnMaxSecs = IntKnob("", "hub",
                "respawn_max_secs", 300, 1, 86400);
            cfg.RespawnStableSecs = IntKnob("", "hub",
                "respawn_stable_secs", 60, 0, 86400);
            if (cfg.RespawnMaxSecs < cfg.RespawnBaseSecs)
                cfg.RespawnMaxSecs = cfg.RespawnBaseSecs;
            cfg.BalloonSecs = IntKnob("", "hub", "balloon_secs",
                4, 1, 120);
            cfg.BalloonClickableSecs = IntKnob("", "hub",
                "balloon_clickable_secs", 6, 1, 120);
            cfg.BalloonThrottleSecs = IntKnob("", "hub",
                "balloon_throttle_secs", 20, 0, 3600);
            cfg.ToastSecs = IntKnob("", "hub",
                "toast_secs",
                ini.Get("hub", "toast_secs", "") == "" &&
                ini.Get("hub", "balloon_clickable_secs",
                    "") != ""
                    ? cfg.BalloonClickableSecs : 0,
                0, 3600);
            cfg.ToastApprovalSecs = IntKnob("", "hub",
                "toast_approval_secs", -1, -1, 3600);
            cfg.ToastProposalSecs = IntKnob("", "hub",
                "toast_proposal_secs", -1, -1, 3600);
            cfg.ToastIrcSecs = IntKnob("", "hub",
                "toast_irc_secs", -1, -1, 3600);
            cfg.ToastScreenshotSecs = IntKnob("", "hub",
                "toast_screenshot_secs", -1, -1, 3600);
            cfg.ToastInfoSecs = IntKnob("", "hub",
                "toast_info_secs", -1, -1, 3600);
            cfg.ToastErrorSecs = IntKnob("", "hub",
                "toast_error_secs", -1, -1, 3600);
            cfg.ToastMaxSecs = IntKnob("", "hub",
                "toast_max_secs", 0, 0, 3600);
            cfg.ToastStackMax = IntKnob("", "hub",
                "toast_stack_max", 8, 1, 32);
            cfg.ToastQueueFullscreen = BoolKnob(
                "", "hub", "toast_queue_fullscreen",
                true);
            cfg.Volume = DoubleKnob("LAPLAYA_VOLUME", "state",
                "volume", DefaultVolume, 0, 1);
            cfg.RestoreState = BoolKnob(
                "LAPLAYA_RESTORE_STATE", "hub",
                "restore_state", true);
            cfg.UpdateStagingKeep = IntKnob(
                "LAPLAYA_UPDATE_STAGING_KEEP", "hub",
                "update_staging_keep", 0, 0, 5);
            cfg.UpdateInPlace = BoolKnob(
                "LAPLAYA_UPDATE_IN_PLACE", "hub",
                "update_in_place", true);
            cfg.UpdateComponentFeed = BoolKnob(
                "LAPLAYA_UPDATE_COMPONENT_FEED", "hub",
                "update_component_feed", true);
            var modulesRaw = Raw("LAPLAYA_MODULES_DIR",
                "hub", "modules_dir");
            if (modulesRaw != "") cfg.ModulesDir = modulesRaw;
            cfg.StartOnLogin = BoolKnob(
                "LAPLAYA_START_ON_LOGIN", "hub",
                "start_on_login", true);
            cfg.ShellWatchdog = BoolKnob(
                "LAPLAYA_SHELL_WATCHDOG", "hub",
                "shell_watchdog", true);
            cfg.ShellWatchdogStaleSecs = IntKnob(
                "LAPLAYA_SHELL_WATCHDOG_STALE_SECS", "hub",
                "shell_watchdog_stale_secs", 75, 30, 3600);
            cfg.ModulesEnabled = BoolKnob(
                "LAPLAYA_MODULES_ENABLED", "hub",
                "modules_enabled", true);
            cfg.ModuleUnloadTimeoutSecs = IntKnob(
                "LAPLAYA_MODULE_UNLOAD_TIMEOUT_SECS",
                "hub", "module_unload_timeout_secs",
                10, 1, 300);
            // [trackist] url: any absolute http(s)
            // url (path/query allowed, unlike the
            // viz343 origin); invalid warns and
            // falls back to the default embed,
            // never a silent blank slide-out.
            var trackistRaw = Raw(
                "LAPLAYA_TRACKIST_URL", "trackist",
                "url");
            if (trackistRaw != "")
            {
                if (Uri.TryCreate(trackistRaw,
                        UriKind.Absolute, out var turi) &&
                    (turi.Scheme == Uri.UriSchemeHttps ||
                     turi.Scheme == Uri.UriSchemeHttp) &&
                    turi.Host != "")
                    cfg.TrackistUrl = trackistRaw;
                else
                    Warn("[trackist] url", trackistRaw,
                        DefaultTrackistUrl);
            }
            // [midi] knobs (la.midi): port name
            // free text, channel/velocity/octave
            // ranged ints (octave 0..8), mode/root
            // raw text the module validates.
            cfg.MidiPort = Raw("LAPLAYA_MIDI_PORT",
                "midi", "port");
            cfg.MidiChannel = IntKnob("", "midi",
                "channel", 1, 1, 16);
            cfg.MidiVelocity = IntKnob("", "midi",
                "velocity", 100, 1, 127);
            cfg.MidiOctave = IntKnob("", "midi",
                "octave", 4, 0, 8);
            var midiModeRaw = Raw("", "midi",
                "mode");
            if (midiModeRaw != "")
                cfg.MidiMode = midiModeRaw;
            var midiRootRaw = Raw("", "midi",
                "root");
            if (midiRootRaw != "")
                cfg.MidiRoot = midiRootRaw;
        }
    }
}
