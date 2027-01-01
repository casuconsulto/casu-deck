using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace CasuDeck.LaIrc
{
    // la.irc client core (oz dec 16 2026): pure state + wire
    // shapes for the bownser api-host contract
    // ([bouncer] base_url, bownser go/API.md
    // "casu-deck contract"). the wpf slide-out is one more
    // client of that contract; everything testable lives
    // here: envelope/rest parsing, conversation + message
    // state, unread/mark_read, resume seq, pending sends.
    // no io, no wpf -- the service layer owns sockets.

    public sealed class IrcConversation
    {
        public string Id { get; set; } = "";
        public string Channel { get; set; } = "";
        public string Server { get; set; } = "";
        public string User { get; set; } = "";
        public string Topic { get; set; } = "";
        public int Users { get; set; }
        public bool Dm { get; set; }
        public bool Ui { get; set; }

        // channel name as-is (#tcpdirect); dm = peer nick
        public string DisplayName =>
            Channel != "" ? Channel : Id;
    }

    public sealed class IrcMessage
    {
        public string Id { get; set; } = "";
        public double Ts { get; set; }
        public string Type { get; set; } = "";
        public string Nick { get; set; } = "";
        public string Text { get; set; } = "";
        public string Channel { get; set; } = "";
        public string Target { get; set; } = "";
        public string Prefix { get; set; } = "";
        public bool Echo { get; set; }
        public bool IsArt { get; set; }
        public List<string> ArtLines { get; set; } =
            new List<string>();

        public bool IsChat =>
            Type == "privmsg" || Type == "notice" ||
            Type == "action";

        // names staging is channel-state plumbing, not chat
        public bool IsDisplayable =>
            Type != "names" && Type != "names_end";

        public bool IsSystem => !IsChat;

        public DateTimeOffset At =>
            DateTimeOffset.FromUnixTimeMilliseconds(
                (long)(Ts * 1000));

        public string TimeText =>
            At.ToLocalTime().ToString("HH:mm");

        // one rendered line's text part. chat keeps nick
        // separate (colored); system events compose here so
        // the window never invents irc semantics.
        public string DisplayText()
        {
            switch (Type)
            {
                case "privmsg":
                case "notice":
                    return Text;
                case "action":
                    return "* " + Nick + " " + Text;
                case "join":
                    return Nick + " joined";
                case "part":
                    return Nick + " left" +
                        (Text != "" ? " (" + Text + ")" : "");
                case "quit":
                    return Nick + " quit" +
                        (Text != "" ? " (" + Text + ")" : "");
                case "nick":
                    return Nick + " is now " + Text;
                case "topic":
                    return (Nick != "" ? Nick + " set topic: "
                        : "topic: ") + Text;
                case "mode":
                    return Nick + " set mode " + Text;
                case "kick":
                    return Nick + " kicked " + Target +
                        (Text != "" ? " (" + Text + ")" : "");
                default:
                    // numeric / system rows from the daemon
                    return Text != "" ? Text
                        : Nick + " " + Type;
            }
        }

        // copy shapes for the message context menu
        // (oz dec 16 2026 21:15 cst): body only, or the
        // full line as read. irc codes stripped either
        // way; system rows copy their composed line.
        public string CopyText => IsChat
            ? IrcFormat.PlainText(Text)
            : IrcFormat.PlainText(DisplayText());

        public string CopyLine => IsChat
            ? TimeText + " " + Nick + ": " + CopyText
            : TimeText + " " + CopyText;

        // nick actions (mention/dm) make sense for anyone
        // but yourself; copy items exist for every row
        public bool HasNickActions(string ownNick) =>
            Nick != "" && Nick != ownNick;

        // stable nick -> palette slot (window maps slot to a
        // theme-consistent brush; core stays color-free)
        public int NickColorSlot
        {
            get
            {
                int h = 0;
                foreach (char c in Nick.ToLowerInvariant())
                    h = h * 31 + c;
                return Math.Abs(h % 8);
            }
        }
    }

    public sealed class IrcUser
    {
        public string Nick { get; set; } = "";
        public string Modes { get; set; } = "";
        public string Prefix { get; set; } = "";
        public string Display => Prefix + Nick;
    }

    public sealed class IrcStatus
    {
        public string Nick { get; set; } = "";
        public string Server { get; set; } = "";
        public bool Connected { get; set; }
        public string User { get; set; } = "";
        public string Version { get; set; } = "";
    }

    // one ws envelope, server -> client (f21 protocol)
    public sealed class IrcEnvelope
    {
        public string Type { get; set; } = "";
        public long Seq { get; set; }
        public string Conversation { get; set; } = "";
        public string User { get; set; } = "";
        public IrcMessage? Event { get; set; }
        public List<IrcUser>? Users { get; set; }
        public IrcStatus? Status { get; set; }
        public List<IrcConversation>? Conversations { get; set; }
        public Dictionary<string, string>? MarkRead { get; set; }
        public string ClientId { get; set; } = "";
        public string EventId { get; set; } = "";
        public string State { get; set; } = "";
        // layout state store (STATE-STORE.md): type=state
        // carries name/rev/doc/client; hello/resync carry
        // state:{layout:{rev,doc}}. doc stays raw json --
        // IrcLayoutDoc parses it. HasLayout distinguishes
        // "rev 0, never written" from "no state in envelope"
        // (older daemon).
        public string Name { get; set; } = "";
        public long Rev { get; set; }
        public string? LayoutDocJson { get; set; }
        public bool HasLayout { get; set; }
        public string LayoutClient { get; set; } = "";
        public string Error { get; set; } = "";
        public string Reason { get; set; } = "";
    }

    public sealed class IrcPendingSend
    {
        public string ClientId { get; set; } = "";
        public string Conversation { get; set; } = "";
        public string Text { get; set; } = "";
        // queued | sent | failed -- never fake sent
        public string State { get; set; } = "queued";
        public string Error { get; set; } = "";
    }

    public static class IrcWire
    {
        // documented default; the config layer
        // owns the same value for ini resolution
        // (guard-pinned in IrcTests, step 4: the
        // module no longer references core config)
        public const string DefaultBaseUrl =
            "https://api.casuconsulto.click/bownser";

        // ---- parsing (tolerant: unknown fields ignored,
        // missing fields default; malformed json -> null) ----

        public static IrcEnvelope? ParseEnvelope(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                if (r.ValueKind != JsonValueKind.Object)
                    return null;
                var env = new IrcEnvelope
                {
                    Type = Str(r, "type"),
                    Seq = Long(r, "seq"),
                    Conversation = Str(r, "conversation"),
                    User = Str(r, "user"),
                    ClientId = Str(r, "client_id"),
                    EventId = Str(r, "event_id"),
                    State = Str(r, "state"),
                    Error = Str(r, "error"),
                    Reason = Str(r, "reason"),
                };
                if (r.TryGetProperty("event", out var ev) &&
                    ev.ValueKind == JsonValueKind.Object)
                    env.Event = ParseMessage(ev);
                if (r.TryGetProperty("users", out var us) &&
                    us.ValueKind == JsonValueKind.Array)
                    env.Users = us.EnumerateArray()
                        .Select(ParseUser).ToList();
                if (r.TryGetProperty("status", out var st) &&
                    st.ValueKind == JsonValueKind.Object)
                    env.Status = ParseStatus(st);
                if (r.TryGetProperty("conversations",
                        out var cs) &&
                    cs.ValueKind == JsonValueKind.Array)
                    env.Conversations = cs.EnumerateArray()
                        .Select(ParseConversation).ToList();
                env.Name = Str(r, "name");
                env.Rev = Long(r, "rev");
                env.LayoutClient = Str(r, "client");
                if (env.Type == "state" &&
                    r.TryGetProperty("doc", out var docEl))
                {
                    env.HasLayout = true;
                    env.LayoutDocJson =
                        docEl.ValueKind == JsonValueKind.Null
                            ? null : docEl.GetRawText();
                }
                // hello/resync state is an object; send_state
                // state is a string (wire name collision kept
                // for compat -- switch on envelope type)
                if (r.TryGetProperty("state", out var stEl) &&
                    stEl.ValueKind == JsonValueKind.Object &&
                    stEl.TryGetProperty("layout",
                        out var layoutEl) &&
                    layoutEl.ValueKind ==
                        JsonValueKind.Object)
                {
                    env.HasLayout = true;
                    env.Rev = Long(layoutEl, "rev");
                    env.LayoutDocJson =
                        layoutEl.TryGetProperty("doc",
                            out var ld) &&
                        ld.ValueKind != JsonValueKind.Null
                            ? ld.GetRawText() : null;
                }
                if (r.TryGetProperty("mark_read", out var mr) &&
                    mr.ValueKind == JsonValueKind.Object)
                {
                    env.MarkRead =
                        new Dictionary<string, string>();
                    foreach (var p in mr.EnumerateObject())
                        if (p.Value.ValueKind ==
                            JsonValueKind.String)
                            env.MarkRead[p.Name] =
                                p.Value.GetString() ?? "";
                }
                return env;
            }
            catch (JsonException) { return null; }
        }

        public static IrcConversation ParseConversation(
            JsonElement r) => new IrcConversation
            {
                Id = Str(r, "id"),
                Channel = Str(r, "channel"),
                Server = Str(r, "server"),
                User = Str(r, "user"),
                Topic = Str(r, "topic"),
                Users = (int)Long(r, "users"),
                Dm = Bool(r, "dm"),
                Ui = Bool(r, "ui"),
            };

        public static IrcMessage ParseMessage(JsonElement r)
        {
            var m = new IrcMessage
            {
                Id = Str(r, "id"),
                Ts = Dbl(r, "ts"),
                Type = Str(r, "type"),
                Nick = Str(r, "nick"),
                Text = Str(r, "text"),
                Channel = Str(r, "channel"),
                Target = Str(r, "target"),
                Prefix = Str(r, "prefix"),
                Echo = Bool(r, "echo"),
                IsArt = Bool(r, "is_art"),
            };
            if (r.TryGetProperty("art_lines", out var al) &&
                al.ValueKind == JsonValueKind.Array)
                foreach (var line in al.EnumerateArray())
                    if (line.ValueKind == JsonValueKind.String)
                        m.ArtLines.Add(line.GetString() ?? "");
            return m;
        }

        public static IrcUser ParseUser(JsonElement r) =>
            new IrcUser
            {
                Nick = Str(r, "nick"),
                Modes = Str(r, "modes"),
                Prefix = Str(r, "prefix"),
            };

        public static IrcStatus ParseStatus(JsonElement r) =>
            new IrcStatus
            {
                Nick = Str(r, "nick"),
                Server = Str(r, "server"),
                Connected = Bool(r, "connected"),
                User = Str(r, "user"),
                Version = Str(r, "version"),
            };

        // rest shapes: {ok, conversations:[...]},
        // {ok, users:[...]}, {ok, messages:[...], has_more},
        // {ok, token, exp}, {ok, error}
        public static List<IrcConversation>? ParseConversations(
            string json) => ParseList(json, "conversations",
                ParseConversation);

        public static List<IrcUser>? ParseUsers(string json) =>
            ParseList(json, "users", ParseUser);

        public static List<IrcMessage>? ParseMessages(
            string json, out bool hasMore)
        {
            hasMore = false;
            try
            {
                using var doc = JsonDocument.Parse(json);
                hasMore = Bool(doc.RootElement, "has_more");
            }
            catch (JsonException) { return null; }
            return ParseList(json, "messages", ParseMessage);
        }

        // search page: {ok, q, results:[archive rows],
        // has_more, next_before_ts?} -- rows are archive
        // shape (channel = bare channel/nick, art_lines
        // ride along), same ParseMessage as history
        public static List<IrcMessage>? ParseSearchResults(
            string json, out bool hasMore,
            out double? nextBeforeTs)
        {
            hasMore = false;
            nextBeforeTs = null;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                hasMore = Bool(r, "has_more");
                if (r.TryGetProperty("next_before_ts",
                        out var nb) &&
                    nb.ValueKind == JsonValueKind.Number &&
                    nb.TryGetDouble(out var v))
                    nextBeforeTs = v;
            }
            catch (JsonException) { return null; }
            return ParseList(json, "results", ParseMessage);
        }

        // upload-token mint reply (hardchats relay
        // /api/bouncer/upload-token): {ok, token, uploadUrl,
        // expiresIn}; token is a short-lived capability for
        // the up-service, never logged
        public static bool TryParseUploadToken(string json,
            out string token, out string uploadUrl)
        {
            token = "";
            uploadUrl = "";
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                if (!Bool(r, "ok")) return false;
                token = Str(r, "token");
                uploadUrl = Str(r, "uploadUrl");
                return token != "" && uploadUrl != "";
            }
            catch (JsonException) { return false; }
        }

        // up-service reply: {ok, url, description?}
        public static bool TryParseUploadResult(string json,
            out string url, out string description)
        {
            url = "";
            description = "";
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                if (!Bool(r, "ok")) return false;
                url = Str(r, "url");
                description = Str(r, "description");
                return url != "";
            }
            catch (JsonException) { return false; }
        }

        // conversation id for a dm/channel from known
        // user+server (join/msg client shaping, web parity)
        public static string ConversationId(string user,
            string server, string channel) =>
            "irc:" + user + ":" + server + ":" + channel;

        // paired-device auth (jan 1 2027): deck-auth
        // token-irc mints a 15m device jwt into ini
        // [bouncer] token; the hardchats relay exchanges
        // it for a scoped bownser session. the exchange
        // endpoint is the upload-token mint's sibling:
        // same relay, leaf swapped. an upload url that
        // does not end in the known leaf falls back to
        // the hardchats default rather than guessing.
        public const string DefaultBownserTokenUrl =
            "https://hardchats.casuconsulto.click" +
            "/api/bouncer/bownser-token";

        public static string BownserTokenUrl(
            string? uploadTokenUrl)
        {
            var url = (uploadTokenUrl ?? "").Trim()
                .TrimEnd('/');
            const string leaf = "/upload-token";
            if (url.EndsWith(leaf,
                    StringComparison.OrdinalIgnoreCase))
                return url.Substring(0,
                    url.Length - leaf.Length) +
                    "/bownser-token";
            return DefaultBownserTokenUrl;
        }

        // stored session is reusable only with real
        // margin left; inside 5m the mint+exchange
        // path is cheaper than a ws dial that dies
        // mid-hello. exp is unix ms (session_exp).
        public static bool SessionFresh(long expMs,
            long nowMs) =>
            expMs > nowMs + 5 * 60 * 1000;

        // device jwt freshness before exchange;
        // token_exp is unix seconds.
        public static bool DeviceTokenFresh(long expSec,
            long nowSec) => expSec > nowSec + 30;

        // identity-gate reason from deck-auth stderr
        // (token-irc fatal line). named states the
        // pair panel can act on; anything else rides
        // through first-line, capped -- deck-auth
        // never prints tokens, so the line is safe
        // to show and log.
        public static string PairingGateReason(
            string? detail)
        {
            var line = FirstLine(detail);
            var lower = line.ToLowerInvariant();
            if (lower.Contains("revoked"))
                return "device revoked -- " +
                    "re-pair this device";
            if (lower.Contains("not paired") ||
                lower.Contains("no device state") ||
                lower.Contains("no such file") ||
                lower.Contains("cannot find the file"))
                return "device not paired";
            if (lower.Contains("scope") ||
                lower.Contains("403"))
                return "device grant missing irc " +
                    "scopes (hardchats:irc:read/write)" +
                    " -- re-pair this device";
            if (line == "")
                return "device identity unavailable";
            return line.Length > 160
                ? line.Substring(0, 160) : line;
        }

        // identity-gate reason from the exchange
        // reply: 403 is the grant lacking the irc
        // read scope, 401 is the device token itself
        // refused (revoked/expired between mint and
        // exchange); other statuses are relay trouble
        // named as-is, retry rides the same panel.
        public static string ExchangeGateReason(
            int status, string? error)
        {
            var detail = FirstLine(error);
            if (status == 403 ||
                detail.ToLowerInvariant()
                    .Contains("scope"))
                return "device grant missing irc " +
                    "scopes (hardchats:irc:read/write)" +
                    " -- re-pair this device";
            if (status == 401)
                return "device token refused (401)" +
                    (detail != "" ? ": " + detail : "") +
                    " -- re-pair this device";
            return "bouncer token exchange failed: " +
                "http " + status +
                (detail != "" ? " " + detail : "");
        }

        private static string FirstLine(string? text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return "";
            var lines = text.Split(
                new[] { '\r', '\n' },
                StringSplitOptions.RemoveEmptyEntries);
            return lines.Length > 0
                ? lines[0].Trim() : "";
        }

        // exchange reply {ok, token, exp(ms), ...}:
        // the scoped bownser session + its expiry.
        public static bool TryParseAuth(string json,
            out string token, out long expMs)
        {
            token = ""; expMs = 0;
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                token = Str(r, "token");
                expMs = Long(r, "exp");
                return token != "";
            }
            catch (JsonException) { return false; }
        }

        // layout state replies: GET {ok, rev, doc},
        // PUT {ok, rev}, 409 {ok:false, rev, doc},
        // 422 {ok:false, error}. doc stays raw json.
        public static bool ParseLayoutReply(string json,
            out long rev, out string? docJson,
            out string error)
        {
            rev = 0;
            docJson = null;
            error = "";
            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                rev = Long(r, "rev");
                error = Str(r, "error");
                if (r.TryGetProperty("doc", out var d) &&
                    d.ValueKind != JsonValueKind.Null)
                    docJson = d.GetRawText();
                return Bool(r, "ok");
            }
            catch (JsonException)
            {
                error = "bad layout reply";
                return false;
            }
        }

        public static string LayoutPutBody(long baseRev,
            string docJson) =>
            "{\"base_rev\":" + baseRev +
            ",\"client\":\"la.irc\",\"doc\":" +
            docJson + "}";

        public static string ErrorOf(string json, string fallback)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var e = Str(doc.RootElement, "error");
                return e != "" ? e : fallback;
            }
            catch (JsonException) { return fallback; }
        }

        private static List<T>? ParseList<T>(string json,
            string field, Func<JsonElement, T> parse)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty(field,
                        out var arr) ||
                    arr.ValueKind != JsonValueKind.Array)
                    return null;
                return arr.EnumerateArray().Select(parse).ToList();
            }
            catch (JsonException) { return null; }
        }

        // ---- outbound envelopes (client -> server) ----

        // slash commands ride the message path: the daemon
        // intercepts known slash (f32), unknown slash is
        // chat, // is literal. the deck invents no irc logic.
        public static string MessageEnvelope(string clientId,
            string conversation, string text) =>
            Json(new Dictionary<string, object?>
            {
                ["type"] = "message",
                ["client_id"] = clientId,
                ["conversation"] = conversation,
                ["text"] = text,
            });

        public static string ControlEnvelope(string clientId,
            string conversation, string action, string text) =>
            Json(new Dictionary<string, object?>
            {
                ["type"] = "control",
                ["client_id"] = clientId,
                ["conversation"] = conversation,
                ["action"] = action,
                ["text"] = text,
            });

        public static string MarkReadEnvelope(
            string conversation, string eventId) =>
            Json(new Dictionary<string, object?>
            {
                ["type"] = "mark_read",
                ["conversation"] = conversation,
                ["event_id"] = eventId,
            });

        public static string SubscribeEnvelope(
            IEnumerable<string> conversations) =>
            Json(new Dictionary<string, object?>
            {
                ["type"] = "subscribe",
                ["conversations"] = conversations.ToArray(),
            });

        public static string PingEnvelope() =>
            Json(new Dictionary<string, object?>
                { ["type"] = "ping" });

        public static string SendBody(string conversation,
            string text, string clientId) =>
            Json(new Dictionary<string, object?>
            {
                ["conversation"] = conversation,
                ["text"] = text,
                ["client_id"] = clientId,
            });

        public static string JoinPartBody(string conversation,
            string reason = "") =>
            Json(new Dictionary<string, object?>
            {
                ["conversation"] = conversation,
                ["reason"] = reason,
            });

        // ws url from rest base: https -> wss, resume seq
        // only when we have one (0 = fresh hello snapshot)
        public static string WsUrl(string baseUrl, long lastSeq)
        {
            var b = baseUrl.TrimEnd('/');
            if (b.StartsWith("https://", StringComparison.Ordinal))
                b = "wss://" + b.Substring("https://".Length);
            else if (b.StartsWith("http://",
                StringComparison.Ordinal))
                b = "ws://" + b.Substring("http://".Length);
            return b + "/ws" +
                (lastSeq > 0 ? "?last_seq=" + lastSeq : "");
        }

        private static string Json(
            Dictionary<string, object?> fields) =>
            JsonSerializer.Serialize(fields);

        private static string Str(JsonElement r, string name) =>
            r.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? "" : "";

        private static long Long(JsonElement r, string name) =>
            r.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.Number &&
            v.TryGetInt64(out var n) ? n : 0;

        private static double Dbl(JsonElement r, string name) =>
            r.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.Number &&
            v.TryGetDouble(out var n) ? n : 0;

        private static bool Bool(JsonElement r, string name) =>
            r.TryGetProperty(name, out var v) &&
            v.ValueKind == JsonValueKind.True;
    }

    // conversation/message/unread state. the window renders
    // this; the service feeds it envelopes + rest pages.
    public sealed class IrcState
    {
        public const int DefaultMaxMessagesPerConversation = 1000;
        // [bouncer] max_messages
        public int MaxMessagesPerConversation { get; set; } =
            DefaultMaxMessagesPerConversation;

        private readonly Dictionary<string, IrcConversation>
            _conversations =
                new Dictionary<string, IrcConversation>();
        // daemon list order as last reported: the layout
        // render algorithm's "daemon order" for derived
        // bucket members. dictionary order is not a contract.
        private readonly List<string> _conversationOrder =
            new List<string>();
        private readonly Dictionary<string, List<IrcMessage>>
            _messages = new Dictionary<string, List<IrcMessage>>();
        private readonly Dictionary<string, HashSet<string>>
            _messageIds =
                new Dictionary<string, HashSet<string>>();
        private readonly Dictionary<string, List<IrcUser>>
            _users = new Dictionary<string, List<IrcUser>>();
        private readonly Dictionary<string, string> _markers =
            new Dictionary<string, string>();
        private readonly Dictionary<string, int> _unread =
            new Dictionary<string, int>();
        private readonly List<IrcPendingSend> _pending =
            new List<IrcPendingSend>();

        // history-on-open (oz dec 16 2026): recent backlog
        // is prefetched for every conversation on panel
        // open/connect, not just the selected one -- before
        // this only select/hello-selected/resync fetched
        // /recent, so a fresh dm (or any never-selected
        // conversation) opened empty and unread/divider
        // state was computed over nothing. this cache is
        // the planner: loaded = /recent landed ok this
        // session (live ws events keep it current after),
        // in-flight dedupes select vs prefetch, failures
        // cool down instead of hammering on every
        // conversations envelope. an empty ok for a
        // conversation the daemon does not list yet (fresh
        // dm opened before it exists server-side) is NOT
        // cached: it retries when the conversation appears
        // / the panel reopens, instead of staying empty
        // for the session.
        public const int BacklogPrefetchConcurrency = 4;
        public const double HistoryRetryCooldownSecs = 30;
        private readonly HashSet<string> _historyLoaded =
            new HashSet<string>();
        private readonly HashSet<string> _historyInFlight =
            new HashSet<string>();
        private readonly Dictionary<string, double>
            _historyFailedAt = new Dictionary<string, double>();

        // unread divider, latched at select time from the
        // pre-select marker/unread snapshot. when the
        // backlog has not landed yet the snapshot stays
        // pending and resolves in LoadMessages, so
        // prefetch landing after select neither loses the
        // divider nor moves it (older paging included).
        private readonly Dictionary<string, string>
            _dividerBefore = new Dictionary<string, string>();
        private readonly Dictionary<string,
            (string Marker, int Unread)> _dividerPending =
            new Dictionary<string, (string, int)>();

        public string OwnUser { get; private set; } = "";
        public IrcStatus? Status { get; private set; }
        public string SelectedId { get; private set; } = "";
        public bool PanelVisible { get; private set; }
        public long LastSeq { get; private set; }
        public bool NeedsResync { get; private set; }
        public IReadOnlyList<IrcPendingSend> Pending => _pending;

        public IrcConversation? Selected =>
            _conversations.TryGetValue(SelectedId, out var c)
                ? c : null;

        public IReadOnlyList<IrcMessage> MessagesFor(string id) =>
            _messages.TryGetValue(id, out var list)
                ? list : Array.Empty<IrcMessage>();

        public IReadOnlyList<IrcUser> UsersFor(string id) =>
            _users.TryGetValue(id, out var list)
                ? list : Array.Empty<IrcUser>();

        public int UnreadFor(string id) =>
            _unread.TryGetValue(id, out var n) ? n : 0;

        // unread total is own-user scoped: foreign
        // (tacitus mirror) conversations never count
        // toward oz's badge (oz dec 16 21:54 cst)
        public int TotalUnread => _unread
            .Where(kv => !IrcNotifyScope.IsForeign(
                kv.Key, "", OwnUser))
            .Sum(kv => kv.Value);

        // ui list is oz's (dec 7 ruling): default view is
        // ui-flagged + dms + anything unread/selected; if
        // nothing is ui-flagged yet, show everything rather
        // than an empty panel. showAll lifts the filter.
        private List<IrcConversation> FilteredConversations(
            bool showAll)
        {
            var all = _conversations.Values
                .Where(c => OwnUser == "" || c.User == "" ||
                    c.User == OwnUser)
                .ToList();
            var filtered = showAll ? all : all.Where(c =>
                c.Ui || c.Dm || c.Id == SelectedId ||
                UnreadFor(c.Id) > 0).ToList();
            return filtered.Count == 0 ? all : filtered;
        }

        public List<IrcConversation> VisibleConversations(
            bool showAll) =>
            FilteredConversations(showAll)
                .OrderBy(c => c.Dm ? 1 : 0)
                .ThenBy(c => c.DisplayName,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();

        // same filter, daemon order: input to the layout
        // render (grouping owns ordering from here; the
        // alphabetical sort above is for flat callers)
        public List<IrcConversation>
            DaemonOrderConversations(bool showAll)
        {
            var rank = new Dictionary<string, int>();
            for (int i = 0; i < _conversationOrder.Count; i++)
                rank[_conversationOrder[i]] = i;
            return FilteredConversations(showAll)
                .OrderBy(c => rank.TryGetValue(c.Id,
                    out var r) ? r : int.MaxValue)
                .ToList();
        }

        public void SetConversations(
            IEnumerable<IrcConversation> conversations)
        {
            var seen = new HashSet<string>();
            _conversationOrder.Clear();
            foreach (var c in conversations)
            {
                if (c.Id == "") continue;
                if (seen.Add(c.Id))
                    _conversationOrder.Add(c.Id);
                _conversations[c.Id] = c;
            }
            // a conversation the daemon no longer lists is
            // gone (parted elsewhere); keep its messages out
            // of the list but do not yank selection silently
            foreach (var id in _conversations.Keys
                .Where(id => !seen.Contains(id)).ToList())
                _conversations.Remove(id);
            if (SelectedId != "" &&
                !_conversations.ContainsKey(SelectedId))
                SelectedId = "";
        }

        public void SetUsers(string conversation,
            List<IrcUser> users) => _users[conversation] = users;

        // merge a rest page (recent/history). dedupe by id,
        // keep ascending ts. returns how many were new.
        public int LoadMessages(string conversation,
            IEnumerable<IrcMessage> messages)
        {
            int added = 0;
            foreach (var m in messages)
                if (AddMessage(conversation, m,
                        countUnread: false))
                    added++;
            RecomputeUnread(conversation);
            ResolvePendingDivider(conversation);
            return added;
        }

        // ---- backlog prefetch planning ----

        public bool HistoryLoaded(string id) =>
            _historyLoaded.Contains(id);

        public bool HistoryInFlight(string id) =>
            _historyInFlight.Contains(id);

        // every own conversation still needing its recent
        // backlog, selected first (fresh dm included even
        // before the daemon lists it), then unread, dms,
        // ui-flagged. cached/in-flight/cooldown entries
        // are excluded; the caller fetches with bounded
        // concurrency (BacklogPrefetchConcurrency).
        public List<string> PlanBacklogPrefetch(
            double nowUnix)
        {
            var convs = VisibleConversations(showAll: true);
            var ids = convs.Select(c => c.Id).ToList();
            if (SelectedId != "" && !ids.Contains(SelectedId))
                ids.Insert(0, SelectedId);
            var byId = convs.ToDictionary(c => c.Id);
            return ids
                .Where(id => NeedsHistory(id, nowUnix))
                .OrderByDescending(id => id == SelectedId)
                .ThenByDescending(id => UnreadFor(id))
                .ThenByDescending(id =>
                    byId.TryGetValue(id, out var c) && c.Dm)
                .ThenByDescending(id =>
                    byId.TryGetValue(id, out var c) && c.Ui)
                .ThenBy(id => byId.TryGetValue(id, out var c)
                    ? c.DisplayName : id,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private bool NeedsHistory(string id, double nowUnix)
        {
            if (id == "" || _historyLoaded.Contains(id) ||
                _historyInFlight.Contains(id))
                return false;
            // selected bypasses cooldown: opening a
            // conversation always tries its backlog
            if (id != SelectedId &&
                _historyFailedAt.TryGetValue(id, out var at) &&
                nowUnix - at < HistoryRetryCooldownSecs)
                return false;
            return true;
        }

        // claim a /recent fetch. false = already loaded /
        // in flight / cooling down (force = explicit
        // reload, e.g. back-to-live; still deduped
        // against an in-flight fetch).
        public bool TryBeginHistoryFetch(string id,
            double nowUnix, bool force = false)
        {
            if (id == "" || _historyInFlight.Contains(id))
                return false;
            if (!force && !NeedsHistory(id, nowUnix))
                return false;
            _historyInFlight.Add(id);
            return true;
        }

        public void CompleteHistoryFetch(string id, bool ok,
            int messageCount, double nowUnix)
        {
            _historyInFlight.Remove(id);
            if (!ok)
            {
                _historyLoaded.Remove(id);
                _historyFailedAt[id] = nowUnix;
                return;
            }
            _historyFailedAt.Remove(id);
            // empty + unlisted = fresh dm the daemon has
            // not created/listed yet: do not cache, the
            // prior backlog must show once it exists
            if (messageCount > 0 ||
                _conversations.ContainsKey(id))
                _historyLoaded.Add(id);
            else
                _historyLoaded.Remove(id);
        }

        // drop the cache (resync: seq gap means cached
        // windows may be stale; one id = explicit reload)
        public void InvalidateHistory(string? id = null)
        {
            if (id == null)
            {
                _historyLoaded.Clear();
                _historyFailedAt.Clear();
            }
            else
            {
                _historyLoaded.Remove(id);
                _historyFailedAt.Remove(id);
            }
        }

        // ---- unread divider ----

        // event id the divider renders before ("" = none)
        public string DividerBeforeId(string id) =>
            _dividerBefore.TryGetValue(id, out var d)
                ? d : "";

        private void CaptureDivider(string id)
        {
            _dividerBefore.Remove(id);
            _dividerPending.Remove(id);
            var marker = _markers.TryGetValue(id, out var mk)
                ? mk : "";
            var unread = UnreadFor(id);
            if (MessagesFor(id).Count > 0 && unread > 0)
            {
                // some messages in hand: resolve now so
                // the divider shows even if the backlog
                // fetch then fails
                var d = ResolveDivider(id, marker, unread,
                    markerImpliesUnread: false);
                if (d != "") _dividerBefore[id] = d;
            }
            if (!_historyLoaded.Contains(id) &&
                (marker != "" || unread > 0))
            {
                // backlog not landed: unread is not yet
                // fully computable from the marker, so
                // latch the snapshot and refine on
                // LoadMessages (first page only; after
                // that the divider is latched for good).
                // no marker + no unread (fresh dm) = prior
                // history is read history, no divider.
                _dividerPending[id] = (marker, unread);
            }
        }

        private void ResolvePendingDivider(string id)
        {
            if (!_dividerPending.TryGetValue(id, out var p))
                return;
            _dividerPending.Remove(id);
            var d = ResolveDivider(id, p.Marker, p.Unread,
                markerImpliesUnread: p.Marker != "");
            if (d != "") _dividerBefore[id] = d;
        }

        private string ResolveDivider(string id,
            string marker, int unread,
            bool markerImpliesUnread)
        {
            var msgs = MessagesFor(id);
            var chat = msgs
                .Where(m => m.IsChat && !m.Echo).ToList();
            if (chat.Count == 0) return "";
            if (marker != "")
            {
                int idx = -1;
                for (int i = 0; i < msgs.Count; i++)
                    if (msgs[i].Id == marker)
                    { idx = i; break; }
                if (idx >= 0)
                {
                    var first = msgs.Skip(idx + 1)
                        .FirstOrDefault(
                            m => m.IsChat && !m.Echo);
                    return first?.Id ?? "";
                }
                // marker older than the loaded window:
                // everything loaded is unread (same upper
                // bound RecomputeUnread uses)
                return unread > 0 || markerImpliesUnread
                    ? chat[0].Id : "";
            }
            if (unread > 0)
                return chat[Math.Max(0,
                    chat.Count - unread)].Id;
            return "";
        }

        // select + mark read: returns the event id the
        // caller should send as mark_read ("" = nothing).
        // the divider snapshot is taken before the marker
        // advances; re-selecting the visible conversation
        // (mark-read) does not recapture/wipe it.
        public string Select(string conversation)
        {
            bool sameVisible = conversation == SelectedId &&
                PanelVisible;
            SelectedId = conversation;
            if (!sameVisible) CaptureDivider(conversation);
            return MarkSelectedRead();
        }

        // after backlog lands for the visible selected
        // conversation, advance the marker over it:
        // returns the event id to send as mark_read
        public string MarkSelectedReadIfVisible() =>
            MarkSelectedRead();

        public string SetPanelVisible(bool visible)
        {
            PanelVisible = visible;
            return visible ? MarkSelectedRead() : "";
        }

        private string MarkSelectedRead()
        {
            if (SelectedId == "" || !PanelVisible) return "";
            _unread[SelectedId] = 0;
            var msgs = MessagesFor(SelectedId);
            var last = msgs.LastOrDefault(m => m.Id != "");
            if (last == null) return "";
            if (_markers.TryGetValue(SelectedId, out var cur) &&
                cur == last.Id)
                return "";
            _markers[SelectedId] = last.Id;
            return last.Id;
        }

        // apply one server envelope. returns true when the
        // selected conversation's messages changed (window
        // re-renders / scrolls). cross-user mirror envelopes
        // (f31 tacitus view) are not this client's view.
        public bool ApplyEnvelope(IrcEnvelope env)
        {
            if (env.Seq > LastSeq) LastSeq = env.Seq;
            if (env.User != "" && OwnUser != "" &&
                env.User != OwnUser &&
                env.Type != "hello")
                return false;
            // pre-hello mirror traffic: own user not known
            // yet, but a tacitus-owned event/conversation
            // is never this client's state (hello lands
            // first on a real tacitus session). without
            // this, foreign unread/messages accrued before
            // hello scoped anything.
            if (env.Type != "hello" && OwnUser !=
                    IrcNotifyScope.TacitusUser &&
                (env.User == IrcNotifyScope.TacitusUser ||
                 IrcNotifyScope.OwnerOf(env.Conversation) ==
                    IrcNotifyScope.TacitusUser))
                return false;
            switch (env.Type)
            {
                case "hello":
                    if (env.User != "") OwnUser = env.User;
                    if (env.Status != null)
                    {
                        Status = env.Status;
                        if (env.Status.User != "")
                            OwnUser = env.Status.User;
                    }
                    if (env.Conversations != null)
                        SetConversations(env.Conversations);
                    if (env.MarkRead != null)
                        foreach (var kv in env.MarkRead)
                        {
                            _markers[kv.Key] = kv.Value;
                            RecomputeUnread(kv.Key);
                        }
                    // own user known now: drop any foreign
                    // unread accrued before hello
                    foreach (var id in _unread.Keys
                                 .Where(id =>
                                     IrcNotifyScope.IsForeign(
                                         id, "", OwnUser))
                                 .ToList())
                        _unread.Remove(id);
                    return false;
                case "status":
                    if (env.Status != null) Status = env.Status;
                    return false;
                case "conversations":
                    if (env.Conversations != null)
                        SetConversations(env.Conversations);
                    return false;
                case "users":
                    if (env.Users != null &&
                        env.Conversation != "")
                        SetUsers(env.Conversation, env.Users);
                    return false;
                case "event":
                    if (env.Event == null ||
                        env.Conversation == "")
                        return false;
                    bool added = AddMessage(env.Conversation,
                        env.Event, countUnread: true);
                    if (env.Event.Echo)
                        ReconcileEcho(env.Conversation,
                            env.Event);
                    return added &&
                        env.Conversation == SelectedId;
                case "mark_read":
                    if (env.Conversation != "" &&
                        env.EventId != "")
                    {
                        _markers[env.Conversation] =
                            env.EventId;
                        RecomputeUnread(env.Conversation);
                    }
                    return false;
                case "send_state":
                    ApplySendState(env.ClientId, env.State);
                    return env.ClientId != "" &&
                        _pending.Any(p =>
                            p.ClientId == env.ClientId &&
                            p.Conversation == SelectedId);
                case "resync":
                    NeedsResync = true;
                    return false;
                case "error":
                    if (env.ClientId != "")
                        FailPending(env.ClientId,
                            env.Error != "" ? env.Error
                                : "send refused");
                    return false;
                default:
                    return false;
            }
        }

        public void ClearResync() => NeedsResync = false;

        public IrcPendingSend AddPending(string clientId,
            string conversation, string text)
        {
            var p = new IrcPendingSend
            {
                ClientId = clientId,
                Conversation = conversation,
                Text = text,
            };
            _pending.Add(p);
            return p;
        }

        public void ApplySendState(string clientId,
            string state)
        {
            var p = _pending.FirstOrDefault(
                x => x.ClientId == clientId);
            if (p == null) return;
            if (state == "sent")
                // the echo event is the record; the pending
                // row has done its job
                _pending.Remove(p);
            else if (state != "")
                p.State = state;
        }

        public void FailPending(string clientId, string error)
        {
            var p = _pending.FirstOrDefault(
                x => x.ClientId == clientId);
            if (p == null) return;
            p.State = "failed";
            p.Error = error;
        }

        public void DismissPending(string clientId) =>
            _pending.RemoveAll(p => p.ClientId == clientId);

        private void ReconcileEcho(string conversation,
            IrcMessage echo)
        {
            var p = _pending.FirstOrDefault(x =>
                x.Conversation == conversation &&
                x.Text == echo.Text);
            if (p != null) _pending.Remove(p);
        }

        private bool AddMessage(string conversation,
            IrcMessage m, bool countUnread)
        {
            if (!_messages.TryGetValue(conversation,
                    out var list))
            {
                list = new List<IrcMessage>();
                _messages[conversation] = list;
                _messageIds[conversation] =
                    new HashSet<string>();
            }
            if (m.Id != "" &&
                !_messageIds[conversation].Add(m.Id))
                return false;
            // ascending insert (live events append at end;
            // history pages land at the front)
            int at = list.Count;
            while (at > 0 && list[at - 1].Ts > m.Ts) at--;
            list.Insert(at, m);
            if (list.Count > MaxMessagesPerConversation)
            {
                var drop = list.Count -
                    MaxMessagesPerConversation;
                foreach (var old in list.Take(drop))
                    if (old.Id != "")
                        _messageIds[conversation].Remove(old.Id);
                list.RemoveRange(0, drop);
            }
            if (countUnread && m.IsChat && !m.Echo &&
                m.Nick != (Status?.Nick ?? "\0") &&
                !(PanelVisible &&
                  conversation == SelectedId))
                _unread[conversation] =
                    UnreadFor(conversation) + 1;
            if (PanelVisible && conversation == SelectedId)
                _unread[conversation] = 0;
            return true;
        }

        // unread from the marker over loaded messages; when
        // the marker is older than the loaded window, every
        // loaded chat line counts (honest upper bound until
        // history paging reaches it). live increments after
        // that stay incremental via AddMessage.
        private void RecomputeUnread(string conversation)
        {
            if (PanelVisible && conversation == SelectedId)
            {
                _unread[conversation] = 0;
                return;
            }
            var msgs = MessagesFor(conversation);
            if (msgs.Count == 0) return;
            if (!_markers.TryGetValue(conversation,
                    out var marker) || marker == "")
            {
                // no marker: leave live count as-is; a fresh
                // recent load should not invent unread for
                // history oz may have read elsewhere
                return;
            }
            int idx = -1;
            for (int i = 0; i < msgs.Count; i++)
                if (msgs[i].Id == marker) { idx = i; break; }
            if (idx < 0)
            {
                // marker not in window: if all loaded are
                // newer than any marker we know, count chat
                _unread[conversation] = msgs.Count(
                    m => m.IsChat && !m.Echo);
                return;
            }
            _unread[conversation] = msgs.Skip(idx + 1)
                .Count(m => m.IsChat && !m.Echo);
        }
    }
}
