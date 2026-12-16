using System.Collections.Generic;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // grammar-driven slash completion (oz dec 16 16:03
    // cst, dsl-ide rules): only-valid offers, complete
    // token/line no popup, did-you-mean, placeholder glue.
    public sealed class SlashCompleteTests
    {
        private static readonly string[] Channels =
            { "#tcpdirect", "#casu", "#random" };
        private static readonly string[] Nicks =
            { "oz", "sq", "sniff", "tacitus" };

        private static SlashCompletion C(string text,
            bool tab = false, int? caret = null) =>
            SlashComplete.Complete(text,
                caret ?? text.Length, Channels, Nicks, tab);

        [Fact]
        public void SchemaCoversEveryCommand()
        {
            foreach (var cmd in Slash.Commands)
                Assert.True(
                    SlashComplete.Schema.ContainsKey(cmd.Name),
                    cmd.Name);
            Assert.Equal(Slash.Commands.Length,
                SlashComplete.Schema.Count);
        }

        [Fact]
        public void CommandPositionPrefixFilters()
        {
            var r = C("/j");
            Assert.True(r.Open);
            Assert.Contains(r.Items,
                i => i.Insert == "join");
            Assert.DoesNotContain(r.Items,
                i => i.Insert == "kick");
        }

        [Fact]
        public void CompleteCommandTokenNoPopup()
        {
            Assert.False(C("/join").Open);
            Assert.False(C("/np").Open);
            // signature still follows
            Assert.NotEmpty(C("/join").Signature);
        }

        [Fact]
        public void DidYouMeanCloseInvalid()
        {
            var r = C("/jion");
            Assert.True(r.Open);
            Assert.Contains(r.Items,
                i => i.Insert == "join" && i.DidYouMean);
            Assert.False(C("/zzzzzz").Open);
        }

        [Fact]
        public void NickArgCompletesUsersOnly()
        {
            var r = C("/msg s");
            Assert.True(r.Open);
            Assert.Equal(2, r.Items.Count); // sq, sniff
            Assert.All(r.Items,
                i => Assert.Equal("nick", i.Detail));
            Assert.Equal(0, r.ActiveArg);
        }

        [Fact]
        public void ChannelArgHashHandling()
        {
            var r = C("/join #t");
            Assert.True(r.Open);
            Assert.Single(r.Items);
            Assert.Equal("#tcpdirect", r.Items[0].Insert);
            var r2 = C("/join t");
            Assert.Single(r2.Items);
        }

        [Fact]
        public void CompleteArgTokenNoPopup()
        {
            Assert.False(C("/msg sq").Open);
            Assert.False(C("/join #casu").Open);
        }

        [Fact]
        public void EmptyArgSlotNeedsTab()
        {
            Assert.False(C("/msg ").Open);
            var r = C("/msg ", tab: true);
            Assert.True(r.Open);
            Assert.Equal(Nicks.Length, r.Items.Count);
        }

        [Fact]
        public void RestArgSignatureOnly()
        {
            var r = C("/msg sq hello th");
            Assert.False(r.Open);
            Assert.Equal(1, r.ActiveArg);
            Assert.Contains(r.Signature,
                p => p.Active && p.Text == "<message>");
            Assert.False(C("/me waves").Open);
            Assert.False(C("/ai what is").Open);
        }

        [Fact]
        public void CompleteValidLineNoPopup()
        {
            Assert.False(C("/np", tab: true).Open);
            Assert.False(C("/back").Open);
            Assert.False(C("/kick sq because").Open);
        }

        [Fact]
        public void PlaceholderTabCompletes()
        {
            var r = C("/msg <nick>", tab: true);
            Assert.True(r.Open);
            Assert.Equal(Nicks.Length, r.Items.Count);
            // typing over placeholder is just text edit;
            // non-tab partial still filters
            Assert.True(C("/msg sq").Signature.Count > 0);
        }

        [Fact]
        public void ApplyCommandGluesPlaceholder()
        {
            var r = C("/ms");
            var item = r.Items.Find(i => i.Insert == "msg");
            var (text, sel, len) =
                SlashComplete.Apply("/ms", r, item);
            Assert.Equal("/msg <nick>", text);
            Assert.Equal("<nick>",
                text.Substring(sel, len));
        }

        [Fact]
        public void ApplyNickAdvancesToMessagePlaceholder()
        {
            var r = C("/msg s");
            var item = r.Items.Find(i => i.Insert == "sq");
            var (text, sel, len) =
                SlashComplete.Apply("/msg s", r, item);
            Assert.Equal("/msg sq <message>", text);
            Assert.Equal("<message>",
                text.Substring(sel, len));
        }

        [Fact]
        public void ApplyAdvanceFromCompleteCommand()
        {
            var adv = SlashComplete.ApplyAdvance("/join", 5);
            Assert.NotNull(adv);
            Assert.Equal("/join <channel>", adv.Value.Text);
            Assert.Null(
                SlashComplete.ApplyAdvance("/np", 3));
        }

        [Fact]
        public void ModeChoiceOffersModesAndChannels()
        {
            var r = C("/mode +");
            Assert.True(r.Open);
            Assert.Contains(r.Items, i => i.Insert == "+o");
            var r2 = C("/mode #t");
            Assert.Contains(r2.Items,
                i => i.Insert == "#tcpdirect");
        }

        [Fact]
        public void PlainNickTabOnlyMachinery()
        {
            var r = SlashComplete.PlainNick("sn", 2, Nicks);
            Assert.True(r.Open);
            var (text, caret, _) =
                SlashComplete.ApplyPlainNick("sn", r,
                    r.Items[0]);
            Assert.Equal("sniff: ", text);
            Assert.Equal(text.Length, caret);
            // exact nick: nothing to complete
            Assert.False(SlashComplete
                .PlainNick("sq", 2, Nicks).Open);
            // slash text never plain-completes
            Assert.False(SlashComplete
                .PlainNick("/sn", 3, Nicks).Open);
        }

        [Fact]
        public void ExactTokenCaretAtEndNoPopup()
        {
            // caret-movement suppression is the ui's job
            // (text unchanged); engine-side, a complete
            // token with caret at its end never pops
            Assert.False(C("/join #casu").Open);
            Assert.False(C("/msg tacitus").Open);
        }

        // bash-semantics tab (oz dec 16 2026 ~16:28 cst):
        // single completes fully, multiple extend to the
        // longest common prefix with popup staying,
        // prefix == typed shows popup only, zero nothing.
        private static SlashTabResult Tab(string text,
            string[]? channels = null, string[]? nicks = null,
            int? caret = null) =>
            SlashComplete.TabComplete(text,
                caret ?? text.Length,
                channels ?? Channels, nicks ?? Nicks);

        [Fact]
        public void TabSingleCandidateCompletesFully()
        {
            // slash command, glue placeholder selected
            var cmd = Tab("/joi");
            Assert.Equal(SlashTabKind.Complete, cmd.Kind);
            Assert.Equal("/join <channel>", cmd.Text);
            Assert.Equal("<channel>",
                cmd.Text.Substring(cmd.SelStart,
                    cmd.SelLen));
            Assert.False(cmd.Completion.Open);
            // channel arg, trailing space glue
            var chan = Tab("/join #tcpd");
            Assert.Equal(SlashTabKind.Complete, chan.Kind);
            Assert.Equal("/join #tcpdirect ", chan.Text);
            // nick arg, next-arg placeholder glue
            var nick = Tab("/msg sn");
            Assert.Equal("/msg sniff <message>", nick.Text);
            // choice arg
            var choice = Tab("/mode +o");
            Assert.Equal(SlashTabKind.Complete, choice.Kind);
            Assert.StartsWith("/mode +o", choice.Text);
            // plain-message nick, address glue
            var plain = Tab("sn");
            Assert.Equal(SlashTabKind.Complete, plain.Kind);
            Assert.Equal("sniff: ", plain.Text);
            var mid = Tab("hey sn");
            Assert.Equal("hey sniff ", mid.Text);
        }

        [Fact]
        public void TabMultipleExtendsToCommonPrefix()
        {
            var nicks = new[] { "sniff", "snide", "oz" };
            var r = Tab("/msg sn", nicks: nicks);
            Assert.Equal(SlashTabKind.Extend, r.Kind);
            Assert.Equal("/msg sni", r.Text);
            Assert.Equal(r.Text.Length, r.SelStart);
            Assert.True(r.Completion.Open);
            Assert.Equal(2, r.Completion.Items.Count);
            // second tab: prefix == typed, no further move
            var again = Tab(r.Text, nicks: nicks);
            Assert.Equal(SlashTabKind.Show, again.Kind);
            Assert.Equal(r.Text, again.Text);
            Assert.False(again.TextChanged);
            Assert.True(again.Completion.Open);
            // plain-message nick extends the same way
            var plain = Tab("sn", nicks: nicks);
            Assert.Equal(SlashTabKind.Extend, plain.Kind);
            Assert.Equal("sni", plain.Text);
            Assert.True(plain.Completion.Open);
            // channel without #: extension carries the #
            var chans = new[] { "#tcpdirect", "#tcpx" };
            var chan = Tab("/join tc", channels: chans);
            Assert.Equal(SlashTabKind.Extend, chan.Kind);
            Assert.Equal("/join #tcp", chan.Text);
            // slash command position
            var cmd = Tab("/m");
            Assert.True(cmd.Kind == SlashTabKind.Show ||
                cmd.Kind == SlashTabKind.Extend);
            Assert.True(cmd.Completion.Open);
            Assert.True(cmd.Completion.Items.Count > 1);
        }

        [Fact]
        public void TabMultipleNoExtendShowsPopupOnly()
        {
            // sq + sniff share only "s" == typed
            var r = Tab("/msg s");
            Assert.Equal(SlashTabKind.Show, r.Kind);
            Assert.Equal("/msg s", r.Text);
            Assert.False(r.TextChanged);
            Assert.True(r.Completion.Open);
            Assert.Equal(2, r.Completion.Items.Count);
            // choice: +o/+v/+m/+i/+t/+n share only "+"
            var choice = Tab("/mode +");
            Assert.Equal(SlashTabKind.Show, choice.Kind);
            Assert.Equal("/mode +", choice.Text);
            Assert.True(choice.Completion.Open);
        }

        [Fact]
        public void TabZeroCandidatesDoesNothing()
        {
            var r = Tab("/msg zzz");
            Assert.Equal(SlashTabKind.None, r.Kind);
            Assert.Equal("/msg zzz", r.Text);
            Assert.False(r.TextChanged);
            Assert.False(r.Completion.Open);
            var plain = Tab("zzz");
            Assert.Equal(SlashTabKind.None, plain.Kind);
            Assert.Equal("zzz", plain.Text);
            // rest arg: signature only, text untouched
            var rest = Tab("/me waves");
            Assert.Equal(SlashTabKind.None, rest.Kind);
            Assert.Equal("/me waves", rest.Text);
        }

        [Fact]
        public void TabMixedCaseCandidateCasing()
        {
            var nicks = new[] { "OzBot", "Ozmos", "sq" };
            // typed lower, extension uses candidate casing
            var r = Tab("/msg o", nicks: nicks);
            Assert.Equal(SlashTabKind.Extend, r.Kind);
            Assert.Equal("/msg Oz", r.Text);
            // prefix equal ignoring case: no rewrite
            var same = Tab("/msg oz", nicks: nicks);
            Assert.Equal(SlashTabKind.Show, same.Kind);
            Assert.Equal("/msg oz", same.Text);
            // single mixed-case completes with its casing
            var single = Tab("/msg ozb", nicks: nicks);
            Assert.Equal(SlashTabKind.Complete, single.Kind);
            Assert.Equal("/msg OzBot <message>",
                single.Text);
            Assert.Equal("Oz",
                SlashComplete.LongestCommonPrefix(
                    new[] { "OzBot", "ozmos" }));
            Assert.Equal("",
                SlashComplete.LongestCommonPrefix(
                    new[] { "abc", "xyz" }));
        }

        [Fact]
        public void TabCompleteCommandAdvancesToGlue()
        {
            var r = Tab("/join");
            Assert.Equal(SlashTabKind.Advance, r.Kind);
            Assert.Equal("/join <channel>", r.Text);
            Assert.Equal("<channel>",
                r.Text.Substring(r.SelStart, r.SelLen));
            Assert.False(r.Completion.Open);
            Assert.NotEmpty(r.Completion.Signature);
            // placeholder tab with one channel completes it
            var one = Tab("/join <channel>",
                channels: new[] { "#only" },
                caret: "/join <channel>".Length);
            Assert.Equal(SlashTabKind.Complete, one.Kind);
            Assert.Equal("/join #only ", one.Text);
        }
    }
}
