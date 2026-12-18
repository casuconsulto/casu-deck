using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Laplaya.Core;

namespace LaplayaWpf.Services
{
    public sealed class LibraryResult
    {
        public List<Track> Tracks { get; set; } = new List<Track>();
        public string Source { get; set; } = "";
        public string Error { get; set; } = "";
        public DateTime LoadedAt { get; set; }
    }

    // track library for search/browse (oz dec 18: the m00n
    // never appeared -- memory cache never expired and disk
    // cache was preferred even on force). now: memory cache
    // expires after StaleAfter; force/stale/first load fetch
    // GET {player_base}/data.json network-first, disk
    // data-cache.json (cache_dir / beside exe / beside
    // daemon) only as fallback, stamped with the file's
    // mtime so old disk data never masquerades as fresh.
    public sealed class LibraryService
    {
        private static readonly HttpClient Http = CreateHttp();
        private readonly IniStore _ini;
        private readonly DaemonService _daemon;
        private readonly Log _log;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private LibraryResult? _cached;
        // auto stale check: opening library/search after this
        // rechecks instead of serving boot-time tracks forever.
        public static readonly TimeSpan StaleAfter =
            TimeSpan.FromMinutes(10);

        public LibraryService(IniStore ini, DaemonService daemon, Log log)
        {
            _ini = ini;
            _daemon = daemon;
            _log = log;
        }

        private static HttpClient CreateHttp()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("casu-deck");
            return http;
        }

        public async Task<LibraryResult> LoadAsync(bool force = false)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!force && _cached != null && _cached.Tracks.Count > 0
                    && DateTime.UtcNow - _cached.LoadedAt < StaleAfter)
                    return _cached;
                var stale = _cached;
                // force/stale/first: network first (new
                // ingests), disk/stale-memory only as fallback.
                var url = _ini.Current.Web.TrimEnd('/') + "/data.json";
                string fetchError;
                try
                {
                    var text = await Http.GetStringAsync(url)
                        .ConfigureAwait(false);
                    var tracks = Library.ParseTracks(text);
                    if (tracks.Count > 0)
                    {
                        _cached = new LibraryResult
                        {
                            Tracks = tracks, Source = url,
                            LoadedAt = DateTime.UtcNow,
                        };
                        _log.Write("library: " + tracks.Count
                            + " tracks from " + url);
                        return _cached;
                    }
                    fetchError = "no tracks parsed from GET " + url;
                }
                catch (Exception ex)
                {
                    fetchError = "library fetch failed: GET " + url
                        + ": " + ex.Message;
                }
                _log.Write(fetchError
                    + " (falling back to disk/stale cache)");

                var daemonDir = Path.GetDirectoryName(
                    _daemon.ResolveDaemonPath()) ?? _ini.BaseDir;
                var candidates = new[]
                {
                    Path.Combine(_ini.Current.CacheDir,
                        "data-cache.json"),
                    Path.Combine(_ini.BaseDir, "data-cache.json"),
                    Path.Combine(daemonDir, "data-cache.json"),
                };
                var seen = new HashSet<string>(
                    StringComparer.OrdinalIgnoreCase);
                foreach (var path in candidates)
                {
                    if (!seen.Add(path)) continue;
                    try
                    {
                        if (!File.Exists(path)) continue;
                        // disk only wins over stale memory
                        // when the daemon synced it more
                        // recently than we loaded.
                        var mtime = File.GetLastWriteTimeUtc(path);
                        if (stale != null && stale.Tracks.Count > 0
                            && mtime <= stale.LoadedAt)
                            continue;
                        var text = await File.ReadAllTextAsync(path)
                            .ConfigureAwait(false);
                        var tracks = Library.ParseTracks(text);
                        if (tracks.Count > 0)
                        {
                            _cached = new LibraryResult
                            {
                                Tracks = tracks,
                                Source = path,
                                // honest age: expiry counts
                                // from the daemon's sync, not
                                // from this fallback read.
                                LoadedAt = mtime,
                            };
                            _log.Write("library: " + tracks.Count
                                + " tracks from " + path);
                            return _cached;
                        }
                    }
                    catch (Exception ex)
                    {
                        _log.Write("library cache read failed "
                            + path + ": " + ex.Message);
                    }
                }

                if (stale != null && stale.Tracks.Count > 0)
                    return stale;
                _cached = new LibraryResult
                {
                    Error = fetchError, Source = url,
                };
                return _cached;
            }
            finally { _gate.Release(); }
        }
    }
}
