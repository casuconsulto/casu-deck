using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Laplaya.Core;

namespace LaplayaWpf.Services
{
    // track library for search/browse. stale-while-
    // revalidate (oz dec 19 02:22 cst): memory/disk cache
    // paints immediately, network refresh runs in the
    // background and repaints via onUpdated when it lands.
    // dec 18 freshness preserved by core LibraryCache:
    // stale-after 10min rechecks on open, force always
    // fetches, disk stamped with file mtime so old data
    // never masquerades as fresh, fresh ingests appear
    // without reopening the window.
    //
    // timeout note (tacitus inference, unratified): the
    // 30s http timeout stays. it no longer blocks paint
    // when any cache exists, and shortening it would
    // risk background refresh never landing on a slow
    // link, leaving stale data forever. the no-cache
    // case names the source in the window status instead.
    public sealed class LibraryService
    {
        private static readonly HttpClient Http = CreateHttp();
        private readonly IniStore _ini;
        private readonly DaemonService _daemon;
        private readonly Log _log;
        private readonly LibraryCache _cache;

        public LibraryService(IniStore ini, DaemonService daemon, Log log)
        {
            _ini = ini;
            _daemon = daemon;
            _log = log;
            _cache = new LibraryCache(FetchAsync,
                ReadDiskAsync, log: msg => _log.Write(msg));
        }

        private static HttpClient CreateHttp()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("casu-deck");
            return http;
        }

        public string SourceUrl =>
            _ini.Current.Web.TrimEnd('/') + "/data.json";

        // returns cached tracks immediately when any cache
        // exists (Refreshing=true while the background
        // recheck runs; onUpdated fires on a pool thread
        // when it settles -- marshal to ui). only a
        // cache-less first load waits on the network.
        public Task<LibrarySnapshot> LoadAsync(
            bool force = false,
            Action<LibrarySnapshot>? onUpdated = null) =>
            _cache.LoadAsync(force, onUpdated);

        // force-refresh to completion for outcome-reporting
        // callers (palette recheck, pond listing); joins
        // an in-flight refresh rather than refetching.
        public Task<LibrarySnapshot> RefreshAsync() =>
            _cache.RefreshAsync();

        private async Task<LibrarySnapshot> FetchAsync()
        {
            var url = SourceUrl;
            string text;
            try
            {
                text = await Http.GetStringAsync(url)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "library fetch failed: GET " + url +
                    ": " + ex.Message);
            }
            var tracks = Library.ParseTracks(text);
            if (tracks.Count == 0)
                throw new InvalidOperationException(
                    "no tracks parsed from GET " + url);
            _log.Write("library: " + tracks.Count
                + " tracks from " + url);
            return new LibrarySnapshot
            {
                Tracks = tracks,
                Source = url,
                LoadedAt = DateTime.UtcNow,
            };
        }

        // daemon-synced disk cache, newest candidate wins;
        // stamped with the file's mtime (honest age).
        private async Task<LibrarySnapshot?> ReadDiskAsync()
        {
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
            LibrarySnapshot? best = null;
            foreach (var path in candidates)
            {
                if (!seen.Add(path)) continue;
                try
                {
                    if (!File.Exists(path)) continue;
                    var mtime = File.GetLastWriteTimeUtc(path);
                    if (best != null && mtime <= best.LoadedAt)
                        continue;
                    var text = await File.ReadAllTextAsync(path)
                        .ConfigureAwait(false);
                    var tracks = Library.ParseTracks(text);
                    if (tracks.Count == 0) continue;
                    best = new LibrarySnapshot
                    {
                        Tracks = tracks,
                        Source = path,
                        LoadedAt = mtime,
                    };
                    _log.Write("library: " + tracks.Count
                        + " tracks from " + path);
                }
                catch (Exception ex)
                {
                    _log.Write("library cache read failed "
                        + path + ": " + ex.Message);
                }
            }
            return best;
        }
    }
}
