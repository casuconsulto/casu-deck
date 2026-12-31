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

        // oz's own soundcloud accounts (oz dec 16, 2026): nov 27
        // sweep 27 + err0r500 + its-yung-toast. mirrors go/api.
        private static readonly HashSet<string> ScMine =
            new HashSet<string>((
                "an-kal-x-bad beware-the-microcosm di-sin-terr0r " +
                "dj-ongakuma doxcat dustemane err0r500 fleye-skeye " +
                "frumdust its-yung-toast killa-vanilla kybalious " +
                "legion-pb lofi-blowfly m-avrelivs m0ct " +
                "magick-johnson noko-sageru oof-x-uwu " +
                "our-lady-of-beats ozmos-dg ozshaman oztex ozzmotik " +
                "re-percent-sign syzygy-antithesis trxsmxgistus " +
                "user-419089251 wachteck").Split(' '));

        // pregenerated system playlists from library groupings
        // (oz dec 13 2026): suno, suno legacy (v45-originals),
        // suno published, each soundcloud account slug, yung
        // innanet, yung innanet stems, each downloaded artist,
        // all. ids sys:... resolve in the daemon locally; the
        // api mirrors the same ids. mirrors go systemPlaylists.
        // dedupe (oz dec 16 2026): byArtist takes every source
        // and a soundcloud artist IS its account slug, so
        // "eraser_pp4l" and "soundcloud · eraser_pp4l" listed
        // the same tracks twice. one listing per identical track
        // set (source groupings first); suppressed ids still
        // resolve daemon/api-side as aliases.
        public static List<PlaylistInfo> SystemFromLibrary(
            IReadOnlyList<Track> tracks)
        {
            var outList = new List<PlaylistInfo>();
            var seenSets = new HashSet<string>();
            void Add(string id, string name, IEnumerable<Track> members)
            {
                var ids = members.Select(t => t.Id)
                    .OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (ids.Count == 0) return;
                if (!seenSets.Add(string.Join("\0", ids))) return;
                outList.Add(new PlaylistInfo
                {
                    Id = id, Name = name,
                    TrackCount = ids.Count, System = true,
                });
            }
            Add("sys:all", "all tracks", tracks);
            Add("sys:suno", "suno", tracks.Where(t => t.Source == "suno"));
            Add("sys:suno-legacy", "suno legacy",
                tracks.Where(t => t.SunoGroup == "v45-originals"));
            Add("sys:suno-published", "suno published",
                tracks.Where(t => t.SunoGroup == "published"));
            Add("sys:yung-innanet", "yung innanet",
                tracks.Where(t => t.Source == "yung-innanet"));
            Add("sys:stems", "yung innanet instrumental stems",
                tracks.Where(t => t.Source == "stems"));
            // individual accounts first, plain name (oz dec 17:
            // dedupe buried hgc/morbid under "soundcloud ·").
            // grouping key = account slug, canonicalized
            // (888hgc -> hgc, ozmos -> ożmøs dec 18 so the
            // split spelling merges into one group); label =
            // display name. pre-backfill tracks without
            // Account fall back to artist-as-slug.
            string Key(Track t) =>
                t.Source == "soundcloud"
                    ? (t.Account != ""
                        ? ArtistNames.Normalize(t.Account)
                        : ArtistNames.Normalize(t.Artist))
                    : ArtistNames.Normalize(t.Artist);
            string Label(Track t) => ArtistNames.Normalize(t.Artist);
            foreach (var g in tracks
                .Where(t => t.Source == "soundcloud" && Key(t) != "")
                .GroupBy(Key)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                var artistIds = tracks
                    .Where(t => Key(t) == g.Key)
                    .Select(t => t.Id).OrderBy(x => x).ToList();
                var scIds = g.Select(t => t.Id)
                    .OrderBy(x => x).ToList();
                var divergent = !artistIds.SequenceEqual(scIds);
                var label = Label(g.First());
                Add("sys:sc:" + g.Key,
                    divergent ? "soundcloud · " + label : label, g);
            }
            foreach (var g in tracks
                .Where(t => Key(t) != "")
                .GroupBy(Key)
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
                Add("sys:artist:" + g.Key, Label(g.First()), g);
            bool Mine(Track t) => ScMine.Contains(
                t.Account != "" ? t.Account
                    : ArtistNames.Normalize(t.Artist));
            Add("sys:sc-mine", "soundcloud · mine",
                tracks.Where(t => t.Source == "soundcloud" && Mine(t)));
            Add("sys:sc-others", "soundcloud · other folks",
                tracks.Where(t => t.Source == "soundcloud" && !Mine(t)));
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
        // tracks currently shown (filtered subset when searching)
        public int TrackCount { get; set; }
        // artist's full catalog size, filter or not
        public int TotalTrackCount { get; set; }
        public string CountText => TotalTrackCount > TrackCount
            ? "  (" + TrackCount + " of " + TotalTrackCount + ")"
            : "  (" + TrackCount + ")";
        public List<Track> Tracks { get; set; } = new List<Track>();
    }

    public static class LibraryBrowser
    {
        // artist -> tracks, alphabetical both levels. filter:
        // every term must match. an artist-name match shows the
        // artist's whole catalog; otherwise only tracks matching
        // every term (title/album/artist) show -- searching a
        // song title must not list the artist's other tracks
        // (oz dec 18: "such small hands" surfaced morbid with her
        // full track list unfiltered).
        public static List<ArtistGroup> Artists(
            IReadOnlyList<Track> tracks, string? query = null)
        {
            var terms = (query ?? "").ToLowerInvariant()
                .Split(new[] { ' ', '\t' },
                    StringSplitOptions.RemoveEmptyEntries)
                .Select(ArtistNames.NormalizeTerm).ToArray();
            var groups = new List<ArtistGroup>();
            foreach (var g in tracks
                .GroupBy(t => ArtistNames.Normalize(t.Artist) == ""
                    ? "(unknown artist)"
                    : ArtistNames.Normalize(t.Artist))
                .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            {
                var list = g.OrderBy(t => t.Album, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(t => t.Title, StringComparer.OrdinalIgnoreCase)
                    .ToList();
                var shown = list;
                if (terms.Length > 0)
                {
                    // slug beside display name (oz dec 18
                    // 14:58): typing an-kal-x-bad finds
                    // "A N . K A L × B A D" whole catalog.
                    var artistHay = g.Key + " " + string.Join(
                        " ", list.Select(t => t.Account)
                            .Distinct());
                    if (!ArtistNames.AllTermsMatch(
                            artistHay, terms))
                    {
                        shown = list.Where(track =>
                        {
                            var hay = track.Title + " " +
                                track.Album + " " + g.Key +
                                " " + track.Account;
                            return ArtistNames.AllTermsMatch(
                                hay, terms);
                        }).ToList();
                        if (shown.Count == 0) continue;
                    }
                }
                groups.Add(new ArtistGroup
                {
                    Artist = g.Key,
                    TrackCount = shown.Count,
                    TotalTrackCount = list.Count,
                    Tracks = shown,
                });
            }
            return groups;
        }
    }

    // one row in the find window: a track or a playlist
    public sealed class SearchHit
    {
        public Track? Track { get; set; }
        public PlaylistInfo? Playlist { get; set; }
        public bool IsPlaylist => Playlist != null;
        public string Title => IsPlaylist ? Playlist!.Name : Track!.Title;
        public string Subtitle => IsPlaylist
            ? "playlist · " + Playlist!.TrackCount + " tracks" +
              (Playlist.System ? " · system" : "")
            : Track!.Artist;
        public string Display => Title + " — " + Subtitle;
    }

    public static class UnifiedSearch
    {
        // tracks + playlists (system and user) in one list.
        // matching playlists rank first (enter loads the whole
        // thing -- the point of searching them), then tracks.
        // empty query = tracks only, as before: 100+ system
        // playlists would flood the default view.
        public static List<SearchHit> Filter(
            IReadOnlyList<Track> tracks,
            IReadOnlyList<PlaylistInfo> playlists,
            string? query, int cap = 200)
        {
            var hits = new List<SearchHit>();
            var terms = (query ?? "").ToLowerInvariant()
                .Split(new[] { ' ', '\t' },
                    StringSplitOptions.RemoveEmptyEntries)
                .Select(ArtistNames.NormalizeTerm).ToArray();
            if (terms.Length > 0)
            {
                foreach (var pl in playlists)
                {
                    var hay = pl.Name + " " + pl.Id;
                    if (ArtistNames.AllTermsMatch(hay, terms))
                        hits.Add(new SearchHit { Playlist = pl });
                    if (hits.Count >= cap) return hits;
                }
            }
            foreach (var t in Library.Filter(tracks, query, cap))
            {
                hits.Add(new SearchHit { Track = t });
                if (hits.Count >= cap) break;
            }
            return hits;
        }
    }

    // playlist-list sort (oz dec 30 2026: the playlist
    // viewer offered track-sort fields -- title/artist/
    // album/duration/added/playcount -- for a list of
    // playlists, "kinda silly"). playlist-appropriate
    // keys only: name, track count, type (manual /
    // downloaded-source sys:dl: / system). spec string
    // "<key>:<asc|desc>" like TrackSort; stable. track
    // sorting inside a playlist stays TrackSort.
    public static class PlaylistSort
    {
        public static readonly string[] Keys =
        {
            "none", "name", "count", "type",
        };

        public static string Normalize(string? spec)
        {
            var s = (spec ?? "").Trim().ToLowerInvariant();
            if (s == "") return "none:asc";
            var parts = s.Split(':');
            var key = parts[0].Trim();
            if (key == "tracks" || key == "track-count")
                key = "count";
            if (key == "source" || key == "kind")
                key = "type";
            if (Array.IndexOf(Keys, key) < 0)
                return "none:asc";
            var dir = parts.Length > 1 &&
                parts[1].Trim() == "desc" ? "desc" : "asc";
            return key + ":" + dir;
        }

        // manual first, then downloaded-source, then
        // library-derived system groupings.
        private static int TypeRank(PlaylistInfo p) =>
            p.Id.StartsWith("sys:dl:",
                StringComparison.Ordinal) ? 1
            : p.System ? 2 : 0;

        public static List<PlaylistInfo> Apply(
            IEnumerable<PlaylistInfo> playlists,
            string? spec)
        {
            var norm = Normalize(spec);
            var key = norm.Split(':')[0];
            if (key == "none")
                return playlists as List<PlaylistInfo>
                    ?? playlists.ToList();
            var list = playlists.ToList();
            var desc = norm.EndsWith(":desc",
                StringComparison.Ordinal);
            var indexed = list.Select((p, i) => (p, i))
                .ToList();
            indexed.Sort((a, b) =>
            {
                int c;
                switch (key)
                {
                    case "count":
                        c = a.p.TrackCount.CompareTo(
                            b.p.TrackCount);
                        break;
                    case "type":
                        c = TypeRank(a.p).CompareTo(
                            TypeRank(b.p));
                        break;
                    default:
                        c = 0;
                        break;
                }
                if (c == 0)
                    c = string.Compare(a.p.Name, b.p.Name,
                        StringComparison.OrdinalIgnoreCase);
                if (c != 0) return desc ? -c : c;
                return a.i.CompareTo(b.i);
            });
            return indexed.Select(x => x.p).ToList();
        }
    }
}
