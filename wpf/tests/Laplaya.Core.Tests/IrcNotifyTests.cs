using System.Collections.Generic;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.irc notifications + panel navigation (oz dec 16
    // 2026 15:32/15:33 cst). pure matcher/coalescer/nav.
    public class IrcNotifyTests
    {
        private const string Chan = "irc:oz:ircd.chat:#tcpdirect";
        private const string Dm = "irc:oz:ircd.chat:alice";
        private static readonly string[] Nicks = { "oz" };

        private static IrcMessage Msg(string text,
            string nick = "alice", string type = "privmsg",
            bool echo = false, bool art = false) =>
            new IrcMessage
            {
                Id = "m1", Ts = 1000, Nick = nick, Text = text,
                Type = type, Echo = echo, IsArt = art,
            };

        // oz dec 16 21:54 cst: toasts for [0] though oz
        // gets no messages from [0] -- tacitus dm mirror
        // leaking into oz notify
        [Fact]
        public void TacitusConversationsDoNotNotify()
        {
            const string tacitusDm =
                "irc:tacitus:ircd.chat:[0]";
            Assert.False(IrcNotifyScope.ShouldNotify(
                tacitusDm, "tacitus", "oz",
                notifyTacitus: false));
            // opt-in config flips exactly that
            Assert.True(IrcNotifyScope.ShouldNotify(
                tacitusDm, "tacitus", "oz",
                notifyTacitus: true));
            // own conversations still notify either way
            Assert.True(IrcNotifyScope.ShouldNotify(
                Dm, "oz", "oz", notifyTacitus: false));
            Assert.True(IrcNotifyScope.ShouldNotify(
                Chan, "oz", "oz", notifyTacitus: false));
            // legacy id = default account, own
            Assert.True(IrcNotifyScope.ShouldNotify(
                "irc:ircd.chat:#tcpdirect", "oz", "oz",
                notifyTacitus: false));
            // own user unknown: named foreign owner is
            // unproven, never toasts
            Assert.False(IrcNotifyScope.ShouldNotify(
                tacitusDm, "tacitus", "",
                notifyTacitus: false));
            Assert.False(IrcNotifyScope.ShouldNotify(
                Dm, "oz", "", notifyTacitus: false));
            // other foreign users never notify, opt-in is
            // tacitus-specific
            Assert.False(IrcNotifyScope.ShouldNotify(
                "irc:alice:ircd.chat:bob", "alice", "oz",
                notifyTacitus: true));
            // a tacitus session's own conversations are
            // its own
            Assert.True(IrcNotifyScope.ShouldNotify(
                tacitusDm, "tacitus", "tacitus",
                notifyTacitus: false));
        }

        private static IrcNotifyDecision Decide(
            IrcNotifySettings s, string text,
            string conv = Chan, bool dm = false,
            string nick = "alice", bool focused = false,
            bool live = true, bool echo = false,
            bool art = false, string type = "privmsg") =>
            IrcNotifyMatcher.Decide(s, conv, dm,
                Msg(text, nick, type, echo, art), Nicks,
                focused, live);

        [Fact]
        public void DefaultsChannelMentionsDmAll()
        {
            var s = new IrcNotifySettings();
            Assert.Equal(IrcNotifyMode.Mentions,
                s.ResolveMode(Chan, dm: false));
            Assert.Equal(IrcNotifyMode.All,
                s.ResolveMode(Dm, dm: true));
            Assert.False(Decide(s, "hello channel").Notify);
            var mention = Decide(s, "oz: look at this");
            Assert.True(mention.Notify);
            Assert.Equal("mention", mention.Reason);
            var dmMsg = Decide(s, "hi there", Dm, dm: true);
            Assert.True(dmMsg.Notify);
            Assert.Equal("dm", dmMsg.Reason);
        }

        [Fact]
        public void GlobalDefaultAndOverridePrecedence()
        {
            var s = new IrcNotifySettings
            {
                DefaultChannel = IrcNotifyMode.All,
                DefaultDm = IrcNotifyMode.Off,
            };
            Assert.True(Decide(s, "anything").Notify);
            Assert.False(
                Decide(s, "hi", Dm, dm: true).Notify);
            s.Modes[Chan] = IrcNotifyMode.Off;
            Assert.False(Decide(s, "oz: ping").Notify);
            s.Modes[Dm] = IrcNotifyMode.Mentions;
            Assert.True(
                Decide(s, "hi", Dm, dm: true).Notify);
        }

        [Fact]
        public void MentionWordBoundary()
        {
            var s = new IrcNotifySettings();
            Assert.True(Decide(s, "hey oz!").Notify);
            Assert.True(Decide(s, "(oz)").Notify);
            Assert.True(Decide(s, "OZ: caps").Notify);
            Assert.False(Decide(s, "ozmos is a name").Notify);
            Assert.False(Decide(s, "frozen yogurt").Notify);
            Assert.False(Decide(s, "xoz").Notify);
        }

        [Fact]
        public void NickVariantsTrimDecoration()
        {
            var variants =
                IrcNotifyMatcher.NickVariants("oz_", "oz");
            Assert.Contains("oz", variants);
            Assert.True(IrcNotifyMatcher.MentionsNick(
                "oz: hi", variants));
        }

        [Fact]
        public void PatternsSubstringAndRegex()
        {
            var s = new IrcNotifySettings();
            s.Modes[Chan] = IrcNotifyMode.Patterns;
            s.Patterns[Chan] = new List<string>
                { "deploy", "re:^alice build \\d+" };
            var sub = Decide(s, "the DEPLOY finished");
            Assert.True(sub.Notify);
            Assert.Equal("pattern", sub.Reason);
            Assert.Equal("deploy", sub.MatchedPattern);
            // regex matches against "nick text"
            Assert.True(Decide(s, "build 71 shipped").Notify);
            Assert.False(Decide(s, "unrelated chatter").Notify);
            // mentions included by default in patterns mode
            Assert.True(Decide(s, "oz: ping").Notify);
            s.PatternsIncludeMentions = false;
            Assert.False(Decide(s, "oz: ping").Notify);
            Assert.True(Decide(s, "deploy again").Notify);
        }

        [Fact]
        public void GlobalPatternsApplyEverywhere()
        {
            var s = new IrcNotifySettings();
            s.Modes[Chan] = IrcNotifyMode.Patterns;
            s.GlobalPatterns.Add("casu-deck");
            Assert.True(
                Decide(s, "casu-deck build is out").Notify);
        }

        [Fact]
        public void InvalidRegexNeverCrashesMatcher()
        {
            var bad = IrcNotifyPattern.Parse("re:([unclosed");
            Assert.False(bad.Valid);
            Assert.NotEqual("", bad.Error);
            Assert.False(bad.Matches("anything"));
            var s = new IrcNotifySettings();
            s.Modes[Chan] = IrcNotifyMode.Patterns;
            s.Patterns[Chan] = new List<string>
                { "re:([unclosed", "needle" };
            Assert.True(Decide(s, "a needle here").Notify);
            Assert.False(Decide(s, "nothing").Notify);
        }

        [Fact]
        public void SuppressionOwnFocusedReplaySystem()
        {
            var s = new IrcNotifySettings
            {
                DefaultChannel = IrcNotifyMode.All,
            };
            Assert.False(Decide(s, "mine", nick: "oz").Notify);
            Assert.False(Decide(s, "mine", echo: true).Notify);
            Assert.False(
                Decide(s, "seen", focused: true).Notify);
            Assert.False(
                Decide(s, "replay", live: false).Notify);
            Assert.False(Decide(s, "alice joined",
                type: "join").Notify);
        }

        [Fact]
        public void ArtSummaryOneDecisionOnSummaryText()
        {
            var s = new IrcNotifySettings();
            // mentions mode: art without mention stays quiet
            Assert.False(Decide(s,
                "[ansi art block: 24 lines from alice]",
                art: true).Notify);
            s.Modes[Chan] = IrcNotifyMode.All;
            var d = Decide(s,
                "[ansi art block: 24 lines from alice]",
                art: true);
            Assert.True(d.Notify);
            Assert.Equal("all", d.Reason);
        }

        [Fact]
        public void IrcCodesStrippedBeforeMatching()
        {
            var s = new IrcNotifySettings();
            // \x03 color code + fg,bg digits around the nick
            Assert.True(
                Decide(s, "\u000304,01oz\u000f: colored").Notify);
        }

        [Fact]
        public void LiveWatermarkAndReplayAge()
        {
            Assert.False(IrcNotifyMatcher.IsLive(
                seq: 10, watermarkSeq: 10,
                messageTs: 1000, connectUnix: 1000));
            Assert.True(IrcNotifyMatcher.IsLive(
                seq: 11, watermarkSeq: 10,
                messageTs: 1000, connectUnix: 1000));
            // missed-while-disconnected replay: old ts
            Assert.False(IrcNotifyMatcher.IsLive(
                seq: 11, watermarkSeq: 10,
                messageTs: 500, connectUnix: 1000));
        }

        [Fact]
        public void CoalescerWindowAndFlush()
        {
            var c = new IrcNotifyCoalescer();
            Assert.Equal((true, 1), c.Offer(Chan, 100));
            Assert.Equal((false, 0), c.Offer(Chan, 102));
            Assert.Equal((false, 0), c.Offer(Chan, 105));
            // other conversation unaffected
            Assert.Equal((true, 1), c.Offer(Dm, 105));
            Assert.Empty(c.FlushDue(109));
            var due = c.FlushDue(111);
            Assert.Single(due);
            Assert.Equal((Chan, 2), due[0]);
            Assert.Empty(c.FlushDue(200));
            // after flush the window restarts from flush time
            Assert.Equal((false, 0), c.Offer(Chan, 115));
            Assert.Equal((true, 2), c.Offer(Chan, 122));
        }

        [Fact]
        public void SettingsJsonRoundTripAndJunk()
        {
            var s = new IrcNotifySettings
            {
                DefaultChannel = IrcNotifyMode.Patterns,
                PatternsIncludeMentions = false,
            };
            s.Modes[Chan] = IrcNotifyMode.All;
            s.GlobalPatterns.Add("re:^bob:");
            s.Patterns[Chan] = new List<string> { "a=b #c" };
            var back = IrcNotifySettings.Parse(s.ToJson());
            Assert.Equal(IrcNotifyMode.Patterns,
                back.DefaultChannel);
            Assert.False(back.PatternsIncludeMentions);
            Assert.Equal(IrcNotifyMode.All,
                back.ResolveMode(Chan, dm: false));
            Assert.Equal(new[] { "/^bob:/" },
                back.GlobalPatterns);
            Assert.Equal(new[] { "a=b #c" },
                back.Patterns[Chan]);
            var junk = IrcNotifySettings.Parse("{not json");
            Assert.Equal(IrcNotifyMode.Mentions,
                junk.ResolveMode(Chan, dm: false));
            Assert.Equal(IrcNotifyMode.Mentions,
                IrcNotifySettings.Parse(null)
                    .ResolveMode(Chan, dm: false));
        }

        [Fact]
        public void SlashWrappedRegexNoModeFlag()
        {
            var re = IrcNotifyPattern.Parse("/^alice build \\d+/");
            Assert.True(re.Valid);
            Assert.True(re.IsRegex);
            Assert.True(re.Matches("alice build 71"));
            Assert.False(re.Matches("alice build x"));
            // plain text stays substring, slashes inside ok
            var plain = IrcNotifyPattern.Parse("a/b");
            Assert.False(plain.IsRegex);
            Assert.True(plain.Matches("x A/B y"));
            // legacy re: parses + canonicalizes
            var legacy = IrcNotifyPattern.Parse("re:^bob:");
            Assert.True(legacy.IsRegex);
            Assert.Equal("/^bob:/", legacy.Raw);
            Assert.True(legacy.Matches("bob: hi"));
            // validation: unterminated / empty regex
            Assert.False(IrcNotifyPattern.Parse("/oops").Valid);
            Assert.False(IrcNotifyPattern.Parse("//").Valid);
            Assert.False(IrcNotifyPattern.Parse("  ").Valid);
            Assert.False(IrcNotifyPattern.Parse("/([/").Valid);
        }

        [Fact]
        public void PatternMigrationMultilineAndLegacy()
        {
            // old multiline entry + re: prefix + dupes
            var json = "{\"global_patterns\":[" +
                "\"deploy\\nre:^bob:\\ndeploy\"," +
                "\"casu-deck\"]," +
                "\"patterns\":{\"" + Chan +
                "\":[\"one\\ntwo\"]}}";
            var back = IrcNotifySettings.Parse(json);
            Assert.Equal(
                new[] { "deploy", "/^bob:/", "casu-deck" },
                back.GlobalPatterns);
            Assert.Equal(new[] { "one", "two" },
                back.Patterns[Chan]);
        }

        [Fact]
        public void PatternListAddRemoveValidation()
        {
            var list = new List<string>();
            Assert.Equal("", IrcNotifyPatternList.TryAdd(
                list, " deploy "));
            Assert.Equal("", IrcNotifyPatternList.TryAdd(
                list, "/^bob:/"));
            // duplicate (incl legacy spelling) is a no-op
            Assert.Equal("", IrcNotifyPatternList.TryAdd(
                list, "re:^bob:"));
            Assert.Equal(new[] { "deploy", "/^bob:/" }, list);
            // invalid rejected with reason, list untouched
            Assert.NotEqual("", IrcNotifyPatternList.TryAdd(
                list, "/([/"));
            Assert.NotEqual("", IrcNotifyPatternList.TryAdd(
                list, ""));
            Assert.Equal(2, list.Count);
            Assert.True(IrcNotifyPatternList.Remove(
                list, "deploy"));
            Assert.False(IrcNotifyPatternList.Remove(
                list, "deploy"));
            Assert.Equal(new[] { "/^bob:/" }, list);
        }

        [Fact]
        public void CycleOrder()
        {
            Assert.Equal(IrcNotifyMode.All,
                IrcNotifySettings.Cycle(
                    IrcNotifyMode.Mentions));
            Assert.Equal(IrcNotifyMode.Patterns,
                IrcNotifySettings.Cycle(IrcNotifyMode.All));
            Assert.Equal(IrcNotifyMode.Off,
                IrcNotifySettings.Cycle(
                    IrcNotifyMode.Patterns));
            Assert.Equal(IrcNotifyMode.Mentions,
                IrcNotifySettings.Cycle(IrcNotifyMode.Off));
        }

        // ---- panel navigation ----

        [Fact]
        public void NavStepWraps()
        {
            Assert.Equal(1, IrcNav.Step(3, 0, 1));
            Assert.Equal(0, IrcNav.Step(3, 2, 1));
            Assert.Equal(2, IrcNav.Step(3, 0, -1));
            Assert.Equal(0, IrcNav.Step(3, -1, 1));
            Assert.Equal(2, IrcNav.Step(3, -1, -1));
            Assert.Equal(-1, IrcNav.Step(0, -1, 1));
        }

        [Fact]
        public void NavJumpBounds()
        {
            Assert.Equal(0, IrcNav.Jump(5, 1));
            Assert.Equal(4, IrcNav.Jump(5, 5));
            Assert.Equal(-1, IrcNav.Jump(5, 6));
            Assert.Equal(-1, IrcNav.Jump(5, 0));
        }

        [Fact]
        public void NavNextUnreadMentionFirst()
        {
            var ids = new List<string> { "a", "b", "c", "d" };
            var unread = new Dictionary<string, int>
                { ["b"] = 3, ["d"] = 1 };
            var mentions = new Dictionary<string, int>
                { ["d"] = 1 };
            int U(string id) =>
                unread.TryGetValue(id, out var n) ? n : 0;
            int M(string id) =>
                mentions.TryGetValue(id, out var n) ? n : 0;
            // mention in d beats nearer unread in b
            Assert.Equal(3, IrcNav.NextUnread(ids, 0, U, M));
            mentions.Clear();
            Assert.Equal(1, IrcNav.NextUnread(ids, 0, U, M));
            // forward from c hits d; from d wraps to b
            Assert.Equal(3, IrcNav.NextUnread(ids, 2, U, M));
            Assert.Equal(1, IrcNav.NextUnread(ids, 3, U, M));
            unread.Clear();
            Assert.Equal(-1, IrcNav.NextUnread(ids, 0, U, M));
        }

        [Fact]
        public void NavPartVsDmClose()
        {
            Assert.Equal(IrcNav.PartKind.None,
                IrcNav.PartAction(false, false));
            Assert.Equal(IrcNav.PartKind.PartChannel,
                IrcNav.PartAction(true, false));
            Assert.Equal(IrcNav.PartKind.CloseDm,
                IrcNav.PartAction(true, true));
        }
    }
}
