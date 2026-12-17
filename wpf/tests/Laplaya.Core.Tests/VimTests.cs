using System.Linq;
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
            var s = v.Feed("x", S("abc", 0)).State;
            Assert.Equal("bc", s.Text);
            Assert.Equal("a", v.Register);
            s = v.Feed("P", s).State;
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

namespace Laplaya.Core.Tests
{
    // exhaustive coverage matrix (oz dec 17: all vim
    // operators/commands if possible)
    public class VimMatrixTests
    {
        private static (VimEditor, EditState) Run(
            string text, int caret, params string[] toks)
        {
            var v = new VimEditor(VimMode.Normal);
            var s = new EditState(text, caret);
            foreach (var t in toks) s = v.Feed(t, s).State;
            return (v, s);
        }
        private static VimResult RunR(string text, int caret,
            params string[] toks)
        {
            var v = new VimEditor(VimMode.Normal);
            var s = new EditState(text, caret);
            VimResult r = default;
            foreach (var t in toks) { r = v.Feed(t, s); s = r.State; }
            return r;
        }

        [Theory]
        [InlineData("dw", "foo bar", 0, "bar")]
        [InlineData("d$", "foo bar", 4, "foo ")]
        [InlineData("dd", "a\nb\nc", 2, "a\nc")]
        [InlineData("2dd", "a\nb\nc\nd", 0, "c\nd")]
        [InlineData("d2w", "a b c d", 0, "c d")]
        [InlineData("2dw", "a b c d", 0, "c d")]
        [InlineData("diw", "foo bar", 5, "foo ")]
        [InlineData("daw", "foo bar baz", 4, "foo baz")]
        [InlineData("di\"", "say \"hi\" ok", 6, "say \"\" ok")]
        [InlineData("da(", "f(x+y) z", 3, "f z")]
        [InlineData("df,", "a,b,c", 0, "b,c")]
        [InlineData("dt,", "a,b,c", 0, ",b,c")]
        [InlineData("d%", "(a+b) c", 0, " c")]
        [InlineData("D", "foo bar", 4, "foo ")]
        [InlineData("x", "abc", 1, "ac")]
        [InlineData("3x", "abcdef", 0, "def")]
        [InlineData("X", "abc", 2, "ac")]
        [InlineData("rZ", "abc", 1, "aZc")]
        [InlineData("~", "aBc", 0, "ABc")]
        [InlineData("J", "a\nb", 0, "a b")]
        [InlineData("gJ", "a\n  b", 0, "ab")]
        [InlineData("guu", "ABC", 0, "abc")]
        [InlineData("gUU", "abc", 0, "ABC")]
        [InlineData("guiw", "FOO bar", 0, "foo bar")]
        [InlineData(">>", "abc", 0, "  abc")]
        [InlineData("<<", "  abc", 2, "abc")]
        [InlineData("yyP", "abc", 0, "abc\nabc")]
        [InlineData("\"ayy\"ap", "abc", 0, "abc\nabc")]
        [InlineData("yiwp", "foo bar", 0, "ffoooo bar")]
        [InlineData("di{", "a{b}c", 2, "a{}c")]
        [InlineData("dip", "one\n\ntwo", 0, "\n\ntwo")]
        public void OperatorMatrix(string keys, string text,
            int caret, string expect)
        {
            var toks = keys.Select(c => c.ToString()).ToArray();
            var (_, s) = Run(text, caret, toks);
            Assert.Equal(expect, s.Text);
        }

        [Theory]
        [InlineData("cw", "foo bar", 0, " bar")]
        [InlineData("cc", "foo\nbar", 1, "\nbar")]
        [InlineData("ciw", "foo bar", 5, "foo ")]
        [InlineData("C", "foo bar", 4, "foo ")]
        [InlineData("s", "abc", 1, "ac")]
        [InlineData("S", "abc\ndef", 1, "\ndef")]
        public void ChangeMatrix(string keys, string text,
            int caret, string expect)
        {
            var (v, s) = Run(text, caret,
                keys.Select(c => c.ToString()).ToArray());
            Assert.Equal(expect, s.Text);
            Assert.Equal(VimMode.Insert, v.Mode);
        }

