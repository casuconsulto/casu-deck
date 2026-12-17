using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Laplaya.Core
{
    // merged log viewer model (oz dec 14 2026: "visible logs
    // pull up from player track what's going on"). pure parse/
    // classify/filter here; the window does file tailing.
    // sources: daemon (cache laplaya-daemon.log, utc stamps),
    // wpf (beside exe, local stamps), stderr (daemon stdout/
    // stderr capture -- panics land here), boots (jsonl boot/
    // exit/duplicate markers from the daemon lifecycle log).
    public sealed class LogLine
    {
        public string Source { get; set; } = "";   // daemon|wpf|stderr|boots
        public DateTimeOffset? At { get; set; }
        public string Text { get; set; } = "";     // message, stamp stripped
        public string Raw { get; set; } = "";      // original line
        public string Level { get; set; } = "info"; // info|warn|error|boot
        public bool IsBootMarker => Level == "boot";

        // long json payloads summarize to shape+counts in
        // the tail (oz dec 16 23:09 cst raw wall); copy
        // still carries Raw via CopyText.
        public string Display =>
            (At?.ToLocalTime().ToString("HH:mm:ss") ?? "--:--:--") +
            " [" + Source + "] " +
            (Text.Length > 200 ? JsonView.Summarize(Text) : Text);

        public string CopyText =>
            (At?.ToLocalTime().ToString("HH:mm:ss") ?? "--:--:--") +
            " [" + Source + "] " + Text;
    }

    public static class LogLines
    {
        // daemon: [2026-12-14T18:01:56.000Z] msg
        private static readonly Regex DaemonStamp = new Regex(
            @"^\[(\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?Z)\]\s?(.*)$",
            RegexOptions.Compiled);
        // retired ps1 daemon: 2026-12-14 11:09:09 msg (local,
        // no brackets -- oz dec 14 log paste showed --:--:--
        // for 2997 lines because this shape never parsed)
        private static readonly Regex LegacyStamp = new Regex(
            @"^(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})\s+(.*)$",
            RegexOptions.Compiled);
        // wpf: [2026-12-14 12:01:56] msg (local)
        private static readonly Regex WpfStamp = new Regex(
            @"^\[(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2})\]\s?(.*)$",
            RegexOptions.Compiled);

        private static readonly string[] BootNeedles =
        {
            "boot:", "exit: daemon", "duplicate spawn",
            "previous daemon", "spawned daemon", "daemon exited",
            "daemon killed", "daemon stopped", "daemon restarted",
            "kill player", "respawn", "backing off respawn",
            "laplaya-wpf starting", "laplaya-wpf exiting",
            "casu-deck starting", "casu-deck exiting",
            "retired daemon", "status transition:", "auth:",
        };

        public static LogLine Parse(string source, string raw)
        {
            var line = new LogLine { Source = source, Raw = raw ?? "" };
            var text = (raw ?? "").TrimEnd('\r', '\n');
            var m = DaemonStamp.Match(text);
            if (m.Success &&
                DateTimeOffset.TryParse(m.Groups[1].Value,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var dto))
            {
                line.At = dto;
                text = m.Groups[2].Value;
            }
            else if ((m = LegacyStamp.Match(text)).Success &&
                DateTime.TryParseExact(m.Groups[1].Value,
                    "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var legacy))
            {
                line.At = new DateTimeOffset(legacy,
                    TimeZoneInfo.Local.GetUtcOffset(legacy));
                text = m.Groups[2].Value;
            }
            else if ((m = WpfStamp.Match(text)).Success &&
                DateTime.TryParseExact(m.Groups[1].Value,
                    "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var local))
            {
                line.At = new DateTimeOffset(local,
                    TimeZoneInfo.Local.GetUtcOffset(local));
                text = m.Groups[2].Value;
            }
            line.Text = text;
            line.Level = Classify(source, text);
            return line;
        }

        public static string Classify(string source, string text)
        {
            var t = (text ?? "").ToLowerInvariant();
            if (source == "boots") return "boot";
            foreach (var n in BootNeedles)
                if (t.Contains(n)) return "boot";
            if (t.Contains("panic") || t.Contains("error") ||
                t.Contains("failed") || t.Contains("unreachable") ||
                t.Contains("exception") || t.Contains("timed out") ||
                t.Contains("401"))
                return "error";
            if (t.Contains("warn") || t.Contains("backing off") ||
                t.Contains("busy") || t.Contains("stale") ||
                t.Contains("retry"))
                return "warn";
            return "info";
        }

        // boots jsonl -> one loud marker line
        public static LogLine ParseBootEvent(string raw)
        {
            string Get(string key)
            {
                var m = Regex.Match(raw ?? "",
                    "\"" + key + "\"\\s*:\\s*\"([^\"]*)\"");
                return m.Success ? m.Groups[1].Value : "";
            }
            string Num(string key)
            {
                var m = Regex.Match(raw ?? "",
                    "\"" + key + "\"\\s*:\\s*(\\d+)");
                return m.Success ? m.Groups[1].Value : "";
            }
            var ev = Get("event");
            var text = ev switch
            {
                "boot" => "== daemon boot " + Get("boot_id") +
                    " pid " + Num("pid") + " reason=" + Get("reason") +
                    " spawned_by=" + Get("spawned_by") + " ==",
                "exit" => "== daemon exit " + Get("boot_id") +
                    " reason=" + Get("exit_reason") +
                    " uptime=" + Num("uptime_secs") + "s ==",
                "duplicate-spawn" => "== duplicate daemon spawn refused " +
                    "(already running) reason=" + Get("reason") +
                    " spawned_by=" + Get("spawned_by") + " ==",
                "previous-unclean" => "== previous daemon " + Get("boot_id") +
                    " died uncleanly (crash/kill/power) ==",
                _ => "== daemon " + ev + " " + Get("boot_id") + " ==",
            };
            var line = new LogLine
            {
                Source = "boots", Raw = raw ?? "", Text = text,
                Level = "boot",
            };
            if (DateTimeOffset.TryParse(Get("at"),
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal, out var dto))
                line.At = dto;
            return line;
        }

        // level filter: all|boot|warn+|error ; search is
        // case-insensitive substring over display text.
        public static bool Matches(LogLine line, string levelFilter,
            string? search)
        {
            bool levelOk = (levelFilter ?? "all") switch
            {
                "boot" => line.Level == "boot",
                "error" => line.Level == "error" || line.Level == "boot",
                "warn" => line.Level != "info",
                _ => true,
            };
            if (!levelOk) return false;
            if (string.IsNullOrWhiteSpace(search)) return true;
            return line.Display.IndexOf(search.Trim(),
                StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // merge sources by timestamp; unstamped lines keep
        // arrival order after stamped peers (stable sort).
        public static List<LogLine> Merge(IEnumerable<LogLine> lines)
        {
            var list = new List<LogLine>(lines);
            var indexed = new List<(LogLine Line, int I)>();
            for (int i = 0; i < list.Count; i++) indexed.Add((list[i], i));
            indexed.Sort((a, b) =>
            {
                var at = a.Line.At ?? DateTimeOffset.MaxValue;
                var bt = b.Line.At ?? DateTimeOffset.MaxValue;
                int c = at.CompareTo(bt);
                return c != 0 ? c : a.I.CompareTo(b.I);
            });
            var outLines = new List<LogLine>(list.Count);
            foreach (var x in indexed) outLines.Add(x.Line);
            return outLines;
        }
    }
}
