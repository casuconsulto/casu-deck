using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using Laplaya.Core;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // retention-pond interface (ctrl+alt+win+r): health, library
    // counts per source/artist, queue jobs + failures, add-url,
    // update track listing. all pond calls go through the player
    // api proxy {api}/add/api/... authed with the existing oz
    // token; the pond credential never reaches this client.
    public partial class PondWindow : Window
    {
        private readonly AppServices _services;
        private readonly IAppHost _host;
        private int _refreshGen;
        private static readonly HttpClient Http =
            new HttpClient { Timeout = TimeSpan.FromSeconds(30) };

        public PondWindow(AppServices services, IAppHost host)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            _services = services;
            _host = host;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += async (_, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
                else if (e.Key == Key.Enter && UrlBox.IsKeyboardFocusWithin)
                {
                    e.Handled = true;
                    await Guard(AddUrlAsync);
                }
            };
            Loaded += async (_, _) => await Guard(RefreshAllAsync);
        }

        private string PondUrl(string path) =>
            _services.Config.Api + "/add" + path;

        private HttpRequestMessage Request(HttpMethod method, string path,
            string? jsonBody = null)
        {
            var req = new HttpRequestMessage(method, PondUrl(path));
            var token = _services.Config.Token;
            if (token != "")
                req.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer", token);
            if (jsonBody != null)
                req.Content = new StringContent(jsonBody, Encoding.UTF8,
                    "application/json");
            return req;
        }

        private async Task<string> GetAsync(string path)
        {
            using var req = Request(HttpMethod.Get, path);
            using var resp = await Http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
                throw new InvalidOperationException(
                    "pond " + path + " http " + (int)resp.StatusCode +
                    ": " + Trim(text));
            return text;
        }

        private static string Trim(string s) =>
            s.Length > 200 ? s.Substring(0, 200) : s;

        private async Task RefreshAllAsync()
        {
            // generation guard: overlapping refreshes (manual +
            // post-add) must not let the older completion
            // overwrite newer stats/jobs
            int gen = ++_refreshGen;
            if (_services.Config.Token == "")
            {
                HealthText.Text = "no oz token -- authenticate in options";
                StatusText.Text = "pond needs the oz token (see options)";
            }
            // library stats (local listing, no pond auth
            // needed); cached paints instantly, background
            // refresh repaints stats when it lands (dec 19)
            var lib = await _services.Library.LoadAsync(
                force: false, fresh =>
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (gen == _refreshGen)
                            StatsList.ItemsSource =
                                PondStats.Lines(fresh.Tracks);
                    })));
            if (gen != _refreshGen) return;
            StatsList.ItemsSource = PondStats.Lines(lib.Tracks);
            // pond health + queue
            try
            {
                var status = PondStatus.Parse(await GetAsync("/api/status"));
                if (gen != _refreshGen) return;
                if (status != null)
                {
                    HealthText.Text = "pond up · v" + status.Version;
                    SummaryText.Text = status.Summary +
                        (status.Delegates.Count > 0
                            ? "\n" + string.Join("\n", status.Delegates)
                            : "");
                }
                var jobs = PondJobs.Parse(await GetAsync("/api/queue"));
                if (gen != _refreshGen) return;
                JobsList.ItemsSource = jobs
                    .OrderBy(j => j.Status == "failed" ? 0
                        : j.Status == "downloading" || j.Status == "tagging" ? 1
                        : j.Status == "queued" ? 2 : 3)
                    .Take(200)
                    .ToList();
                StatusText.Text = jobs.Count + " jobs · " +
                    jobs.Count(j => j.Status == "failed") + " failed";
            }
            catch (Exception ex)
            {
                if (gen != _refreshGen) return;
                HealthText.Text = "pond unreachable";
                StatusText.Text = ex.Message;
                _services.Log.Error("pond refresh", ex);
            }
        }

        private async Task AddUrlAsync()
        {
            var url = UrlBox.Text.Trim();
            if (url == "")
            {
                StatusText.Text = "paste a url first";
                UrlBox.Focus();
                return;
            }
            StatusText.Text = "reading the link…";
            var body = JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["source"] = PondStats.InferSource(url),
                ["playlist_url"] = url,
                ["oztoken"] = _services.Config.Token,
            });
            using var req = Request(HttpMethod.Post, "/api/enqueue", body);
            using var resp = await Http.SendAsync(req);
            var text = await resp.Content.ReadAsStringAsync();
            if (!resp.IsSuccessStatusCode)
            {
                StatusText.Text = "pond add failed http " +
                    (int)resp.StatusCode + ": " + Trim(text);
                return;
            }
            try
            {
                using var doc = JsonDocument.Parse(text);
                var r = doc.RootElement;
                var error = r.TryGetProperty("error", out var ev) &&
                    ev.ValueKind == JsonValueKind.String
                    ? ev.GetString() ?? "" : "";
                if (error != "")
                {
                    StatusText.Text = error;
                    return;
                }
                var queued = r.TryGetProperty("queued", out var qv) &&
                    qv.ValueKind == JsonValueKind.Number
                    ? (int)qv.GetDouble() : 0;
                StatusText.Text = "queued " + queued + " track" +
                    (queued == 1 ? "" : "s") + " in the pond";
                UrlBox.Text = "";
            }
            catch (JsonException)
            {
                StatusText.Text = "pond answered: " + Trim(text);
            }
            await RefreshAllAsync();
        }

        private async Task RefreshListingAsync()
        {
            // daemon resyncs its library from data.json; this
            // window reloads the listing + counts. player data
            // itself refreshes via live pond merge server-side.
            var error = await _services.SendAsync("library-refresh");
            // outcome-reporting: await refresh completion
            var lib = await _services.Library.RefreshAsync();
            StatsList.ItemsSource = PondStats.Lines(lib.Tracks);
            StatusText.Text = error != ""
                ? error
                : "track listing updated: " + lib.Tracks.Count +
                  " tracks (daemon resync requested)";
            await RefreshAllAsync();
        }

        private async void AddUrlBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(AddUrlAsync);
        private async void RefreshListingBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(RefreshListingAsync);
        private async void RefreshBtn_Click(object sender, RoutedEventArgs e) =>
            await Guard(RefreshAllAsync);
        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();

        private async Task Guard(Func<Task> action)
        {
            try { await action(); }
            catch (Exception ex)
            {
                _services.Log.Error("pond window", ex);
                StatusText.Text = ex.Message;
            }
        }
    }
}
