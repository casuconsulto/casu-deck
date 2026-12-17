using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

namespace Laplaya.Core.Hub
{
    // ui state restore (oz dec 16 2026 21:32 cst: remember
    // last state before update, restore after, everything
    // ideally). the shell captures what is open + where +
    // the drafts/filters inside, continuously (debounced on
    // the status poll) and force-flushed before quit/update,
    // into cache_dir/casu-deck-ui-state.json; the next launch
    // reopens it. pure model + serialization + atomic write
    // here; MainWindow.Restore supplies live values and does
    // the reopening. transient surfaces (palette, dialogue
    // cards, toasts) are deliberately absent: the daemon
    // re-presents pending approvals itself. pin/topmost,
    // eq_json, spectrum_mode and viz343 options already
    // persist in the ini -- not duplicated here.
    public sealed class UiSnapshot
    {
        public const string FileName = "casu-deck-ui-state.json";
        public const int CurrentSchema = 1;
        // older than this is a different session's life, not
        // a restart: refuse rather than resurrect it
        public static readonly TimeSpan MaxAge =
            TimeSpan.FromDays(7);

        public int Schema { get; set; } = CurrentSchema;
        public DateTimeOffset SavedAt { get; set; }
        public bool BarVisible { get; set; } = true;
        public bool QueueOpen { get; set; }
        public string QueueFilter { get; set; } = "";
        public List<WindowGeom> Windows { get; set; } =
            new List<WindowGeom>();
        // library window tab: true = playlists tab active
        public bool LibraryPlaylists { get; set; }
        public string SearchQuery { get; set; } = "";
        public IrcSnapshot Irc { get; set; } = new IrcSnapshot();
        public PromptSnapshot Prompt { get; set; } =
            new PromptSnapshot();

        public sealed class WindowGeom
        {
            // search|library|pond|eq|viz:<mode>|cheatsheet|
            // options|logs|approvals|audit|prompt|irc
            public string Key { get; set; } = "";
            public double Left { get; set; }
            public double Top { get; set; }
            public double Width { get; set; }
            public double Height { get; set; }
        }

        public sealed class IrcSnapshot
        {
            public bool Open { get; set; }
            public bool PopOut { get; set; }
            public string Selected { get; set; } = "";
            public string Draft { get; set; } = "";
        }

        public sealed class PromptSnapshot
        {
            public bool Open { get; set; }
            public string Draft { get; set; } = "";
            public int SelStart { get; set; }
            public int SelLength { get; set; }
        }

        public string ToJson() => ToJson(includeSavedAt: true);

        // change signature for the debounced writer: same
        // json minus saved_at, so a poll that changed
        // nothing writes nothing
        public string Signature() => ToJson(includeSavedAt: false);

        private string ToJson(bool includeSavedAt)
        {
            var windows = new JsonArray();
            foreach (var w in Windows)
            {
                windows.Add(new JsonObject
                {
                    ["key"] = w.Key,
                    ["left"] = w.Left,
                    ["top"] = w.Top,
                    ["width"] = w.Width,
                    ["height"] = w.Height,
                });
            }
            var obj = new JsonObject
            {
                ["schema"] = Schema,
                ["bar_visible"] = BarVisible,
                ["queue_open"] = QueueOpen,
                ["queue_filter"] = QueueFilter,
                ["windows"] = windows,
                ["library_playlists"] = LibraryPlaylists,
                ["search_query"] = SearchQuery,
                ["irc"] = new JsonObject
                {
                    ["open"] = Irc.Open,
                    ["pop_out"] = Irc.PopOut,
                    ["selected"] = Irc.Selected,
                    ["draft"] = Irc.Draft,
                },
                ["prompt"] = new JsonObject
                {
                    ["open"] = Prompt.Open,
                    ["draft"] = Prompt.Draft,
                    ["sel_start"] = Prompt.SelStart,
                    ["sel_length"] = Prompt.SelLength,
                },
            };
            if (includeSavedAt)
                obj["saved_at"] = ShellState.Stamp(SavedAt);
            // relaxed escaping, same eyeball-the-cache-dir
            // reasoning as ShellState: drafts stay readable
            return obj.ToJsonString(new JsonSerializerOptions
            {
                Encoder = JavaScriptEncoder
                    .UnsafeRelaxedJsonEscaping,
                TypeInfoResolver = new System.Text.Json
                    .Serialization.Metadata
                    .DefaultJsonTypeInfoResolver(),
            });
        }

