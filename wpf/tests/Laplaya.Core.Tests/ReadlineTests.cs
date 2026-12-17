using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class ReadlineTests
    {
        private static EditState S(string text, int caret) =>
            new EditState(text, caret);

        [Fact]
        public void LineStartEndMultiline()
        {
            var ed = new ReadlineEditor();
            var s = S("one\ntwo three\nfour", 9);
            Assert.Equal(4,
                ed.Apply(ReadlineOp.LineStart, s).Caret);
            Assert.Equal(13,
                ed.Apply(ReadlineOp.LineEnd, s).Caret);
        }

        [Fact]
        public void KillToEndAndYank()
        {
            var ed = new ReadlineEditor();
            var s = ed.Apply(ReadlineOp.KillToEnd,
                S("hello world", 5));
            Assert.Equal("hello", s.Text);
            Assert.Equal(" world", ed.KillRing[0]);
            s = ed.Apply(ReadlineOp.Yank, s);
            Assert.Equal("hello world", s.Text);
            Assert.Equal(11, s.Caret);
        }

        [Fact]
        public void KillToEndAtNewlineKillsNewline()
        {
            var ed = new ReadlineEditor();
            var s = ed.Apply(ReadlineOp.KillToEnd,
                S("one\ntwo", 3));
            Assert.Equal("onetwo", s.Text);
            Assert.Equal("\n", ed.KillRing[0]);
        }

        [Fact]
        public void KillToStart()
        {
            var ed = new ReadlineEditor();
            var s = ed.Apply(ReadlineOp.KillToStart,
                S("one\ntwo three", 8));
            Assert.Equal("one\nthree", s.Text);
            Assert.Equal(4, s.Caret);
            Assert.Equal("two ", ed.KillRing[0]);
        }

        [Fact]
        public void CtrlWWsDelimitedAltDWord()
        {
            var ed = new ReadlineEditor();
            // ctrl+w eats the whole path chunk
            var s = ed.Apply(ReadlineOp.KillWordBackWs,
                S("open /tmp/a-b.txt now", 17));
            Assert.Equal("open  now", s.Text);
            // alt+d stops at punctuation boundaries
            s = ed.Apply(ReadlineOp.KillWordForward,
                S("foo-bar baz", 0));
            Assert.Equal("-bar baz", s.Text);
        }

        [Fact]
        public void WordMoveAndKillWordBack()
        {
            var ed = new ReadlineEditor();
            var s = S("foo  bar_baz qux", 16);
            Assert.Equal(13,
                ed.Apply(ReadlineOp.WordBack, s).Caret);
            Assert.Equal(12,
                ed.Apply(ReadlineOp.WordForward,
                    S("foo  bar_baz qux", 3)).Caret);
            s = ed.Apply(ReadlineOp.KillWordBack, s);
            Assert.Equal("foo  bar_baz ", s.Text);
        }

        [Fact]
        public void ConsecutiveKillsCoalesce()
        {
            var ed = new ReadlineEditor();
            var s = ed.Apply(ReadlineOp.KillWordForward,
                S("one two three", 0));
            s = ed.Apply(ReadlineOp.KillWordForward, s);
            Assert.Single(ed.KillRing);
            Assert.Equal("one two", ed.KillRing[0]);
            // external edit breaks coalescing
            ed.NoteExternalEdit();
            s = ed.Apply(ReadlineOp.KillWordForward, s);
            Assert.Equal(2, ed.KillRing.Count);
        }

        [Fact]
        public void YankPopCyclesRing()
        {
            var ed = new ReadlineEditor();
            var s = ed.Apply(ReadlineOp.KillToEnd,
                S("aaa", 0));
            ed.NoteExternalEdit();
            s = ed.Apply(ReadlineOp.KillToEnd, S("bbb", 0));
            s = ed.Apply(ReadlineOp.Yank, S("", 0));
            Assert.Equal("bbb", s.Text);
            s = ed.Apply(ReadlineOp.YankPop, s);
            Assert.Equal("aaa", s.Text);
            s = ed.Apply(ReadlineOp.YankPop, s);
            Assert.Equal("bbb", s.Text);
        }

        [Fact]
        public void SelectionKilledByAnyKillOp()
        {
            var ed = new ReadlineEditor();
            var s = ed.Apply(ReadlineOp.KillToEnd,
                new EditState("hello world", 11, 6));
            Assert.Equal("hello ", s.Text);
            Assert.Equal("world", ed.KillRing[0]);
        }

        [Fact]
        public void HistoryBrowsePreservesDraft()
        {
            var ed = new ReadlineEditor();
            ed.RecordHistory("first");
            ed.RecordHistory("second");
            ed.RecordHistory("second"); // dedupe
            Assert.Equal(2, ed.History.Count);
            var s = ed.Apply(ReadlineOp.HistoryPrev,
                S("draft", 5));
            Assert.Equal("second", s.Text);
            s = ed.Apply(ReadlineOp.HistoryPrev, s);
            Assert.Equal("first", s.Text);
            s = ed.Apply(ReadlineOp.HistoryPrev, s);
            Assert.Equal("first", s.Text); // clamps
            s = ed.Apply(ReadlineOp.HistoryNext, s);
            Assert.Equal("second", s.Text);
            s = ed.Apply(ReadlineOp.HistoryNext, s);
            Assert.Equal("draft", s.Text);
            Assert.False(ed.BrowsingHistory);
        }

        [Fact]
        public void ReverseSearch()
        {
            var ed = new ReadlineEditor();
            ed.RecordHistory("git status");
            ed.RecordHistory("ls -la");
            ed.RecordHistory("git push");
            var rs = ed.BeginReverseSearch(S("draft", 5));
            foreach (char c in "git") rs.Type(c);
            Assert.Equal("git push", rs.Match);
            rs.Step(-1);
            Assert.Equal("git status", rs.Match);
            rs.Step(-1); // no older: stays
            Assert.Equal("git status", rs.Match);
            rs.Step(1);
            Assert.Equal("git push", rs.Match);
            rs.Type('z');
            Assert.True(rs.Failed);
            rs.Backspace();
            Assert.False(rs.Failed);
            Assert.Equal("draft", rs.Original);
        }

        [Fact]
        public void EnterSendsShiftEnterNewlines()
        {
            Assert.True(
                ReadlineEditor.EnterSends(false));
            Assert.False(
                ReadlineEditor.EnterSends(true));
        }

        [Fact]
        public void CaretStyleNormalize()
        {
            Assert.Equal("halfblock",
                ReadlineEditor.NormalizeCaretStyle(""));
            Assert.Equal("underscore",
                ReadlineEditor.NormalizeCaretStyle(
                    " Underscore "));
            Assert.Equal("bar",
                ReadlineEditor.NormalizeCaretStyle("bar"));
            Assert.Equal("halfblock",
                ReadlineEditor.NormalizeCaretStyle("sparkle"));
        }
    }
}
