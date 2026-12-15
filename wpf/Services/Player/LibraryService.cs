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
    }

    // track library for search: data-cache.json (cache_dir / beside
    // exe / beside daemon) first, GET {player_base}/data.json as
    // fallback. cached in memory; refresh forces a re-read.
    public sealed class LibraryService
    {
        private static readonly HttpClient Http = CreateHttp();
        private readonly IniStore _ini;
        private readonly DaemonService _daemon;
        private readonly Log _log;
        private readonly SemaphoreSlim _gate = new SemaphoreSlim(1, 1);
        private LibraryResult? _cached;

        public LibraryService(IniStore ini, DaemonService daemon, Log log)
        {
            _ini = ini;
            _daemon = daemon;
            _log = log;
        }

        private static HttpClient CreateHttp()
        {
            var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("laplaya-wpf");
            return http;
        }

        public async Task<LibraryResult> LoadAsync(bool force = false)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (!force && _cached != null && _cached.Tracks.Count > 0)
                    return _cached;

                var daemonDir = Path.GetDirectoryName(_daemon.ResolveDaemonPath())
                    ?? _ini.BaseDir;
                var candidates = new[]
                {
                    Path.Combine(_ini.Current.CacheDir, "data-cache.json"),
                    Path.Combine(_ini.BaseDir, "data-cache.json"),
                    Path.Combine(daemonDir, "data-cache.json"),
                };
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var path in candidates)
                {
                    if (!seen.Add(path)) continue;
                    try
                    {
                        if (!File.Exists(path)) continue;
                        var text = await File.ReadAllTextAsync(path)
                            .ConfigureAwait(false);
                        var tracks = Library.ParseTracks(text);
                        if (tracks.Count > 0)
                        {
                            _cached = new LibraryResult
                            {
                                Tracks = tracks,
                                Source = path,
                            };
                            _log.Write("library: " + tracks.Count + " tracks from " + path);
                            return _cached;
                        }
                    }
                    catch (Exception ex)
                    {
                        _log.Write("library cache read failed " + path + ": " + ex.Message);
                    }
                }

                var url = _ini.Current.Web.TrimEnd('/') + "/data.json";
                try
                {
                    var text = await Http.GetStringAsync(url).ConfigureAwait(false);
                    var tracks = Library.ParseTracks(text);
                    _cached = new LibraryResult { Tracks = tracks, Source = url };
                    if (tracks.Count == 0)
                        _cached.Error = "no tracks parsed from GET " + url;
                    _log.Write("library: " + tracks.Count + " tracks from " + url);
                    return _cached;
                }
                catch (Exception ex)
                {
                    var msg = "library fetch failed: GET " + url + ": " + ex.Message;
                    _log.Write(msg);
                    _cached = new LibraryResult { Error = msg, Source = url };
                    return _cached;
                }
            }
            finally { _gate.Release(); }
        }
    }
}
