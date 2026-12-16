using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Laplaya.Core;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // deck-side prompt dispatch -> api host -> 343-harness
    // (docs/prompt-harness.md). stateless cold dispatch:
    // assemble bootstrap fresh from the onboarding front
    // door, one request, one reply, one history jsonl
    // record. bootstrap failure never dispatches
    // unbootstrapped; failures fall back to the outbox
    // when configured (honest queue, never auto-resend).
    public sealed class PromptDispatchService
    {
        private static readonly HttpClient Http = new HttpClient
        {
            // per-dispatch cts owns the timeout so user
            // cancel and timeout stay distinguishable
            Timeout = Timeout.InfiniteTimeSpan,
        };

        private readonly IniStore _ini;
        private readonly Log _log;

        public PromptDispatchService(IniStore ini, Log log)
        {
            _ini = ini;
            _log = log;
        }

        public PromptConfig CurrentConfig => _ini.Current.Prompt;

        // phase callback: "assembling bootstrap" /
        // "dispatching" for the window status line.
        public async Task<PromptOutcome> DispatchAsync(
            string prompt, string? carriedPrompt,
            string? carriedReply, Action<string>? phase,
            CancellationToken userCancel)
        {
            var sw = Stopwatch.StartNew();
            var outcome = new PromptOutcome
            {
                Prompt = prompt,
                CarryContext = carriedPrompt != null &&
                    carriedReply != null,
                Ts = DateTimeOffset.UtcNow,
            };
            // fresh config + bouncer session per dispatch:
            // ini edits and la.irc login land without restart
            var cfg = (await _ini.LoadAsync()
                .ConfigureAwait(false)).Prompt;
            var bouncer = await _ini.SectionValuesAsync(
                "bouncer").ConfigureAwait(false);

            PromptOutcome Finish(string status, string kind,
                string detail)
            {
                outcome.Status = status;
                outcome.ErrorKind = kind;
                outcome.ErrorDetail = detail;
                outcome.LatencyMs = sw.ElapsedMilliseconds;
                if (status == "failed" && cfg.OutboxFallback)
                    outcome.OutboxAppended =
                        AppendOutbox(cfg, outcome);
                AppendLog(cfg, outcome);
                _log.Write("prompt dispatch " + status +
                    (kind == "" ? "" : " " + kind) + " (" +
                    outcome.LatencyMs + "ms, pack " +
                    cfg.Pack + ", routing " +
                    cfg.RoutingClass + ")");
                return outcome;
            }

            if (cfg.Error != "")
                return Finish("failed", "config_error",
                    cfg.Error);
            if (!cfg.DispatchEnabled)
            {
                // endpoint empty: outbox-only by choice
                outcome.OutboxAppended =
                    AppendOutbox(cfg, outcome);
                return Finish("outbox_only", "", "");
            }

            var session = BouncerSession(bouncer);
            var (token, authSource) =
                PromptWire.SelectAuth(cfg, session);
            outcome.AuthSource = authSource;
            if (token == "")
                return Finish("failed", "auth_unavailable",
                    "no [prompt] token and no [bouncer] " +
                    "passcode session; log in via la.irc " +
                    "or set [prompt] token");

            using var timeout = new CancellationTokenSource(
                TimeSpan.FromSeconds(cfg.TimeoutSecs));
            using var linked = CancellationTokenSource
                .CreateLinkedTokenSource(userCancel,
                    timeout.Token);
            var ct = linked.Token;
            string stage = "bootstrap";
            try
            {
                phase?.Invoke("assembling bootstrap");
                var welcomeTask = FetchPiece(cfg, "welcome",
                    cfg.WelcomeUrl, ct);
                var packTask = FetchPiece(cfg, "pack",
                    cfg.PackUrl, ct);
                var currentTask = FetchPiece(cfg,
                    "current-state", cfg.CurrentStateUrl, ct);
                var pieces = await Task.WhenAll(welcomeTask,
                    packTask, currentTask)
                    .ConfigureAwait(false);
                outcome.Bootstrap.AddRange(pieces);
                var system = PromptBootstrap.AssembleSystem(
                    pieces[0], pieces[1], pieces[2],
                    cfg.Pack, cfg.Tier);
                var user = PromptBootstrap.AssembleUser(
                    prompt, carriedPrompt, carriedReply);

                stage = "dispatch";
                phase?.Invoke("dispatching");
                using var req = new HttpRequestMessage(
                    HttpMethod.Post, cfg.Endpoint);
                req.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer",
                        token);
                foreach (var (name, value) in
                    PromptWire.RoutingHeaders(cfg))
                    req.Headers.TryAddWithoutValidation(name,
                        value);
                req.Content = new StringContent(
                    PromptWire.BuildRequestBody(cfg, system,
                        user),
                    Encoding.UTF8, "application/json");
                using var resp = await Http.SendAsync(req, ct)
                    .ConfigureAwait(false);
                var body = await resp.Content
                    .ReadAsStringAsync(ct)
                    .ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    var (kind, detail) = PromptWire.MapError(
                        (int)resp.StatusCode, body);
                    return Finish("failed", kind, detail);
                }
                var reply = PromptWire.ParseReply(body);
                if (reply == null)
                    return Finish("failed", "malformed_reply",
                        "2xx without choices[0].message." +
                        "content: " +
                        PromptWire.Truncate(body.Trim(), 300));
                outcome.Reply = reply.Text;
                outcome.Model = reply.Model;
                outcome.Provider = reply.Provider;
                outcome.UsageJson = reply.UsageJson;
                return Finish("answered", "", "");
            }
            catch (OperationCanceledException)
                when (userCancel.IsCancellationRequested)
            {
                // cancelled logs as cancelled; no outbox
                // fallback (oz chose to stop it), no reply
                // rendered if the harness later completes
                return Finish("cancelled", "cancelled",
                    "cancelled by oz during " + stage);
            }
            catch (OperationCanceledException)
                when (timeout.IsCancellationRequested)
            {
                return Finish("failed",
                    stage == "bootstrap"
                        ? "bootstrap_unavailable"
                        : "dispatch_timeout",
                    stage + " exceeded [prompt] " +
                    "timeout_secs=" + cfg.TimeoutSecs);
            }
            catch (BootstrapException ex)
            {
                return Finish("failed",
                    "bootstrap_unavailable", ex.Message);
            }
            catch (HttpRequestException ex)
            {
                return Finish("failed",
                    stage == "bootstrap"
                        ? "bootstrap_unavailable"
                        : "endpoint_unreachable",
                    ex.Message);
            }
            catch (Exception ex)
            {
                _log.Error("prompt dispatch", ex);
                return Finish("failed", "dispatch_error",
                    ex.Message);
            }
        }

        private sealed class BootstrapException : Exception
        {
            public BootstrapException(string message)
                : base(message) { }
        }

        private async Task<BootstrapPiece> FetchPiece(
            PromptConfig cfg, string name, string url,
            CancellationToken ct)
        {
            using var req = new HttpRequestMessage(
                HttpMethod.Get, url);
            if (cfg.OnboardingToken != "")
                req.Headers.Authorization =
                    new AuthenticationHeaderValue("Bearer",
                        cfg.OnboardingToken);
            using var resp = await Http.SendAsync(req, ct)
                .ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
                throw new BootstrapException(name + " fetch " +
                    url + " -> http " +
                    (int)resp.StatusCode);
            var text = await resp.Content.ReadAsStringAsync(ct)
                .ConfigureAwait(false);
            if (text.Trim() == "")
                throw new BootstrapException(name + " fetch " +
                    url + " -> empty body");
            return PromptBootstrap.Piece(name, url, text);
        }

        // [bouncer] session, expiry honored the same way
        // BouncerClient honors it (24h ttl, session_exp ms)
        private static string BouncerSession(
            System.Collections.Generic.Dictionary<string,
                string> bouncer)
        {
            if (!bouncer.TryGetValue("session", out var s) ||
                s == "")
                return "";
            if (bouncer.TryGetValue("session_exp", out var exp) &&
                long.TryParse(exp, out var expMs) &&
                expMs > 0 &&
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                    > expMs)
                return "";
            return s;
        }

        private string OutboxPath(PromptConfig cfg)
        {
            var dir = Path.GetDirectoryName(_ini.IniPath)
                ?? ".";
            return Path.Combine(dir,
                PromptConfig.OutboxFileName);
        }

        private bool AppendOutbox(PromptConfig cfg,
            PromptOutcome outcome)
        {
            try
            {
                File.AppendAllText(OutboxPath(cfg),
                    PromptLog.BuildOutboxLine(outcome.Ts,
                        outcome.Prompt,
                        outcome.ErrorKind) + "\n");
                return true;
            }
            catch (Exception ex)
            {
                _log.Error("prompt outbox append", ex);
                return false;
            }
        }

        private void AppendLog(PromptConfig cfg,
            PromptOutcome outcome)
        {
            try
            {
                var dir = Path.GetDirectoryName(cfg.LogPath);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.AppendAllText(cfg.LogPath,
                    PromptLog.BuildRecord(cfg, outcome) +
                    "\n");
            }
            catch (Exception ex)
            {
                // log failure must not fake the outcome;
                // it lands in the deck log by name
                _log.Error("prompt history append to " +
                    cfg.LogPath, ex);
            }
        }
    }
}
