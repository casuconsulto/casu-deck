using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Laplaya.Core
{
    // one library listing + where it came from and how old
    // it is. LoadedAt is when the data was synced (network
    // fetch time, or disk cache file mtime), never when a
    // fallback read happened -- old data must not
    // masquerade as fresh (oz dec 18, the m00n ingest).
    public sealed class LibrarySnapshot
    {
        public List<Track> Tracks { get; set; } =
            new List<Track>();
        public string Source { get; set; } = "";
        public string Error { get; set; } = "";
        public DateTime LoadedAt { get; set; }
        // a background network refresh is in flight; this
        // snapshot is what to paint meanwhile.
        public bool Refreshing { get; set; }
        // last background refresh failure, when this
        // snapshot is the cache that stayed on screen.
        public string RefreshError { get; set; } = "";

        public bool HasTracks => Tracks.Count > 0;

        public LibrarySnapshot With(bool refreshing,
            string refreshError = "")
        {
            return new LibrarySnapshot
            {
                Tracks = Tracks,
                Source = Source,
                Error = Error,
                LoadedAt = LoadedAt,
                Refreshing = refreshing,
                RefreshError = refreshError,
            };
        }

        // honest status: count, source, age when it is old
        // enough to matter, refresh state. disk paths are
        // named as disk cache, not a raw filesystem path.
        public string StatusLine(DateTime nowUtc)
        {
            if (Error != "" && !HasTracks) return Error;
            var src = Source.EndsWith("data-cache.json",
                    StringComparison.OrdinalIgnoreCase)
                ? "disk cache" : Source;
            var line = Tracks.Count + " tracks";
            if (src != "") line += " · " + src;
            if (LoadedAt != default)
            {
                var age = nowUtc - LoadedAt;
                if (age >= TimeSpan.FromMinutes(2))
                    line += " · " + AgeText(age) + " old";
            }
            if (Refreshing) line += " · refreshing…";
            else if (RefreshError != "")
                line += " · refresh failed, showing cache";
            return line;
        }

        private static string AgeText(TimeSpan age)
        {
            if (age.TotalDays >= 1)
                return (int)age.TotalDays + "d";
            if (age.TotalHours >= 1)
                return (int)age.TotalHours + "h";
            return Math.Max(1, (int)age.TotalMinutes) + "m";
        }
    }

    // stale-while-revalidate library cache (oz dec 19
    // 02:22 cst: "loading library seems to take forever" --
    // first open after an update restart blocked ~30s on
    // network-first fetch while the daemon's disk cache
    // held 2355 tracks ready in ms; flaky dns ate the
    // whole http timeout before fallback was consulted).
    //
    // rules, preserving dec 18 freshness:
    // - cached (memory, else disk) paints immediately,
    //   always. network never blocks first paint when
    //   any cache exists.
    // - stale (> StaleAfter) or force starts ONE shared
    //   background refresh; concurrent callers join it
    //   instead of queueing separate fetches. onUpdated
    //   fires (pool thread; marshal to ui) when it
    //   settles, success or failure, with the snapshot
    //   to repaint -- fresh ingests land without
    //   reopening the window.
    // - fresh cache (< StaleAfter, incl. disk mtime --
    //   the daemon synced it from the same data.json)
    //   skips the network entirely, as memory cache did.
    // - no cache at all: the one case that still waits
    //   on network, sharing the single in-flight fetch.
    // - refresh failure keeps the cache on screen and
    //   LoadedAt untouched, so the next open retries.
    public sealed class LibraryCache
    {
        public static readonly TimeSpan StaleAfter =
            TimeSpan.FromMinutes(10);

        private readonly Func<Task<LibrarySnapshot>> _fetch;
        private readonly Func<Task<LibrarySnapshot?>>
            _readDisk;
        private readonly Func<DateTime> _now;
        private readonly Action<string>? _log;
        private readonly object _lock = new object();
        private LibrarySnapshot? _cached;
        private Task<LibrarySnapshot>? _inflight;
        private Task<LibrarySnapshot?>? _diskInflight;

        public LibraryCache(
            Func<Task<LibrarySnapshot>> fetch,
            Func<Task<LibrarySnapshot?>> readDisk,
            Func<DateTime>? now = null,
            Action<string>? log = null)
        {
            _fetch = fetch;
            _readDisk = readDisk;
            _now = now ?? (() => DateTime.UtcNow);
            _log = log;
        }

        public LibrarySnapshot? Current
        {
            get { lock (_lock) return _cached; }
        }

        private bool IsFresh(LibrarySnapshot s) =>
            s.HasTracks && _now() - s.LoadedAt < StaleAfter;

        public async Task<LibrarySnapshot> LoadAsync(
            bool force = false,
            Action<LibrarySnapshot>? onUpdated = null)
        {
            var cached = Current;
            if (cached != null && cached.HasTracks)
                return Serve(cached, force, onUpdated);

            // first load after restart: disk cache is a
            // local file read, not a network wait.
            var disk = await ReadDiskShared()
                .ConfigureAwait(false);
            if (disk != null && disk.HasTracks)
            {
                lock (_lock)
                {
                    if (_cached == null ||
                        disk.LoadedAt > _cached.LoadedAt)
                        _cached = disk;
                    cached = _cached;
                }
                return Serve(cached, force, onUpdated);
            }

            // a concurrent caller may have landed the
            // fetch while we read disk; serve that
            // instead of fetching again.
            cached = Current;
            if (cached != null && cached.HasTracks)
                return Serve(cached, force, onUpdated);

            // nothing cached anywhere: wait on the shared
            // fetch; caller gets the settled result (or
            // the named error) directly.
            return await StartOrJoinRefresh()
                .ConfigureAwait(false);
        }

        // force-refresh to completion, for callers that
        // report the outcome (palette recheck, pond
        // listing). joins an in-flight refresh instead
        // of starting a second fetch.
        public Task<LibrarySnapshot> RefreshAsync() =>
            StartOrJoinRefresh();

        private LibrarySnapshot Serve(LibrarySnapshot cached,
            bool force,
            Action<LibrarySnapshot>? onUpdated)
        {
            if (!force && IsFresh(cached))
            {
                bool busy;
                lock (_lock)
                    busy = _inflight != null &&
                        !_inflight.IsCompleted;
                return cached.With(refreshing: busy);
            }
            var refresh = StartOrJoinRefresh();
            if (onUpdated != null)
                _ = refresh.ContinueWith(
                    t => onUpdated(t.Result),
                    TaskScheduler.Default);
            return cached.With(refreshing: true);
        }

        private Task<LibrarySnapshot> StartOrJoinRefresh()
        {
            lock (_lock)
            {
                if (_inflight != null &&
                    !_inflight.IsCompleted)
                    return _inflight;
                var task = RunRefreshAsync();
                _inflight = task;
                _ = task.ContinueWith(_ =>
                {
                    lock (_lock)
                    {
                        if (ReferenceEquals(_inflight, task))
                            _inflight = null;
                    }
                }, TaskScheduler.Default);
                return task;
            }
        }

        private async Task<LibrarySnapshot> RunRefreshAsync()
        {
            try
            {
                var fresh = await _fetch()
                    .ConfigureAwait(false);
                if (!fresh.HasTracks)
                    throw new InvalidOperationException(
                        fresh.Error != "" ? fresh.Error
                            : "no tracks parsed");
                var settled = fresh.With(refreshing: false);
                lock (_lock) _cached = settled;
                return settled;
            }
            catch (Exception ex)
            {
                _log?.Invoke("library refresh failed: " +
                    ex.Message +
                    " (keeping cached library)");
                var cached = Current;
                if (cached != null && cached.HasTracks)
                    return cached.With(refreshing: false,
                        refreshError: ex.Message);
                return new LibrarySnapshot
                {
                    Error = ex.Message,
                    LoadedAt = _now(),
                };
            }
        }

        private Task<LibrarySnapshot?> ReadDiskShared()
        {
            lock (_lock)
            {
                if (_diskInflight != null &&
                    !_diskInflight.IsCompleted)
                    return _diskInflight;
                var task = ReadDiskSafeAsync();
                _diskInflight = task;
                _ = task.ContinueWith(_ =>
                {
                    lock (_lock)
                    {
                        if (ReferenceEquals(
                                _diskInflight, task))
                            _diskInflight = null;
                    }
                }, TaskScheduler.Default);
                return task;
            }
        }

        private async Task<LibrarySnapshot?>
            ReadDiskSafeAsync()
        {
            try
            {
                return await _readDisk()
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _log?.Invoke("library disk cache read " +
                    "failed: " + ex.Message);
                return null;
            }
        }
    }
}
