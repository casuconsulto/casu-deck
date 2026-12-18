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
        // "video" | "channel" (oz dec 18: searching
        // ozmos.343 never showed the channel -- only
        // videoRenderer was parsed)
        public string Kind { get; set; } = "video";
        public string ChannelId { get; set; } = "";
        public string Thumb { get; set; } = "";
        public string ThumbnailUrl => Thumb != ""
            ? Thumb
            : "https://i.ytimg.com/vi/" + VideoId +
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

        // channel click = that channel's videos only
        // (oz dec 18 13:52 cst): browse its /videos tab,
        // never a name search that mixes other channels
        public static string ChannelVideosUrl(
            string channelId) =>
            "https://www.youtube.com/channel/" +
            Uri.EscapeDataString(channelId ?? "") +
            "/videos";

        public static List<YouTubeResult>
            ParseChannelVideos(string html,
                string channelTitle, int max = 40)
        {
            var videos = new List<YouTubeResult>();
            foreach (var r in Parse(html, max * 2))
            {
                if (r.Kind != "video") continue;
                if (r.Channel == "")
                    r.Channel = channelTitle ?? "";
                videos.Add(r);
                if (videos.Count >= max) break;
            }
            return videos;
        }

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
                // channel /videos grids use
                // gridVideoRenderer on some surfaces
                if (el.TryGetProperty(
                        "gridVideoRenderer", out var gv) &&
                    gv.ValueKind == JsonValueKind.Object)
                {
                    var r = FromRenderer(gv);
                    if (r != null && seen.Add(r.VideoId))
                        results.Add(r);
                }
                if (el.TryGetProperty("channelRenderer",
                        out var cr) &&
                    cr.ValueKind == JsonValueKind.Object)
                {
                    var r = FromChannel(cr);
                    if (r != null &&
                        seen.Add("ch:" + r.ChannelId))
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
                // byline key varies by surface; ownerText
                // alone left channel names blank/missing
                Channel = FirstText(vr, "ownerText",
                    "shortBylineText", "longBylineText"),
                Length = SimpleText(vr, "lengthText"),
            };
        }

        private static string FirstText(JsonElement vr,
            params string[] keys)
        {
            foreach (var k in keys)
            {
                var t = RunsText(vr, k);
                if (t != "") return t;
            }
            return "";
        }

        private static YouTubeResult? FromChannel(
            JsonElement cr)
        {
            if (!cr.TryGetProperty("channelId",
                    out var idEl) ||
                idEl.ValueKind != JsonValueKind.String)
                return null;
            var title = FirstText(cr, "title");
            if (title == "") return null;
            var thumb = "";
            if (cr.TryGetProperty("thumbnail", out var th) &&
                th.TryGetProperty("thumbnails", out var arr) &&
                arr.ValueKind == JsonValueKind.Array)
                foreach (var t in arr.EnumerateArray())
                    if (t.TryGetProperty("url", out var u))
                        thumb = u.GetString() ?? "";
            if (thumb.StartsWith("//"))
                thumb = "https:" + thumb;
            var subs = FirstText(cr,
                "subscriberCountText", "videoCountText");
            return new YouTubeResult
            {
                Kind = "channel",
                ChannelId = idEl.GetString() ?? "",
                Title = title,
                Channel = "channel" +
                    (subs == "" ? "" : " \u00b7 " + subs),
                Thumb = thumb,
            };
        }

        // lazy load-more (oz dec 18): continuation token
        // + innertube key ride the results page; the
        // shell POSTs youtubei search on scroll-near-end
        public static string ContinuationToken(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                return FindContinuation(doc.RootElement);
            }
            catch { return ""; }
        }

        private static string FindContinuation(
            JsonElement el)
        {
            if (el.ValueKind == JsonValueKind.Object)
            {
                if (el.TryGetProperty(
                        "continuationCommand", out var cc) &&
                    cc.TryGetProperty("token", out var tok))
                    return tok.GetString() ?? "";
                foreach (var prop in el.EnumerateObject())
                {
                    var t = FindContinuation(prop.Value);
                    if (t != "") return t;
                }
            }
            else if (el.ValueKind == JsonValueKind.Array)
                foreach (var item in el.EnumerateArray())
                {
                    var t = FindContinuation(item);
                    if (t != "") return t;
                }
            return "";
        }

        public static string ApiKey(string html)
        {
            var marker = "\"INNERTUBE_API_KEY\":\"";
            var i = (html ?? "").IndexOf(marker,
                StringComparison.Ordinal);
            if (i < 0) return "";
            var start = i + marker.Length;
            var end = html!.IndexOf('"', start);
            return end > start
                ? html.Substring(start, end - start) : "";
        }

        public static string PageContinuation(string html)
        {
            var json = ExtractInitialData(html ?? "");
            return json == "" ? ""
                : ContinuationToken(json);
        }

        // continuation response: same renderer walk over
        // the whole payload, dedupe handled by caller
        public static List<YouTubeResult> ParseMore(
            string json, int max = 20)
        {
            var results = new List<YouTubeResult>();
            try
            {
                using var doc = JsonDocument.Parse(json);
                Walk(doc.RootElement, results,
                    new HashSet<string>(), max);
            }
            catch { }
            return results;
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
