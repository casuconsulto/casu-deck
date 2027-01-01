using System;
using System.Collections.Generic;
using CasuDeck.Contracts;

namespace CasuDeck.LaScreenshots
{
    // [screenshots] ownership declaration (oz
    // jan 1 2027 core-extraction step 8, contract
    // v24): la.screenshots claims the section
    // whole -- every row below, plus the written
    // paused/restore.json excluded keys. these
    // rows lived in core OptionsRegistry until
    // this move; label/group/kind/default/apply/
    // help/min/max are transcribed exactly, so
    // options rendering + config-set behavior is
    // frozen. base_url/token/token_file/
    // state_dir rows are declared here too: the
    // shell seam still consumes those raw values
    // (http + provisioning + token dir), but the
    // section's registry shape is the module's.
    // the host persists this declaration
    // (declared-settings.json) so the section
    // resolves while the generation is down.
    public static class ScreenshotsSettings
    {
        public static IReadOnlyList<
            ModuleConfigSectionDescriptor> Sections
            { get; } = new[]
        {
            new ModuleConfigSectionDescriptor
            {
                Section = "screenshots",
                ExcludedKeys = new[]
                {
                    new ModuleConfigExcludedKeyDescriptor
                    {
                        Key = "paused",
                        Reason = "written palette/tray " +
                            "pause toggle",
                    },
                    new ModuleConfigExcludedKeyDescriptor
                    {
                        Key = "restore.json",
                        Reason = "written la.screenshots " +
                            "restart-restore state " +
                            "(search window open/query/" +
                            "selection/scroll/geometry; " +
                            "restoring never uploads)",
                    },
                },
            },
        };

        private static ModuleSettingsRowDescriptor R(
            string key, string label, string kind,
            string def, string apply, string help,
            double? min = null, double? max = null) =>
            new ModuleSettingsRowDescriptor
            {
                Section = "screenshots",
                Key = key,
                Label = label,
                Group = "screenshots",
                Kind = kind,
                Default = def,
                Apply = apply,
                Help = help,
                Min = min,
                Max = max,
            };

        public static IReadOnlyList<
            ModuleSettingsRowDescriptor> Rows
            { get; } = new[]
        {
            R("enabled", "screenshots enabled",
                "bool", "true",
                "daemon-reload",
                "master switch"),
            R("base_url", "indexer base url",
                "text", "https://up.casuconsulto.click",
                "daemon-reload",
                "screenshot indexer base"),
            R("token", "indexer token",
                "secret", "",
                "restart",
                "provisioning, one-time: paste once and " +
                    "restart; dpapi-encrypted into the " +
                    "state dir and scrubbed from the ini. " +
                    "rotate = paste new token, restart"),
            R("token_file", "indexer token file",
                "text", "",
                "restart",
                "path to a plaintext token file; same " +
                    "dpapi+scrub (file deleted after " +
                    "provisioning)"),
            R("watch_dirs", "watch dirs",
                "text", "",
                "daemon-reload",
                "';'-separated, replaces defaults; " +
                    "empty = Pictures\\Screenshots plus " +
                    "Videos\\Captures when watch_captures"),
            R("watch_captures", "watch captures folder",
                "bool", "true",
                "daemon-reload",
                "also watch Videos\\Captures by default"),
            R("clipboard", "clipboard source",
                "bool", "false",
                "daemon-reload",
                "clipboard source (later slice; true " +
                    "today logs not-implemented)"),
            R("denylist_processes", "denylist processes",
                "text", "1Password*;Bitwarden*;KeePass*;LastPass*;Dashlane*;NordPass*",
                "daemon-reload",
                "';'-separated wildcards (* ?) on " +
                    "foreground process; no-wildcard = " +
                    "substring. present-but-empty clears " +
                    "the seed"),
            R("denylist_titles", "denylist titles",
                "text", "",
                "daemon-reload",
                "same as denylist_processes, on window " +
                    "titles"),
            R("privacy", "upload privacy",
                "text", "url",
                "daemon-reload",
                "upload privacy class"),
            R("ocr", "deck ocr",
                "bool", "true",
                "daemon-reload",
                "deck ocr if an engine exists (box " +
                    "transcribes regardless)"),
            R("search_limit", "search limit",
                "int", "50",
                "daemon-reload",
                "screenshot search result cap",
                1, 10000),
            R("backfill_recent_days", "backfill recent (days)",
                "int", "0",
                "daemon-reload",
                "0 = report existing unindexed pile in " +
                    "status only; >0 enqueues last-N-days " +
                    "unindexed on startup",
                0, 3650),
            R("copy_url", "copy url on upload",
                "bool", "true",
                "daemon-reload",
                "copy url on upload unless you copied " +
                    "other text since the shot; toast click " +
                    "always copies"),
            R("state_dir", "state dir",
                "text", "",
                "restart",
                "queue.json + mirror.json + " +
                    "indexer-token.dpapi; empty = " +
                    "<cache_dir>/casu-deck-screenshots"),
            R("max_attempts", "upload attempts",
                "int", "5",
                "daemon-reload",
                "upload retries (backoff) before " +
                    "parking",
                0, 100),
            R("retry_base_secs", "retry base (secs)",
                "int", "30",
                "daemon-reload",
                "upload retry backoff base",
                0, 86400),
            R("retry_max_secs", "retry cap (secs)",
                "int", "1800",
                "daemon-reload",
                "upload retry backoff cap",
                0, 86400),
            R("debounce_ms", "file-stable debounce (ms)",
                "int", "800",
                "daemon-reload",
                "file-size-stable window",
                0, 60000),
        };

        // resolve [screenshots] module-side: host-
        // lent section values (secret keys already
        // filtered shell-side) + env, with the
        // secret env names stripped so the token
        // value never enters the generation --
        // provisioning stays the shell seam, the
        // resolved config's token fields stay empty
        // by construction.
        public static ScreenshotConfig Resolve(
            IReadOnlyDictionary<string, string> values,
            Func<string, string?>? env = null)
        {
            env ??= Environment.GetEnvironmentVariable;
            return ScreenshotConfigResolver.Resolve(
                values,
                name => name ==
                        "LAPLAYA_SCREENSHOTS_TOKEN" ||
                    name ==
                        "LAPLAYA_SCREENSHOTS_TOKEN_FILE"
                    ? null
                    : env(name));
        }
    }
}
