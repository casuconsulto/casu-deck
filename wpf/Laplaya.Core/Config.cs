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
        public bool AlwaysOnTop { get; set; } = true;
        public bool Fade { get; set; } = true;
        public int IdleOpacity { get; set; } = 205;
        public int UiPollMs { get; set; } = 1000;
        public bool AutolaunchDaemon { get; set; } = true;
        public string EqJson { get; set; } = "";
        public bool CrossfadeOn { get; set; }
        public double CrossfadeSecs { get; set; } = 4;
        public Dictionary<string, string> KeybindOverrides { get; set; } =
            new Dictionary<string, string>();
        // [keybinds] double_tap_ms: double-tap gesture window
        // (release -> second press), env LAPLAYA_DOUBLE_TAP_MS.
        // lives in [keybinds] beside the binds it times; it is
        // not a slug, Resolve ignores it as an override.
        public int DoubleTapMs { get; set; } =
            Hub.DoubleTapDetector.DefaultWindowMs;
        // [hub] manifest_dir: interface-manifest override
        // directory (point at a checkout for hot-reload
        // iteration). "" = bundled manifests/ beside the exe.
        // env LAPLAYA_MANIFEST_DIR wins.
        public string ManifestDirRaw { get; set; } = "";
        // [ui] spectrum_mode: silhouette | heat (FL-style
        // full-height color columns), eq background + viz
        public string SpectrumMode { get; set; } =
            Player.SpectrumDisplay.Silhouette;
    }

    public static class ConfigResolver
    {
        public const string DefaultApi = "https://api.casuconsulto.click/player";
        public const string DefaultWeb = "https://tunes.casuconsulto.click";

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
                Accent = ini.Get("ui", "accent", "#7cfc9a"),
                AlwaysOnTop = IniValues.Bool(ini.Get("ui", "always_on_top", ""), true),
                Fade = IniValues.Bool(ini.Get("ui", "fade", ""), true),
                AutolaunchDaemon = IniValues.Bool(ini.Get("player", "autolaunch", ""), true),
                EqJson = ini.Get("audio", "eq_json", ""),
                CrossfadeOn = IniValues.Bool(ini.Get("audio", "crossfade_on", ""), false),
                KeybindOverrides = ini.SectionValues("keybinds"),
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

            if (IniValues.TryInt(Get("LAPLAYA_DOUBLE_TAP_MS",
                    "keybinds", "double_tap_ms"), out var dtMs))
                cfg.DoubleTapMs =
                    Hub.DoubleTapDetector.ClampWindowMs(dtMs);

            return cfg;
        }
    }
}
