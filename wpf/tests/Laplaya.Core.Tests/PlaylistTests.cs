using System.Collections.Generic;
using System.Linq;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class PlaylistTests
    {
        private static List<Track> Library() => new List<Track>
        {
            new Track { Id = "1", Title = "Arms Dealer", Artist = "0xdade", Source = "soundcloud" },
            new Track { Id = "2", Title = "Beta", Artist = "0xdade", Source = "soundcloud" },
            new Track { Id = "3", Title = "Gamma", Artist = "morbid", Source = "soundcloud" },
            new Track { Id = "4", Title = "Delta", Artist = "ozmos", Source = "suno", SunoGroup = "v45-originals" },
            new Track { Id = "5", Title = "Epsilon", Artist = "ozmos", Source = "suno", SunoGroup = "published" },
            new Track { Id = "6", Title = "Zeta", Artist = "yung innanet", Source = "yung-innanet" },
            new Track { Id = "7", Title = "page fault [instrumental]", Artist = "yung innanet instrumental stems", Source = "stems" },
            new Track { Id = "8", Title = "Eta", Artist = "vap0r", Source = "youtube" },
        };

        [Fact]
        public void SystemPlaylistsFromGroupings()
        {
            var lists = Playlists.SystemFromLibrary(Library())
                .ToDictionary(p => p.Id, p => p.TrackCount);
            Assert.Equal(8, lists["sys:all"]);
            Assert.Equal(2, lists["sys:suno"]);
            Assert.Equal(1, lists["sys:suno-legacy"]);
            Assert.Equal(1, lists["sys:suno-published"]);
            Assert.Equal(1, lists["sys:yung-innanet"]);
            Assert.Equal(1, lists["sys:stems"]);
            Assert.Equal(2, lists["sys:sc:0xdade"]);
            Assert.Equal(1, lists["sys:sc:morbid"]);
            Assert.Equal(3, lists["sys:sc-others"]);
            Assert.False(lists.ContainsKey("sys:sc-mine"));
            Assert.Equal(1, lists["sys:artist:vap0r"]);
            // dedupe (oz dec 16): identical track sets list once.
            Assert.False(lists.ContainsKey("sys:artist:0xdade"));
            Assert.False(lists.ContainsKey("sys:artist:morbid"));
            Assert.False(lists.ContainsKey("sys:artist:ozmos"));
            Assert.False(lists.ContainsKey("sys:artist:yung innanet"));
            Assert.False(lists.ContainsKey(
                "sys:artist:yung innanet instrumental stems"));
            // plain account name (oz dec 17 hgc/morbid)
            Assert.Contains(Playlists.SystemFromLibrary(Library()),
                p => p.Id == "sys:sc:morbid" && p.Name == "morbid");
        }

        [Fact]
        public void SystemPlaylistsDisplayNames()
        {
            // oz dec 18, 2026: artist = actual account name, slug
            // in Account; ids + mine/others key on the slug.
            var lib = new List<Track>
            {
                new Track { Id = "1", Title = "2", Artist = "Morbid",
                    Account = "morbid", Source = "soundcloud" },
                new Track { Id = "2", Title = "aphid",
                    Artist = "A N . K A L \u00d7 B A D",
                    Account = "an-kal-x-bad", Source = "soundcloud" },
                new Track { Id = "3", Title = "x", Artist = "hgc",
                    Account = "888hgc", Source = "soundcloud" },
            };
            var lists = Playlists.SystemFromLibrary(lib);
            Assert.Contains(lists,
                p => p.Id == "sys:sc:morbid" && p.Name == "Morbid");
            Assert.Contains(lists, p => p.Id == "sys:sc:an-kal-x-bad");
            Assert.Contains(lists, p => p.Id == "sys:sc:hgc");
            // sc-mine == the individual an-kal-x-bad set here, so
            // the listing dedupes it; others (2) still lists.
            Assert.DoesNotContain(lists, p => p.Id == "sys:sc-mine");
            Assert.Equal(2, lists.Single(
                p => p.Id == "sys:sc-others").TrackCount);
        }

        [Fact]
        public void ParseAndMergePlaylists()
        {
            var user = Playlists.ParseList(
                "{\"ok\":true,\"playlists\":[" +
                "{\"id\":\"pl_abc\",\"name\":\"mine\",\"track_count\":3}," +
                "{\"id\":\"sys:all\",\"name\":\"all tracks\",\"track_count\":8,\"system\":true}]}");
            Assert.Equal(2, user.Count);
            var merged = Playlists.Merge(
                Playlists.SystemFromLibrary(Library()), user);
            Assert.Equal(1, merged.Count(p => p.Id == "sys:all"));
            Assert.Contains(merged, p => p.Id == "pl_abc" && !p.System);
        }

        [Fact]
        public void LibraryBrowserArtists()
        {
            var artists = LibraryBrowser.Artists(Library());
            Assert.Equal("0xdade", artists[0].Artist);
            Assert.Equal(2, artists[0].TrackCount);
            var filtered = LibraryBrowser.Artists(Library(), "dealer");
            Assert.Single(filtered);
            Assert.Equal("0xdade", filtered[0].Artist);
            // title search filters the track list too, not just
            // the artist list (oz dec 18: "such small hands"
            // surfaced morbid with all her tracks listed).
            Assert.Single(filtered[0].Tracks);
            Assert.Equal("Arms Dealer", filtered[0].Tracks[0].Title);
            Assert.Equal(1, filtered[0].TrackCount);
            Assert.Equal(2, filtered[0].TotalTrackCount);
            Assert.Equal("  (1 of 2)", filtered[0].CountText);
        }

        [Fact]
        public void LibraryBrowserTitleSearchFiltersTracks()
        {
            var lib = new List<Track>
            {
                new Track { Id = "1", Title = "such small hands", Artist = "morbid" },
                new Track { Id = "2", Title = "other song", Artist = "morbid" },
                new Track { Id = "3", Title = "third song", Artist = "morbid" },
                new Track { Id = "4", Title = "small hands reprise", Artist = "ozmos" },
            };
            var hits = LibraryBrowser.Artists(lib, "such small hands");
            Assert.Single(hits);
            Assert.Equal("morbid", hits[0].Artist);
            Assert.Single(hits[0].Tracks);
            Assert.Equal("such small hands", hits[0].Tracks[0].Title);
            // artist-name search keeps the whole catalog visible.
            var byArtist = LibraryBrowser.Artists(lib, "morbid");
            Assert.Single(byArtist);
            Assert.Equal(3, byArtist[0].Tracks.Count);
            Assert.Equal("  (3)", byArtist[0].CountText);
            // mixed artist + title terms narrow to the track.
            var mixed = LibraryBrowser.Artists(lib, "morbid small");
            Assert.Single(mixed);
            Assert.Single(mixed[0].Tracks);
            // no match anywhere = no artists.
            Assert.Empty(LibraryBrowser.Artists(lib, "nonexistent"));
        }

        // 888hgc -> hgc (oz dec 17): ingest rename, playlist
        // named hgc (sys:sc:hgc), search hgc + old term alias.
        [Fact]
        public void ArtistRenameHgc()
        {
            var tracks = Laplaya.Core.Library.ParseTracks(
                "[{\"id\":\"sc:h1\",\"title\":\"H1\"," +
                "\"artist\":\"888hgc\",\"source\":\"soundcloud\"}," +
                "{\"id\":\"sc:h2\",\"title\":\"H2\"," +
                "\"artist\":\"888hgc\",\"source\":\"soundcloud\"}," +
                "{\"id\":\"suno:a\",\"title\":\"A\"," +
                "\"artist\":\"oz\",\"source\":\"suno\"}]");
            Assert.Equal("hgc", tracks[0].Artist);
            Assert.Equal("hgc", tracks[1].Artist);
            var lists = Playlists.SystemFromLibrary(tracks);
            Assert.Contains(lists,
                p => p.Id == "sys:sc:hgc" && p.Name == "hgc");
            Assert.DoesNotContain(lists,
                p => p.Id.Contains("888hgc") ||
                     p.Name.Contains("888hgc"));
            // grouping robust even if tracks carry the old name
            tracks[0].Artist = "888hgc";
            Assert.Contains(Playlists.SystemFromLibrary(tracks),
                p => p.Id == "sys:sc:hgc" && p.Name == "hgc");
            Assert.Equal("hgc",
                LibraryBrowser.Artists(tracks)[0].Artist);
            tracks[0].Artist = "hgc";
            Assert.Equal(2, Laplaya.Core.Library.Filter(tracks, "hgc").Count);
            Assert.Equal(2, Laplaya.Core.Library.Filter(tracks, "888hgc").Count);
            var hits = UnifiedSearch.Filter(tracks, lists, "888hgc");
            Assert.Contains(hits,
                h => h.IsPlaylist && h.Playlist!.Name == "hgc");
        }

        // oz dec 18 2026 14:58 cst: untypable display
        // names match by soundcloud slug / folded name.
        [Fact]
        public void LibraryFilterMatchesSlugAndFoldedName()
        {
            var lib = new List<Track>
            {
                new Track { Id = "1", Title = "aphid",
                    Artist = "A N . K A L \u00d7 B A D",
                    Account = "an-kal-x-bad",
                    Source = "soundcloud" },
                new Track { Id = "2", Title = "second",
                    Artist = "A N . K A L \u00d7 B A D",
                    Account = "an-kal-x-bad",
                    Source = "soundcloud" },
                new Track { Id = "3", Title = "other",
                    Artist = "morbid", Account = "morbid",
                    Source = "soundcloud" },
            };
            foreach (var q in new[] { "an-kal-x-bad",
                "ankalxbad", "ankal", "an kal" })
            {
                var hits = LibraryBrowser.Artists(lib, q);
                Assert.Single(hits);
                Assert.Equal(2, hits[0].Tracks.Count);
            }
            // slug + title narrows to the track
            var mixed = LibraryBrowser.Artists(
                lib, "an-kal-x-bad aphid");
            Assert.Single(mixed);
            Assert.Single(mixed[0].Tracks);
            // find-window filter + queue filter fold too
            Assert.Equal(2, Laplaya.Core.Library.Filter(
                lib, "ankalxbad").Count);
            Assert.True(QueueFilter.Matches(
                "aphid", "A N . K A L \u00d7 B A D",
                "ankal"));
            Assert.Equal("ankalbad",
                ArtistNames.Fold("A N . K A L \u00d7 B A D"));
        }

        // ozmos -> ożmøs canonical (oz dec 18): ingest
        // rename merges the split spelling, playlists group
        // canonical, both spellings search (fold: ż and ø).
        [Fact]
        public void ArtistRenameOzmosCanonical()
        {
            var tracks = Laplaya.Core.Library.ParseTracks(
                "[{\"id\":\"suno:1\",\"title\":\"the m00n\"," +
                "\"artist\":\"ozmos\",\"source\":\"suno\"}," +
                "{\"id\":\"suno:2\",\"title\":\"two\"," +
                "\"artist\":\"ożmøs\",\"source\":\"suno\"}," +
                "{\"id\":\"suno:3\",\"title\":\"three\"," +
                "\"artist\":\"Ozmos\",\"source\":\"suno\"}," +
                "{\"id\":\"sc:h1\",\"title\":\"H1\"," +
                "\"artist\":\"888hgc\",\"source\":\"soundcloud\"}]");
            Assert.All(tracks.Take(3),
                t => Assert.Equal("ożmøs", t.Artist));
            Assert.Equal("hgc", tracks[3].Artist);
            Assert.Equal("ozmos", ArtistNames.Fold("ożmøs"));
            Assert.Equal("ozmos", ArtistNames.Fold("OŻMØS"));
            // grouping canonical even if a track still
            // carries the old spelling
            tracks[0].Artist = "ozmos";
            var lists = Playlists.SystemFromLibrary(tracks);
            Assert.DoesNotContain(lists,
                p => p.Id.Contains("ozmos") || p.Name == "ozmos");
            var groups = LibraryBrowser.Artists(tracks);
            Assert.Contains(groups,
                g => g.Artist == "ożmøs" && g.TrackCount == 3);
            Assert.DoesNotContain(groups,
                g => g.Artist == "ozmos");
            tracks[0].Artist = "ożmøs";
            foreach (var q in new[] { "ozmos", "ożmøs" })
            {
                Assert.Equal(3,
                    Laplaya.Core.Library.Filter(tracks, q).Count);
                var hits = LibraryBrowser.Artists(tracks, q);
                Assert.Single(hits);
                Assert.Equal(3, hits[0].Tracks.Count);
                var found = UnifiedSearch.Filter(tracks, lists, q);
                Assert.Equal(3, found.Count(h => !h.IsPlaylist));
            }
            Assert.True(QueueFilter.Matches(
                "the m00n", "ożmøs", "ozmos"));
            Assert.True(QueueFilter.Matches(
                "H1", "hgc", "888hgc"));
        }

        [Fact]
        public void QueueKeybindsExist()
        {
            var binds = Keybinds.Resolve(null).Binds;
            Assert.Contains(binds, b => b.Action == "queue" &&
                b.Display == "ctrl+alt+win+q");
            Assert.Contains(binds, b => b.Action == "queue" &&
                b.Display == "ctrl+win+kp8");
            Assert.Contains(binds, b => b.Action == "library" &&
                b.Display == "ctrl+alt+win+l");
            Assert.Contains(binds, b => b.Action == "options" &&
                b.Display == "ctrl+alt+win+o");
            Assert.Contains(binds, b => b.Action == "options" &&
                b.Display == "ctrl+win+kp9");
        }

        [Fact]
        public void PlaylistSortKeysArePlaylistFields()
        {
            var lists = new List<PlaylistInfo>
            {
                new PlaylistInfo { Id = "sys:artist:b",
                    Name = "beta", TrackCount = 1,
                    System = true },
                new PlaylistInfo {
                    Id = "sys:dl:youtube:PLx",
                    Name = "mexican music, all of it",
                    TrackCount = 59, System = true },
                new PlaylistInfo { Id = "pl_1",
                    Name = "alpha", TrackCount = 9 },
            };
            Assert.Equal(
                new[] { "alpha", "beta",
                    "mexican music, all of it" },
                PlaylistSort.Apply(lists, "name:asc")
                    .Select(p => p.Name).ToArray());
            Assert.Equal(
                new[] { "mexican music, all of it",
                    "alpha", "beta" },
                PlaylistSort.Apply(lists, "count:desc")
                    .Select(p => p.Name).ToArray());
            Assert.Equal(
                new[] { "alpha",
                    "mexican music, all of it", "beta" },
                PlaylistSort.Apply(lists, "type:asc")
                    .Select(p => p.Name).ToArray());
            // track-sort vocabulary is not playlist sort
            Assert.Equal("none:asc",
                PlaylistSort.Normalize("playcount:desc"));
            Assert.Equal(3, PlaylistSort.Apply(lists,
                "none:asc").Count);
        }
    }
}
