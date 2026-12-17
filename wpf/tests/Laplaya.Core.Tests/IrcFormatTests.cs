using System.Linq;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // la.irc parity core (oz dec 16 2026): irc formatting
    // parser ported from hardchats app.js parseIrc, slash
    // registry/classification, upload rules, archive pager.
    // screenshot regression: mirc codes rendered as literal
    // digits 13,11,08 in art rows -- never again.
    // note: escapes here are \u00NN, never \xNN: c# \x
    // is greedy (1-4 hex digits) where js \x03 is fixed
    // two, so "\x0313" would be U+0313, not a color code
    // followed by fg 13. that encoding bug shipped 5 red
    // tests inside a green ci run (build 65, dec 16).
    public class IrcFormatTests
    {
        [Fact]
        public void ScreenshotArtRowColorsNotDigits()
        {
            // shape from oz screenshot: fg,bg runs in art
            var segs = IrcFormat.Parse(
                "\u000313,11██\u000308,09▒▒\u0003 plain");
            Assert.Equal(3, segs.Count);
            Assert.Equal(13, segs[0].Fg);
            Assert.Equal(11, segs[0].Bg);
            Assert.Equal("██", segs[0].Text);
            Assert.Equal(8, segs[1].Fg);
            Assert.Equal(9, segs[1].Bg);
            Assert.Null(segs[2].Fg); // bare \u0003 resets
            Assert.Null(segs[2].Bg);
            Assert.Equal("██▒▒ plain",
                IrcFormat.PlainText(
                    "\u000313,11██\u000308,09▒▒\u0003 plain"));
        }

        [Fact]
        public void ColorEdgeCasesMatchWeb()
        {
            // digits past two are text: color 45 (>15 =
            // default) + literal 6
            var segs = IrcFormat.Parse("\u0003456");
            Assert.Single(segs);
            Assert.Null(segs[0].Fg);
            Assert.Equal("6", segs[0].Text);
            // comma with no bg digits stays text
            segs = IrcFormat.Parse("\u00034,abc");
            Assert.Equal(4, segs[0].Fg);
            Assert.Null(segs[0].Bg);
            Assert.Equal(",abc", segs[0].Text);
            // 99 = default slot
            segs = IrcFormat.Parse("\u000399,99x");
            Assert.Null(segs[0].Fg);
            Assert.Null(segs[0].Bg);
            // single digit fg,bg
            segs = IrcFormat.Parse("\u00034,8x");
            Assert.Equal(4, segs[0].Fg);
            Assert.Equal(8, segs[0].Bg);
            // malformed: code at end, stray controls
            Assert.Empty(IrcFormat.Parse("\u0003"));
            Assert.Equal("ab",
                IrcFormat.PlainText("a\u0001\u0007b\u007f"));
            Assert.Equal("a\tb",
                IrcFormat.PlainText("a\tb"));
        }

        [Fact]
        public void TogglesAndReset()
        {
            var segs = IrcFormat.Parse(
                "\u0002bold\u0002 \u001dital\u000fplain");
            Assert.True(segs[0].Bold);
            Assert.False(segs[1].Bold);
            Assert.True(segs[2].Italic);
            Assert.False(segs[3].Italic);
            Assert.False(segs[3].Bold);
            var rev = IrcFormat.Parse("\u00034,8\u0016x");
            Assert.Equal(8, rev[0].EffectiveFg);
            Assert.Equal(4, rev[0].EffectiveBg);
            var revDef = IrcFormat.Parse("\u0016x");
            Assert.True(revDef[0].FgIsSwappedDefault);
            Assert.True(revDef[0].BgIsSwappedDefault);
            var all = IrcFormat.Parse(
                "\u001f\u001e\u0011x");
            Assert.True(all[0].Underline);
            Assert.True(all[0].Strike);
            Assert.True(all[0].Mono);
        }

        [Fact]
        public void LinkifyPerSegmentRules()
        {
            var pieces = IrcFormat.Linkify(
                "see https://x.example/a. and (www.y.example/b)");
            var links = pieces.Where(p => p.Href != "")
                .ToList();
            Assert.Equal(2, links.Count);
            Assert.Equal("https://x.example/a", links[0].Href);
            Assert.Equal("https://www.y.example/b",
                links[1].Href);
            Assert.Contains(pieces, p => p.Text == ".");
            Assert.Contains(pieces, p => p.Text == ")");
            Assert.DoesNotContain(
                IrcFormat.Linkify("no links"),
                p => p.Href != "");
        }

        [Fact]
        public void ArtSanitizeAndColumns()
        {
            var lines = IrcFormat.SanitizeArtLines(
                Enumerable.Range(0, 150)
                    .Select(i => new string('x', 700)));
            Assert.Equal(100, lines.Count);
            Assert.Equal(600, lines[0].Length);
            Assert.Equal(8, IrcFormat.VisibleColumns(
                "\u00034ab\t")); // codes invisible, tab to col 8
            Assert.Equal(2, IrcFormat.VisibleColumns("あ"));
            Assert.Equal(1, IrcFormat.VisibleColumns("é"));
        }

        [Fact]
        public void SnippetMarksVisibleMatch()
        {
            var pieces = IrcFormat.Snippet(
                "\u00034hello \u00039world", "WORLD");
            Assert.Contains(pieces,
                p => p.Marked && p.Segment.Text == "world");
            Assert.DoesNotContain(pieces,
                p => p.Segment.Text.Contains("4"));
        }

        [Fact]
        public void SlashPopupState()
        {
            Assert.Equal("", Slash.Token("/"));
            Assert.Equal("jo", Slash.Token("/jo"));
            Assert.Null(Slash.Token("/join #x"));
            Assert.Null(Slash.Token("nick: /join"));
            var (open, items) = Slash.PopupState("/j", null);
            Assert.True(open);
            Assert.Contains(items, c => c.Name == "join");
            var (open2, _) = Slash.PopupState("/j", "/j");
            Assert.False(open2); // esc-dismissed at value
            var (open3, _) = Slash.PopupState("/zzz", null);
            Assert.False(open3);
            Assert.Equal(22, Slash.Commands.Length);
        }

        [Fact]
        public void SlashClassifyMatchesWeb()
        {
            Assert.Equal(Slash.SendKind.Join,
                Slash.Classify("/join tcpdirect").Kind);
            Assert.Equal("#tcpdirect",
                Slash.Classify("/join tcpdirect").Arg);
            var msg = Slash.Classify("/msg bob hi there");
            Assert.Equal(Slash.SendKind.Msg, msg.Kind);
            Assert.Equal("bob", msg.Arg);
            Assert.Equal("hi there", msg.Text);
            Assert.Equal(Slash.SendKind.UsageError,
                Slash.Classify("/msg #chan hi").Kind);
            Assert.Equal("", Slash.Classify("/part").Arg);
            Assert.Equal("#x", Slash.Classify("/part #x").Arg);
            var ctl = Slash.Classify("/kick bob reason");
            Assert.Equal(Slash.SendKind.Control, ctl.Kind);
            Assert.Equal("kick", ctl.Arg);
            Assert.Equal("bob reason", ctl.Text);
            Assert.Equal(Slash.SendKind.TopicShow,
                Slash.Classify("/topic").Kind);
            Assert.Equal(Slash.SendKind.Control,
                Slash.Classify("/topic new one").Kind);
            Assert.Equal("/np",
                Slash.Classify("//np").Text);
            Assert.Equal(Slash.SendKind.CommandEcho,
                Slash.Classify("/np").Kind);
            Assert.Equal(Slash.SendKind.CommandEcho,
                Slash.Classify("/ai what").Kind);
            var me = Slash.Classify("/me waves");
            Assert.Equal("action", me.MessageKind);
            Assert.Equal("waves", me.Text);
            // multiline slash is a message, not a command
            Assert.Equal(Slash.SendKind.Message,
                Slash.Classify("/join #x\nmore").Kind);
            Assert.Equal(Slash.SendKind.Message,
                Slash.Classify("hello").Kind);
        }

        [Fact]
        public void UploadRulesCapsAndKinds()
        {
            Assert.Equal(UploadRules.Kind.Image,
                UploadRules.Classify("a.png", null));
            Assert.Equal(UploadRules.Kind.Audio,
                UploadRules.Classify("a.m4a", ""));
            Assert.Equal(UploadRules.Kind.Text,
                UploadRules.Classify("a.json",
                    "application/json"));
            Assert.Equal(UploadRules.Kind.Unknown,
                UploadRules.Classify("a.bin", ""));
            Assert.Equal(UploadRules.Kind.Rejected,
                UploadRules.Classify("a.pdf",
                    "application/pdf"));
            Assert.Equal("", UploadRules.Check(
                "a.png", "image/png", 1024));
            Assert.Contains("cap", UploadRules.Check(
                "a.png", "image/png",
                UploadRules.ImageCap + 1));
            Assert.Contains("cap", UploadRules.Check(
                "a.txt", "text/plain",
                UploadRules.TextCap + 1));
            Assert.Equal("", UploadRules.Check(
                "a.mp3", "audio/mpeg",
                UploadRules.MediaCap));
            Assert.Equal("image/png",
                UploadRules.ContentTypeFor("a.PNG"));
        }

        [Fact]
        public void ArchivePagerLazyRules()
        {
            var p = new ArchivePager();
            // opening state is never the error bar
            Assert.Equal("↑ load older messages", p.BarText);
            Assert.False(p.Error);
            // layout scroll at offset 0 on open: no intent,
            // no auto-load (oz dec 16 21:15 cst)
            Assert.False(p.OnScroll(0, 2000));
            Assert.False(p.OnScroll(0, 2000));
            // short conversation, nothing scrollable: the
            // reader sitting at the top is not asking
            Assert.False(p.OnScroll(0, 0));
            // genuine scroll-up near the top fires once
            Assert.False(p.OnScroll(800, 2000));
            Assert.True(p.OnScroll(50, 2000));
            Assert.False(p.OnScroll(50, 2000)); // disarmed
            Assert.False(p.OnScroll(300, 2000)); // re-arms
            Assert.True(p.OnScroll(100, 2000));
            // wheel-up at the top is explicit intent;
            // mid-scroll it is just scrolling
            Assert.True(p.OnWheelUp(0));
            Assert.False(p.OnWheelUp(500));
            Assert.True(p.TryBeginLoad());
            Assert.False(p.TryBeginLoad()); // in flight
            Assert.Equal("loading older…", p.BarText);
            // all-duplicate page chains, capped
            Assert.True(p.PageLanded(100, 0, true, 10, 0));
            Assert.True(p.TryBeginLoad());
            Assert.False(p.PageLanded(100, 0, true, 9, 5));
            Assert.True(p.TryBeginLoad());
            p.PageLanded(10, 10, false, 1, 0);
            Assert.True(p.Beginning);
            Assert.Equal("beginning of archive", p.BarText);
            Assert.False(p.TryBeginLoad());
            p.Reset();
            Assert.True(p.TryBeginLoad());
            p.LoadFailed(unavailable: true);
            Assert.Equal("archive unavailable", p.BarText);
        }

        [Fact]
        public void ArchivePagerAbortIsNotError()
        {
            var p = new ArchivePager();
            Assert.True(p.TryBeginLoad());
            p.LoadAborted(); // nothing to page from yet
            Assert.False(p.Loading);
            Assert.False(p.Error);
            Assert.Equal("↑ load older messages", p.BarText);
            // genuine failure: honest inline retry state
            Assert.True(p.TryBeginLoad());
            p.LoadFailed(unavailable: false);
            Assert.True(p.Error);
            Assert.Equal("couldn't load older — tap to retry",
                p.BarText);
            Assert.True(p.BarIsButton);
            // reset (conversation switch) clears it: the
            // error is never the next opening state
            p.Reset();
            Assert.False(p.Error);
            Assert.Equal("↑ load older messages", p.BarText);
        }

        [Fact]
        public void TextSelectionDragRules()
        {
            Assert.False(IrcTextSelection.IsDrag(0, 0));
            Assert.False(IrcTextSelection.IsDrag(4, -4));
            Assert.True(IrcTextSelection.IsDrag(5, 0));
            Assert.True(IrcTextSelection.IsDrag(0, -20));
            Assert.Equal("a\nb",
                IrcTextSelection.JoinRows(
                    new[] { "", "a", "b", "  " }));
            Assert.Equal("",
                IrcTextSelection.JoinRows(new[] { "", " " }));
        }

        [Fact]
        public void SearchAndUploadShapesParse()
        {
            var results = IrcWire.ParseSearchResults(
                "{\"ok\":true,\"has_more\":true," +
                "\"next_before_ts\":123.5,\"results\":[" +
                "{\"id\":\"e1\",\"ts\":100,\"type\":\"privmsg\"," +
                "\"channel\":\"#tcpdirect\",\"nick\":\"a\"," +
                "\"text\":\"hi\",\"art_lines\":[\"x\"]}]}",
                out var hasMore, out var next);
            Assert.True(hasMore);
            Assert.Equal(123.5, next);
            Assert.Single(results!);
            Assert.Single(results![0].ArtLines);
            Assert.True(IrcWire.TryParseUploadToken(
                "{\"ok\":true,\"token\":\"t\"," +
                "\"uploadUrl\":\"https://up.example/upload\"}",
                out var tok, out var url));
            Assert.Equal("t", tok);
            Assert.Contains("up.example", url);
            Assert.True(IrcWire.TryParseUploadResult(
                "{\"ok\":true,\"url\":\"https://u/x.png\"," +
                "\"description\":\"a cat\"}",
                out var u, out var d));
            Assert.Equal("a cat", d);
            Assert.False(IrcWire.TryParseUploadResult(
                "{\"ok\":false,\"error\":\"no\"}",
                out _, out _));
        }
    }
}
