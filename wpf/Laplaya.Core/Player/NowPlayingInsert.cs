using System;

namespace Laplaya.Core.Player
{
    // now-playing insert (oz dec 26 2026): one line of
    // text for the cursor -- "title — artist <link>".
    // the link is derived from the track id where the
    // id carries it (yt:<video-id>); ids that don't
    // (sc:, suno, local) insert name-only rather than
    // a guessed url. empty title = nothing playing,
    // caller names that instead of inserting blank.
    public static class NowPlayingInsert
    {
        public static string LinkFor(string? trackId)
        {
            var id = (trackId ?? "").Trim();
            if (id.StartsWith("yt:", StringComparison.OrdinalIgnoreCase))
            {
                var video = id.Substring(3).Trim();
                if (video != "" && video.IndexOfAny(
                        new[] { ' ', '/', '?', '&' }) < 0)
                    return "https://www.youtube.com/watch?v=" + video;
                return "";
            }
            if (id.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                id.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                return id;
            return "";
        }

        // "" when nothing is playing (no title).
        public static string Format(string? title,
            string? artist, string? trackId)
        {
            var t = (title ?? "").Trim();
            if (t == "") return "";
            var a = (artist ?? "").Trim();
            var name = a == "" ? t : t + " — " + a;
            var link = LinkFor(trackId);
            return link == "" ? name : name + " " + link;
        }
    }
}
