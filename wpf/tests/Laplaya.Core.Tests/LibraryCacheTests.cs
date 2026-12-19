using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Core.Tests
{
    // stale-while-revalidate (oz dec 19 02:22 cst):
    // first library open after restart blocked ~30s on
    // network-first fetch while disk cache sat ready.
    // cache must paint immediately; refresh lands after.
    public class LibraryCacheTests
    {
        private static readonly DateTime Now =
            new DateTime(2026, 12, 19, 8, 22, 0,
                DateTimeKind.Utc);

        private static LibrarySnapshot Snap(int n,
            string source, DateTime loadedAt)
        {
            var tracks = new List<Track>();
            for (int i = 0; i < n; i++)
                tracks.Add(new Track
                {
                    Id = i.ToString(),
                    Title = "t" + i,
                    Artist = "a",
                });
            return new LibrarySnapshot
            {
                Tracks = tracks,
                Source = source,
                LoadedAt = loadedAt,
            };
        }

        private static LibraryCache Cache(
            Func<Task<LibrarySnapshot>> fetch,
            LibrarySnapshot? disk) =>
            new LibraryCache(fetch,
                () => Task.FromResult(disk),
                now: () => Now);

        [Fact]
        public async Task StaleDiskPaintsImmediatelyWhileFetchHangs()
        {
            var fetchGate =
                new TaskCompletionSource<LibrarySnapshot>();
            var updated =
                new TaskCompletionSource<LibrarySnapshot>();
            var cache = Cache(() => fetchGate.Task,
                Snap(2355, "C:\\cache\\data-cache.json",
                    Now.AddHours(-2)));

            // must return without the fetch completing
            var first = await cache.LoadAsync(
                onUpdated: s => updated.TrySetResult(s));
            Assert.Equal(2355, first.Tracks.Count);
            Assert.True(first.Refreshing);
            Assert.Contains("disk cache",
                first.StatusLine(Now));
            Assert.Contains("2h old", first.StatusLine(Now));
            Assert.Contains("refreshing",
                first.StatusLine(Now));

            fetchGate.SetResult(Snap(2486,
                "https://tunes.example/data.json", Now));
            var fresh = await updated.Task;
            Assert.Equal(2486, fresh.Tracks.Count);
            Assert.False(fresh.Refreshing);
            Assert.Equal(2486,
                cache.Current!.Tracks.Count);
        }

        [Fact]
        public async Task FreshDiskSkipsNetwork()
        {
            int fetches = 0;
            var cache = Cache(() =>
            {
                fetches++;
                return Task.FromResult(
                    Snap(9, "net", Now));
            }, Snap(5, "C:\\cache\\data-cache.json",
                Now.AddMinutes(-1)));

            var result = await cache.LoadAsync();
            Assert.Equal(5, result.Tracks.Count);
            Assert.False(result.Refreshing);
            Assert.Equal(0, fetches);
        }

        [Fact]
        public async Task ForceKeepsListAndConcurrentLoadsShareOneRefresh()
        {
            int fetches = 0;
            var fetchGate =
                new TaskCompletionSource<LibrarySnapshot>();
            var cache = Cache(() =>
            {
                fetches++;
                return fetchGate.Task;
            }, Snap(3, "C:\\cache\\data-cache.json",
                Now.AddMinutes(-1)));
            await cache.LoadAsync(); // fresh disk, no fetch

            var updated =
                new TaskCompletionSource<LibrarySnapshot>();
            var a = await cache.LoadAsync(force: true,
                onUpdated: s => updated.TrySetResult(s));
            var b = await cache.LoadAsync(force: true);
            var joiner = cache.RefreshAsync();
            // both forced loads returned the current list
            // immediately; one shared fetch in flight
            Assert.Equal(3, a.Tracks.Count);
            Assert.True(a.Refreshing);
            Assert.Equal(3, b.Tracks.Count);
            Assert.Equal(1, fetches);

            fetchGate.SetResult(Snap(4, "net", Now));
            Assert.Equal(4, (await updated.Task)
                .Tracks.Count);
            Assert.Equal(4, (await joiner).Tracks.Count);
            Assert.Equal(1, fetches);
        }

        [Fact]
        public async Task ConcurrentNoCacheLoadsShareOneFetch()
        {
            int fetches = 0;
            var fetchGate =
                new TaskCompletionSource<LibrarySnapshot>();
            var cache = Cache(() =>
            {
                fetches++;
                return fetchGate.Task;
            }, disk: null);

            var a = cache.LoadAsync();
            var b = cache.LoadAsync();
            fetchGate.SetResult(Snap(7, "net", Now));
            Assert.Equal(7, (await a).Tracks.Count);
            Assert.Equal(7, (await b).Tracks.Count);
            Assert.Equal(1, fetches);
        }

        [Fact]
        public async Task RefreshFailureKeepsCacheAndNextOpenRetries()
        {
            int fetches = 0;
            var cache = Cache(() =>
            {
                fetches++;
                throw new InvalidOperationException(
                    "library fetch failed: GET x: " +
                    "no such host");
            }, Snap(10, "C:\\cache\\data-cache.json",
                Now.AddHours(-1)));

            var updated =
                new TaskCompletionSource<LibrarySnapshot>();
            var first = await cache.LoadAsync(
                onUpdated: s => updated.TrySetResult(s));
            Assert.Equal(10, first.Tracks.Count);
            var settled = await updated.Task;
            Assert.Equal(10, settled.Tracks.Count);
            Assert.False(settled.Refreshing);
            Assert.Contains("no such host",
                settled.RefreshError);
            Assert.Contains("refresh failed",
                settled.StatusLine(Now));
            // LoadedAt untouched: still stale, so the
            // next open retries instead of serving the
            // failure as fresh for 10 minutes.
            Assert.Equal(Now.AddHours(-1),
                settled.LoadedAt);

            var again = await cache.LoadAsync();
            Assert.Equal(10, again.Tracks.Count);
            Assert.True(again.Refreshing);
            Assert.Equal(2, fetches);
        }

        [Fact]
        public async Task NoCacheFetchFailureNamesError()
        {
            var cache = Cache(() =>
                throw new InvalidOperationException(
                    "library fetch failed: GET " +
                    "https://tunes.example/data.json: " +
                    "no such host"), disk: null);
            var result = await cache.LoadAsync();
            Assert.Empty(result.Tracks);
            Assert.Contains("no such host", result.Error);
            Assert.Contains("no such host",
                result.StatusLine(Now));
        }
    }
}
