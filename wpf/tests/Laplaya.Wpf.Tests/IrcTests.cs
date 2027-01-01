using System;
using System.Collections.Generic;
using System.IO;
using CasuDeck.LaIrc;
using Laplaya.Core;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.irc core (oz dec 16 2026): bownser api-host
    // contract shapes, unread/mark_read, resume seq,
    // pending-send honesty. no live server, no credentials.
    public class IrcTests
    {
        private const string Conv = "irc:oz:ircd.chat:#tcpdirect";

        private static IrcMessage Msg(string id, double ts,
            string nick = "alice", string text = "hi",
            string type = "privmsg", bool echo = false) =>
            new IrcMessage
            {
                Id = id, Ts = ts, Nick = nick, Text = text,
                Type = type, Echo = echo, Channel = "#tcpdirect",
            };

        private static IrcEnvelope Event(long seq, IrcMessage m,
            string conv = Conv, string user = "oz") =>
            new IrcEnvelope
            {
                Type = "event", Seq = seq, Conversation = conv,
                User = user, Event = m,
            };

        [Fact]
        public void HelloEnvelopeParses()
        {
            var env = IrcWire.ParseEnvelope(
                "{\"type\":\"hello\",\"seq\":42,\"user\":\"oz\"," +
                "\"status\":{\"nick\":\"oz\",\"server\":\"ircd.chat\"," +
                "\"connected\":true,\"user\":\"oz\"}," +
                "\"conversations\":[{\"id\":\"" + Conv + "\"," +
                "\"channel\":\"#tcpdirect\",\"server\":\"ircd.chat\"," +
                "\"user\":\"oz\",\"users\":44,\"topic\":\"t\",\"ui\":true}]," +
                "\"mark_read\":{\"" + Conv + "\":\"ev1\"}}");
            Assert.NotNull(env);
            Assert.Equal("hello", env!.Type);
            Assert.Equal(42, env.Seq);
            Assert.Equal("oz", env.User);
            Assert.True(env.Status!.Connected);
            var conv = Assert.Single(env.Conversations!);
            Assert.Equal("#tcpdirect", conv.DisplayName);
            Assert.True(conv.Ui);
            Assert.Equal("ev1", env.MarkRead![Conv]);
        }

        [Fact]
        public void EventEnvelopeAndSystemText()
        {
            var env = IrcWire.ParseEnvelope(
                "{\"type\":\"event\",\"seq\":7,\"conversation\":\"" +
                Conv + "\",\"user\":\"oz\",\"event\":{\"id\":\"e1\"," +
                "\"ts\":1765900000.5,\"type\":\"join\"," +
                "\"channel\":\"#tcpdirect\",\"nick\":\"bob\"," +
                "\"target\":\"#tcpdirect\",\"text\":\"\"}}");
            Assert.NotNull(env?.Event);
            Assert.True(env!.Event!.IsSystem);
            Assert.Equal("bob joined", env.Event.DisplayText());
            Assert.Equal("privmsg",
                Msg("x", 1).Type);
            Assert.Equal("* alice waves",
                Msg("x", 1, text: "waves", type: "action")
                    .DisplayText());
            Assert.False(Msg("x", 1, type: "names")
                .IsDisplayable);
        }

        [Fact]
        public void MalformedJsonIsNullNotCrash()
        {
            Assert.Null(IrcWire.ParseEnvelope("not json"));
            Assert.Null(IrcWire.ParseEnvelope("[1,2]"));
            Assert.Null(IrcWire.ParseConversations("{}"));
            Assert.False(IrcWire.TryParseAuth("{}",
                out _, out _));
        }

        [Fact]
        public void RestShapesParse()
        {
            var convs = IrcWire.ParseConversations(
                "{\"ok\":true,\"conversations\":[{\"id\":\"" +
                Conv + "\",\"channel\":\"#tcpdirect\",\"dm\":false}]}");
            Assert.Single(convs!);
            var users = IrcWire.ParseUsers(
                "{\"ok\":true,\"users\":[{\"nick\":\"alice\"," +
                "\"modes\":\"o\",\"prefix\":\"@\"}]}");
            Assert.Equal("@alice", users![0].Display);
            var msgs = IrcWire.ParseMessages(
                "{\"ok\":true,\"has_more\":true,\"messages\":[" +
                "{\"id\":\"e1\",\"ts\":1,\"type\":\"privmsg\"," +
                "\"nick\":\"a\",\"text\":\"hi\"}]}",
                out var hasMore);
            Assert.True(hasMore);
            Assert.Single(msgs!);
            Assert.True(IrcWire.TryParseAuth(
                "{\"ok\":true,\"token\":\"tok\",\"exp\":123}",
                out var token, out var exp));
            Assert.Equal("tok", token);
            Assert.Equal(123, exp);
            Assert.Equal("unauthorized",
                IrcWire.ErrorOf(
                    "{\"ok\":false,\"error\":\"unauthorized\"}",
                    "fallback"));
        }

        [Fact]
        public void OutboundEnvelopesAndWsUrl()
        {
            Assert.Contains("\"type\":\"message\"",
                IrcWire.MessageEnvelope("c1", Conv, "/join #x"));
            Assert.Contains("\"action\":\"part\"",
                IrcWire.ControlEnvelope("c1", Conv, "part", ""));
            Assert.Contains("\"event_id\":\"e9\"",
                IrcWire.MarkReadEnvelope(Conv, "e9"));
            // module default guard-pinned against
            // the config layer's documented value
            Assert.Equal(
                ConfigResolver.DefaultBouncerBaseUrl,
                IrcWire.DefaultBaseUrl);
            Assert.Equal(
                "wss://api.casuconsulto.click/bownser/ws",
                IrcWire.WsUrl(IrcWire.DefaultBaseUrl, 0));
            Assert.Equal(
                "wss://api.casuconsulto.click/bownser/ws?last_seq=9",
                IrcWire.WsUrl(IrcWire.DefaultBaseUrl + "/", 9));
        }

        [Fact]
        public void UnreadCountsAndMarkRead()
        {
            var s = new IrcState();
            s.ApplyEnvelope(new IrcEnvelope
            {
                Type = "hello", Seq = 1, User = "oz",
                Status = new IrcStatus
                    { Nick = "oz", User = "oz", Connected = true },
                Conversations = new List<IrcConversation>
                {
                    new IrcConversation
                    {
                        Id = Conv, Channel = "#tcpdirect",
                        User = "oz", Ui = true,
                    },
                },
                MarkRead = new Dictionary<string, string>
                    { [Conv] = "e1" },
            });
            s.LoadMessages(Conv, new[]
            {
                Msg("e1", 1), Msg("e2", 2), Msg("e3", 3),
            });
            // two chat lines after the marker
            Assert.Equal(2, s.UnreadFor(Conv));
            // live event while panel hidden increments
            s.ApplyEnvelope(Event(2, Msg("e4", 4)));
            Assert.Equal(3, s.UnreadFor(Conv));
            // own echo never counts
            s.ApplyEnvelope(Event(3,
                Msg("e5", 5, nick: "oz", echo: true)));
            Assert.Equal(3, s.UnreadFor(Conv));
            // opening + selecting clears and yields marker
            s.SetPanelVisible(true);
            var marker = s.Select(Conv);
            Assert.Equal("e5", marker);
            Assert.Equal(0, s.UnreadFor(Conv));
            // live event in selected visible conv: no unread
            s.ApplyEnvelope(Event(4, Msg("e6", 6)));
            Assert.Equal(0, s.UnreadFor(Conv));
        }

        [Fact]
        public void DedupeAndResumeSeqAndResync()
        {
            var s = new IrcState();
            s.ApplyEnvelope(Event(10, Msg("e1", 1)));
            s.ApplyEnvelope(Event(11, Msg("e1", 1))); // replay
            Assert.Single(s.MessagesFor(Conv));
            Assert.Equal(11, s.LastSeq);
            s.ApplyEnvelope(new IrcEnvelope
                { Type = "resync", Seq = 99, Reason = "gap" });
            Assert.True(s.NeedsResync);
            Assert.Equal(99, s.LastSeq);
            s.ClearResync();
            Assert.False(s.NeedsResync);
        }

        [Fact]
        public void CrossUserMirrorIgnored()
        {
            var s = new IrcState();
            s.ApplyEnvelope(new IrcEnvelope
            {
                Type = "hello", Seq = 1, User = "oz",
                Status = new IrcStatus
                    { Nick = "oz", User = "oz" },
            });
            // f31 mirror: tacitus events reach oz connections
            // for the read-only view; this client is oz-only
            s.ApplyEnvelope(Event(2, Msg("e1", 1),
                conv: "irc:tacitus:ircd.chat:#tcpdirect",
                user: "tacitus"));
            Assert.Empty(s.MessagesFor(
                "irc:tacitus:ircd.chat:#tcpdirect"));
        }

        [Fact]
        public void TacitusMirrorNeverCountsUnread()
        {
            var s = new IrcState();
            const string tacitusDm =
                "irc:tacitus:ircd.chat:[0]";
            // mirror event before hello (own user unknown)
            s.ApplyEnvelope(Event(1, Msg("e1", 1),
                conv: tacitusDm, user: "tacitus"));
            Assert.Empty(s.MessagesFor(tacitusDm));
            Assert.Equal(0, s.UnreadFor(tacitusDm));
            Assert.Equal(0, s.TotalUnread);
            // hello as oz, then mirror dm + channel events
            s.ApplyEnvelope(new IrcEnvelope
            {
                Type = "hello", Seq = 2, User = "oz",
                Status = new IrcStatus
                    { Nick = "oz", User = "oz" },
                Conversations = new List<IrcConversation>
                {
                    new IrcConversation
                    {
                        Id = Conv, Channel = "#tcpdirect",
                        User = "oz", Ui = true,
                    },
                    new IrcConversation
                    {
                        Id = tacitusDm, Channel = "[0]",
                        User = "tacitus", Dm = true,
                    },
                },
            });
            s.ApplyEnvelope(Event(3, Msg("e2", 2),
                conv: tacitusDm, user: "tacitus"));
            s.ApplyEnvelope(Event(4, Msg("e3", 3)));
            Assert.Equal(0, s.UnreadFor(tacitusDm));
            Assert.Equal(1, s.UnreadFor(Conv));
            Assert.Equal(1, s.TotalUnread);
            // rendered list is own-user only
            var visible = s.DaemonOrderConversations(true);
            Assert.Single(visible);
            Assert.Equal(Conv, visible[0].Id);
        }

        [Fact]
        public void PendingSendLifecycle()
        {
            var s = new IrcState();
            s.AddPending("c1", Conv, "hello");
            Assert.Equal("queued", s.Pending[0].State);
            // echo reconciles before send_state lands
            s.ApplyEnvelope(Event(1,
                Msg("e1", 1, nick: "oz", text: "hello",
                    echo: true)));
            Assert.Empty(s.Pending);
            s.AddPending("c2", Conv, "again");
            s.ApplyEnvelope(new IrcEnvelope
            {
                Type = "send_state", Seq = 2, ClientId = "c2",
                State = "sent",
            });
            Assert.Empty(s.Pending);
            s.AddPending("c3", Conv, "boom");
            s.ApplyEnvelope(new IrcEnvelope
            {
                Type = "error", Seq = 3, ClientId = "c3",
                Error = "rate limited",
            });
            Assert.Equal("failed", s.Pending[0].State);
            Assert.Equal("rate limited", s.Pending[0].Error);
        }

        [Fact]
        public void VisibleConversationsFilter()
        {
            var s = new IrcState();
            s.SetConversations(new[]
            {
                new IrcConversation
                {
                    Id = Conv, Channel = "#tcpdirect",
                    User = "oz", Ui = true,
                },
                new IrcConversation
                {
                    Id = "irc:oz:ircd.chat:#other",
                    Channel = "#other", User = "oz", Ui = false,
                },
                new IrcConversation
                {
                    Id = "irc:oz:ircd.chat:alice",
                    Channel = "alice", User = "oz", Dm = true,
                },
            });
            var visible = s.VisibleConversations(false);
            Assert.Equal(2, visible.Count);
            Assert.Equal("#tcpdirect", visible[0].DisplayName);
            Assert.Equal(3, s.VisibleConversations(true).Count);
        }

        // ---- history-on-open (oz dec 16 2026) ----

        private static IrcConversation ConvOf(string id,
            string channel, bool dm = false, bool ui = false) =>
            new IrcConversation
            {
                Id = id, Channel = channel, User = "oz",
                Dm = dm, Ui = ui,
            };

        [Fact]
        public void PrefetchPlansEveryConversation()
        {
            var s = new IrcState();
            s.ApplyEnvelope(new IrcEnvelope
            {
                Type = "hello", Seq = 1, User = "oz",
                Status = new IrcStatus
                    { Nick = "oz", User = "oz" },
                Conversations = new List<IrcConversation>
                {
                    ConvOf(Conv, "#tcpdirect", ui: true),
                    ConvOf("irc:oz:ircd.chat:#other", "#other"),
                    ConvOf("irc:oz:ircd.chat:alice", "alice",
                        dm: true),
                },
            });
            // nothing loaded yet: every conversation is
            // planned, dm ahead of plain channel
            var plan = s.PlanBacklogPrefetch(nowUnix: 1000);
            Assert.Equal(3, plan.Count);
            Assert.Equal("irc:oz:ircd.chat:alice", plan[0]);
            // selected goes first even if it is plain
            s.Select("irc:oz:ircd.chat:#other");
            plan = s.PlanBacklogPrefetch(nowUnix: 1000);
            Assert.Equal("irc:oz:ircd.chat:#other", plan[0]);
            // in-flight + loaded drop out of the plan
            Assert.True(s.TryBeginHistoryFetch(Conv, 1000));
            Assert.False(s.TryBeginHistoryFetch(Conv, 1000));
            s.CompleteHistoryFetch(Conv, ok: true,
                messageCount: 5, nowUnix: 1000);
            Assert.True(s.HistoryLoaded(Conv));
            Assert.DoesNotContain(Conv,
                s.PlanBacklogPrefetch(nowUnix: 1000));
            // cache: a plain re-begin is refused, force
            // (back-to-live) is allowed once
            Assert.False(s.TryBeginHistoryFetch(Conv, 1000));
            Assert.True(s.TryBeginHistoryFetch(Conv, 1000,
                force: true));
            Assert.False(s.TryBeginHistoryFetch(Conv, 1000,
                force: true));
        }

        [Fact]
        public void FreshDmEmptyIsNotCached()
        {
            var s = new IrcState();
            const string dm = "irc:oz:ircd.chat:alice";
            s.SetPanelVisible(true);
            s.Select(dm); // opened before daemon lists it
            // plan includes the unlisted selected dm
            Assert.Contains(dm,
                s.PlanBacklogPrefetch(nowUnix: 1000));
            Assert.True(s.TryBeginHistoryFetch(dm, 1000));
            // empty ok while unlisted: not cached, so it
            // retries instead of staying empty all session
            s.CompleteHistoryFetch(dm, ok: true,
                messageCount: 0, nowUnix: 1000);
            Assert.False(s.HistoryLoaded(dm));
            Assert.Contains(dm,
                s.PlanBacklogPrefetch(nowUnix: 1000));
            // daemon lists it; prior backlog now lands
            s.SetConversations(new[]
                { ConvOf(dm, "alice", dm: true) });
            Assert.True(s.TryBeginHistoryFetch(dm, 1001));
            s.LoadMessages(dm, new[]
                { Msg("e1", 1), Msg("e2", 2) });
            s.CompleteHistoryFetch(dm, ok: true,
                messageCount: 2, nowUnix: 1001);
            Assert.True(s.HistoryLoaded(dm));
            Assert.Equal(2, s.MessagesFor(dm).Count);
            // fresh dm: prior is read history, no divider,
            // no invented unread while visible
            Assert.Equal("", s.DividerBeforeId(dm));
            Assert.Equal(0, s.UnreadFor(dm));
            // empty but listed caches fine (quiet channel)
            const string quiet = "irc:oz:ircd.chat:#quiet";
            s.SetConversations(new[]
            {
                ConvOf(dm, "alice", dm: true),
                ConvOf(quiet, "#quiet"),
            });
            Assert.True(s.TryBeginHistoryFetch(quiet, 1002));
            s.CompleteHistoryFetch(quiet, ok: true,
                messageCount: 0, nowUnix: 1002);
            Assert.True(s.HistoryLoaded(quiet));
        }

        [Fact]
        public void HistoryFailureCoolsDownExceptSelected()
        {
            var s = new IrcState();
            s.SetConversations(new[]
            {
                ConvOf(Conv, "#tcpdirect", ui: true),
                ConvOf("irc:oz:ircd.chat:#other", "#other"),
            });
            Assert.True(s.TryBeginHistoryFetch(Conv, 1000));
            s.CompleteHistoryFetch(Conv, ok: false,
                messageCount: 0, nowUnix: 1000);
            // cooling down: not replanned, not re-begun
            Assert.DoesNotContain(Conv,
                s.PlanBacklogPrefetch(nowUnix: 1010));
            Assert.False(s.TryBeginHistoryFetch(Conv, 1010));
            // after cooldown it retries
            Assert.Contains(Conv, s.PlanBacklogPrefetch(
                nowUnix: 1000 +
                    IrcState.HistoryRetryCooldownSecs));
            // selected bypasses cooldown (opening tries)
            s.Select(Conv);
            Assert.Contains(Conv,
                s.PlanBacklogPrefetch(nowUnix: 1010));
            Assert.True(s.TryBeginHistoryFetch(Conv, 1010));
            // resync invalidation drops cache + cooldown
            s.CompleteHistoryFetch(Conv, ok: true,
                messageCount: 3, nowUnix: 1010);
            Assert.True(s.HistoryLoaded(Conv));
            s.InvalidateHistory();
            Assert.False(s.HistoryLoaded(Conv));
            Assert.Contains(Conv,
                s.PlanBacklogPrefetch(nowUnix: 1010));
        }

        [Fact]
        public void DividerSurvivesBacklogLandingAfterSelect()
        {
            var s = new IrcState();
            // hello carries the marker; no backlog loaded
            // yet, unread not yet computable
            s.ApplyEnvelope(new IrcEnvelope
            {
                Type = "hello", Seq = 1, User = "oz",
                Status = new IrcStatus
                    { Nick = "oz", User = "oz" },
                Conversations = new List<IrcConversation>
                    { ConvOf(Conv, "#tcpdirect", ui: true) },
                MarkRead = new Dictionary<string, string>
                    { [Conv] = "e2" },
            });
            Assert.Equal(0, s.UnreadFor(Conv));
            s.SetPanelVisible(true);
            s.Select(Conv);
            Assert.Equal("", s.DividerBeforeId(Conv));
            // prefetch lands after select: divider resolves
            // to the first chat line after the marker
            s.LoadMessages(Conv, new[]
            {
                Msg("e1", 1), Msg("e2", 2), Msg("e3", 3),
                Msg("e4", 4),
            });
            Assert.Equal("e3", s.DividerBeforeId(Conv));
            Assert.Equal(0, s.UnreadFor(Conv));
            // marker advances over the landed backlog
            Assert.Equal("e4", s.MarkSelectedReadIfVisible());
            // older paging never moves the latched divider
            s.LoadMessages(Conv, new[] { Msg("e0", 0) });
            Assert.Equal("e3", s.DividerBeforeId(Conv));
            // mark-read re-select does not wipe it
            s.Select(Conv);
            Assert.Equal("e3", s.DividerBeforeId(Conv));
        }

        [Fact]
        public void DividerFromLiveUnreadBeforeBacklog()
        {
            var s = new IrcState();
            s.ApplyEnvelope(new IrcEnvelope
            {
                Type = "hello", Seq = 1, User = "oz",
                Status = new IrcStatus
                    { Nick = "oz", User = "oz" },
                Conversations = new List<IrcConversation>
                    { ConvOf(Conv, "#tcpdirect", ui: true) },
            });
            // live events while panel hidden, no marker,
            // backlog never fetched
            s.ApplyEnvelope(Event(2, Msg("e5", 5)));
            s.ApplyEnvelope(Event(3, Msg("e6", 6)));
            Assert.Equal(2, s.UnreadFor(Conv));
            s.SetPanelVisible(true);
            s.Select(Conv);
            Assert.Equal("e5", s.DividerBeforeId(Conv));
            // backlog with earlier read history lands:
            // divider refines to first unread, stays put
            s.LoadMessages(Conv, new[]
            {
                Msg("e3", 3), Msg("e4", 4),
                Msg("e5", 5), Msg("e6", 6),
            });
            Assert.Equal("e5", s.DividerBeforeId(Conv));
        }

        [Fact]
        public void MessageCopyShapes()
        {
            var chat = Msg("e1", 1765900000, nick: "alice",
                text: "hi there");
            Assert.Equal("hi there", chat.CopyText);
            Assert.Equal(
                chat.TimeText + " alice: hi there",
                chat.CopyLine);
            Assert.True(chat.HasNickActions("oz"));
            Assert.False(chat.HasNickActions("alice"));
            var join = Msg("e2", 1765900000, nick: "bob",
                text: "", type: "join");
            Assert.Equal("bob joined", join.CopyText);
            Assert.Equal(join.TimeText + " bob joined",
                join.CopyLine);
            Assert.True(join.HasNickActions("oz"));
            var anon = Msg("e3", 1765900000, nick: "",
                text: "server notice", type: "notice");
            Assert.False(anon.HasNickActions("oz"));
        }

        [Fact]
        public void HistoryPrependKeepsOrder()
        {
            var s = new IrcState();
            s.LoadMessages(Conv, new[] { Msg("e3", 3) });
            var added = s.LoadMessages(Conv, new[]
            {
                Msg("e1", 1), Msg("e2", 2), Msg("e3", 3),
            });
            Assert.Equal(2, added);
            var msgs = s.MessagesFor(Conv);
            Assert.Equal("e1", msgs[0].Id);
            Assert.Equal("e3", msgs[2].Id);
        }

        // paired-device auth (jan 1 2027): exchange
        // url is the upload-token mint's sibling;
        // unknown leaf falls back to hardchats default
        [Fact]
        public void BownserTokenUrlDerivation()
        {
            Assert.Equal(
                "https://api.casuconsulto.click" +
                "/api/bouncer/bownser-token",
                IrcWire.BownserTokenUrl(
                    "https://api.casuconsulto.click" +
                    "/api/bouncer/upload-token"));
            Assert.Equal(
                "https://hardchats.casuconsulto.click" +
                "/api/bouncer/bownser-token",
                IrcWire.BownserTokenUrl(
                    "https://hardchats.casuconsulto" +
                    ".click/api/bouncer/upload-token/"));
            Assert.Equal(
                IrcWire.DefaultBownserTokenUrl,
                IrcWire.BownserTokenUrl(
                    "https://up.example/mint"));
            Assert.Equal(
                IrcWire.DefaultBownserTokenUrl,
                IrcWire.BownserTokenUrl(""));
            Assert.Equal(
                IrcWire.DefaultBownserTokenUrl,
                IrcWire.BownserTokenUrl(null));
        }

        [Fact]
        public void ExchangeReplyParses()
        {
            Assert.True(IrcWire.TryParseAuth(
                "{\"ok\":true,\"token\":\"sess\"," +
                "\"exp\":1765900000000," +
                "\"account\":\"oz\"," +
                "\"apiBase\":\"https://api.example" +
                "/bownser\",\"wsUrl\":\"wss://api" +
                ".example/bownser/ws\"}",
                out var token, out var exp));
            Assert.Equal("sess", token);
            Assert.Equal(1765900000000L, exp);
            Assert.False(IrcWire.TryParseAuth(
                "{\"ok\":false,\"error\":\"no\"}",
                out _, out _));
            Assert.False(IrcWire.TryParseAuth(
                "not json", out _, out _));
        }

        // gate reasons name the state the pair panel
        // acts on; deck-auth stderr vocabulary is the
        // input (token-irc fatal line)
        [Fact]
        public void PairingGateReasonMapping()
        {
            Assert.Equal("device not paired",
                IrcWire.PairingGateReason(
                    "not paired: la.irc unavailable " +
                    "until device pairing"));
            Assert.Equal("device not paired",
                IrcWire.PairingGateReason(
                    "open C:\\x\\state: no such file"));
            Assert.Contains("revoked",
                IrcWire.PairingGateReason(
                    "device revoked"));
            Assert.Contains("missing irc scopes",
                IrcWire.PairingGateReason(
                    "refresh 403: scope not granted"));
            Assert.Contains("missing irc scopes",
                IrcWire.PairingGateReason(
                    "refresh 403: forbidden"));
            Assert.Equal(
                "device identity unavailable",
                IrcWire.PairingGateReason(""));
            Assert.Equal("checkin 500: boom",
                IrcWire.PairingGateReason(
                    "checkin 500: boom\nsecond line"));
        }

        [Fact]
        public void ExchangeGateReasonMapping()
        {
            Assert.Contains("missing irc scopes",
                IrcWire.ExchangeGateReason(
                    403, "missing scope"));
            Assert.Contains("refused (401)",
                IrcWire.ExchangeGateReason(
                    401, "revoked"));
            Assert.Contains("http 502",
                IrcWire.ExchangeGateReason(502, ""));
        }

        [Fact]
        public void TokenFreshnessMargins()
        {
            long nowMs = 1765900000000L;
            Assert.True(IrcWire.SessionFresh(
                nowMs + 6 * 60 * 1000, nowMs));
            Assert.False(IrcWire.SessionFresh(
                nowMs + 5 * 60 * 1000, nowMs));
            Assert.False(IrcWire.SessionFresh(0, nowMs));
            long nowSec = nowMs / 1000;
            Assert.True(IrcWire.DeviceTokenFresh(
                nowSec + 900, nowSec));
            Assert.False(IrcWire.DeviceTokenFresh(
                nowSec + 30, nowSec));
        }

        // source audit: the module carries no
        // credential prompt path at all -- paired
        // device identity or the gate panel, nothing
        // to type a secret into
        [Fact]
        public void ModuleHasNoCredentialPrompt()
        {
            var dir = Path.Combine(RepoRoot(),
                "modules", "la.irc");
            var forbidden = new[]
            {
                "passcode", "passkey", "needslogin",
                "loginasync",
            };
            foreach (var file in Directory.GetFiles(
                         dir, "*.*",
                         SearchOption.TopDirectoryOnly))
            {
                var ext = Path.GetExtension(file)
                    .ToLowerInvariant();
                if (ext != ".cs" && ext != ".xaml" &&
                    ext != ".md")
                    continue;
                var src = File.ReadAllText(file)
                    .ToLowerInvariant();
                foreach (var bad in forbidden)
                    Assert.DoesNotContain(bad, src);
                // no secret entry control in markup
                // (the type name alone in keyboard
                // handling is not a prompt)
                if (ext == ".xaml")
                    Assert.DoesNotContain(
                        "passwordbox", src);
            }
        }

        private static string RepoRoot()
        {
            var dir = new DirectoryInfo(
                AppContext.BaseDirectory);
            for (var i = 0; i < 10 && dir != null; i++)
            {
                if (File.Exists(Path.Combine(
                        dir.FullName,
                        "laplaya-remote.ini.example")))
                    return dir.FullName;
                dir = dir.Parent;
            }
            throw new FileNotFoundException(
                "repo root not found walking up from " +
                AppContext.BaseDirectory);
        }
    }
}
