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
    }
}