        // parse + validate. null + reason on corrupt json,
        // a future schema (newer build wrote it; guessing
        // at its shape helps nobody), or stale (>7d).
        // schema absent/0 = pre-versioning shape: migrate
        // (missing fields take defaults, saved_at = now
        // when absent) instead of refusing.
        public static UiSnapshot? TryParse(string json,
            DateTimeOffset now, out string reason)
        {
            reason = "";
            JsonObject? node;
            try
            {
                node = JsonNode.Parse(json) as JsonObject;
            }
            catch (Exception ex)
            {
                reason = "corrupt: " + ex.Message;
                return null;
            }
            if (node == null)
            {
                reason = "corrupt: not a json object";
                return null;
            }

            int schema = 0;
            if (node["schema"] != null)
            {
                try { schema = node["schema"]!.GetValue<int>(); }
                catch
                {
                    reason = "corrupt: schema is not a number";
                    return null;
                }
            }
            if (schema > CurrentSchema)
            {
                reason = "future schema " + schema +
                    " (this build reads <= " + CurrentSchema +
                    "); leaving it for the newer build";
                return null;
            }
            if (schema < 0)
            {
                reason = "corrupt: negative schema " + schema;
                return null;
            }

            var savedAt = now;
            var savedRaw = Str(node, "saved_at");
            if (savedRaw != "")
            {
                if (!DateTimeOffset.TryParse(savedRaw,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind,
                        out savedAt))
                {
                    reason = "corrupt: saved_at '" + savedRaw +
                        "' is not a timestamp";
                    return null;
                }
                if (now - savedAt > MaxAge)
                {
                    reason = "stale: saved " +
                        ShellState.Stamp(savedAt) + " (" +
                        (now - savedAt).TotalDays.ToString(
                            "0.0", CultureInfo.InvariantCulture) +
                        "d ago, limit 7d)";
                    return null;
                }
            }
            else if (schema >= 1)
            {
                reason = "corrupt: schema " + schema +
                    " without saved_at";
                return null;
            }

            var snap = new UiSnapshot
            {
                Schema = CurrentSchema,
                SavedAt = savedAt,
                BarVisible = Bool(node, "bar_visible", true),
                QueueOpen = Bool(node, "queue_open", false),
                QueueFilter = Str(node, "queue_filter"),
                LibraryPlaylists = Bool(node,
                    "library_playlists", false),
                SearchQuery = Str(node, "search_query"),
            };
            if (node["windows"] is JsonArray windows)
            {
                foreach (var item in windows)
                {
                    if (item is not JsonObject w) continue;
                    var key = Str(w, "key");
                    if (key == "") continue;
                    snap.Windows.Add(new WindowGeom
                    {
                        Key = key,
                        Left = Num(w, "left"),
                        Top = Num(w, "top"),
                        Width = Num(w, "width"),
                        Height = Num(w, "height"),
                    });
                }
            }
            if (node["irc"] is JsonObject irc)
            {
                snap.Irc = new IrcSnapshot
                {
                    Open = Bool(irc, "open", false),
                    PopOut = Bool(irc, "pop_out", false),
                    Selected = Str(irc, "selected"),
                    Draft = Str(irc, "draft"),
                };
            }
            if (node["prompt"] is JsonObject prompt)
            {
                snap.Prompt = new PromptSnapshot
                {
                    Open = Bool(prompt, "open", false),
                    Draft = Str(prompt, "draft"),
                    SelStart = Math.Max(0,
                        (int)Num(prompt, "sel_start")),
                    SelLength = Math.Max(0,
                        (int)Num(prompt, "sel_length")),
                };
            }
            return snap;
        }

        // load from cache_dir; missing file is a reason,
        // not an error (first run, restore just switched on)
        public static UiSnapshot? TryLoad(string cacheDir,
            DateTimeOffset now, out string reason)
        {
            var path = Path.Combine(cacheDir, FileName);
            string json;
            try
            {
                if (!File.Exists(path))
                {
                    reason = "no saved ui state";
                    return null;
                }
                json = File.ReadAllText(path);
            }
            catch (Exception ex)
            {
                reason = "unreadable: " + ex.Message;
                return null;
            }
            return TryParse(json, now, out reason);
        }

        private static string Str(JsonObject node, string key)
        {
            try { return node[key]?.GetValue<string>() ?? ""; }
            catch { return ""; }
        }

        private static bool Bool(JsonObject node, string key,
            bool fallback)
        {
            try
            {
                return node[key]?.GetValue<bool>() ?? fallback;
            }
            catch { return fallback; }
        }

        private static double Num(JsonObject node, string key)
        {
            try
            {
                var v = node[key]?.GetValue<double>() ?? 0;
                return double.IsFinite(v) ? v : 0;
            }
            catch { return 0; }
        }

        // atomic write into cache_dir: unique tmp + rename
        // with retry, mirroring ShellState.WriteAtomic
        // (update overlap runs two shells briefly; a shared
        // tmp name locked -- oz dec 16 2026 16:15/16:39).
        // returns the written path.
        public static string WriteAtomic(string cacheDir,
            UiSnapshot snapshot)
        {
            Directory.CreateDirectory(cacheDir);
            var path = Path.Combine(cacheDir, FileName);
            var tmp = path + "." + Environment.ProcessId +
                "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(tmp, snapshot.ToJson());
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
