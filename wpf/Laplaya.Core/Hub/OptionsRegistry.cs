using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Laplaya.Core.Hub
{
    // declarative options registry (oz dec 16 2026): every
    // user-facing key in laplaya-remote.ini.example, as data,
    // so the options surface renders from one list instead of
    // hand-built rows per knob. parity with the ini example
    // is pinned by OptionsRegistryTests: a key added to the
    // example must land in All or Excluded (written/state
    // keys the app persists itself) or the test fails.
    //
    // pattern defs: a Key containing '*' matches keys with
    // that shape (approval policy.<name>, surface_policy.*
    // ); exact defs always win over pattern defs in Find.
    // bool defaults are canonical "true"/"false" even where
    // the ini example spells them 1/0 -- same value, one
    // spelling for the editor ui. TryValidate accepts both.
    public enum OptionKind
    {
        Bool, Int, Double, Enum, Text, Secret,
    }

    // how a change takes effect: Live = shell applies it
    // immediately, DaemonReload = daemon/surface re-reads
    // config, Restart = deck (or daemon) must restart.
    public enum OptionApply
    {
        Live, DaemonReload, Restart,
    }

    public sealed class OptionDef
    {
        public string Section { get; init; } = "";
        public string Key { get; init; } = "";
        public string Label { get; init; } = "";
        public string Group { get; init; } = "";
        public OptionKind Kind { get; init; }
        public string[] Choices { get; init; } =
            Array.Empty<string>();
        public string Default { get; init; } = "";
        public OptionApply Apply { get; init; }
        public string Help { get; init; } = "";
        public double? Min { get; init; }
        public double? Max { get; init; }
        // slider/stepper increment; null derives
        // (int 1, double range/100) in the row
        public double? Step { get; init; }
        // slider travel, narrower than Min/Max where
        // the validation range is huge (oz dec 26:
        // toast secs 0..3600 in a ~110px slider meant
        // a nudge jumped -1 -> 75). the box/spinner
        // still reach the full Min/Max.
        public double? SliderMin { get; init; }
        public double? SliderMax { get; init; }

        public bool IsPattern => Key.Contains("*");
    }

    public static class OptionsRegistry
    {
        private const OptionApply Live = OptionApply.Live;
        private const OptionApply DR =
            OptionApply.DaemonReload;
        private const OptionApply RS = OptionApply.Restart;

        private static OptionDef D(string section, string key,
            string label, string group, OptionKind kind,
            string def, OptionApply apply, string help,
            double? min = null, double? max = null,
            string[]? choices = null,
            double? step = null,
            double? sliderMax = null) => new OptionDef
            {
                Section = section, Key = key, Label = label,
                Group = group, Kind = kind, Default = def,
                Apply = apply, Help = help, Min = min,
                Max = max, Step = step,
                SliderMax = sliderMax,
                Choices = choices ?? Array.Empty<string>(),
            };

        private static OptionDef B(string s, string k,
            string label, string g, bool def,
            OptionApply a, string help) =>
            D(s, k, label, g, OptionKind.Bool,
                def ? "true" : "false", a, help);

        private static OptionDef I(string s, string k,
            string label, string g, string def,
            OptionApply a, string help,
            double? min = null, double? max = null,
            double? step = null,
            double? sliderMax = null) =>
            D(s, k, label, g, OptionKind.Int, def, a, help,
                min, max, step: step,
                sliderMax: sliderMax);

        private static OptionDef F(string s, string k,
            string label, string g, string def,
            OptionApply a, string help,
            double? min = null, double? max = null,
            double? step = null,
            double? sliderMax = null) =>
            D(s, k, label, g, OptionKind.Double, def, a,
                help, min, max, step: step,
                sliderMax: sliderMax);

        private static OptionDef T(string s, string k,
            string label, string g, string def,
            OptionApply a, string help) =>
            D(s, k, label, g, OptionKind.Text, def, a, help);

        private static OptionDef S(string s, string k,
            string label, string g, OptionApply a,
            string help) =>
            D(s, k, label, g, OptionKind.Secret, "", a,
                help);

        private static OptionDef E(string s, string k,
            string label, string g, string def,
            OptionApply a, string help,
            params string[] choices) =>
            D(s, k, label, g, OptionKind.Enum, def, a, help,
                choices: choices);

        private const string FontChain =
            "ShureTechMono Nerd Font Mono, Cascadia Mono, " +
            "Consolas, monospace";
        private const string EmphasisChain =
            "BigBlueTerm437 Nerd Font Mono, " +
            "ShureTechMono Nerd Font Mono, Consolas, " +
            "monospace";

        public static readonly IReadOnlyList<OptionDef> All =
            new List<OptionDef>
        {
            // ---- connection / daemon ([config], [auth],
            // [player]) ----
            T("config", "api_base_url", "player api base url",
                "connection",
                "https://api.casuconsulto.click/player", DR,
                "base serving the la.playa api; origin, " +
                "origin/api, origin/api/player or api-host " +
                "root all accepted. env LAPLAYA_API_BASE"),
            T("config", "player_base_url",
                "player web base url", "connection",
                "https://tunes.casuconsulto.click", DR,
                "web installation url; api derived as " +
                "<web>/api/player. set both when api and " +
                "web live on different hosts. " +
                "env LAPLAYA_BASE"),
            T("config", "session_id", "session id",
                "connection", "desktop-daemon", RS,
                "env LAPLAYA_SESSION_ID"),
            T("config", "session_label", "session label",
                "connection", "desktop-daemon", RS,
                "env LAPLAYA_SESSION_LABEL"),
            T("config", "session_class", "session class",
                "connection", "desktop", RS,
                "env LAPLAYA_SESSION_CLASS"),
            I("config", "control_port", "control port",
                "daemon", "47831", RS,
                "local tcp control protocol (127.0.0.1). " +
                "env LAPLAYA_CONTROL_PORT", 1, 65535),
            T("config", "daemon_path", "daemon path",
                "daemon", "", RS,
                "casu-daemon.exe location; empty = beside " +
                "the shell"),
            T("config", "cache_dir", "cache dir", "daemon",
                "", RS,
                "empty = beside the exe. " +
                "env LAPLAYA_CACHE_DIR"),
            I("config", "poll_ms", "daemon poll (ms)",
                "daemon", "2000", DR,
                "daemon api command poll. " +
                "env LAPLAYA_POLL_MS", 50, 3600000),
            I("config", "heartbeat_ms", "heartbeat (ms)",
                "daemon", "5000", DR,
                "daemon now-playing heartbeat. " +
                "env LAPLAYA_HEARTBEAT_MS", 50, 3600000),
            I("config", "library_refresh_mins",
                "library auto-recheck (mins)", "daemon", "15", DR,
                "daemon resyncs library this often so new " +
                "ingests appear (0=off). " +
                "env LAPLAYA_LIBRARY_REFRESH_MINS", 0, 1440),
            I("config", "cache_hours", "library cache (hours)",
                "daemon", "24", DR,
                "one-shot driver/tui cache age; daemon " +
                "always syncs at startup + periodically. " +
                "env LAPLAYA_CACHE_HOURS", 0, 8760),
            I("config", "api_timeout_secs",
                "api timeout (secs)", "daemon", "15", DR,
                "daemon api http timeout. " +
                "env LAPLAYA_API_TIMEOUT_SECS", 1, 600),
            I("config", "stream_timeout_secs",
                "stream timeout (secs)", "daemon", "10", DR,
                "stream header-wait bound (body has no " +
                "total timeout). " +
                "env LAPLAYA_STREAM_TIMEOUT_SECS", 1, 600),
            I("config", "ui_poll_ms", "bar refresh (ms)",
                "daemon", "1000", Live,
                "bar now-playing refresh (also read from " +
                "[ui])", 50, 3600000),
            T("config", "pipe_name", "pipe name (legacy)",
                "daemon", "laplaya-daemon", RS,
                "ps1-era only: retired powershell daemon " +
                "named pipe. go daemon uses control_port. " +
                "env LAPLAYA_PIPE"),
            S("auth", "token", "session token", "connection",
                DR,
                "session token from login (~30-day), " +
                "written by login; set manually only to " +
                "pre-seed. env LAPLAYA_TOKEN"),
            B("player", "autolaunch", "autolaunch daemon",
                "daemon", true, DR,
                "start the daemon with the bar"),
            T("player", "sort_default", "default sort",
                "player", "none:asc", Live,
                "library/queue/playlist sort: " +
                "none|title|artist|album|duration|added|" +
                "playcount : asc|desc. " +
                "env LAPLAYA_SORT_DEFAULT"),

            // ---- appearance / editor / fonts ([ui]) ----
            B("ui", "show_debug", "show debug section",
                "appearance", false, Live,
                "daemon/debug section in options, hidden " +
                "unless requested. env LAPLAYA_SHOW_DEBUG"),
            B("ui", "palette_group_by_owner",
                "palette group by owner", "appearance",
                true, Live,
                "command palette results grouped by owner " +
                "(hub/player/pet/...), groups ordered by " +
                "best match; off = pure relevance order. " +
                "env LAPLAYA_PALETTE_GROUP_BY_OWNER"),
            T("ui", "theme", "theme", "appearance",
                "hub", Live,
                "named theme from the site catalogue " +
                "(hub, paper, vhs, terminal, ...); " +
                "palette command hub.theme picks live"),
            T("ui", "palette", "theme palette",
                "appearance", "", Live,
                "sub-theme palette id where the theme " +
                "has palettes (terminal/bbs/phosphor)"),
            B("ui", "font_lock", "font lock",
                "appearance", false, Live,
                "on: [ui] font wins in every theme; " +
                "off: body font follows the theme's " +
                "preferred bundled face"),
            E("ui", "motion", "theme motion",
                "appearance", "auto", Live,
                "theme-enter/ambient material; auto " +
                "follows the system animation setting " +
                "(reduced-motion), off = stillness",
                new[] { "auto", "on", "off" }),
            T("ui", "palettes", "theme palettes",
                "appearance", "", Live,
                "per-theme palette memory " +
                "(theme=palette,...), managed by " +
                "hub.theme; site cookie shape"),
            T("ui", "accent", "accent color override",
                "appearance", "", Live,
                "hex override; empty = theme positive " +
                "token"),
            E("ui", "anchor", "bar anchor", "appearance",
                "bottom-right", Live,
                "corners + edge-centers, flush to the " +
                "work-area edges; alt-drag snaps. " +
                "left/right-center = vertical bar",
                "bottom-right", "bottom-center",
                "bottom-left", "top-right", "top-center",
                "top-left", "right-center", "left-center"),
            B("ui", "appbar", "appbar strip", "appearance",
                false, Live,
                "full-height side strip reserving screen " +
                "space (windows appbar). env LAPLAYA_APPBAR"),
            E("ui", "spectrum_mode", "spectrum mode",
                "appearance", "silhouette", Live,
                "silhouette, or heat (FL-style full-height " +
                "color columns). env LAPLAYA_SPECTRUM_MODE",
                "silhouette", "heat"),
            I("ui", "strip_width", "strip width",
                "appearance", "88", Live,
                "vertical strip width", 64, 240),
            B("ui", "always_on_top", "bar always on top",
                "appearance", false, Live,
                "bar default pin (per-window pins are " +
                "written state in [windows])"),
            B("ui", "fade", "fade until hovered",
                "appearance", true, Live,
                "semi-transparent until hovered"),
            I("ui", "idle_opacity", "idle opacity",
                "appearance", "205", Live,
                "0-255, lower is ghostlier", 0, 255),
            I("ui", "ui_poll_ms", "bar refresh (ms)",
                "appearance", "1000", Live,
                "bar refresh (see [config])", 50, 3600000),
            E("ui", "caret_style", "caret style", "editor",
                "halfblock", Live, "terminal caret shape",
                "halfblock", "underscore", "block", "bar"),
            E("ui", "editor_mode", "editor mode", "editor",
                "readline", Live,
                "composer + prompt editing. plain keeps " +
                "native ctrl+a select-all; readline/vim: " +
                "ctrl+a = line start, double ctrl+a = " +
                "select all; vim: esc normal, i/a/A/I/o " +
                "insert, v visual, hjkl wbe 0$ gg G, " +
                "x dd yy p u ctrl+r redo",
                "plain", "readline", "vim"),
            B("ui", "vim_normal_enter_send",
                "vim normal enter sends", "editor", true,
                Live,
                "vim normal-mode enter sends/dispatches; " +
                "off = enter does nothing in normal mode"),
            T("ui", "vim_shell", "vim shell", "editor",
                "wsl", Live,
                "vim :!cmd shell: wsl (default), " +
                "powershell, cmd, or exe path. local " +
                "user-typed command only, no approval"),
            B("ui", "select_all_double_ctrl_a",
                "double ctrl+a selects all", "editor", true,
                Live,
                "double ctrl+a select-all in readline/vim"),
            I("ui", "caret_blink_ms", "caret blink (ms)",
                "editor", "0", Live,
                "0 = system blink (solid when system/" +
                "reduce-motion says so); >0 overrides " +
                "the rate", 0, 10000),
            F("ui", "caret_gap_px", "caret gap (px)",
                "editor", "2", Live,
                "gap between last glyph and the caret " +
                "block", 0, 24),
            T("ui", "font", "body font", "fonts", FontChain,
                Live,
                "body font fallback chain, whole deck + " +
                "la.irc (bundled, OFL). env LAPLAYA_FONT"),
            T("ui", "font_emphasis", "emphasis font",
                "fonts", EmphasisChain, Live,
                "headings/nicks/bold chain (bundled, " +
                "CC BY-SA 4.0). env LAPLAYA_FONT_EMPHASIS"),

            // ---- bar / keybinds / audio ----
            T("bar", "buttons", "bar buttons", "bar",
                "hub.approvals,player.search," +
                "player.library,player.queue,player.eq," +
                "cast.open,hub.options,hub.bar", Live,
                "action-cluster buttons as csv of registry " +
                "command ids, in order; any command " +
                "eligible, unknown ids ignored + logged. " +
                "empty/none = no buttons. " +
                "env LAPLAYA_BAR_BUTTONS"),
            T("bar", "segment_order",
                "bar segment order", "bar", "", Live,
                "user ctrl+drag order of bar segments " +
                "and chips as csv of surface ids; " +
                "beats declared priority inside a " +
                "zone, absent ids keep their slots. " +
                "written by dragging on the bar; " +
                "empty = declared order"),
            T("tray", "item_order",
                "tray item order", "tray", "", Live,
                "user order of tray menu items as csv " +
                "of tray-item surface ids (shell.search, " +
                "irc.tray, ...); beats declared " +
                "priority, absent ids keep their slots. " +
                "empty = declared order"),
            T("tray", "hidden_items",
                "tray hidden items", "tray", "", Live,
                "tray items withdrawn from the menu, " +
                "csv of surface ids. quit, supervisor " +
                "lifecycle, and the approvals badge " +
                "item cannot be hidden. empty = " +
                "nothing hidden"),
            T("tray", "pinned_items",
                "tray pinned items", "tray", "", Live,
                "tray items pinned in a block at the " +
                "top of the menu, csv of surface ids, " +
                "separator below the block. empty = " +
                "nothing pinned"),
            T("context-menu", "item_order",
                "context menu item order", "tray",
                "", Live,
                "user order of bar context menu " +
                "items as csv of context-menu-item " +
                "surface ids (shell.ctx.auth, ...); " +
                "beats declared priority, absent " +
                "ids keep their slots. empty = " +
                "declared order"),
            T("context-menu", "hidden_items",
                "context menu hidden items", "tray",
                "", Live,
                "context menu items withdrawn, csv " +
                "of surface ids. quit/kill cannot " +
                "be hidden. empty = nothing hidden"),
            T("context-menu", "pinned_items",
                "context menu pinned items", "tray",
                "", Live,
                "context menu items pinned in a " +
                "block at the top, csv of surface " +
                "ids, separator below the block. " +
                "empty = nothing pinned"),
            I("keys", "double_tap_ms",
                "double-tap window (ms)", "keys", "350",
                Live,
                "release->second-press window for " +
                "double-tap binds. slug binds themselves " +
                "are captured in the command palette. " +
                "env LAPLAYA_DOUBLE_TAP_MS", 150, 1000),
            F("state", "volume", "initial volume", "audio",
                "0.8", Live,
                "initial volume 0-1 (daemon + bar before " +
                "first snapshot). env LAPLAYA_VOLUME",
                0, 1),
            B("audio", "stream_cache", "stream cache",
                "audio", false, DR,
                "tee streamed tracks to stream-cache/ in " +
                "background; off = pure http streaming. " +
                "pinned downloads play offline either way. " +
                "env LAPLAYA_STREAM_CACHE"),
            I("audio", "stream_cache_max_mb",
                "stream cache cap (mb)", "audio", "2048", DR,
                "auto-cache total cap; least recently " +
                "played evicted first, pinned exempt. " +
                "env LAPLAYA_STREAM_CACHE_MAX_MB",
                16, 65536),
            I("audio", "stream_cache_track_max_mb",
                "stream cache per-track cap (mb)", "audio",
                "25", DR,
                "tracks larger than this are never " +
                "auto-cached (station radio never is). " +
                "env LAPLAYA_STREAM_CACHE_TRACK_MAX_MB",
                1, 1024),
            B("audio", "crossfade_on", "crossfade", "audio",
                false, DR, "crossfade between tracks"),
            F("audio", "crossfade_secs", "crossfade (secs)",
                "audio", "4", DR, "crossfade duration",
                0, 60),

            // ---- approvals ([approval]) ----
            T("approval", "policy.*", "approval policy rule",
                "approvals", "", DR,
                "policy.<name>=ask[:secs]|veto:<secs>|" +
                "always; <name> is an exact command or a " +
                "daemon class (hub.update, hub.reload, " +
                "hub.lifecycle, hub, module.update, " +
                "module, player.transport, " +
                "player.playback, player.queue, " +
                "player.playlist, player.library, " +
                "player.audio, player.read, player). " +
                "exact beats class beats legacy; invalid " +
                "fails closed to ask. " +
                "env LAPLAYA_APPROVAL_POLICY"),
            T("approval", "surface_policy.*",
                "surface policy rule", "approvals", "", DR,
                "surface_policy.<class>=ask|auto-yes:<secs>" +
                "|auto-no:<secs>|ignore; desktop standing " +
                "answers on the card bus. absent = legacy " +
                "policy.* translated. " +
                "env LAPLAYA_APPROVAL_SURFACE_POLICY"),
            I("approval", "default_veto_secs",
                "default veto window (secs)", "approvals",
                "120", DR,
                "lifecycle veto window default. " +
                "env LAPLAYA_APPROVAL_DEFAULT_VETO_SECS",
                1, 3600),
            E("approval", "mode", "approval mode",
                "approvals", "ask", DR,
                "auto executes mcp playback immediately " +
                "(still audited); never ungates lifecycle. " +
                "env LAPLAYA_APPROVAL_MODE", "ask", "auto"),
            T("approval", "auto_approve", "auto-approve list",
                "approvals", "pause,volume", DR,
                "legacy csv = always for those commands. " +
                "env LAPLAYA_APPROVAL_AUTO_APPROVE"),
            I("approval", "timeout_secs",
                "ask timeout (secs)", "approvals", "180", DR,
                "ask expiry = denial. " +
                "env LAPLAYA_APPROVAL_TIMEOUT_SECS",
                1, 86400),
            I("approval", "dialogue_timeout_secs",
                "dialogue timeout (secs)", "approvals",
                "300", DR,
                "arbitrary dialogue expiry. env " +
                "LAPLAYA_APPROVAL_DIALOGUE_TIMEOUT_SECS",
                1, 86400),
            B("approval", "phone_push", "phone push",
                "approvals", true, DR,
                "parked cards also post to the deck-cards " +
                "relay for the approve pwa; off = no " +
                "posts, phone answers refused. " +
                "env LAPLAYA_APPROVAL_PHONE_PUSH"),
            T("approval", "phone_relay_url",
                "phone relay url", "approvals",
                "https://mcp.casuconsulto.click/" +
                "deck-cards/v1", DR,
                "env LAPLAYA_APPROVAL_PHONE_RELAY_URL"),
            T("approval", "phone_approve_url",
                "phone approve url", "approvals",
                "https://approve.casuconsulto.click", DR,
                "push deep-link origin. " +
                "env LAPLAYA_APPROVAL_PHONE_APPROVE_URL"),
            T("approval", "bus_url", "card bus url",
                "approvals",
                "https://mcp.casuconsulto.click/cards/v1",
                DR,
                "empty = phone relay only; set = daemon " +
                "is desktop surface + executor on the " +
                "bus, bus down = relay fallback per card. " +
                "env LAPLAYA_APPROVAL_BUS_URL"),
            T("approval", "history_url",
                "approval history ledger url", "approvals",
                "https://mcp.casuconsulto.click/" +
                "approvals/v1/history", DR,
                "api append-only approval ledger sync; " +
                "empty disables sync, local audit " +
                "history still shows. " +
                "env LAPLAYA_APPROVAL_HISTORY_URL"),
            T("approval", "relay_url",
                "local-agent proposal relay url", "approvals",
                "https://mcp.casuconsulto.click/" +
                "local-agent/relay/v1", DR,
                "native deck yes/no passkey signing relay; " +
                "empty = default. " +
                "env LAPLAYA_APPROVAL_RELAY_URL"),
            I("approval", "bus_idle_secs",
                "bus idle threshold (secs)", "approvals",
                "300", DR,
                "desktop presence idle threshold. " +
                "env LAPLAYA_APPROVAL_BUS_IDLE_SECS",
                0, 86400),
            E("approval", "presentation_default",
                "presentation default", "approvals", "toast",
                DR,
                "tier when proposer sets none: queue = " +
                "queue + badge, toast = + deck toast, " +
                "card = + modal pop. env " +
                "LAPLAYA_APPROVAL_PRESENTATION_DEFAULT",
                "queue", "toast", "card"),
            B("approval", "card_respect_fullscreen",
                "defer cards in fullscreen", "approvals",
                true, DR,
                "defer card pop while a fullscreen app " +
                "owns the screen (toast+badge carry it). " +
                "env LAPLAYA_APPROVAL_CARD_RESPECT_" +
                "FULLSCREEN"),
            B("approval", "escalation", "escalation",
                "approvals", true, DR,
                "re-toast at half-life and final minute. " +
                "env LAPLAYA_APPROVAL_ESCALATION"),
            I("approval", "escalation_final_secs",
                "escalation final window (secs)",
                "approvals", "60", DR,
                "env LAPLAYA_APPROVAL_ESCALATION_FINAL_" +
                "SECS", 0, 3600),

            // ---- hub ([hub]) ----
            T("hub", "manifest_dir", "manifest dir", "hub",
                "", RS,
                "interface-manifest override directory; " +
                "empty = manifests/ beside the exe. " +
                "env LAPLAYA_MANIFEST_DIR"),
            T("hub", "update_url", "update url", "hub",
                "https://github.com/casuconsulto/" +
                "casu-deck/releases/download/edge/" +
                "version.json", RS,
                "self-update version.json; present-but-" +
                "empty disables updates entirely. " +
                "env LAPLAYA_UPDATE_URL"),
            I("hub", "respawn_base_secs",
                "respawn base (secs)", "hub", "15", Live,
                "daemon respawn backoff ladder base " +
                "(base -> x2 -> cap)", 1, 3600),
            I("hub", "respawn_max_secs", "respawn cap (secs)",
                "hub", "300", Live,
                "daemon respawn backoff cap", 1, 86400),
            I("hub", "respawn_stable_secs",
                "respawn stable (secs)", "hub", "60", Live,
                "uptime that resets the respawn ladder",
                0, 86400),
            B("hub", "restore_state", "restore state", "hub",
                true, Live,
                "remember open windows, geometry, queue " +
                "filter, search query, irc selection/" +
                "draft and prompt draft across restarts/" +
                "updates; off = nothing written or " +
                "restored. env LAPLAYA_RESTORE_STATE"),
            I("hub", "update_staging_keep",
                "update staging keep", "hub", "0", RS,
                "%TEMP% casu-deck-update-<build> staging " +
                "dirs the startup sweep retains; 0 = none " +
                "(rollback is the install dir .bak set), " +
                "1 keeps newest package. env " +
                "LAPLAYA_UPDATE_STAGING_KEEP", 0, 10),
            B("hub", "update_in_place", "update in place",
                "hub", true, Live,
                "when the holder process split is live, " +
                "updates hot-swap the brain generation + " +
                "hand off the shell instead of restarting " +
                "the whole deck; off forces the restart " +
                "path. env LAPLAYA_UPDATE_IN_PLACE"),
            B("hub", "update_component_feed",
                "component update feed", "hub", true, Live,
                "manifest v2 per-component hash-diff " +
                "apply: only changed daemon/shell/module " +
                "components download + swap; off forces " +
                "the whole-zip update. env " +
                "LAPLAYA_UPDATE_COMPONENT_FEED"),
            T("hub", "modules_dir", "modules dir", "hub",
                "modules", RS,
                "module tree shared by the tier 2 host " +
                "(loads <modules_dir>/<id>/module.json + " +
                "dll, sha256-verified) and the component " +
                "feed (installs/stages module:<id> " +
                "there), relative to the exe dir. env " +
                "LAPLAYA_MODULES_DIR"),
            B("hub", "start_on_login", "start on login",
                "hub", true, Live,
                "start casu-deck when you log in to " +
                "windows (HKCU Run key, reconciled on " +
                "start and on toggle; updates preserve " +
                "it). env LAPLAYA_START_ON_LOGIN"),
            B("hub", "shell_watchdog", "shell watchdog",
                "hub", true, DR,
                "daemon relaunches the shell when its " +
                "heartbeat goes stale (crash/hang, no " +
                "tray); clean quit/update exit is never " +
                "resurrected. env LAPLAYA_SHELL_WATCHDOG"),
            I("hub", "shell_watchdog_stale_secs",
                "shell watchdog stale (secs)", "hub",
                "75", DR,
                "heartbeat age that reads dead/hung " +
                "(shell writes ~15s); crash-loop cap 3 " +
                "relaunches per 10min. env " +
                "LAPLAYA_SHELL_WATCHDOG_STALE_SECS",
                15, 3600),
            B("hub", "modules_enabled", "modules enabled",
                "hub", true, RS,
                "hot-swap tier 2 kill switch: off = no " +
                "module loads (la.pet/la.keys/la.irc " +
                "absent, named in " +
                "log/options). env LAPLAYA_MODULES_ENABLED"),
            I("hub", "module_unload_timeout_secs",
                "module unload timeout (secs)", "hub",
                "10", Live,
                "weakref unload verify budget per module " +
                "generation; past it the generation is a " +
                "named zombie in log/diagnostics. env " +
                "LAPLAYA_MODULE_UNLOAD_TIMEOUT_SECS",
                1, 300),
            B("hub", "supervisor_enabled",
                "supervisor enabled", "hub", false, RS,
                "casu-supervisor.exe owns shell+daemon " +
                "lifecycle (docs/supervisor.md); the " +
                "shell tray stays always, the " +
                "supervisor tray is rescue-only. " +
                "turning it on starts the supervisor: " +
                "lifecycle moves to it, daemon " +
                "shell-watchdog turns off. off = " +
                "daemon watchdog, after quitting the " +
                "supervisor. env " +
                "LAPLAYA_SUPERVISOR_ENABLED"),
            B("hub", "holder_enabled", "holder enabled",
                "hub", false, RS,
                "holder/brain seam (docs/hot-swap.md): " +
                "daemon takes holder+brain roles. env " +
                "LAPLAYA_HOLDER_ENABLED"),
            B("hub", "holder_process_split",
                "holder process split", "hub", false, RS,
                "with holder_enabled, the holder process " +
                "owns the control port + lock and spawns " +
                "the brain as a child process; hub_reload " +
                "attempts a brain hot-swap, restart path " +
                "is the fallback. env " +
                "LAPLAYA_HOLDER_PROCESS_SPLIT"),
            T("hub", "holder_brain_path",
                "holder brain path", "hub", "", RS,
                "staged brain exe for the process split; " +
                "empty = own exe. env " +
                "LAPLAYA_HOLDER_BRAIN_PATH"),
            I("hub", "balloon_secs", "balloon (secs)", "hub",
                "4", Live, "tray balloon duration", 1, 120),
            I("hub", "balloon_clickable_secs",
                "clickable balloon (secs)", "hub", "6", Live,
                "clickable toast window secs (approvals/" +
                "irc/screenshots)", 1, 120),
            I("hub", "balloon_throttle_secs",
                "balloon throttle (secs)", "hub", "20", Live,
                "min gap between plain balloons", 0, 3600,
                sliderMax: 120),
            I("hub", "toast_secs", "toast duration (secs)",
                "hub", "0", Live,
                "generic toast secs; 0 = persistent " +
                "until dismissed/clicked", 0, 3600,
                sliderMax: 120),
            I("hub", "toast_approval_secs",
                "approval toast (secs)", "hub", "-1", Live,
                "-1 inherits toast_secs, 0 persistent; " +
                "clears when the approval resolves " +
                "(approval timer itself untouched)",
                -1, 3600,
                sliderMax: 120),
            I("hub", "toast_proposal_secs",
                "proposal toast (secs)", "hub", "-1", Live,
                "-1 inherits, 0 persistent; clears on " +
                "resolution", -1, 3600,
                sliderMax: 120),
            I("hub", "toast_irc_secs",
                "irc toast (secs)", "hub", "-1", Live,
                "-1 inherits, 0 persistent", -1, 3600,
                sliderMax: 120),
            I("hub", "toast_screenshot_secs",
                "screenshot toast (secs)", "hub", "-1",
                Live, "-1 inherits, 0 persistent",
                -1, 3600,
                sliderMax: 120),
            I("hub", "toast_info_secs",
                "info toast (secs)", "hub", "-1", Live,
                "-1 inherits, 0 persistent", -1, 3600,
                sliderMax: 120),
            I("hub", "toast_error_secs",
                "error toast (secs)", "hub", "-1", Live,
                "-1 inherits, 0 persistent", -1, 3600,
                sliderMax: 120),
            I("hub", "toast_max_secs",
                "toast max lifetime (secs)", "hub", "0",
                Live,
                "max lifetime for any/all toasts, " +
                "persistent kinds included; " +
                "0 = unlimited", 0, 3600,
                sliderMax: 120),
            I("hub", "toast_stack_max",
                "toast stack max", "hub", "8", Live,
                "visible toast stack cap; approval/" +
                "proposal toasts are never evicted",
                1, 32),
            B("hub", "toast_queue_fullscreen",
                "queue toasts in fullscreen/dnd",
                "hub", true, Live,
                "non-urgent toasts queue while a " +
                "fullscreen app or windows dnd/focus " +
                "assist owns the screen, flush after; " +
                "approval/proposal/error always show"),

            // ---- irc / bouncer ([bouncer]) ----
            T("bouncer", "base_url", "bouncer base url",
                "irc", "https://api.casuconsulto.click/" +
                "bownser", DR,
                "point at your own bouncer and the rest " +
                "derives. env LAPLAYA_BOUNCER_BASE"),
            T("bouncer", "upload_token_url",
                "upload token url", "irc", "", DR,
                "upload-token mint endpoint; empty derives " +
                "from base_url host. env " +
                "LAPLAYA_BOUNCER_UPLOAD_TOKEN_URL"),
            T("bouncer", "user", "bouncer user", "irc", "",
                DR,
                "your bouncer user/nick fallback for " +
                "mention matching + dm/join before hello " +
                "lands; empty = no fallback. " +
                "env LAPLAYA_BOUNCER_USER"),
            S("bouncer", "token", "bouncer token", "irc", DR,
                "dedicated bearer override (instead of " +
                "passcode session)"),
            B("bouncer", "notify.tacitus",
                "notify for tacitus conversations", "irc",
                false, Live,
                "opt-in: toast for tacitus-instance " +
                "conversations too"),
            F("bouncer", "notify_coalesce_secs",
                "notify coalesce (secs)", "irc", "10", Live,
                "max 1 toast per conversation per window",
                0, 3600),
            I("bouncer", "max_messages",
                "history cap per conversation", "irc",
                "1000", DR, "per-conversation history cap",
                10, 100000),
            F("bouncer", "upload_image_cap_mb",
                "image upload cap (mb)", "irc", "10", DR,
                "staging cap; raise only if your " +
                "up-service allows", 0.01, 10000),
            F("bouncer", "upload_media_cap_mb",
                "media upload cap (mb)", "irc", "50", DR,
                "staging cap; raise only if your " +
                "up-service allows", 0.01, 10000),
            F("bouncer", "upload_text_cap_mb",
                "text upload cap (mb)", "irc", "5", DR,
                "staging cap; raise only if your " +
                "up-service allows", 0.01, 10000),
            I("bouncer", "reconnect_max_secs",
                "reconnect backoff cap (secs)", "irc", "30",
                DR, "ws reconnect backoff cap", 1, 3600),
            F("bouncer", "ansi_font_cap", "ansi font cap",
                "irc", "20", Live, "ansi viewer font cap",
                4, 200),
            F("bouncer", "ansi_font_floor", "ansi font floor",
                "irc", "8", Live,
                "ansi viewer font floor (then sideways " +
                "scroll)", 2, 200),
            T("bouncer", "composer_prompt", "composer prompt",
                "irc", "❯", Live, "terminal prompt glyph"),
            T("bouncer", "composer_font", "composer font",
                "irc", FontChain, Live,
                "fallback chain; blank/unset follows " +
                "[ui] font"),
            I("bouncer", "composer_history_max",
                "composer history depth", "irc", "500", Live,
                "readline history depth (session only, " +
                "not persisted)", 1, 100000),
            B("bouncer", "show_send_button",
                "show send button", "irc", false, Live,
                "enter sends, shift+enter newline; " +
                "button is opt-in"),

            // ---- visualizer ([viz343]) ----
            T("viz343", "origin", "visualizer origin",
                "visualizer", "https://343.casuconsulto." +
                "click", DR,
                "343 embed host; webview navigation " +
                "allowlist derives from this host. " +
                "env LAPLAYA_VIZ343_ORIGIN"),

            // ---- trackist ([trackist]) ----
            T("trackist", "url", "trackist url",
                "trackist",
                "https://trackist.casuconsulto." +
                "click/", Live,
                "la.trackist slide-out embed url; " +
                "point at your own trackist host. " +
                "env LAPLAYA_TRACKIST_URL"),

            // ---- midi ([midi]) ----
            T("midi", "port", "midi output port",
                "midi", "", Live,
                "la.midi winmm output port name " +
                "(exact or substring); empty " +
                "auto-picks a virtual-style port " +
                "only (loopMIDI etc -- windows " +
                "cannot create one without a " +
                "driver). env LAPLAYA_MIDI_PORT"),
            I("midi", "channel", "midi channel",
                "midi", "1", Live,
                "la.midi output channel", 1, 16),
            I("midi", "velocity", "midi velocity",
                "midi", "100", Live,
                "la.midi note-on velocity", 1, 127),
            E("midi", "mode", "midi keyboard mode",
                "midi", "chromatic", Live,
                "trackist typing geometry: " +
                "chromatic = regular piano, " +
                "chromatic-flat + named scales = " +
                "degree rows (zaq1 roots)",
                // row data until module row
                // registration; guard-pinned
                // against la.midi MidiScales.Ids
                new[]
            {
                "chromatic", "chromatic-flat", "ionian", "dorian",
                "phrygian", "lydian", "mixolydian", "aeolian",
                "locrian", "harmonic-minor", "melodic-minor",
                "dorian-b2", "lydian-augmented", "lydian-dominant",
                "mixolydian-b6", "locrian-natural-2", "altered",
                "locrian-natural-6", "ionian-augmented",
                "ukrainian-dorian", "phrygian-dominant",
                "lydian-sharp-2", "harmonic-major", "double-harmonic",
                "hungarian-minor", "hungarian-major",
                "neapolitan-major", "neapolitan-minor", "persian",
                "arabian", "enigmatic", "prometheus",
                "major-pentatonic", "minor-pentatonic", "minor-blues",
                "major-blues", "egyptian", "hirajoshi", "in", "yo",
                "iwato", "kumoi", "whole-tone",
                "diminished-half-whole", "diminished-whole-half",
                "augmented", "bebop-dominant", "bebop-major",
                "bebop-minor", "tritone",
            }),
            E("midi", "root", "midi root",
                "midi", "C", Live,
                "root pitch class z sounds at " +
                "the current octave (kp4/kp6 " +
                "transpose live)",
                // guard-pinned against la.midi
                // MidiRoot.Names
                new[]
            {
                "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A",
                "A#", "B",
            }),
            I("midi", "octave", "midi octave",
                "midi", "4", Live,
                "current octave (kp2/kp8 shift " +
                "live)", 0, 8),

            // ---- lay ([lay]) ----
            F("lay", "default_opacity",
                "lay default opacity", "lay", "0.92",
                Live,
                "la.lay overlay pane opacity when an " +
                "element has no per-element opacity " +
                "([lay.<tenant>.<element>] opacity); " +
                "the one overlay-specific visual knob",
                0.2, 1.0, step: 0.01),
            F("lay", "dim_opacity",
                "lay dim opacity", "lay", "0.45",
                Live,
                "how dark the screen under the " +
                "la.lay pane gets while overlay " +
                "mode is on (oz dec 26 2026); " +
                "0 turns the dim layer off",
                0, 0.9, step: 0.01),

            // ---- prompt ([prompt]) ----
            T("prompt", "endpoint", "prompt endpoint",
                "prompt",
                "https://api.casuconsulto.click/harness/" +
                "v1/chat/completions", DR,
                "dispatch target; present-but-empty " +
                "disables dispatch (outbox-only). " +
                "env LAPLAYA_PROMPT_ENDPOINT"),
            S("prompt", "token", "prompt token", "prompt",
                DR,
                "dedicated bearer; empty = reuse the " +
                "[bouncer] passcode session. " +
                "env LAPLAYA_PROMPT_TOKEN"),
            T("prompt", "model", "prompt model", "prompt",
                "", DR,
                "empty = harness picks from its pool; " +
                "set = pin model id. " +
                "env LAPLAYA_PROMPT_MODEL"),
            E("prompt", "pack", "onboarding pack", "prompt",
                "medium", DR,
                "onboarding pack tier. " +
                "env LAPLAYA_PROMPT_PACK",
                "small", "medium", "large"),
            T("prompt", "bootstrap_base", "bootstrap base",
                "prompt", "https://agent.casuconsulto." +
                "click", DR,
                "onboarding front door (WELCOME.md, " +
                "packs/<pack>.md, state/current.md). " +
                "env LAPLAYA_PROMPT_BOOTSTRAP_BASE"),
            S("prompt", "onboarding_token",
                "onboarding token", "prompt", DR,
                "operator-tier token; empty = public " +
                "tier only. " +
                "env LAPLAYA_PROMPT_ONBOARDING_TOKEN"),
            I("prompt", "timeout_secs",
                "prompt timeout (secs)", "prompt", "300",
                DR,
                "deck-side dispatch timeout, sized for " +
                "local cold load + long generation. " +
                "env LAPLAYA_PROMPT_TIMEOUT_SECS",
                1, 86400),
            I("prompt", "max_tokens", "max reply tokens",
                "prompt", "2048", DR,
                "reply token cap requested (route may " +
                "cap lower). env LAPLAYA_PROMPT_MAX_TOKENS",
                1, 1000000),
            T("prompt", "log_path", "prompt log path",
                "prompt", "", DR,
                "dispatch/evaluation jsonl; empty = " +
                "casu-deck-prompt-log.jsonl beside the " +
                "ini; relative = beside the ini. " +
                "env LAPLAYA_PROMPT_LOG_PATH"),
            B("prompt", "outbox_fallback", "outbox fallback",
                "prompt", true, DR,
                "on dispatch failure also append to the " +
                "outbox jsonl (manual retry, never " +
                "auto-resend). " +
                "env LAPLAYA_PROMPT_OUTBOX_FALLBACK"),
            B("prompt", "carry_context_default",
                "carry context by default", "prompt",
                false, DR,
                "carry-context toggle initial state; off " +
                "= stateless. env LAPLAYA_PROMPT_CARRY_" +
                "CONTEXT_DEFAULT"),
            E("prompt", "routing_class", "routing class",
                "prompt", "decision", DR,
                "sent as X-Prompt-Routing-Class. " +
                "env LAPLAYA_PROMPT_ROUTING_CLASS",
                "decision", "chat", "tool"),
            B("prompt", "local_first", "local first",
                "prompt", true, DR,
                "prefer local pool entries, sent as " +
                "X-Prompt-Local-First. " +
                "env LAPLAYA_PROMPT_LOCAL_FIRST"),

            // ---- screenshots ([screenshots]) ----
            B("screenshots", "enabled", "screenshots enabled",
                "screenshots", true, DR, "master switch"),
            T("screenshots", "base_url", "indexer base url",
                "screenshots", "https://up.casuconsulto." +
                "click", DR, "screenshot indexer base"),
            S("screenshots", "token", "indexer token",
                "screenshots", RS,
                "provisioning, one-time: paste once and " +
                "restart; dpapi-encrypted into the state " +
                "dir and scrubbed from the ini. rotate = " +
                "paste new token, restart"),
            T("screenshots", "token_file", "indexer token file",
                "screenshots", "", RS,
                "path to a plaintext token file; same " +
                "dpapi+scrub (file deleted after " +
                "provisioning)"),
            T("screenshots", "watch_dirs", "watch dirs",
                "screenshots", "", DR,
                "';'-separated, replaces defaults; empty " +
                "= Pictures\\Screenshots plus " +
                "Videos\\Captures when watch_captures"),
            B("screenshots", "watch_captures",
                "watch captures folder", "screenshots",
                true, DR,
                "also watch Videos\\Captures by default"),
            B("screenshots", "clipboard", "clipboard source",
                "screenshots", false, DR,
                "clipboard source (later slice; true " +
                "today logs not-implemented)"),
            T("screenshots", "denylist_processes",
                "denylist processes", "screenshots",
                "1Password*;Bitwarden*;KeePass*;" +
                "LastPass*;Dashlane*;NordPass*", DR,
                "';'-separated wildcards (* ?) on " +
                "foreground process; no-wildcard = " +
                "substring. present-but-empty clears " +
                "the seed"),
            T("screenshots", "denylist_titles",
                "denylist titles", "screenshots", "", DR,
                "same as denylist_processes, on window " +
                "titles"),
            T("screenshots", "privacy", "upload privacy",
                "screenshots", "url", DR,
                "upload privacy class"),
            B("screenshots", "ocr", "deck ocr",
                "screenshots", true, DR,
                "deck ocr if an engine exists (box " +
                "transcribes regardless)"),
            I("screenshots", "search_limit", "search limit",
                "screenshots", "50", DR,
                "screenshot search result cap", 1, 10000),
            I("screenshots", "backfill_recent_days",
                "backfill recent (days)", "screenshots",
                "0", DR,
                "0 = report existing unindexed pile in " +
                "status only; >0 enqueues last-N-days " +
                "unindexed on startup", 0, 3650),
            B("screenshots", "copy_url", "copy url on upload",
                "screenshots", true, DR,
                "copy url on upload unless you copied " +
                "other text since the shot; toast click " +
                "always copies"),
            T("screenshots", "state_dir", "state dir",
                "screenshots", "", RS,
                "queue.json + mirror.json + indexer-" +
                "token.dpapi; empty = <cache_dir>/" +
                "casu-deck-screenshots"),
            I("screenshots", "max_attempts",
                "upload attempts", "screenshots", "5", DR,
                "upload retries (backoff) before parking",
                0, 100),
            I("screenshots", "retry_base_secs",
                "retry base (secs)", "screenshots", "30",
                DR, "upload retry backoff base", 0, 86400),
            I("screenshots", "retry_max_secs",
                "retry cap (secs)", "screenshots", "1800",
                DR, "upload retry backoff cap", 0, 86400),
            I("screenshots", "debounce_ms",
                "file-stable debounce (ms)", "screenshots",
                "800", DR, "file-size-stable window",
                0, 60000),

            // ---- la.cast ([cast], docs/la-cast.md) ----
            // enabled/device/ip/media_assistant_id are
            // daemon rows; layout is the surface row
            // la.cast declares (contract v10).
            B("cast", "enabled", "la.cast enabled",
                "cast", true, DR,
                "roku tv control over ecp; cast only " +
                "acts on an explicit command, discovery " +
                "on demand. env LAPLAYA_CAST_ENABLED"),
            T("cast", "device", "tv device (usn/serial)",
                "cast", "", DR,
                "persisted pick among several rokus; " +
                "empty = the only tv found. " +
                "env LAPLAYA_CAST_DEVICE"),
            T("cast", "ip", "tv ip (manual override)",
                "cast", "", DR,
                "set = discovery bypassed entirely " +
                "(client isolation, weird networks). " +
                "env LAPLAYA_CAST_IP"),
            T("cast", "layout", "cast popout layout",
                "cast", "", Live,
                "opt-in ordered elements, csv: pair," +
                "omnibox,remote,keyboard,volume," +
                "channel,inputs. " +
                "empty = all. pair " +
                "always shows first"),
            T("cast", "media_assistant_id",
                "media assistant channel id", "cast",
                "782875", DR,
                "slice 2 track-casting channel; " +
                "\"dev\" if sideloaded. " +
                "env LAPLAYA_CAST_MEDIA_ASSISTANT_ID"),

            // ---- la.pet ([pet], docs/la-pet.md) ----
            // keys/defaults mirror web pet settings;
            // group renders in the theme window's pet
            // section (oz dec 21 2026: pet settings
            // live in the theme window, not options;
            // options all-settings skips this group)
            B("pet", "enabled", "la.pet enabled",
                "pet", true, Live,
                "desktop tacitus pet overlay; palette " +
                "pet.toggle shows/hides"),
            E("pet", "chase_mode", "follow mode",
                "pet", "sometimes", Live,
                "off = stays home; sometimes = chase " +
                "bursts by probability; wander = always " +
                "out roaming; follow = always follow " +
                "the cursor",
                "off", "sometimes", "wander", "follow"),
            I("pet", "chase_probability",
                "chase probability %", "pet", "50", Live,
                "sometimes mode: chance an eligible " +
                "trigger starts a chase burst", 0, 100),
            I("pet", "chase_speed", "chase speed %",
                "pet", "100", Live,
                "follow/wander movement speed", 25, 200),
            I("pet", "chase_cooldown_sec",
                "chase cooldown (secs)", "pet", "25",
                Live, "minimum gap between chase bursts",
                0, 120),
            I("pet", "float_size", "float size %",
                "pet", "100", Live,
                "size while out wandering/following",
                50, 150),
            I("pet", "size_px", "pet size (px)",
                "pet", "150", Live,
                "home size of the glyph cloud", 64, 400),
            B("pet", "idle_acts", "idle acts",
                "pet", true, Live,
                "autonomous acts when left alone"),
            I("pet", "idle_intensity",
                "idle intensity %", "pet", "100", Live,
                "idle act frequency", 0, 200),
            B("pet", "scroll_follow", "scroll follow",
                "pet", true, Live,
                "desktop: foreground-window scroll " +
                "bursts (slice 2); stored now for " +
                "web parity"),
            I("pet", "scroll_intensity",
                "scroll intensity %", "pet", "100", Live,
                "scroll-follow sensitivity", 0, 200),
            E("pet", "glyph_palette", "glyph palette",
                "pet", "theme", Live,
                "density ramp he is made of; theme = " +
                "the active deck theme's ramp + colour, " +
                "a manual palette wins over the theme " +
                "ramp (colour still follows theme); " +
                "custom uses glyph_palette_custom",
                // row data until spec step 8 moves row
                // registration into la.pet; guard test
                // pins this to PetPalettes.Choices()
                "theme", "full-ascii", "blocks",
                "braille", "binary", "hex", "katakana",
                "runes", "symbols", "dense", "sparse",
                "brutal", "matrix", "baroque",
                "wet_socks", "liturgical",
                "meat_printer", "aphasia", "low_tide",
                "braille_fog", "debt", "static_litany",
                "moth_ball", "phoneme_soup",
                "wet_socks_2", "custom"),
            T("pet", "glyph_palette_custom",
                "custom glyph ramp", "pet", "", Live,
                "light -> dense characters, as typed"),
            I("pet", "glyph_rotation",
                "glyph rotation %", "pet", "50", Live,
                "texture churn within density bands; " +
                "0 = static assignment", 0, 200),
            I("pet", "glyph_emission",
                "jet trail density %", "pet", "100",
                Live,
                "glyphs shed opposite travel while " +
                "moving fast; 0 = off", 0, 200),
            I("pet", "glyph_emission_threshold",
                "jet trail speed threshold", "pet", "3",
                Live,
                "px/frame before shedding starts " +
                "(desktop default 3, web 5: ordinary " +
                "chase/wander must visibly shed)",
                0, 20),
            E("pet", "glyph_physics", "glyph physics",
                "pet", "bounce", Live,
                "off = culled at edges; bounce = work " +
                "area + window rects physical; full = " +
                "bounce + impact sparkle (desktop " +
                "cannot wobble other apps' windows)",
                "off", "bounce", "full"),
            I("pet", "particle_cap",
                "jet trail particle cap", "pet", "90",
                Live,
                "max live trail glyphs; frame rate " +
                "shedding also applies", 10, 300),
            T("pet", "action_weights",
                "action probabilities", "pet", "", Live,
                "per-act percent sliders below; 0 " +
                "disables, 300 triples, absent = 100, " +
                "only changed values persist"),
            B("pet", "toy_enabled", "toy enabled",
                "pet", true, Live,
                "stray-glyph toy: drag it, throw it, " +
                "he may chase it; pet.toy recalls it"),
            I("pet", "toy_size_px", "toy size (px)",
                "pet", "56", Live,
                "larger than the web toy so it never " +
                "gets lost on the desktop", 32, 128),
            I("pet", "toy_chase_probability",
                "toy chase probability %", "pet", "65",
                Live,
                "chance he chases a thrown toy, " +
                "battery-tilted; not always", 0, 100),
            I("pet", "toy_carry_chance",
                "toy carry chance %", "pet", "45", Live,
                "after catching a thrown toy, chance he " +
                "picks it up and carries it instead of " +
                "re-flinging; battery-tilted, scaled by " +
                "the toy-carry action probability " +
                "(0 there = never carries). defaults " +
                "are tacitus inference", 0, 100),
            I("pet", "toy_carry_min_secs",
                "toy carry min (secs)", "pet", "8", Live,
                "shortest carry before a timed drop",
                2, 120),
            I("pet", "toy_carry_max_secs",
                "toy carry max (secs)", "pet", "22", Live,
                "longest carry before a timed drop",
                2, 180),
            I("pet", "toy_carry_seek_secs",
                "toy carry seek (secs)", "pet", "20",
                Live,
                "how long the sampled toy-carry act " +
                "hunts for the toy before giving up",
                3, 120),
            I("pet", "toy_carry_drop_mouse_weight",
                "toy drop near mouse weight", "pet",
                "45", Live,
                "relative weight: carry ends by " +
                "delivering the toy near the cursor " +
                "(fetch)", 0, 100),
            I("pet", "toy_carry_drop_home_weight",
                "toy drop at home weight", "pet", "25",
                Live,
                "relative weight: carry ends by " +
                "taking the toy home", 0, 100),
            I("pet", "toy_carry_drop_wander_weight",
                "toy drop mid-wander weight", "pet",
                "30", Live,
                "relative weight: carry ends dropped " +
                "wherever the wander took him; all " +
                "three weights 0 = wander", 0, 100),
            I("pet", "toy_carry_poke_drop_probability",
                "toy poke drop probability %", "pet",
                "50", Live,
                "click-poking him while he carries may " +
                "make him drop the toy", 0, 100),
            I("pet", "toy_shrink_floor_pct",
                "toy shrink floor %", "pet", "40", Live,
                "unused toy shrinks to this % of toy " +
                "size (ring + sparkle stay, never " +
                "lost); 100 = never shrinks", 10, 100),
            I("pet", "toy_shrink_after_secs",
                "toy shrink after (secs)", "pet", "90",
                Live,
                "unused grace before shrinking starts",
                0, 3600),
            I("pet", "toy_shrink_secs",
                "toy shrink over (secs)", "pet", "180",
                Live,
                "time to shrink from full size to " +
                "the floor", 5, 3600),
            I("pet", "toy_expand_ms",
                "toy expand (ms)", "pet", "800", Live,
                "expand back to full size on use " +
                "(grab/throw/chase/carry/recall); " +
                "0 = instant", 0, 5000),
            I("pet", "toy_catch_probability",
                "toy catch probability %", "pet", "70",
                Live,
                "ball thrown directly at him: chance " +
                "he catches it mid-flight instead of " +
                "waiting for it to settle; battery-" +
                "tilted, scaled by the toy-catch action " +
                "probability (0 there = act off, ball " +
                "passes through; 0 here = always misses, " +
                "ball bonks off him). defaults are " +
                "tacitus inference", 0, 100),
            I("pet", "toy_catch_radius_pct",
                "toy catch radius (% of pet size)",
                "pet", "55", Live,
                "how close the thrown ball's path must " +
                "cross his centre to count as thrown " +
                "directly at him", 10, 150),
            I("pet", "toy_catch_window_ms",
                "toy catch window (ms)", "pet", "450",
                Live,
                "how far ahead the ball's trajectory " +
                "is read when deciding a direct throw",
                50, 2000),
            I("pet", "toy_catch_min_speed",
                "toy catch min speed (dip/s)", "pet",
                "320", Live,
                "below this speed the settled catch " +
                "owns it; mid-flight catch is for balls " +
                "still moving fast", 0, 2000),
            I("pet", "act_stack_cap",
                "act stack cap", "pet", "5", Live,
                "acts stack/compose instead of " +
                "interrupting; max concurrent acts " +
                "(default is tacitus inference)", 1, 10),
            B("pet", "audio_reactive",
                "audio reactive", "pet", true, Live,
                "bobbing, glyph churn, sparkle and " +
                "visualizer forms follow la.playa " +
                "playback (post-eq analysis); pause " +
                "decays to normal pet"),
            I("pet", "audio_intensity",
                "audio intensity %", "pet", "100",
                Live,
                "how hard the music moves him; " +
                "0 = still, 200 = double " +
                "(default is tacitus inference)",
                0, 200),
            E("pet", "form_preference",
                "pet form", "pet", "cat", Live,
                "cat = cat body is the home form " +
                "(default, oz dec 19); transforms " +
                "depart from and return to cat, " +
                "cloud appears contextually; auto = " +
                "cat for cat behaviours plus " +
                "occasional stretches; cloud = " +
                "mostly glyph cloud (cat behaviours " +
                "still morph so they read)",
                "auto", "cat", "cloud"),
            I("pet", "form_linger_secs",
                "cat form linger (secs)", "pet", "25",
                Live,
                "how long the cat form holds after " +
                "a cat behaviour before melting back " +
                "to cloud (auto mode; default is " +
                "tacitus inference)", 0, 600),
            I("pet", "ear_twitch_cooldown_secs",
                "ear twitch cooldown (secs)", "pet",
                "45", Live,
                "minimum seconds between idle ear " +
                "twitches; probability editor weight " +
                "for cat-ear-twitch still applies " +
                "(default is tacitus inference)",
                5, 600),
            B("pet", "ambient_ears",
                "ambient ear movement", "pet",
                true, Live,
                "ears drift/flick continuously in " +
                "cat form, under behaviours; the " +
                "cat-ear-twitch behaviour still " +
                "reads stronger on top"),
            I("pet", "ambient_ear_intensity",
                "ambient ear intensity (%)", "pet",
                "100", Live,
                "how much the ambient ears move " +
                "(default is tacitus inference)",
                0, 200),
            I("pet", "loaf_after_secs",
                "loaf after idle (secs)", "pet",
                "180", Live,
                "left alone this long he settles " +
                "into a loaf (default is tacitus " +
                "inference)", 30, 3600),
            I("pet", "sleep_after_secs",
                "sleep-curl after idle (secs)",
                "pet", "420", Live,
                "longer idle escalates loaf to " +
                "sleep-curl; cursor near/poke/" +
                "typing/music wakes him", 60, 7200),
            B("pet", "cursor_wobble",
                "cursor wobble (opt-in)", "pet",
                false, Live,
                "cat-bat-cursor nudges your cursor: " +
                "small stagger away from the paw, " +
                "spring back to the exact spot. " +
                "never during drag/typing/passkey/" +
                "fullscreen; your mouse movement " +
                "cancels instantly. default off"),
            I("pet", "cursor_wobble_px",
                "cursor wobble px", "pet", "10",
                Live, "stagger distance in px " +
                "(default is tacitus inference)",
                0, 24),
            I("pet", "keyboard_brightness",
                "keyboard brightness (%)", "pet",
                "130", Live,
                "glyph keyboard cluster brightness; " +
                "floor keeps it readable on dark " +
                "desktops (default is tacitus " +
                "inference)", 50, 200),
            // keyboard transform (oz dec 19): opt-in,
            // default off. help names the privacy
            // shape plainly, incl. the imperfect
            // password-field exclusion.
            B("pet", "keyboard_transform",
                "keyboard transform (opt-in)",
                "pet", false, Live,
                "occasionally while typing he becomes " +
                "a glyph keyboard and pressed keys " +
                "animate; typing idle returns him to " +
                "cat. off = no key observation at " +
                "all. on = shell raw-input observer " +
                "lights keycaps locally only: no key " +
                "buffer, history, log, storage, or " +
                "transmission, ever. badge shows " +
                "while observing; auto-off during " +
                "passkey ceremony and fullscreen. " +
                "password fields: classic password " +
                "controls are excluded best-effort, " +
                "browser/custom fields cannot be " +
                "detected reliably -- imperfect, " +
                "named here and in docs/la-pet.md"),
            E("pet", "keyboard_layout",
                "keyboard layout", "pet", "qwerty",
                Live,
                "keycap labels follow this layout; " +
                "board shape is a generic 15-unit " +
                "keyboard, layout is data",
                // row data until spec step 8; guard
                // test pins this to
                // PetKeyboardLayouts.Choices
                "qwerty", "dvorak", "colemak",
                "qwertz", "azerty"),
            I("pet", "keyboard_probability",
                "keyboard transform probability %",
                "pet", "50", Live,
                "chance per typing burst he " +
                "transforms; battery-tilted, scaled " +
                "by the keyboard-transform action " +
                "probability (0 there = never). " +
                "defaults are tacitus inference",
                0, 100, step: 5),
            I("pet", "keyboard_cooldown_sec",
                "keyboard cooldown (secs)", "pet",
                "75", Live,
                "minimum gap after returning to cat " +
                "before the next transform",
                0, 600, step: 5),
            I("pet", "keyboard_idle_sec",
                "keyboard typing idle (secs)", "pet",
                "4", Live,
                "no typing for this long returns " +
                "him to cat form", 1, 30, step: 1),
            I("pet", "keyboard_max_sec",
                "keyboard max duration (secs)",
                "pet", "60", Live,
                "longest one transform lasts even " +
                "while typing continues",
                5, 600, step: 5),
            I("pet", "keyboard_burst_keys",
                "keyboard burst keys", "pet", "6",
                Live,
                "fresh key presses inside the burst " +
                "window that count as typing " +
                "(timing/count only, no content)",
                2, 30, step: 1),
            I("pet", "keyboard_burst_window_ms",
                "keyboard burst window (ms)", "pet",
                "2500", Live,
                "window the burst keys must land in",
                500, 10000, step: 250),
            I("pet", "keyboard_morph_ms",
                "keyboard morph (ms)", "pet", "450",
                Live,
                "cat <-> keyboard morph time; " +
                "reduced motion cuts instantly",
                0, 2000, step: 50),
            I("pet", "keyboard_press_ms",
                "keyboard press tail (ms)", "pet",
                "350", Live,
                "how long a cap stays lit if its " +
                "key-up is missed; identity is " +
                "dropped after this, always",
                50, 2000, step: 50),
            B("pet", "battery", "battery behaviour",
                "pet", true, Live,
                "behaviour follows the cads battery " +
                "state (public latest.json)"),
            T("pet", "battery_url", "battery url",
                "pet",
                "https://api.casuconsulto.click" +
                "/cads/latest.json", Live,
                "effective-state json the pet reads"),
            I("pet", "battery_poll_mins",
                "battery poll (mins)", "pet", "5", Live,
                "how often the battery state refreshes",
                1, 120),
            B("pet", "reduced_motion", "reduced motion",
                "pet", false, Live,
                "still frame; acts become still forms, " +
                "no wander/follow motion"),
            B("pet", "hide_on_fullscreen",
                "hide on fullscreen", "pet", true, Live,
                "step aside while a fullscreen app " +
                "owns the screen"),
            B("pet", "click_through",
                "click through pet", "pet", false, Live,
                "body clicks pass to the app below " +
                "and still count as pokes (oz dec " +
                "25 2026); no drag/menu from the " +
                "body while on. pet.click-through " +
                "toggles this"),
            // la.logia slice 3 (oz dec 26 2026):
            // viewer + error-toast routing rows;
            // module declares the same rows, static
            // registry wins the merge
            I("logia", "retention_days",
                "viewer retention (days)", "logia",
                "0", Live,
                "viewer hides entries older than " +
                "this; 0 = all",
                min: 0, max: 365),
            B("logia", "progress_collapse",
                "collapse progress entries", "logia",
                true, Live,
                "hide kind=progress rows in the " +
                "viewer"),
            E("logia", "error_toast_floor",
                "error toast floor", "logia",
                "error", Live,
                "lowest level that raises a toast; " +
                "entries always land in the log",
                "error", "fatal", "off"),
            T("logia", "error_toast_suppress_modules",
                "error toast suppress modules",
                "logia", "", Live,
                "comma-separated module ids whose " +
                "errors log without a toast"),
        };

        // written/state/secret-managed keys that are NOT
        // user options: the app persists them itself, or
        // another surface owns them. pattern keys ('*')
        // cover families. parity test: every ini.example
        // key is in All or here.
        public static readonly IReadOnlyList<
            (string Section, string Key, string Reason)>
            Excluded = new List<(string, string, string)>
        {
            ("audio", "eq_json",
                "written parametric eq state; edited in " +
                "the eq window"),
            ("player", "mode",
                "written direct/stream station mode; " +
                "flipped by the bar stream chip"),
            ("bouncer", "session",
                "written passcode session"),
            ("bouncer", "session_exp",
                "written session expiry"),
            ("bouncer", "restore.json",
                "written la.irc restart-restore state " +
                "(open/scroll/draft/layout; no session)"),
            ("prompt", "restore.json",
                "written la.prompt restart-restore state " +
                "(open/draft/selection/geometry; draft " +
                "never logs)"),
            ("options", "restore.json",
                "written la.options restart-restore " +
                "state (open/focus/expanded/search/" +
                "scroll/geometry; secret fields never " +
                "ride it)"),
            ("library", "restore.json",
                "written la.library restart-restore " +
                "state (open/tab/query/selection/" +
                "sort/scroll/cache-version/geometry)"),
            ("cast", "restore.json",
                "written la.cast restart-restore " +
                "state (open/query/channel/results/" +
                "scroll/association/mode/geometry; " +
                "restoring never casts)"),
            ("bouncer", "ansi_inline",
                "written art inline/collapsed view toggle"),
            ("bouncer", "describe_images",
                "written upload describe toggle"),
            ("bouncer", "preserve_filename",
                "written upload name toggle"),
            ("bouncer", "notify.json",
                "written per-conversation notify json"),
            ("bouncer", "layout.json",
                "written grouping layout cache"),
            ("bouncer", "layout_collapsed.json",
                "written locally-collapsed group keys"),
            ("viz343", "reactivity",
                "written visualizer window option"),
            ("viz343", "sensitivity",
                "written visualizer window option"),
            ("viz343", "autovj",
                "written visualizer window option"),
            ("viz343", "mouse",
                "written visualizer window option"),
            ("lay", "last_tenant",
                "written la.lay last-tenant state; " +
                "summon lands there, per-element " +
                "geometry lives under " +
                "[lay.<element-id>] sections"),
            ("screenshots", "paused",
                "written palette/tray pause toggle"),
            ("trackist", "restore.json",
                "written la.trackist restart-" +
                "restore state (open/geometry; " +
                "restoring reopens + navigates " +
                "the embed, never plays)"),
            ("midi", "restore.json",
                "written la.midi restart-restore " +
                "state (open/geometry/mode/root/" +
                "octave; armed never restores -- " +
                "capture is always explicit)"),
            ("search", "restore.json",
                "written la.search restart-restore " +
                "state (open/query+caret/selection/" +
                "scroll/geometry; restoring never " +
                "plays or queues)"),
            ("screenshots", "restore.json",
                "written la.screenshots restart-" +
                "restore state (search window " +
                "open/query/selection/scroll/" +
                "geometry; restoring never " +
                "uploads)"),
            ("windows", "topmost.*",
                "written per-window always-on-top pins; " +
                "toggled from each window"),
            ("views", "pinned",
                "written agent-view pinned ids"),
            ("views", "*.*",
                "written per-view geometry " +
                "(<view>.x/y/w/h)"),
            ("keys", "*",
                "keybind slugs; captured as actual " +
                "presses in the command palette, not " +
                "free text (double_tap_ms is a def)"),
            ("pet", "clicks",
                "written click-ladder total; poking " +
                "the pet advances it"),
            ("pet", "scars",
                "written stray-glyph count from " +
                "scatter acts"),
            ("pet", "pos_x",
                "written pet home position; drag the " +
                "pet to move it"),
            ("pet", "pos_y",
                "written pet home position; drag the " +
                "pet to move it"),
        };

        public static IReadOnlyList<string> Groups =>
            All.Select(d => d.Group).Distinct().ToList();

        // exact def wins; then pattern defs in All order.
        public static OptionDef? Find(string section,
            string key)
        {
            foreach (var d in All)
                if (Same(d.Section, section) &&
                    Same(d.Key, key))
                    return d;
            foreach (var d in All)
                if (d.IsPattern && Same(d.Section, section) &&
                    MatchesPattern(d.Key, key))
                    return d;
            return null;
        }

        // ini.example parity: covered by a def (exact or
        // pattern), an Excluded entry (exact or pattern),
        // or a module-declared config section's row /
        // excluded key (step 8: claimed sections leave
        // this registry whole, DeclaredSettings is
        // their registry).
        public static bool IsCovered(string section,
            string key)
        {
            if (Find(section, key) != null) return true;
            if (DeclaredSettings.IsCovered(section, key))
                return true;
            foreach (var e in Excluded)
                if (Same(e.Section, section) &&
                    (Same(e.Key, key) ||
                     (e.Key.Contains("*") &&
                      MatchesPattern(e.Key, key))))
                    return true;
            return false;
        }

        // '*' matches a non-empty run; the rest is literal
        // (case-insensitive). "policy.*" needs a name after
        // the dot, "*.*" needs both sides, "*" any key.
        public static bool MatchesPattern(string pattern,
            string key)
        {
            var parts = pattern.Split('*');
            if (parts.Length == 1)
                return Same(pattern, key);
            if (key.Length <= pattern.Length - 1)
                return false;
            var pos = 0;
            for (var i = 0; i < parts.Length; i++)
            {
                var part = parts[i];
                if (part.Length == 0) continue;
                if (i == 0)
                {
                    if (!key.StartsWith(part,
                            StringComparison
                                .OrdinalIgnoreCase))
                        return false;
                    pos = part.Length;
                }
                else if (i == parts.Length - 1)
                {
                    if (!key.EndsWith(part,
                            StringComparison
                                .OrdinalIgnoreCase))
                        return false;
                    if (key.Length - part.Length <= pos)
                        return false;
                }
                else
                {
                    var at = key.IndexOf(part, pos,
                        StringComparison.OrdinalIgnoreCase);
                    if (at <= pos) return false;
                    pos = at + part.Length;
                }
            }
            return true;
        }

        private static bool Same(string a, string b) =>
            string.Equals(a, b,
                StringComparison.OrdinalIgnoreCase);

        // validate + normalize one raw editor value.
        // bool accepts 1/0/true/false; int/double honor
        // Min/Max; enum matches a choice case-insensitively
        // and normalizes to its canonical spelling; text
        // and secret accept anything (trimmed, empty ok --
        // several keys use present-but-empty as a signal).
        public static bool TryValidate(OptionDef def,
            string raw, out string normalized,
            out string error)
        {
            normalized = "";
            error = "";
            if (def == null)
            {
                error = "no option definition";
                return false;
            }
            var value = (raw ?? "").Trim();
            switch (def.Kind)
            {
                case OptionKind.Bool:
                    switch (value.ToLowerInvariant())
                    {
                        case "1":
                        case "true":
                            normalized = "true";
                            return true;
                        case "0":
                        case "false":
                            normalized = "false";
                            return true;
                        default:
                            error = "expected true/false " +
                                "(or 1/0)";
                            return false;
                    }
                case OptionKind.Int:
                    if (!long.TryParse(value,
                            NumberStyles.Integer,
                            CultureInfo.InvariantCulture,
                            out var n))
                    {
                        error = "expected a whole number";
                        return false;
                    }
                    if (!InRange(def, n, out error))
                        return false;
                    normalized = n.ToString(
                        CultureInfo.InvariantCulture);
                    return true;
                case OptionKind.Double:
                    if (!double.TryParse(value,
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out var x) ||
                        double.IsNaN(x) ||
                        double.IsInfinity(x))
                    {
                        error = "expected a number";
                        return false;
                    }
                    if (!InRange(def, x, out error))
                        return false;
                    normalized = x.ToString(
                        CultureInfo.InvariantCulture);
                    return true;
                case OptionKind.Enum:
                    foreach (var choice in def.Choices)
                        if (Same(choice, value))
                        {
                            normalized = choice;
                            return true;
                        }
                    error = "expected one of: " +
                        string.Join(", ", def.Choices);
                    return false;
                default: // Text, Secret
                    normalized = value;
                    return true;
            }
        }

        private static bool InRange(OptionDef def, double x,
            out string error)
        {
            error = "";
            if (def.Min.HasValue && x < def.Min.Value)
            {
                error = "must be at least " +
                    def.Min.Value.ToString(
                        CultureInfo.InvariantCulture);
                return false;
            }
            if (def.Max.HasValue && x > def.Max.Value)
            {
                error = "must be at most " +
                    def.Max.Value.ToString(
                        CultureInfo.InvariantCulture);
                return false;
            }
            return true;
        }
    }
}

// rebuild shell after failed publishes (ambient ears)

// rebuild after failed publishes (nkro)
