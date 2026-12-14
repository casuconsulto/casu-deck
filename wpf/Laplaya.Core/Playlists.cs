using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Laplaya.Core
{
    public sealed class PlaylistInfo
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public int TrackCount { get; set; }
        public bool System { get; set; }
        public string CountText => "  (" + TrackCount + (System ? ", system" : "") + ")";
    }

    public static class Playlists
    {
        // GET {api}/playlists -> {ok, playlists:[{id,name,track_count,system?}]}
        public static List<PlaylistInfo> ParseList(string? json)
        {
            var outList = new List<PlaylistInfo>();
            if (string.IsNullOrWhiteSpace(json)) return outList;
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.ValueKind != JsonValueKind.Object) return outList;
                if (!doc.RootElement.TryGetProperty("playlists", out var arr) ||
                    arr.ValueKind != JsonValueKind.Array)
                    return outList;
                foreach (var item in arr.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object) continue;
                    var p = new PlaylistInfo
                    {
                        Id = StatusSnapshot.GetString(item, "id"),
                        Name = StatusSnapshot.GetString(item, "name"),
                        TrackCount = (int)StatusSnapshot.GetDouble(item, "track_count"),
                        System = StatusSnapshot.GetBool(item, "system"),
                    };
                    if (p.Id != "") outList.Add(p);
                }
            }
            catch (JsonException) { }
            return outList;
        }

        // pregenerated system playlists from library groupings
        // (oz dec 13 2026): suno, suno legacy (v45-originals),
        // suno published, each soundcloud account slug, yung
        // innanet, yung innanet stems, each downloaded artist,
        // all. ids sys:... resolve in the daemon locally; the
        // api mirrors the same ids. mirrors go systemPlaylists.
        public static List<PlaylistInfo> SystemFromLibrary(
            IReadOnlyList<Track> tracks)
        {
            var outList = new List<PlaylistInfo>();
            void Add(string id, string name, int count)
            {
                if (count > 0)
                    outList.Add(new PlaylistInfo
                    {
                        Id = id, Name = name, TrackCount = count, System = true,
                    });
            }
            Add("sys:all", "all tracks", tracks.Count);
            Add("sys:suno", "suno", tracks.Count(t => t.Source == "suno"));
            Add("sys:suno-legacy", "suno legacy",
                tracks.Count(t => t.SunoGroup == "v45-originals"));
            Add("sys:suno-published", "suno published",
                tracks.Count(t => t.SunoGroup == "published"));
            Add("sys:yung-innanet", "yung innanet",
                tracks.Count(t => t.Source == "yung-innanet"));
            Add("sys:stems", "yung innanet instrumental stems",
                tracks.Count(t => t.Source == "stems"));
            foreach (var g in tracks
                .Where(t => t.Source == "soundcloud" && t.Artist != "")
                .GroupBy(t => t.Artist)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                Add("sys:sc:" + g.Key, "soundcloud · " + g.Key, g.Count());
            foreach (var g in tracks
                .Where(t => t.Artist != "")
                .GroupBy(t => t.Artist)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                Add("sys:artist:" + g.Key, g.Key, g.Count());
            return outList;
        }

        // system first, then user playlists; dedupe by id (api may
        // already include system entries).
        public static List<PlaylistInfo> Merge(
            IEnumerable<PlaylistInfo> system, IEnumerable<PlaylistInfo> user)
        {
            var seen = new HashSet<string>();
            var outList = new List<PlaylistInfo>();
            foreach (var p in system.Concat(user))
            {
                if (seen.Add(p.Id)) outList.Add(p);
            }
            return outList;
        }
    }

    public sealed class ArtistGroup
    {
        public string Artist { get; set; } = "";
        public int TrackCount { get; set; }
        public string CountText => "  (" + TrackCount + ")";
        public List<Track> Tracks { get; set; } = new List<Track>();
    }

    public static class LibraryBrowser
    {
        // artist -> tracks, alphabetical both levels; optional
        // filter matches artist or any track title.
        public static List<ArtistGroup> Artists(
            IReadOnlyList<Track> tracks, string? query = null)
        {
            var q = (query ?? "").Trim().ToLowerInvariant();
            var groups = new List<ArtistGroup>();
            foreach (var g in tracks
                .GroupBy(t => t.Artist == "" ? "(unknown artist)" : t.Artist)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                var list = g.OrderBy(t => t.Album, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                if (q != "" &&
                    !g.Key.ToLowerInvariant().Contains(q) &&
                    !list.Any(t => t.Title.ToLowerInvariant().Contains(q)))
                    continue;
                groups.Add(new ArtistGroup
                {
                    Artist = g.Key,
                    TrackCount = list.Count,
                    Tracks = list,
                });
            }
            return groups;
        }
    }
}