        [Theory]
        [InlineData("W", "foo.bar baz", 0, 8)]
        [InlineData("E", "foo.bar baz", 0, 6)]
        [InlineData("e", "foo.bar", 0, 2)]
        [InlineData("ge", "foo bar", 4, 2)]
        [InlineData("fb", "abcbd", 0, 1)]
        [InlineData("fb;", "abcbd", 0, 3)]
        [InlineData("tb", "abcbd", 0, 0)]
        [InlineData("%", "(a+b)", 0, 4)]
        [InlineData("}", "one\n\ntwo", 0, 4)]
        [InlineData("g_", "abc  ", 0, 2)]
        [InlineData("3|", "abcdef", 0, 2)]
        [InlineData("G", "a\nb\nc", 0, 4)]
        [InlineData("2G", "a\nb\nc", 0, 2)]
        [InlineData("gg", "a\nb", 2, 0)]
        [InlineData("$", "abc\ndef", 0, 2)]
        [InlineData("^", "  abc", 4, 2)]
        public void MotionMatrix(string keys, string text,
            int caret, int expect)
        {
            var (_, s) = Run(text, caret,
                keys.Select(c => c.ToString()).ToArray());
            Assert.Equal(expect, s.Caret);
        }

        [Fact]
        public void ExCommands()
        {
            Assert.Equal(VimAction.Send,
                RunR("hi",0,":","w","enter").Action);
            Assert.Equal(VimAction.Close,
                RunR("hi",0,":","q","enter").Action);
            Assert.Equal(VimAction.SendAndClose,
                RunR("hi",0,":","w","q","enter").Action);
            Assert.Equal(VimAction.Shell,
                RunR("hi",0,":","!","l","s","enter").Action);
            Assert.Equal("ls",
                RunR("hi",0,":","!","l","s","enter").Message);
            Assert.Equal(VimAction.ShellInsert,
                RunR("hi",0,":","r"," ","!","l","s","enter").Action);
            var sub = RunR("foo foo",0,":","%","s","/","f","o","o","/","b","a","r","/","g","enter");
            Assert.Equal("bar bar", sub.State.Text);
            var bad = RunR("hi",0,":","z","z","z","enter");
            Assert.Contains("not an editor command", bad.Message);
        }

        [Fact]
        public void SearchAndMarksAndRepeat()
        {
            var (_, s) = Run("foo bar foo", 0,
                "/","b","a","r","enter");
            Assert.Equal(4, s.Caret);
            var (_, s2) = Run("foo bar foo", 4, "n");
            Assert.Equal(4, s2.Caret); // no search yet
            var (v, s3) = Run("abc def", 0, "m","a","w","'","a");
            Assert.Equal(0, s3.Caret);
            var (_, s4) = Run("abcdef", 0, "x",".");
            Assert.Equal("cdef", s4.Text);
        }

        [Fact]
        public void DoubleEscCloses()
        {
            var v = new VimEditor(VimMode.Insert);
            var s = new EditState("hi", 2);
            var r1 = v.Feed("esc", s);
            Assert.Equal(VimAction.None, r1.Action);
            Assert.Equal(VimMode.Normal, v.Mode);
            var r2 = v.Feed("esc", r1.State);
            Assert.Equal(VimAction.Close, r2.Action);
        }

        [Fact]
        public void VisualLineAndReplaceAndZZ()
        {
            var (v, s) = Run("a\nb\nc", 0, "V","j","d");
            Assert.Equal("c", s.Text);
            var (v2, s2) = Run("abc", 0, "R","X","Y","esc");
            Assert.Equal("XYc", s2.Text);
            Assert.Equal(VimAction.SendAndClose,
                RunR("hi",0,"Z","Z").Action);
            Assert.Equal(VimAction.Close,
                RunR("hi",0,"Z","Q").Action);
            var (v3, _) = Run("hi",0,":");
            Assert.Equal(": ", v3.Indicator + " ");
        }
    }
}
