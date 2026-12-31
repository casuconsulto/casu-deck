using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaIrc
{
    // la.irc transport (oz dec 16 2026; extracted to
    // modules/la.irc dec 20 2026): wpf-direct client of
    // the bownser api-host contract ([bouncer] base_url).
    // no daemon
    // involvement -- the deck is one more client, same as
    // hardchats. auth v1: passcode session like hardchats
    // (POST /auth -> session token persisted in ini
    // [bouncer] session, 24h ttl, expiry returns to login);
    // ini [bouncer] token= bearer override + base_url=
    // override exist for the future dedicated deck token.
    // passcode itself is never persisted or logged; neither
    // is any token.
    public sealed class BouncerClient : IDisposable
    {
        // instance, not static: a static handler pool
        // would outlive the generation and pin the
        // collectible context (la.irc extraction)
        // cookies OFF (oz dec 29 2026): the default
        // container silently renewed the rest session
        // cookie while the bearer token the ws dials
        // with expired -- rest kept working, ws 401'd
        // into capped backoff, and the 401 probe passed
        // on the cookie so login was never offered.
        // bearer is the one credential; sliding renewal
        // arrives as X-Session-Token and is persisted
        // in CaptureRenewedSession.
        private readonly HttpClient Http = new HttpClient(
            new HttpClientHandler { UseCookies = false })
        {
            Timeout = TimeSpan.FromSeconds(20),
        };

        private readonly IModuleHostContext _host;
        private readonly CancellationTokenSource _cts =
            new CancellationTokenSource();
        private readonly SemaphoreSlim _sendGate =
            new SemaphoreSlim(1, 1);
        private ClientWebSocket? _ws;
        private Task? _loop;
        private string _baseUrl = IrcWire.DefaultBaseUrl;
        private string _token = "";
        private bool _tokenIsSession;
        private long _lastSeq;
        private bool _started;
        // force-connect wake for the backoff delay
        private TaskCompletionSource<bool>? _wake;
        private volatile bool _forceReset;
        // status reconcile: rest success while ws is
        // down means sends work; say so instead of a
        // bare backoff countdown
        private DateTimeOffset _restOkAt;
        private int _backoffSec;
        private bool _inBackoff;

        // raised on background threads; window marshals
        public event Action<IrcEnvelope>? Envelope;
        // human connection state: "connected", "reconnecting
        // in Ns", "disconnected", "login needed", ...
        public event Action<string>? ConnectionChanged;
        public event Action? NeedsLogin;

        public bool Connected { get; private set; }
        public bool HasToken => _token != "";
        public string BaseUrl => _baseUrl;

        public BouncerClient(IModuleHostContext host)
        {
            _host = host;
        }

        // read ini [bouncer] and start the connect loop.
        // idempotent; safe to call on every slide-out open.
        public async Task StartAsync()
        {
            if (_started)
            {
                // reopening the panel retries a parked
                // ini session before asking passcode
                await RefreshAsync().ConfigureAwait(false);
                return;
            }
            _started = true;
            await ReloadConfigAsync().ConfigureAwait(false);
            _loop = Task.Run(() => ConnectLoopAsync(_cts.Token));
        }

        private async Task ReloadConfigAsync()
        {
            var values = _host.GetIniSection("bouncer");
            string Get(string key) =>
                values.TryGetValue(key, out var v) ? v.Trim() : "";
            // endpoints from the config layer (ini/env/default
            // + upload-token derived from base host there)
            var cfg = _host.GetIrcConfig();
            _uploadTokenUrl = cfg.BouncerUploadTokenUrl;
            _baseUrl = cfg.BouncerBaseUrl;
            var token = Get("token");
            // slice 3: [bouncer] token= is the deck-core-minted
            // unified-auth module token (15m, token_exp unix s).
            // expired = degrade named, never delete credential,
            // never kill shell; deck core re-mints.
            if (token != "" &&
                long.TryParse(Get("token_exp"), out var texp) &&
                texp > 0 &&
                texp <= DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            {
                _host.Log("irc: module token expired " +
                    "(token_exp passed); la.irc degraded until " +
                    "deck core re-mints (deck-auth token-irc)");
                token = "";
            }
            if (token != "")
            {
                _token = token;
                _tokenIsSession = false;
            }
            else
            {
                _token = Get("session");
                _tokenIsSession = _token != "";
                // expired session (24h ttl): drop it here so
                // the panel opens on login, not on a 401 loop
                if (_token != "" &&
                    long.TryParse(Get("session_exp"), out var exp) &&
                    exp > 0 &&
                    exp <= DateTimeOffset.UtcNow
                        .ToUnixTimeMilliseconds())
                {
                    _token = "";
                    _tokenIsSession = false;
                    _host.Log("irc: stored session " +
                        "expired (session_exp passed); " +
                        "clearing");
                    await _host.SetIniValuesAsync(new[]
                    {
                        new ModuleIniWrite
                        {
                            Section = "bouncer",
                            Key = "session", Value = null,
                        },
                        new ModuleIniWrite
                        {
                            Section = "bouncer",
                            Key = "session_exp",
                            Value = null,
                        },
                    }).ConfigureAwait(false);
                }
            }
        }

        // passcode login. returns "" on success (connect loop
        // picks the new session up), honest error otherwise.
        public async Task<string> LoginAsync(string passcode)
        {
            try
            {
                using var req = new HttpRequestMessage(
                    HttpMethod.Post, _baseUrl + "/auth");
                req.Content = new StringContent(
                    IrcWire.AuthBody(passcode),
                    Encoding.UTF8, "application/json");
                using var resp = await Http.SendAsync(req)
                    .ConfigureAwait(false);
                var body = await resp.Content
                    .ReadAsStringAsync().ConfigureAwait(false);
                if (resp.StatusCode ==
                    HttpStatusCode.TooManyRequests)
                    return "rate limited -- wait a minute, " +
                        "then try again";
                if (resp.StatusCode ==
                    HttpStatusCode.Unauthorized)
                    return "wrong passcode";
                if (!resp.IsSuccessStatusCode)
                    return "login failed: http " +
                        (int)resp.StatusCode + " " +
                        IrcWire.ErrorOf(body, "");
                return await AcceptSessionAsync(body,
                    "passcode").ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _host.LogError("irc login", ex);
                return "login failed: " + ex.Message;
            }
        }

        // passkey login alternative (oz dec 17 2026 17:17
        // cst); passcode above stays. same session minted.
        public async Task<string> LoginPasskeyAsync(
            IntPtr hwnd)
        {
            var result = await _host.PasskeyLoginAsync(
                _baseUrl, hwnd).ConfigureAwait(false);
            if (result.Error != "") return result.Error;
            return await AcceptSessionAsync(result.Body,
                    "passkey")
                .ConfigureAwait(false);
        }

        private async Task<string> AcceptSessionAsync(
            string body, string method)
        {
            if (!IrcWire.TryParseAuth(body, out var token,
                    out var exp))
                return "login failed: no session in reply";
            await _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "bouncer", Key = "session",
                    Value = token,
                },
                new ModuleIniWrite
                {
                    Section = "bouncer",
                    Key = "session_exp",
                    Value = exp.ToString(),
                },
            }).ConfigureAwait(false);
            _token = token;
            _tokenIsSession = true;
            _host.Log("irc: " + method +
                " session established (24h ttl)");
            ConnectionChanged?.Invoke("connecting");
            return "";
        }

        // force-connect (oz dec 29 2026): reset backoff
        // and dial now. in backoff: wake the delay.
        // connected: abort the socket so the loop
        // redials (stale-socket escape). tokenless:
        // retry the ini session first.
        public void ForceReconnect()
        {
            _forceReset = true;
            _host.Log("irc: force-connect requested");
            if (_token == "")
                _ = RefreshAsync();
            var ws = _ws;
            if (Connected && ws != null)
            {
                try { ws.Abort(); } catch { }
            }
            _wake?.TrySetResult(true);
            if (!Connected)
                ConnectionChanged?.Invoke("connecting");
        }

        private void EmitReconnectStatus()
        {
            var restOk = DateTimeOffset.UtcNow -
                _restOkAt < TimeSpan.FromMinutes(2);
            ConnectionChanged?.Invoke(
                "reconnecting in " + _backoffSec + "s" +
                (restOk
                    ? " (rest ok -- sends work)"
                    : ""));
        }

        private void NoteRestOk()
        {
            _restOkAt = DateTimeOffset.UtcNow;
            if (_inBackoff && !Connected)
                EmitReconnectStatus();
        }

        // sliding renewal (bownser dec 27): an authed
        // rest reply under half-ttl carries a fresh
        // session in X-Session-Token/-Exp. persist it
        // over the stored token or the ws bearer
        // expires under a working rest path.
        private void CaptureRenewedSession(
            HttpResponseMessage resp)
        {
            if (!_tokenIsSession) return;
            if (!resp.Headers.TryGetValues(
                    "X-Session-Token", out var values))
                return;
            var token = "";
            foreach (var v in values) token = v.Trim();
            if (token == "" || token == _token) return;
            var exp = "";
            if (resp.Headers.TryGetValues(
                    "X-Session-Exp", out var exps))
                foreach (var v in exps) exp = v.Trim();
            _token = token;
            _host.Log("irc: session renewed " +
                "(sliding ttl); persisting");
            var writes = new List<ModuleIniWrite>
            {
                new ModuleIniWrite
                {
                    Section = "bouncer",
                    Key = "session", Value = token,
                },
            };
            if (exp != "")
                writes.Add(new ModuleIniWrite
                {
                    Section = "bouncer",
                    Key = "session_exp", Value = exp,
                });
            _ = _host.SetIniValuesAsync(writes);
        }

        private async Task ConnectLoopAsync(
            CancellationToken ct)
        {
            int backoffSec = 1;
            while (!ct.IsCancellationRequested)
            {
                if (_token == "")
                {
                    ConnectionChanged?.Invoke("login needed");
                    NeedsLogin?.Invoke();
                    // wait for LoginAsync to land a token
                    while (_token == "" &&
                        !ct.IsCancellationRequested)
                        await Task.Delay(500, ct)
                            .ConfigureAwait(false);
                    continue;
                }
                try
                {
                    await RunSocketAsync(ct).ConfigureAwait(false);
                    backoffSec = 1;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (WebSocketException ex)
                {
                    // 401 on upgrade surfaces here on some
                    // stacks; probe rest to tell auth expiry
                    // from a plain drop
                    _host.Log("irc ws dropped: " + ex.Message);
                    if (await ProbeUnauthorizedAsync(ct)
                            .ConfigureAwait(false))
                    {
                        await DropSessionAsync("ws 401 probe")
                            .ConfigureAwait(false);
                        continue;
                    }
                }
                catch (Exception ex)
                {
                    _host.LogError("irc connect loop", ex);
                }
                Connected = false;
                if (ct.IsCancellationRequested) break;
                if (_forceReset)
                {
                    _forceReset = false;
                    backoffSec = 1;
                    continue;
                }
                _backoffSec = backoffSec;
                _inBackoff = true;
                EmitReconnectStatus();
                _wake = new TaskCompletionSource<bool>(
                    TaskCreationOptions
                        .RunContinuationsAsynchronously);
                if (_forceReset) _wake.TrySetResult(true);
                try
                {
                    await Task.WhenAny(
                        Task.Delay(
                            TimeSpan.FromSeconds(
                                backoffSec), ct),
                        _wake.Task).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { break; }
                finally { _inBackoff = false; _wake = null; }
                if (ct.IsCancellationRequested) break;
                if (_forceReset)
                {
                    _forceReset = false;
                    backoffSec = 1;
                    continue;
                }
                backoffSec = Math.Min(backoffSec * 2,
                    Math.Max(1,
                        _host.GetIrcConfig().BouncerReconnectMaxSecs));
            }
        }

        private async Task RunSocketAsync(CancellationToken ct)
        {
            using var ws = new ClientWebSocket();
            ws.Options.SetRequestHeader("Authorization",
                "Bearer " + _token);
            var url = IrcWire.WsUrl(_baseUrl, _lastSeq);
            ConnectionChanged?.Invoke("connecting");
            await ws.ConnectAsync(new Uri(url), ct)
                .ConfigureAwait(false);
            _ws = ws;
            Connected = true;
            ConnectionChanged?.Invoke("connected");
            _host.Log("irc ws connected (resume seq " +
                _lastSeq + ")");
            using var pingCts =
                CancellationTokenSource.CreateLinkedTokenSource(ct);
            var ping = PingLoopAsync(pingCts.Token);
            try
            {
                var buffer = new byte[64 * 1024];
                var text = new StringBuilder();
                while (ws.State == WebSocketState.Open &&
                    !ct.IsCancellationRequested)
                {
                    var result = await ws.ReceiveAsync(
                        new ArraySegment<byte>(buffer), ct)
                        .ConfigureAwait(false);
                    if (result.MessageType ==
                        WebSocketMessageType.Close)
                        break;
                    text.Append(Encoding.UTF8.GetString(
                        buffer, 0, result.Count));
                    if (!result.EndOfMessage) continue;
                    var json = text.ToString();
                    text.Clear();
                    var env = IrcWire.ParseEnvelope(json);
                    if (env == null) continue;
                    if (env.Seq > _lastSeq) _lastSeq = env.Seq;
                    Envelope?.Invoke(env);
                }
            }
            finally
            {
                pingCts.Cancel();
                try { await ping.ConfigureAwait(false); }
                catch { /* ping loop ends with the socket */ }
                Connected = false;
                if (ReferenceEquals(_ws, ws)) _ws = null;
            }
        }

        private async Task PingLoopAsync(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct)
                    .ConfigureAwait(false);
                await SendRawAsync(IrcWire.PingEnvelope())
                    .ConfigureAwait(false);
            }
        }

        private async Task<bool> ProbeUnauthorizedAsync(
            CancellationToken ct)
        {
            try
            {
                using var resp = await RestAsync(HttpMethod.Get,
                    "/status", null, ct).ConfigureAwait(false);
                return resp.StatusCode ==
                    HttpStatusCode.Unauthorized;
            }
            catch { return false; }
        }

        // a 401 parks the session in memory ONLY (oz dec
        // 17 14:36 cst: hub reload appeared to reset the
        // irc passcode). the ini session is never deleted
        // here: a transient 401 (brain/api restart, secret
        // rotation mid-flight, proxy hiccup) must not
        // destroy a credential that may verify again on
        // the next reload/refresh. genuinely expired
        // sessions are dropped by expiry in
        // ReloadConfigAsync; a fresh login overwrites.
        // every park logs its reason -- the old silent
        // delete made this undiagnosable.
        private async Task DropSessionAsync(string reason)
        {
            _host.Log("irc: session parked (" + reason +
                "); ini session preserved, login offered");
            _token = "";
            _tokenIsSession = false;
            Connected = false;
            ConnectionChanged?.Invoke("login needed");
            NeedsLogin?.Invoke();
            await Task.CompletedTask.ConfigureAwait(false);
        }

        // re-read ini credentials (hub reload / external
        // config edit): if we are parked or tokenless and
        // the ini still holds a session, retry it instead
        // of demanding the passcode again.
        public async Task RefreshAsync()
        {
            if (_token != "") return;
            await ReloadConfigAsync().ConfigureAwait(false);
            if (_token != "")
            {
                _host.Log("irc: session restored from " +
                    "ini on refresh");
                ConnectionChanged?.Invoke("connecting");
            }
        }

        // ---- outbound ----

        // returns "" when handed to ws/rest, error otherwise.
        // send_state/echo reconcile in core state; a rest
        // fallback ack means journaled (queued), not sent.
        public async Task<string> SendMessageAsync(
            string clientId, string conversation, string text)
        {
            if (Connected && await SendRawAsync(
                    IrcWire.MessageEnvelope(
                        clientId, conversation, text))
                    .ConfigureAwait(false))
                return "";
            try
            {
                using var resp = await RestAsync(HttpMethod.Post,
                    "/send",
                    IrcWire.SendBody(conversation, text, clientId),
                    _cts.Token).ConfigureAwait(false);
                var body = await resp.Content
                    .ReadAsStringAsync().ConfigureAwait(false);
                if (resp.StatusCode ==
                    HttpStatusCode.Unauthorized)
                {
                    await DropSessionAsync("rest 401")
                        .ConfigureAwait(false);
                    return "login needed";
                }
                if (!resp.IsSuccessStatusCode)
                    return "send failed: http " +
                        (int)resp.StatusCode + " " +
                        IrcWire.ErrorOf(body, "");
                return "";
            }
            catch (Exception ex)
            {
                return "send failed: " + ex.Message;
            }
        }

        public async Task<string> JoinAsync(string conversation)
            => await JoinPartAsync("/join", conversation)
                .ConfigureAwait(false);

        public async Task<string> PartAsync(string conversation)
            => await JoinPartAsync("/part", conversation)
                .ConfigureAwait(false);

        private async Task<string> JoinPartAsync(string path,
            string conversation)
        {
            try
            {
                using var resp = await RestAsync(HttpMethod.Post,
                    path, IrcWire.JoinPartBody(conversation),
                    _cts.Token).ConfigureAwait(false);
                var body = await resp.Content
                    .ReadAsStringAsync().ConfigureAwait(false);
                if (resp.StatusCode ==
                    HttpStatusCode.Unauthorized)
                {
                    await DropSessionAsync("rest 401")
                        .ConfigureAwait(false);
                    return "login needed";
                }
                return resp.IsSuccessStatusCode ? ""
                    : path + " failed: http " +
                      (int)resp.StatusCode + " " +
                      IrcWire.ErrorOf(body, "");
            }
            catch (Exception ex)
            {
                return path + " failed: " + ex.Message;
            }
        }

        // f32 control command (op/kick/topic/...): ws
        // control envelope, rest /send slash fallback when
        // ws is down (daemon intercepts either way, web
        // sendCommand parity)
        public async Task<string> SendControlAsync(
            string clientId, string conversation,
            string action, string arg, string rawText)
        {
            if (Connected && await SendRawAsync(
                    IrcWire.ControlEnvelope(clientId,
                        conversation, action, arg))
                    .ConfigureAwait(false))
                return "";
            return await SendMessageAsync(clientId,
                conversation, rawText).ConfigureAwait(false);
        }

        // search page (archive fts via daemon /search):
        // scope conversation or all (null = all)
        public async Task<(List<IrcMessage>?, bool, double?,
            string)> SearchAsync(string query,
            string? conversation, double? beforeTs,
            int limit = 50)
        {
            var path = "/search?q=" +
                Uri.EscapeDataString(query) +
                "&limit=" + limit;
            if (conversation != null)
                path += "&conversation=" +
                    Uri.EscapeDataString(conversation);
            if (beforeTs != null)
                path += "&before_ts=" + beforeTs.Value
                    .ToString(System.Globalization
                        .CultureInfo.InvariantCulture);
            var (body, error) = await GetAsync(path)
                .ConfigureAwait(false);
            if (body == null)
                return (null, false, null, error);
            var results = IrcWire.ParseSearchResults(body,
                out var hasMore, out var next);
            return (results, hasMore, next,
                results == null ? "bad /search reply" : "");
        }

        // upload one file (web uploadFile parity): mint a
        // short-lived token from the hardchats relay
        // (api host /api/bouncer/upload-token, ui-session
        // bearer -- the deck's passcode session is the same
        // secret family, wire-compatible), then multipart
        // POST {file, token, describe?, preserve_name?} to
        // the up-service. returns message text
        // ("<url> — <description>" when described) or
        // error. ini [bouncer] upload_token_url overrides
        // the mint endpoint. a dedicated-token bearer
        // (ini token=) is not a ui session and the relay
        // will 401 the mint -- surfaced honestly.
        private string _uploadTokenUrl = "";

        public async Task<(string?, string)> UploadAsync(
            string filePath, bool describe,
            bool preserveName,
            Action<string>? onPhase = null)
        {
            try
            {
                if (_token == "")
                    return (null, "login needed");
                using var mintReq = new HttpRequestMessage(
                    HttpMethod.Get, _uploadTokenUrl);
                mintReq.Headers.Authorization =
                    new AuthenticationHeaderValue(
                        "Bearer", _token);
                using var mintResp = await Http
                    .SendAsync(mintReq, _cts.Token)
                    .ConfigureAwait(false);
                CaptureRenewedSession(mintResp);
                var mintBody = await mintResp.Content
                    .ReadAsStringAsync().ConfigureAwait(false);
                if (mintResp.StatusCode ==
                    HttpStatusCode.Unauthorized)
                    return (null,
                        "upload token refused (401) -- " +
                        "uploads need the passcode session");
                if (!mintResp.IsSuccessStatusCode ||
                    !IrcWire.TryParseUploadToken(mintBody,
                        out var upToken, out var uploadUrl))
                    return (null, "upload token failed: http " +
                        (int)mintResp.StatusCode + " " +
                        IrcWire.ErrorOf(mintBody, ""));
                var fileName =
                    System.IO.Path.GetFileName(filePath);
                var capCfg = _host.GetIrcConfig();
                // shared rules via broker (step 4);
                // absence refuses by name
                var assessed = UploadCapabilities
                    .Assess(_host.Broker,
                        new UploadAssessRequest
                        {
                            FileName = fileName,
                            SizeBytes = new System.IO
                                .FileInfo(filePath)
                                .Length,
                            ImageCapMb =
                                capCfg.UploadImageCapMb,
                            MediaCapMb =
                                capCfg.UploadMediaCapMb,
                            TextCapMb =
                                capCfg.UploadTextCapMb,
                        });
                if (assessed.Error != "")
                    return (null, assessed.Error);
                bool wantDescribe = describe &&
                    assessed.Kind ==
                        UploadKind.Image;
                if (wantDescribe) onPhase?.Invoke("describing");
                using var form = new MultipartFormDataContent();
                var bytes = await System.IO.File
                    .ReadAllBytesAsync(filePath, _cts.Token)
                    .ConfigureAwait(false);
                var fileContent = new ByteArrayContent(bytes);
                fileContent.Headers.ContentType =
                    new MediaTypeHeaderValue(
                        assessed.ContentType);
                form.Add(fileContent, "file", fileName);
                form.Add(new StringContent(upToken), "token");
                if (wantDescribe)
                    form.Add(new StringContent("1"),
                        "describe");
                if (preserveName)
                    form.Add(new StringContent("1"),
                        "preserve_name");
                using var upHttp = new HttpClient
                {
                    Timeout = TimeSpan.FromMinutes(5),
                };
                using var upResp = await upHttp.PostAsync(
                    uploadUrl, form, _cts.Token)
                    .ConfigureAwait(false);
                var upBody = await upResp.Content
                    .ReadAsStringAsync().ConfigureAwait(false);
                if (!upResp.IsSuccessStatusCode ||
                    !IrcWire.TryParseUploadResult(upBody,
                        out var url, out var description))
                    return (null, "upload failed: http " +
                        (int)upResp.StatusCode + " " +
                        IrcWire.ErrorOf(upBody, ""));
                var text = wantDescribe && description != ""
                    ? url + " — " + description : url;
                return (text, "");
            }
            catch (Exception ex)
            {
                _host.LogError("irc upload", ex);
                return (null, "upload failed: " + ex.Message);
            }
        }

        public void MarkRead(string conversation, string eventId)
        {
            if (eventId == "") return;
            _ = SendRawAsync(IrcWire.MarkReadEnvelope(
                conversation, eventId));
        }

        private async Task<bool> SendRawAsync(string json)
        {
            var ws = _ws;
            if (ws == null || ws.State != WebSocketState.Open)
                return false;
            await _sendGate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (ws.State != WebSocketState.Open) return false;
                await ws.SendAsync(
                    new ArraySegment<byte>(
                        Encoding.UTF8.GetBytes(json)),
                    WebSocketMessageType.Text, true, _cts.Token)
                    .ConfigureAwait(false);
                return true;
            }
            catch (Exception ex)
            {
                _host.Log("irc ws send failed: " + ex.Message);
                return false;
            }
            finally { _sendGate.Release(); }
        }

        // ---- rest reads ----

        public async Task<(List<IrcMessage>?, bool, string)>
            RecentAsync(string conversation, int limit = 100)
        {
            var (body, error) = await GetAsync(
                "/recent?conversation=" +
                Uri.EscapeDataString(conversation) +
                "&limit=" + limit).ConfigureAwait(false);
            if (body == null) return (null, false, error);
            var msgs = IrcWire.ParseMessages(body, out _);
            return (msgs, false,
                msgs == null ? "bad /recent reply" : "");
        }

        public async Task<(List<IrcMessage>?, bool, string)>
            HistoryAsync(string conversation, double beforeTs,
                int limit = 100)
        {
            var (body, error) = await GetAsync(
                "/history?conversation=" +
                Uri.EscapeDataString(conversation) +
                "&before_ts=" + beforeTs.ToString(
                    System.Globalization.CultureInfo
                        .InvariantCulture) +
                "&limit=" + limit).ConfigureAwait(false);
            if (body == null) return (null, false, error);
            var msgs = IrcWire.ParseMessages(body,
                out var hasMore);
            return (msgs, hasMore,
                msgs == null ? "bad /history reply" : "");
        }

        public async Task<(List<IrcUser>?, string)> UsersAsync(
            string conversation)
        {
            var (body, error) = await GetAsync(
                "/users?conversation=" +
                Uri.EscapeDataString(conversation))
                .ConfigureAwait(false);
            if (body == null) return (null, error);
            var users = IrcWire.ParseUsers(body);
            return (users,
                users == null ? "bad /users reply" : "");
        }

        public async Task<(List<IrcConversation>?, string)>
            ConversationsAsync()
        {
            var (body, error) = await GetAsync("/conversations")
                .ConfigureAwait(false);
            if (body == null) return (null, error);
            var convs = IrcWire.ParseConversations(body);
            return (convs,
                convs == null ? "bad /conversations reply" : "");
        }

        // ---- layout state store (STATE-STORE.md) ----
        // same passcode session as everything else: it acts
        // as oz, which is what makes the write own-user.
        // status is returned, never flattened to ok/error:
        // 409 carries the server doc, 422 names the rule,
        // 403 = a token that may read but not write.

        public async Task<(int, long, string?, string)>
            LayoutGetAsync()
        {
            try
            {
                using var resp = await RestAsync(
                    HttpMethod.Get, "/state/layout", null,
                    _cts.Token).ConfigureAwait(false);
                var body = await resp.Content
                    .ReadAsStringAsync().ConfigureAwait(false);
                if (resp.StatusCode ==
                    HttpStatusCode.Unauthorized)
                {
                    await DropSessionAsync("layout 401")
                        .ConfigureAwait(false);
                    return (401, 0, null, "login needed");
                }
                IrcWire.ParseLayoutReply(body, out var rev,
                    out var doc, out var error);
                return ((int)resp.StatusCode, rev, doc,
                    resp.IsSuccessStatusCode ? "" : error);
            }
            catch (Exception ex)
            {
                return (0, 0, null, ex.Message);
            }
        }

        public async Task<(int, long, string?, string)>
            LayoutPutAsync(long baseRev, string docJson)
        {
            try
            {
                using var resp = await RestAsync(
                    HttpMethod.Put, "/state/layout",
                    IrcWire.LayoutPutBody(baseRev, docJson),
                    _cts.Token).ConfigureAwait(false);
                var body = await resp.Content
                    .ReadAsStringAsync().ConfigureAwait(false);
                if (resp.StatusCode ==
                    HttpStatusCode.Unauthorized)
                {
                    await DropSessionAsync("layout 401")
                        .ConfigureAwait(false);
                    return (401, 0, null, "login needed");
                }
                IrcWire.ParseLayoutReply(body, out var rev,
                    out var doc, out var error);
                return ((int)resp.StatusCode, rev, doc,
                    resp.IsSuccessStatusCode ? "" : error);
            }
            catch (Exception ex)
            {
                return (0, 0, null, ex.Message);
            }
        }

        private async Task<(string?, string)> GetAsync(string path)
        {
            try
            {
                using var resp = await RestAsync(HttpMethod.Get,
                    path, null, _cts.Token).ConfigureAwait(false);
                var body = await resp.Content
                    .ReadAsStringAsync().ConfigureAwait(false);
                if (resp.StatusCode ==
                    HttpStatusCode.Unauthorized)
                {
                    await DropSessionAsync("rest 401")
                        .ConfigureAwait(false);
                    return (null, "login needed");
                }
                if (!resp.IsSuccessStatusCode)
                    return (null, "http " +
                        (int)resp.StatusCode + " " +
                        IrcWire.ErrorOf(body, ""));
                return (body, "");
            }
            catch (Exception ex)
            {
                return (null, ex.Message);
            }
        }

        private async Task<HttpResponseMessage> RestAsync(
            HttpMethod method, string path, string? jsonBody,
            CancellationToken ct)
        {
            var req = new HttpRequestMessage(method,
                _baseUrl + path);
            if (_token != "")
                req.Headers.Authorization =
                    new AuthenticationHeaderValue(
                        "Bearer", _token);
            if (jsonBody != null)
                req.Content = new StringContent(jsonBody,
                    Encoding.UTF8, "application/json");
            var resp = await Http.SendAsync(req, ct)
                .ConfigureAwait(false);
            CaptureRenewedSession(resp);
            if (resp.IsSuccessStatusCode) NoteRestOk();
            return resp;
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _ws?.Abort(); } catch { }
            Http.Dispose();
            _cts.Dispose();
        }
    }
}
