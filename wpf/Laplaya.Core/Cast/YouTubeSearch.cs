using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Laplaya.Core.Cast
{
    // minimal youtube search for the cast popout (oz dec
    // 18): parse ytInitialData out of the public results
    // page, no api key. pure here, shell does the fetch
    // on demand only (enter/button, never on open) and
    // lazy-loads thumbnails for realized rows only.
    // a consent/block page parses to zero results; the
    // shell says so instead of faking a list.
    public sealed class YouTubeResult
    {
        public string VideoId { get; set; } = "";
        public string Title { get; set; } = "";
        public string Channel { get; set; } = "";
        public string Length { get; set; } = "";
        public string ThumbnailUrl =>
            "https://i.ytimg.com/vi/" + VideoId +
            "/mqdefault.jpg";
        public string Subtitle =>
            (Channel == "" ? "" : Channel) +
            (Length == "" ? "" :
                (Channel == "" ? "" : " · ") + Length);
    }

    public static class YouTubeSearch
    {
        // omnibox (oz dec 18 13:43 cst): one box takes
        // a search query OR a youtube url / bare video
        // id; a ref launches directly, anything else
        // searches. daemon re-extracts the id.
        public static bool IsVideoRef(string? input)
        {
            var t = (input ?? "").Trim();
            if (t == "") return false;
            var lower = t.ToLowerInvariant();
            if (lower.Contains("youtube.com/") ||
                lower.Contains("youtu.be/") ||
                lower.StartsWith("http://") ||
                lower.StartsWith("https://"))
                return true;
            if (t.Length != 11) return false;
            foreach (var c in t)
                if (!char.IsLetterOrDigit(c) &&
                    c != '-' && c != '_') return false;
            return true;
        }

        public static string SearchUrl(string query) =>
            "https://www.youtube.com/results?search_query=" +
            Uri.EscapeDataString(query ?? "");

        public static List<YouTubeResult> Parse(
            string html, int max = 20)
        {
            var results = new List<YouTubeResult>();
            var json = ExtractInitialData(html ?? "");
            if (json == "") return results;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var seen = new HashSet<string>();
                Walk(doc.RootElement, results, seen, max);
            }
            catch { /* malformed page = no results */ }
            return results;
        }

        private static void Walk(JsonElement el,
            List<YouTubeResult> results,
            HashSet<string> seen, int max)
        {
            if (results.Count >= max) return;
            if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty("videoRenderer",
                        out var vr) &&
                    vr.ValueKind == JsonValueKind.Object)
                {
                    var r = FromRenderer(vr);
                    if (r != null && seen.Add(r.VideoId))
                        results.Add(r);
                }
                foreach (var prop in el.EnumerateObject())
                    Walk(prop.Value, results, seen, max);
            }
            else if (el.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in el.EnumerateArray())
                    Walk(item, results, seen, max);
            }
        }

        private static YouTubeResult? FromRenderer(
            JsonElement vr)
        {
            if (!vr.TryGetProperty("videoId", out var idEl) ||
                idEl.ValueKind != JsonValueKind.String)
                return null;
            var id = idEl.GetString() ?? "";
            if (id.Length != 11) return null;
            var title = RunsText(vr, "title");
            if (title == "") return null;
            return new YouTubeResult
            {
                VideoId = id,
                Title = title,
                Channel = RunsText(vr, "ownerText"),
                Length = SimpleText(vr, "lengthText"),
            };
        }

        private static string RunsText(JsonElement vr,
            string key)
        {
            if (!vr.TryGetProperty(key, out var el))
                return "";
            if (el.TryGetProperty("simpleText", out var st))
                return st.GetString() ?? "";
            if (!el.TryGetProperty("runs", out var runs) ||
                runs.ValueKind != JsonValueKind.Array)
                return "";
            var parts = new List<string>();
            foreach (var run in runs.EnumerateArray())
                if (run.TryGetProperty("text", out var t))
                    parts.Add(t.GetString() ?? "");
            return string.Join("", parts).Trim();
        }

        private static string SimpleText(JsonElement vr,
            string key) =>
            vr.TryGetProperty(key, out var el) &&
            el.TryGetProperty("simpleText", out var st)
                ? st.GetString() ?? "" : "";

        // var ytInitialData = {...}; balanced-brace extract,
        // string/escape aware
        private static string ExtractInitialData(string html)
        {
            var marker = html.IndexOf("ytInitialData",
                StringComparison.Ordinal);
            if (marker < 0) return "";
            var start = html.IndexOf('{', marker);
            if (start < 0) return "";
            var depth = 0;
            var inString = false;
            var escaped = false;
            for (var i = start; i < html.Length; i++)
            {
                var c = html[i];
                if (inString)
                {
                    if (escaped) escaped = false;
                    else if (c == '\\') escaped = true;
                    else if (c == '"') inString = false;
                    continue;
                }
                if (c == '"') inString = true;
                else if (c == '{') depth++;
                else if (c == '}' && --depth == 0)
                    return html.Substring(start,
                        i - start + 1);
            }
            return "";
        }
    }
}
