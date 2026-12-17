using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    public class VimTests
    {
        private static VimEditor Normal() =>
            new VimEditor(VimMode.Normal);

        private static EditState S(string text, int caret) =>
            new EditState(text, caret);

        [Fact]
        public void EditorModeNormalize()
        {
            Assert.Equal(EditorMode.Plain,
                EditorModes.Normalize("plain"));
            Assert.Equal(EditorMode.Vim,
                EditorModes.Normalize(" VIM "));
            Assert.Equal(EditorMode.Readline,
                EditorModes.Normalize("readline"));
            Assert.Equal(EditorMode.Readline,
                EditorModes.Normalize("bogus"));
            Assert.Equal(EditorMode.Readline,
                EditorModes.Normalize(null));
        }

        [Fact]
        public void DoubleCtrlASelectsAll()
        {
            var tap = new DoubleTap { WindowMs = 450 };
            Assert.False(tap.Tap(1000));
            Assert.True(tap.Tap(1200));
            // third tap starts a fresh pair
            Assert.False(tap.Tap(1300));
            Assert.False(tap.Tap(2000));
        }

        [Fact]
        public void HjklAndLineMotions()
        {
            var v = Normal();
            var s = S("abc\ndefg", 1);
            s = v.Feed("l", s).State;
            Assert.Equal(2, s.Caret);
            s = v.Feed("j", s).State;
            Assert.Equal(6, s.Caret);
            s = v.Feed("h", s).State;
            Assert.Equal(5, s.Caret);
            s = v.Feed("k", s).State;
            Assert.Equal(1, s.Caret);
            s = v.Feed("$", s).State;
            Assert.Equal(2, s.Caret);
            s = v.Feed("0", s).State;
            Assert.Equal(0, s.Caret);
            // l never leaves the line
            s = v.Feed("l", v.Feed("l",
                v.Feed("l", s).State).State).State;
            Assert.Equal(2, s.Caret);
        }

        [Fact]
        public void WordMotions()
        {
            var v = Normal();
            var s = S("foo bar baz", 0);
            s = v.Feed("w", s).State;
            Assert.Equal(4, s.Caret);
            s = v.Feed("e", s).State;
            Assert.Equal(6, s.Caret);
            s = v.Feed("b", s).State;
            Assert.Equal(4, s.Caret);
            s = v.Feed("2", s).State;
            s = v.Feed("w", s).State;
            Assert.Equal(10, s.Caret);
        }

        [Fact]
        public void GgAndG()
        {
            var v = Normal();
            var s = S("one\ntwo\nthree", 5);
            s = v.Feed("g", s).State;
            s = v.Feed("g", s).State;
            Assert.Equal(0, s.Caret);
            s = v.Feed("G", s).State;
            Assert.Equal(8, s.Caret);
        }

        [Fact]
        public void InsertEntriesAndEsc()
        {
            var v = Normal();
            var s = S("  hello", 4);
            s = v.Feed("A", s).State;
            Assert.Equal(VimMode.Insert, v.Mode);
            Assert.Equal(7, s.Caret);
            s = v.Feed("esc", S("  hello!", 8)).State;
            Assert.Equal(VimMode.Normal, v.Mode);
            Assert.Equal(7, s.Caret);
            s = v.Feed("I", s).State;
            Assert.Equal(2, s.Caret);
            v.Feed("esc", s);
            s = v.Feed("a", S("ab", 0)).State;
            Assert.Equal(1, s.Caret);
            Assert.Equal("-- INSERT --", v.Indicator);
        }

        [Fact]
        public void OpenLine()
        {
            var v = Normal();
            var s = v.Feed("o", S("one\ntwo", 1)).State;
            Assert.Equal("one\n\ntwo", s.Text);
            Assert.Equal(4, s.Caret);
            Assert.Equal(VimMode.Insert, v.Mode);
            var v2 = Normal();
            s = v2.Feed("O", S("one\ntwo", 5)).State;
            Assert.Equal("one\n\ntwo", s.Text);
            Assert.Equal(4, s.Caret);
        }

        [Fact]
        public void XDdYyP()
        {
            var v = Normal();
            var s = v.Feed("x", S("abc", 1)).State;
            Assert.Equal("ac", s.Text);
            Assert.Equal("b", v.Register);
            s = v.Feed("p", s).State;
            Assert.Equal("abc", s.Text);

            var v2 = Normal();
            s = S("one\ntwo\nthree", 5);
            s = v2.Feed("y", s).State;
            s = v2.Feed("y", s).State;
            Assert.Equal("two\n", v2.Register);
            s = v2.Feed("p", s).State;
            Assert.Equal("one\ntwo\ntwo\nthree", s.Text);
            s = v2.Feed("d", s).State;
            s = v2.Feed("d", s).State;
            Assert.Equal("one\ntwo\nthree", s.Text);
        }

        [Fact]
        public void OperatorMotion()
        {
            var v = Normal();
            var s = S("foo bar baz", 0);
            s = v.Feed("d", s).State;
            s = v.Feed("w", s).State;
            Assert.Equal("bar baz", s.Text);
            var v2 = Normal();
            s = v2.Feed("y", S("foo bar", 0)).State;
            s = v2.Feed("e", s).State;
            Assert.Equal("foo", v2.Register);
            var v3 = Normal();
            s = v3.Feed("d", S("foo bar", 4)).State;
            s = v3.Feed("$", s).State;
            Assert.Equal("foo ", s.Text);
        }

        [Fact]
        public void UndoRedo()
        {
            var v = Normal();
            var s = v.Feed("x", S("abc", 0)).State;
            Assert.Equal("bc", s.Text);
            s = v.Feed("u", s).State;
            Assert.Equal("abc", s.Text);
            s = v.Feed("ctrl+r", s).State;
            Assert.Equal("bc", s.Text);
        }

        [Fact]
        public void VisualDeleteYank()
        {
            var v = Normal();
            var s = v.Feed("v", S("hello world", 0)).State;
            Assert.Equal(VimMode.Visual, v.Mode);
            s = v.Feed("e", s).State;
            Assert.Equal("hello", s.Selected);
            s = v.Feed("y", s).State;
            Assert.Equal("hello", v.Register);
            Assert.Equal(VimMode.Normal, v.Mode);
            s = v.Feed("v", S("hello world", 6)).State;
            s = v.Feed("$", s).State;
            s = v.Feed("d", s).State;
            Assert.Equal("hello ", s.Text);
        }

        [Fact]
        public void NormalEnterSendsConfig()
        {
            var v = Normal();
            var r = v.Feed("enter", S("hi", 0));
            Assert.Equal(VimAction.Send, r.Action);
            v.NormalEnterSends = false;
            r = v.Feed("enter", S("hi", 0));
            Assert.Equal(VimAction.None, r.Action);
            Assert.True(r.Consumed);
        }

        [Fact]
        public void InsertTypingNotConsumed()
        {
            var v = new VimEditor(VimMode.Insert);
            var r = v.Feed("x", S("ab", 2));
            Assert.False(r.Consumed);
            // normal swallows printables
            v.Feed("esc", S("ab", 2));
            r = v.Feed("z", S("ab", 1));
            Assert.True(r.Consumed);
            Assert.Equal("ab", r.State.Text);
        }
    }
}
