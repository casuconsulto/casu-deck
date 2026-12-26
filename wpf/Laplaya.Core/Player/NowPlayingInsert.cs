using System;
using System.Text.Json;

namespace Laplaya.Core.Player
{
    // now-playing insert (oz dec 26 2026): same line
    // hardchats /np 1 sends -- "♪ NP: <title> -
    // <artist> | <listen link>". the link is the
    // tunes listen url (short_url preferred, then
    // listen_url), never a source url guessed from
    // the track id. FormatNowJson mirrors bownser's
    // format_np(with_link=true) over GET
    // <api>/now; the local-status fallback derives
    // the long listen url from the track id, which
    // is the same url listen_url carries.
    // empty = nothing playing, caller names that
    // instead of inserting blank.
    public static class NowPlayingInsert
    {
        // relative listen paths hang off the web
        // (tunes) base; absolute links pass through.
        public static string ResolveLink(string? link,
            string? webBase)
        {
            var l = (link ?? "").Trim();
            if (l == "") return "";
            if (l.StartsWith("https://",
                    StringComparison.OrdinalIgnoreCase) ||
                l.StartsWith("http://",
                    StringComparison.OrdinalIgnoreCase))
                return l;
            var b = (webBase ?? "").Trim().TrimEnd('/');
            if (b == "") return "";
            return l.StartsWith("/", StringComparison.Ordinal)
                ? b + l : b + "/" + l;
        }

        // long-form listen url for a track id, the
        // fallback when /now can't be fetched (no
        // short_url without the endpoint).
        public static string ListenLink(string? trackId,
            string? webBase)
        {
            var id = (trackId ?? "").Trim();
            if (id == "" || id.IndexOfAny(
                    new[] { ' ', '/', '?', '&', '#' }) >= 0)
                return "";
            return ResolveLink("/listen/" + id + "/",
                webBase);
        }

        // "" when nothing is playing (no title).
        public static string Format(string? title,
            string? artist, string? link)
        {
            var t = (title ?? "").Trim();
            if (t == "") return "";
            var a = (artist ?? "").Trim();
            var line = "♪ NP: " + t;
            if (a != "") line += " - " + a;
            var l = (link ?? "").Trim();
            if (l != "") line += " | " + l;
            return line;
        }

        // /np 1 over the /now payload: silent ("")
        // when not playing, stale, or trackless,
        // exactly like format_np.
        public static string FormatNowJson(string? json,
            string? webBase)
        {
            if (string.IsNullOrWhiteSpace(json)) return "";
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object)
                    return "";
                if (!GetBool(r, "is_playing") ||
                    GetBool(r, "stale"))
                    return "";
                if (!r.TryGetProperty("track", out var track) ||
                    track.ValueKind != JsonValueKind.Object)
                    return "";
                var link = GetString(track, "short_url");
                if (link == "")
                    link = GetString(track, "listen_url");
                return Format(GetString(track, "title"),
                    GetString(track, "artist"),
                    ResolveLink(link, webBase));
            }
            catch (JsonException)
            {
                return "";
            }
        }

        private static bool GetBool(JsonElement obj,
            string name) =>
            obj.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.True;

        private static string GetString(JsonElement obj,
            string name) =>
            obj.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.String
                ? (v.GetString() ?? "").Trim() : "";
    }
}
