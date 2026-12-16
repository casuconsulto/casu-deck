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
    }
}
