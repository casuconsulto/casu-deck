using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace Laplaya.Core
{
    // shell state file for remote diagnostics (oz dec 16 2026
    // ~00:28 cst: query errors remotely without describing).
    // the wpf shell writes cache_dir/casu-deck-shell.json on
    // startup, hotkey rebind, and ~60s (throttled status
    // poll); the go daemon reads it for its __diagnostics
    // shell section and tails wpf_log_path / update_log_path.
    // the daemon never echoes the log paths back (they carry
    // the windows user name) and treats a missing/stale file
    // as data (present:false / stale:true), never an error --
    // so this writer's only job is: current, complete, atomic.
    // pure model + serialization + atomic write here; the
    // shell (MainWindow) supplies live values.
    public sealed class ShellState
    {
        public const string FileName = "casu-deck-shell.json";

        // shell's own informational version stamp
        // (per-artifact versioning). Build is legacy-named
        // feed snapshot (watchdog/old daemon compat);
        // ComponentBuild is the shell's own counter.
        // diagnostics presents snapshot + component_build,
        // never the snapshot as the shell's build.
        public string Version { get; set; } = "";
        public int Build { get; set; }
        public int ComponentBuild { get; set; }
        public int Pid { get; set; }
        public DateTimeOffset StartedAt { get; set; }
        public DateTimeOffset UpdatedAt { get; set; }
        public int HotkeysRegistered { get; set; }
        public int HotkeysTotal { get; set; }
        public List<string> HotkeyFailures { get; set; } =
            new List<string>();
        // resolved binds (slug/action/display) after ini
        // overrides: counts + failures alone cannot answer
        // "what chord is sem-lay on" when a press does
        // nothing (oz dec 27 2026 la.lay).
        public List<BindEntry> Binds { get; set; } =
            new List<BindEntry>();

        public sealed class BindEntry
        {
            public string Slug { get; set; } = "";
            public string Action { get; set; } = "";
            public string Display { get; set; } = "";
        }
        public bool UpdatesEnabled { get; set; } = true;
        // running | exiting. the daemon shell watchdog
        // (oz dec 16 23:40 cst: shell died, no tray, daemon
        // alive) relaunches a shell whose heartbeat went
        // stale -- but never one that exited on purpose
        // (tray quit, update handoff), so clean exit writes
        // state=exiting synchronously. "" (old builds) reads
        // as running.
        public string State { get; set; } = "running";
        // why the shell is exiting (supervisor slice 1,
        // dec 27 2026): "quit" tray/menu quit (ui only),
        // "kill" ctrl+alt+win+x (daemon too), "handoff"
        // update/restart successor expected. "" while
        // running and on pre-supervisor builds. The
        // supervisor distinguishes tray-quit (desired
        // stopped, never resurrect) from handoff
        // (desired stays running; successor death
        // relaunches) on this field alone.
        public string ExitReason { get; set; } = "";
        // supervised (cutover dec 28 2026):
        // casu-supervisor owns lifecycle + daemon
        // autolaunch -- spawned with CASU_SUPERVISOR=1
        // or adopted in-process. the shell tray stays
        // either way; absent on pre-cutover builds.
        public bool Supervised { get; set; }
        // tray_present (tray restore dec 28 2026): the
        // shell always keeps its tray (declared items,
        // badge, icon); the supervisor tray is
        // rescue-only and hides while this heartbeat
        // reports tray_present=true with the shell
        // running. absent (pre-restore builds) reads
        // false, so the supervisor tray stays up.
        public bool TrayPresent { get; set; }
        // installed exe path, for the watchdog relaunch.
        // daemon never echoes it in diagnostics (user name).
        public string ExePath { get; set; } = "";
        public string WpfLogPath { get; set; } = "";
        public string UpdateLogPath { get; set; } = "";
        // passkey provider diagnostics (oz dec 18 2026
        // 13:16 cst: bitwarden still absent from picker on
        // build 201 attachment-any, windows 26100). the
        // picker question is unanswerable remotely without:
        // windows build+ubr (plugin providers need
        // 26100.6725+ / 26200.6725+), webauthn api version,
        // and which plugin authenticators windows has
        // registered/enabled (HKLM\SOFTWARE\Microsoft\FIDO).
        // names+enabled only, never credential material.
        public string WindowsBuild { get; set; } = "";
        public int WindowsUbr { get; set; }
        public int WebAuthnApi { get; set; }
        public List<string> PasskeyPlugins { get; set; } =
            new List<string>();
        // hot-swap tier 2 module generations (oz go dec
        // 19 2026): id/version/generation/state/source +
        // zombie generations + last error, so diagnostics
        // can name the running module generation (or the
        // leak) without describing. no paths: source is a
        // label (modules_dir|bundled|last-good).
        public List<ModuleStateEntry> Modules { get; set; } =
            new List<ModuleStateEntry>();

        public sealed class ModuleStateEntry
        {
            public string Id { get; set; } = "";
            public string Version { get; set; } = "";
            // module's own build counter + history pointer
            public int Build { get; set; }
            public string HistoryUrl { get; set; } = "";
            public int Generation { get; set; }
            public string State { get; set; } = "";
            public string Source { get; set; } = "";
            public string LastError { get; set; } = "";
            public List<int> ZombieGenerations { get; set; } =
                new List<int>();
            // declared sidecar dependencies (contract
            // v16) + supervised state, so diagnostics
            // names a down/restarting brain without
            // describing. no paths, no args.
            public List<DependencyEntry> Dependencies
                { get; set; } =
                new List<DependencyEntry>();
            // overlay elements registered for la.lay
            // (contract v17), element ids only.
            public List<string> OverlayElements
                { get; set; } = new List<string>();
            // declared surfaces (contract v20),
            // surface ids only.
            public List<string> Surfaces
                { get; set; } = new List<string>();
        }

        public sealed class DependencyEntry
        {
            public string Id { get; set; } = "";
            public string State { get; set; } = "";
            public int Pid { get; set; }
            public int Restarts { get; set; }
            public int? LastExitCode { get; set; }
            public string LastError { get; set; } = "";
        }

        // daemon timestamps are rfc3339 utc with millis; match
        // so one parser serves every surface.
        public static string Stamp(DateTimeOffset at) =>
            at.ToUniversalTime().ToString(
                "yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

        public string ToJson()
        {
            var failures = new JsonArray();
            foreach (var f in HotkeyFailures) failures.Add(f);
            var binds = new JsonArray();
            foreach (var b in Binds)
                binds.Add(new JsonObject
                {
                    ["slug"] = b.Slug,
                    ["action"] = b.Action,
                    ["display"] = b.Display,
                });
            var plugins = new JsonArray();
            foreach (var f in PasskeyPlugins) plugins.Add(f);
            var modules = new JsonArray();
            foreach (var m in Modules)
            {
                var zombies = new JsonArray();
                foreach (var z in m.ZombieGenerations)
                    zombies.Add(z);
                var overlay = new JsonArray();
                foreach (var e in m.OverlayElements)
                    overlay.Add(e);
                var surfaces = new JsonArray();
                foreach (var e in m.Surfaces)
                    surfaces.Add(e);
                var deps = new JsonArray();
                foreach (var d in m.Dependencies)
                    deps.Add(new JsonObject
                    {
                        ["id"] = d.Id,
                        ["state"] = d.State,
                        ["pid"] = d.Pid,
                        ["restarts"] = d.Restarts,
                        ["last_exit_code"] =
                            d.LastExitCode.HasValue
                                ? JsonValue.Create(
                                    d.LastExitCode.Value)
                                : null,
                        ["last_error"] = d.LastError,
                    });
                modules.Add(new JsonObject
                {
                    ["id"] = m.Id,
                    ["version"] = m.Version,
                    ["build"] = m.Build,
                    ["history_url"] = m.HistoryUrl,
                    ["generation"] = m.Generation,
                    ["state"] = m.State,
                    ["source"] = m.Source,
                    ["last_error"] = m.LastError,
                    ["zombie_generations"] = zombies,
                    ["dependencies"] = deps,
                    ["overlay_elements"] = overlay,
                    ["surfaces"] = surfaces,
                });
            }
            var obj = new JsonObject
            {
                ["version"] = Version,
                ["build"] = Build,
                ["snapshot"] = Build,
                ["component_build"] = ComponentBuild,
                ["pid"] = Pid,
                ["started_at"] = Stamp(StartedAt),
                ["updated_at"] = Stamp(UpdatedAt),
                ["hotkeys_registered"] = HotkeysRegistered,
                ["hotkeys_total"] = HotkeysTotal,
                ["hotkey_failures"] = failures,
                ["binds"] = binds,
                ["updates_enabled"] = UpdatesEnabled,
                ["state"] = State,
                ["exit_reason"] = ExitReason,
                ["supervised"] = Supervised,
                ["tray_present"] = TrayPresent,
                ["exe_path"] = ExePath,
                ["wpf_log_path"] = WpfLogPath,
                ["update_log_path"] = UpdateLogPath,
                ["windows_build"] = WindowsBuild,
                ["windows_ubr"] = WindowsUbr,
                ["webauthn_api"] = WebAuthnApi,
                ["passkey_plugins"] = plugins,
                ["modules"] = modules,
            };
            // relaxed escaping: the default encoder writes
            // version "0.1.0\u002Bbuild.77" -- valid json, but
            // this file is meant to be eyeballed in the cache
            // dir when diagnostics itself is the question.
            return obj.ToJsonString(new JsonSerializerOptions
            {
                Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                TypeInfoResolver = new System.Text.Json.Serialization
                    .Metadata.DefaultJsonTypeInfoResolver(),
            });
        }

        // mirror of the daemon's parse, for round-trip tests
        // across the seam: what wpf writes is what go reads.
        public static ShellState? Parse(string json)
        {
            try
            {
                var node = JsonNode.Parse(json) as JsonObject;
                if (node == null) return null;
                string S(string key) =>
                    node[key]?.GetValue<string>() ?? "";
                int I(string key)
                {
                    var v = node[key];
                    if (v == null) return 0;
                    try { return v.GetValue<int>(); }
                    catch { return 0; }
                }
                DateTimeOffset T(string key) =>
                    DateTimeOffset.TryParse(S(key),
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind, out var at)
                        ? at : DateTimeOffset.MinValue;
                var state = new ShellState
                {
                    Version = S("version"),
                    Build = I("snapshot") > 0
                        ? I("snapshot") : I("build"),
                    ComponentBuild = I("component_build"),
                    Pid = I("pid"),
                    StartedAt = T("started_at"),
                    UpdatedAt = T("updated_at"),
                    HotkeysRegistered = I("hotkeys_registered"),
                    HotkeysTotal = I("hotkeys_total"),
                    UpdatesEnabled =
                        node["updates_enabled"]?.GetValue<bool>()
                        ?? true,
                    State = S("state") == "" ? "running" : S("state"),
                    ExitReason = S("exit_reason"),
                    Supervised =
                        node["supervised"]?.GetValue<bool>()
                        ?? false,
                    TrayPresent =
                        node["tray_present"]?.GetValue<bool>()
                        ?? false,
                    ExePath = S("exe_path"),
                    WpfLogPath = S("wpf_log_path"),
                    UpdateLogPath = S("update_log_path"),
                    WindowsBuild = S("windows_build"),
                    WindowsUbr = I("windows_ubr"),
                    WebAuthnApi = I("webauthn_api"),
                };
                if (node["hotkey_failures"] is JsonArray arr)
                    foreach (var item in arr)
                        if (item != null)
                            state.HotkeyFailures.Add(item.ToString());
                if (node["binds"] is JsonArray barr)
                    foreach (var item in barr)
                    {
                        if (item is not JsonObject bo)
                            continue;
                        string BS(string key) =>
                            bo[key]?.GetValue<string>()
                            ?? "";
                        state.Binds.Add(new BindEntry
                        {
                            Slug = BS("slug"),
                            Action = BS("action"),
                            Display = BS("display"),
                        });
                    }
                if (node["passkey_plugins"] is JsonArray parr)
                    foreach (var item in parr)
                        if (item != null)
                            state.PasskeyPlugins.Add(item.ToString());
                if (node["modules"] is JsonArray marr)
                    foreach (var item in marr)
                    {
                        if (item is not JsonObject mo) continue;
                        string MS(string key) =>
                            mo[key]?.GetValue<string>() ?? "";
                        var entry = new ModuleStateEntry
                        {
                            Id = MS("id"),
                            Version = MS("version"),
                            HistoryUrl = MS("history_url"),
                            State = MS("state"),
                            Source = MS("source"),
                            LastError = MS("last_error"),
                        };
                        try
                        {
                            entry.Build =
                                mo["build"]
                                    ?.GetValue<int>() ?? 0;
                        }
                        catch { }
                        try
                        {
                            entry.Generation =
                                mo["generation"]
                                    ?.GetValue<int>() ?? 0;
                        }
                        catch { }
                        if (mo["zombie_generations"]
                                is JsonArray zarr)
                            foreach (var z in zarr)
                            {
                                try
                                {
                                    entry.ZombieGenerations
                                        .Add(z!.GetValue<int>());
                                }
                                catch { }
                            }
                        if (mo["dependencies"]
                                is JsonArray darr)
                            foreach (var dnode in darr)
                            {
                                if (dnode is not
                                        JsonObject dob)
                                    continue;
                                string DS(string key) =>
                                    dob[key]
                                        ?.GetValue<string>()
                                        ?? "";
                                int DI(string key)
                                {
                                    try
                                    {
                                        return dob[key]
                                            ?.GetValue<int>()
                                            ?? 0;
                                    }
                                    catch { return 0; }
                                }
                                var dep =
                                    new DependencyEntry
                                    {
                                        Id = DS("id"),
                                        State =
                                            DS("state"),
                                        Pid = DI("pid"),
                                        Restarts =
                                            DI("restarts"),
                                        LastError =
                                            DS("last_error"),
                                    };
                                try
                                {
                                    dep.LastExitCode =
                                        dob["last_exit_code"]
                                            ?.GetValue<int>();
                                }
                                catch { }
                                entry.Dependencies
                                    .Add(dep);
                            }
                        if (mo["overlay_elements"]
                                is JsonArray oarr)
                            foreach (var o in oarr)
                                if (o != null)
                                    entry.OverlayElements
                                        .Add(o.ToString());
                        if (mo["surfaces"]
                                is JsonArray sarr)
                            foreach (var o in sarr)
                                if (o != null)
                                    entry.Surfaces
                                        .Add(o.ToString());
                        state.Modules.Add(entry);
                    }
                return state;
            }
            catch { return null; }
        }

        // atomic write into cache_dir: tmp + rename, rename
        // retried (windows: rename over a file the daemon has
        // open for a diagnostics read fails sharing-violation;
        // the read is brief, so a few retries land it). never
        // truncate-in-place -- a torn read parses as no shell.
        // returns the written path.
        public static string WriteAtomic(string cacheDir, ShellState state)
        {
            Directory.CreateDirectory(cacheDir);
            var path = Path.Combine(cacheDir, FileName);
            // unique tmp per write (pid+guid): update
            // overlap runs two shells briefly and a shared
            // pid tmp locked (oz dec 16 2026 16:15/16:39).
            var tmp = path + "." + state.Pid + "." +
                Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, state.ToJson());
                for (int i = 0; ; i++)
                {
                    try
                    {
                        File.Move(tmp, path, overwrite: true);
                        return path;
                    }
                    catch (Exception ex) when (
                        (ex is IOException ||
                         ex is UnauthorizedAccessException)
                        && i < 25)
                    {
                        Thread.Sleep(20);
                    }
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                }
                catch { /* orphan tmp is harmless */ }
            }
        }
    }
}
