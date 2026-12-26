using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Laplaya.Core.Hub
{
    // la.logia slice 3 viewer logic (oz dec 26 2026):
    // pure entry parse / filter / crash-banner /
    // export rules, test-pinned in core; the module
    // window is rendering + the sink query only.
    // level is shape + label, never color alone.
    public sealed class LogiaEntry
    {
        public long Seq;
        public string Ts = "";
        public string Level = "info";
        public string Kind = "";
        public string Component = "";
        public string Module = "";
        public string Message = "";
        public string Raw = "";
        public string FieldsJson = "";
        public string ObjectsJson = "";
        public string ExceptionJson = "";
        public string CorrelationId = "";

        public string SourceLabel =>
            Module.Length > 0 ? Module : Component;

        public static LogiaEntry? Parse(string line)
        {
            if (string.IsNullOrWhiteSpace(line))
                return null;
            try
            {
                var o = JsonNode.Parse(line) as JsonObject;
                if (o == null) return null;
                var src = o["source"] as JsonObject;
                long seq = 0;
                try { seq = o["seq"]?.GetValue<long>() ?? 0; }
                catch { }
                return new LogiaEntry
                {
                    Seq = seq,
                    Ts = Str(o["ts"]),
                    Level = Str(o["level"], "info"),
                    Kind = Str(o["kind"]),
                    Component = Str(src?["component"]),
                    Module = Str(src?["module"]),
                    Message = Str(o["message"]),
                    Raw = line.Trim(),
                    FieldsJson = o["fields"]?.ToJsonString() ?? "",
                    ObjectsJson = o["objects"]?.ToJsonString() ?? "",
                    ExceptionJson =
                        o["exception"]?.ToJsonString() ?? "",
                    CorrelationId = Str(o["correlation_id"]),
                };
            }
            catch { return null; }
        }

        private static string Str(JsonNode? n,
            string fallback = "")
        {
            try { return n?.GetValue<string>() ?? fallback; }
            catch { return n?.ToString() ?? fallback; }
        }

        public string RowText() =>
            "#" + Seq + " " + Ts + " " +
            LogiaViewer.LevelShape(Level) + " [" +
            Level + "] " + SourceLabel + " " +
            Kind + " " + Message;

        public string DetailText()
        {
            var sb = new StringBuilder(RowText());
            if (CorrelationId.Length > 0)
                sb.Append("\ncorrelation_id: ")
                    .Append(CorrelationId);
            if (FieldsJson.Length > 0)
                sb.Append("\nfields: ").Append(FieldsJson);
            if (ObjectsJson.Length > 0)
                sb.Append("\nobjects: ").Append(ObjectsJson);
            if (ExceptionJson.Length > 0)
                sb.Append("\nexception: ")
                    .Append(ExceptionJson);
            return sb.ToString();
        }
    }

    public sealed class LogiaFilter
    {
        // pane: all | shell | daemon | supervisor |
        // module:<id>
        public string Pane = "all";
        public string LevelFloor = "debug";
        public string Module = "";
        public string Kind = "";
        public string Text = "";
        public bool Regex;
        public bool ErrorsOnly;

        public bool Matches(LogiaEntry e)
        {
            if (Pane.StartsWith("module:",
                    StringComparison.Ordinal))
            {
                if (!string.Equals(e.Module,
                        Pane.Substring(7),
                        StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            else if (Pane != "all" && Pane.Length > 0 &&
                !string.Equals(e.Component, Pane,
                    StringComparison.OrdinalIgnoreCase) &&
                // legacy shell lines land component=wpf
                !(Pane == "shell" &&
                    e.Component == "wpf"))
                return false;
            if (ErrorsOnly &&
                LogiaViewer.LevelRank(e.Level) <
                    LogiaViewer.LevelRank("error"))
                return false;
            if (LogiaViewer.LevelRank(e.Level) <
                LogiaViewer.LevelRank(LevelFloor))
                return false;
            if (Module.Length > 0 &&
                e.SourceLabel.IndexOf(Module,
                    StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            if (Kind.Length > 0 &&
                e.Kind.IndexOf(Kind,
                    StringComparison.OrdinalIgnoreCase) < 0)
                return false;
            if (Text.Length > 0)
            {
                var hay = e.RowText();
                if (Regex)
                {
                    try
                    {
                        if (!System.Text.RegularExpressions
                                .Regex.IsMatch(hay, Text,
                                    RegexOptions.IgnoreCase))
                            return false;
                    }
                    catch
                    {
                        // bad regex matches nothing,
                        // named in the status line by
                        // the window, never a crash
                        return false;
                    }
                }
                else if (hay.IndexOf(Text,
                        StringComparison
                            .OrdinalIgnoreCase) < 0)
                    return false;
            }
            return true;
        }
    }

    public sealed class LogiaCrashBannerItem
    {
        public LogiaEntry Entry = new LogiaEntry();
        public string DumpName = "";
        public int RelaunchCount;
        public string Label = "";
    }

    public static class LogiaViewer
    {
        public static int LevelRank(string level) =>
            (level ?? "").ToLowerInvariant() switch
            {
                "debug" => 0,
                "info" => 1,
                "warn" => 2,
                "error" => 3,
                "fatal" => 4,
                _ => 1,
            };

        // shape beside the label: protanomaly-safe,
        // level never rides color alone
        public static string LevelShape(string level) =>
            (level ?? "").ToLowerInvariant() switch
            {
                "debug" => "·",
                "info" => "○",
                "warn" => "▲",
                "error" => "■",
                "fatal" => "✕",
                _ => "○",
            };

        private static readonly Regex DumpRe =
            new Regex(@"[\w.\-]+\.dmp",
                RegexOptions.IgnoreCase);
        private static readonly Regex RelaunchRe =
            new Regex(@"relaunch\w*\s+(\d+)\s*/",
                RegexOptions.IgnoreCase);

        // crash banner membership: native crash /
        // watchdog relaunch / unclean boot / fatal.
        // dismissed seqs persisted by the window;
        // banner shows newest first, capped.
        public static List<LogiaCrashBannerItem>
            CrashBanner(IEnumerable<LogiaEntry> entries,
                ISet<long> dismissed, int cap = 5)
        {
            var hits = new List<LogiaCrashBannerItem>();
            foreach (var e in entries)
            {
                if (dismissed.Contains(e.Seq)) continue;
                var m = e.Message ?? "";
                var isCrash =
                    e.Level == "fatal" ||
                    e.Kind.Contains("crash") ||
                    e.Kind.Contains("unclean") ||
                    m.IndexOf("watchdog: relaunched",
                        StringComparison
                            .OrdinalIgnoreCase) >= 0 ||
                    m.IndexOf("previous-unclean",
                        StringComparison
                            .OrdinalIgnoreCase) >= 0 ||
                    m.IndexOf("native crash",
                        StringComparison
                            .OrdinalIgnoreCase) >= 0 ||
                    DumpRe.IsMatch(m);
                if (!isCrash) continue;
                var item = new LogiaCrashBannerItem
                {
                    Entry = e,
                    DumpName = DumpRe.Match(m).Value,
                };
                var rm = RelaunchRe.Match(m);
                if (rm.Success)
                    int.TryParse(rm.Groups[1].Value,
                        out item.RelaunchCount);
                item.Label = e.Ts + " " +
                    LevelShape(e.Level) + " [" + e.Level +
                    "] " + e.SourceLabel + ": " + m +
                    (item.DumpName.Length > 0
                        ? " · dump " + item.DumpName : "") +
                    (item.RelaunchCount > 0
                        ? " · relaunch " +
                            item.RelaunchCount : "");
                hits.Add(item);
            }
            hits.Reverse();
            if (hits.Count > cap)
                hits.RemoveRange(cap, hits.Count - cap);
            return hits;
        }

        // source panes: fixed components plus every
        // module seen, sorted
        public static List<string> Panes(
            IEnumerable<LogiaEntry> entries)
        {
            var panes = new List<string>
            {
                "all", "shell", "daemon", "supervisor",
            };
            foreach (var mod in entries
                .Select(e => e.Module)
                .Where(m => m.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(m => m,
                    StringComparer.OrdinalIgnoreCase))
                panes.Add("module:" + mod);
            return panes;
        }

        // logia-query verb response (daemon local
        // protocol): {ok, entries[], next_cursor,
        // resync, truncated}. the viewer queries
        // through the sink; it never opens the store.
        // null = no entries array (older daemon that
        // answered the unknown verb with a plain ok,
        // or a malformed reply) -- the window names
        // that instead of showing an empty log.
        public static List<LogiaEntry>?
            ParseQueryResponse(string? rawJson)
        {
            if (string.IsNullOrWhiteSpace(rawJson))
                return null;
            try
            {
                var o = JsonNode.Parse(rawJson)
                    as JsonObject;
                if (o?["entries"] is not JsonArray arr)
                    return null;
                var entries = new List<LogiaEntry>();
                foreach (var node in arr)
                {
                    var e = LogiaEntry.Parse(
                        node?.ToJsonString() ?? "");
                    if (e != null) entries.Add(e);
                }
                return entries;
            }
            catch { return null; }
        }

        public static string ExportJsonl(
            IEnumerable<LogiaEntry> entries) =>
            string.Join("\n",
                entries.Select(e => e.Raw)) + "\n";

        public static string ExportText(
            IEnumerable<LogiaEntry> entries) =>
            string.Join("\n",
                entries.Select(e => e.RowText())) + "\n";

        // dismissed-seq persistence shape (json array
        // of seqs in cache/logia/banner-dismissed.json)
        public static string DismissedToJson(
            IEnumerable<long> seqs) =>
            "[" + string.Join(",",
                seqs.OrderBy(s => s)) + "]";

        public static HashSet<long> DismissedFromJson(
            string? json)
        {
            var set = new HashSet<long>();
            if (string.IsNullOrWhiteSpace(json))
                return set;
            try
            {
                var arr = JsonNode.Parse(json) as JsonArray;
                if (arr == null) return set;
                foreach (var n in arr)
                {
                    try { set.Add(n!.GetValue<long>()); }
                    catch { }
                }
            }
            catch { }
            return set;
        }
    }

    // follow-tail: scrolling up pauses; new errors
    // while paused count into the badge; resuming
    // clears it. pure state, window feeds it.
    public sealed class LogiaFollowTail
    {
        public bool Following { get; private set; } = true;
        public int PausedNewErrors { get; private set; }

        public void OnScroll(bool atBottom)
        {
            Following = atBottom;
            if (atBottom) PausedNewErrors = 0;
        }

        public void OnNewEntries(
            IEnumerable<LogiaEntry> fresh)
        {
            if (Following) return;
            PausedNewErrors += fresh.Count(e =>
                LogiaViewer.LevelRank(e.Level) >=
                    LogiaViewer.LevelRank("error"));
        }

        public string BadgeText() =>
            Following ? "following tail"
                : PausedNewErrors > 0
                    ? "paused · " + PausedNewErrors +
                        " new errors"
                    : "paused";
    }
}
