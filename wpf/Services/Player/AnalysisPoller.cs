using System;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using Laplaya.Core.Player;

namespace LaplayaWpf.Services
{
    // polls the daemon `analysis` verb while a visual surface
    // is open (eq background, visualizer windows). ~30fps,
    // non-overlapping, quiet on failure (daemon offline just
    // freezes the last frame; the bar already says offline).
    // frames arrive on the ui thread.
    public sealed class AnalysisPoller : IDisposable
    {
        private readonly AppServices _services;
        private readonly Dispatcher _dispatcher;
        private readonly Action<AnalysisFrame> _onFrame;
        private readonly int _bands;
        private readonly int _scopePoints;
        private CancellationTokenSource? _cts;
        private bool _inFlight;

        public AnalysisPoller(AppServices services,
            Action<AnalysisFrame> onFrame,
            int bands = 128, int scopePoints = 512)
        {
            _services = services;
            _dispatcher = Dispatcher.CurrentDispatcher;
            _onFrame = onFrame;
            _bands = bands;
            _scopePoints = scopePoints;
        }

        public void Start()
        {
            if (_cts != null) return;
            _cts = new CancellationTokenSource();
            _ = LoopAsync(_cts.Token);
        }

        public void Stop()
        {
            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;
        }

        public void Dispose() => Stop();

        private async Task LoopAsync(CancellationToken ct)
        {
            int consecutiveErrors = 0;
            while (!ct.IsCancellationRequested)
            {
                var started = DateTime.UtcNow;
                if (!_inFlight)
                {
                    _inFlight = true;
                    try
                    {
                        // fresh args per poll: JsonNode single-
                        // parent rule (see Protocol.BuildRequest)
                        var args = new JsonObject
                        {
                            ["bands"] = _bands,
                            ["scope_points"] = _scopePoints,
                        };
                        var resp = await _services.Protocol
                            .SendAsync("analysis", args, ct, quiet: true)
                            .ConfigureAwait(false);
                        if (resp.Ok)
                        {
                            consecutiveErrors = 0;
                            var frame = AnalysisFrame.Parse(resp.Raw);
                            if (frame != null)
                                await _dispatcher.InvokeAsync(
                                    () => _onFrame(frame));
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                    catch (Exception ex)
                    {
                        // throttle: 30fps error spam buried the
                        // log (and diagnostics) dec 16 2026
                        consecutiveErrors++;
                        if (consecutiveErrors == 1 ||
                            consecutiveErrors % 150 == 0)
                            _services.Log.Write("analysis poll: " +
                                ex.Message + " (x" +
                                consecutiveErrors + ")");
                    }
                    finally
                    {
                        _inFlight = false;
                    }
                }
                int elapsed = (int)(DateTime.UtcNow - started)
                    .TotalMilliseconds;
                int wait = Math.Max(5, 33 - elapsed);
                try
                {
                    await Task.Delay(wait, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }
}
