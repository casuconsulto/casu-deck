using System;
using System.Collections.Generic;
using System.Linq;

namespace Laplaya.Core.Player
{
    // basic sort options (oz dec 17 14:01 cst): library /
    // queue / playlist share one vocabulary. spec string is
    // "<key>:<asc|desc>", key none|title|artist|album|
    // duration|added|playcount. stable; missing values
    // (no duration / no created_at) sort last either way.
    public static class TrackSort
    {
        public static readonly string[] Keys =
        {
            "none", "title", "artist", "album", "duration",
            "added", "playcount",
        };

        public static string Normalize(string? spec)
        {
            var s = (spec ?? "").Trim().ToLowerInvariant();
            if (s == "") return "none:asc";
            var parts = s.Split(':');
            var key = parts[0].Trim();
            if (key == "date" || key == "date-added" ||
                key == "created") key = "added";
            if (key == "plays" || key == "play-count")
                key = "playcount";
            if (Array.IndexOf(Keys, key) < 0) return "none:asc";
            var dir = parts.Length > 1 &&
                parts[1].Trim() == "desc" ? "desc" : "asc";
            return key + ":" + dir;
        }

        public static List<Track> Apply(
            IEnumerable<Track> tracks, string? spec)
        {
            var list = tracks.ToList();
            var norm = Normalize(spec);
            var key = norm.Split(':')[0];
            if (key == "none") return list;
            var desc = norm.EndsWith(":desc",
                StringComparison.Ordinal);
            // index tiebreak = stable in both directions
            var indexed = list.Select((t, i) => (t, i)).ToList();
            indexed.Sort((a, b) =>
            {
                var ma = Missing(a.t, key);
                var mb = Missing(b.t, key);
                if (ma != mb) return ma ? 1 : -1;
                var c = Compare(a.t, b.t, key);
                if (c != 0) return desc ? -c : c;
                return a.i.CompareTo(b.i);
            });
            return indexed.Select(x => x.t).ToList();
        }

        private static int Compare(Track a, Track b, string key)
        {
            switch (key)
            {
                case "title":
                    return Str(a.Title, b.Title, a, b);
                case "artist":
                    var c = Str(a.Artist, b.Artist, null, null);
                    return c != 0 ? c : Str(a.Title, b.Title, a, b);
                case "album":
                    c = Str(a.Album, b.Album, null, null);
                    return c != 0 ? c : Str(a.Title, b.Title, a, b);
                case "duration":
                    return Num(a.DurationMs, b.DurationMs, a, b);
                case "added":
                    return Str(a.CreatedAt, b.CreatedAt, a, b);
                case "playcount":
                    c = a.PlayCount.CompareTo(b.PlayCount);
                    return c != 0 ? c : Str(a.Title, b.Title, a, b);
                default:
                    return 0;
            }
        }

        private static int Str(string? x, string? y,
            Track? a, Track? b)
        {
            var c = string.Compare(x ?? "", y ?? "",
                StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            if (a != null && b != null)
                return string.Compare(a.Id, b.Id,
                    StringComparison.Ordinal);
            return 0;
        }

        private static int Num(double? x, double? y,
            Track a, Track b)
        {
            if (x.HasValue && y.HasValue)
            {
                var c = x.Value.CompareTo(y.Value);
                if (c != 0) return c;
            }
            return string.Compare(a.Id, b.Id,
                StringComparison.Ordinal);
        }

        public static bool Missing(Track t, string key)
        {
            switch (key)
            {
                case "duration": return !t.DurationMs.HasValue;
                case "added":
                    return string.IsNullOrEmpty(t.CreatedAt);
                case "album":
                    return string.IsNullOrEmpty(t.Album);
                default: return false;
            }
        }
    }
}
