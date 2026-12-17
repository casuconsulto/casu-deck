using System;
using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    // vim editing mode (oz dec 16 23:10 cst): pure
    // state machine, no wpf. composer + prompt share
    // it; windows map keys to tokens and apply the
    // returned EditState. slash popup / tab completion
    // / alt nav stay ahead of this in insert mode, and
    // normal/visual never see alt chords.
    //
    // ctrl+a conflict (oz follow-up): plain mode keeps
    // native select-all untouched. readline/vim keep
    // ctrl+a = line start, and a second ctrl+a inside
    // the double-tap window selects all -- documented,
    // config-gated, never silent.

    public enum EditorMode { Plain, Readline, Vim }

    public enum VimMode { Normal, Insert, Visual }

    public enum VimAction { None, Send }

    public readonly struct VimResult
    {
        public EditState State { get; }
        public bool Consumed { get; }
        public VimAction Action { get; }
        public VimResult(EditState s, bool consumed,
            VimAction a = VimAction.None)
        {
            State = s; Consumed = consumed; Action = a;
        }
    }

    public static class EditorModes
    {
        public static EditorMode Normalize(string? raw)
        {
            switch ((raw ?? "").Trim().ToLowerInvariant())
            {
                case "plain": return EditorMode.Plain;
                case "vim": return EditorMode.Vim;
                default: return EditorMode.Readline;
            }
        }

        public static string Name(EditorMode m) => m switch
        {
            EditorMode.Plain => "plain",
            EditorMode.Vim => "vim",
            _ => "readline",
        };
    }

    // double ctrl+a -> select all (readline/vim). pure:
    // caller passes monotonic ms.
    public sealed class DoubleTap
    {
        private long _last = long.MinValue;
        public int WindowMs { get; set; } = 450;

        // true on the second tap inside the window
        public bool Tap(long nowMs)
        {
            bool second = _last != long.MinValue &&
                nowMs - _last <= WindowMs &&
                nowMs >= _last;
            _last = second ? long.MinValue : nowMs;
            return second;
        }

        public void Reset() => _last = long.MinValue;
    }

    public sealed class VimEditor
    {
        private readonly Stack<(string Text, int Caret)>
            _undo = new();
        private readonly Stack<(string Text, int Caret)>
            _redo = new();
        private string _register = "";
        private bool _registerLinewise;
        private char _pendingOp;      // 'd' / 'y' / 0
        private bool _pendingG;
        private int _count;           // 0 = none typed
        private int _visualAnchor;
        private string _insertEntryText = "";
        private int _insertEntryCaret;

        public VimMode Mode { get; private set; }
        public bool NormalEnterSends { get; set; } = true;
        public string Register => _register;

        public VimEditor(VimMode start = VimMode.Insert)
        {
            Mode = start;
        }

        public string Indicator => Mode switch
        {
            VimMode.Normal => "-- NORMAL --",
            VimMode.Visual => "-- VISUAL --",
            _ => "-- INSERT --",
        };

        public void Reset(VimMode start = VimMode.Insert)
        {
            Mode = start;
            _pendingOp = (char)0;
            _pendingG = false;
            _count = 0;
            _undo.Clear();
            _redo.Clear();
        }

        // token: single char for printable keys, or
        // "esc" "enter" "backspace" "delete" "left"
        // "right" "up" "down" "ctrl+r" "ctrl+a" etc.
        public VimResult Feed(string token, EditState s)
        {
            if (Mode == VimMode.Insert)
                return FeedInsert(token, s);
            return FeedNormalVisual(token, s);
        }

        private VimResult FeedInsert(string token,
            EditState s)
        {
            if (token == "esc")
            {
                // one undo unit for the insert session
                if (s.Text != _insertEntryText)
                    PushUndo(_insertEntryText,
                        _insertEntryCaret);
                Mode = VimMode.Normal;
                int caret = ClampNormal(s.Text,
                    s.Caret - 1);
                return new VimResult(
                    new EditState(s.Text, caret), true);
            }
            // typing etc. is the textbox's job
            return new VimResult(s, false);
        }

        private VimResult FeedNormalVisual(string token,
            EditState s)
        {
            bool visual = Mode == VimMode.Visual;
            if (token == "esc")
            {
                Mode = VimMode.Normal;
                _pendingOp = (char)0;
                _pendingG = false;
                _count = 0;
                return new VimResult(new EditState(s.Text,
                    ClampNormal(s.Text, s.Caret)), true);
            }
            if (token == "enter")
            {
                if (!visual && NormalEnterSends)
                    return new VimResult(s, true,
                        VimAction.Send);
                return new VimResult(s, true);
            }
            if (token == "ctrl+r")
            {
                return new VimResult(Redo(s), true);
            }
            if (token.Length == 1 &&
                char.IsDigit(token[0]) &&
                !(_count == 0 && token[0] == '0'))
            {
                _count = Math.Min(999,
                    _count * 10 + (token[0] - '0'));
                return new VimResult(s, true);
            }
            int count = _count == 0 ? 1 : _count;
            _count = 0;

            // pending g: gg
            if (_pendingG)
            {
                _pendingG = false;
                if (token == "g")
                    return Motion(s, 0, visual, count,
                        linewise: true);
                return new VimResult(s, true);
            }
            if (token == "g" && _pendingOp == 0)
            {
                _pendingG = true;
                return new VimResult(s, true);
            }

            // operator pending: dd yy, or op+motion
            if (_pendingOp != 0)
            {
                char op = _pendingOp;
                _pendingOp = (char)0;
                if (token.Length == 1 && token[0] == op)
                    return LineOp(s, op, count);
                if (token == "g")
                {
                    // dgg / ygg: to start, linewise-ish
                    return OpSpan(s, op, 0,
                        LineEnd(s.Text, s.Caret));
                }
                int? target = MotionTarget(token, s, count);
                if (target == null)
                    return new VimResult(s, true);
                int from = Math.Min(s.Caret, target.Value);
                int to = Math.Max(s.Caret, target.Value);
                // inclusive motions (e, $) include the
                // char landed on
                if (token == "e" || token == "$")
                    to = Math.Min(s.Text.Length, to + 1);
                return OpSpan(s, op, from, to);
            }

            switch (token)
            {
                case "i":
                    return EnterInsert(s, s.Caret);
                case "a":
                    return EnterInsert(s,
                        Math.Min(LineEnd(s.Text, s.Caret),
                            s.Caret + 1));
                case "A":
                    return EnterInsert(s,
                        LineEnd(s.Text, s.Caret));
                case "I":
                    return EnterInsert(s,
                        FirstNonBlank(s.Text, s.Caret));
                case "o":
                case "O":
                    return OpenLine(s, token == "o");
                case "v":
                    if (visual)
                    {
                        Mode = VimMode.Normal;
                        return new VimResult(new EditState(
                            s.Text, ClampNormal(s.Text,
                                s.Caret)), true);
                    }
                    Mode = VimMode.Visual;
                    _visualAnchor = s.Caret;
                    return new VimResult(VisualState(s,
                        s.Caret), true);
                case "x":
                    return visual
                        ? VisualOp(s, 'd')
                        : DeleteChars(s, count);
                case "d":
                    return visual
                        ? VisualOp(s, 'd')
                        : Pending(s, 'd');
                case "y":
                    return visual
                        ? VisualOp(s, 'y')
                        : Pending(s, 'y');
                case "p":
                    return Paste(s, after: true, count,
                        visual);
                case "P":
                    return Paste(s, after: false, count,
                        visual);
                case "u":
                    return new VimResult(Undo(s), true);
                case "D":
                    return OpSpan(s, 'd', s.Caret,
                        LineEnd(s.Text, s.Caret));
                case "C":
                {
                    var r = OpSpan(s, 'd', s.Caret,
                        LineEnd(s.Text, s.Caret));
                    return EnterInsert(r.State, r.State.Caret);
                }
                case "backspace":
                    return Motion(s,
                        Math.Max(LineStart(s.Text, s.Caret),
                            s.Caret - count), visual, 1);
                case "delete":
                    return DeleteChars(s, count);
            }

            int? mt = MotionTarget(token, s, count);
            if (mt != null)
                return Motion(s, mt.Value, visual, 1);
            // swallow other printable keys in normal/
            // visual so they don't type into the box
            return new VimResult(s, true);
        }

        private VimResult Pending(EditState s, char op)
        {
            _pendingOp = op;
            return new VimResult(s, true);
        }

        private VimResult EnterInsert(EditState s, int caret)
        {
            Mode = VimMode.Insert;
            _insertEntryText = s.Text;
            _insertEntryCaret = caret;
            return new VimResult(
                new EditState(s.Text, caret), true);
        }

        private VimResult OpenLine(EditState s, bool below)
        {
            PushUndo(s.Text, s.Caret);
            int at = below
                ? LineEnd(s.Text, s.Caret)
                : LineStart(s.Text, s.Caret);
            string text = below
                ? s.Text.Insert(at, "\n")
                : s.Text.Insert(at, "\n");
            int caret = below ? at + 1 : at;
            return EnterInsert(new EditState(text, caret),
                caret);
        }

        private int? MotionTarget(string token, EditState s,
            int count)
        {
            string t = s.Text;
            int c = s.Caret;
            switch (token)
            {
                case "h": case "left":
                    return Math.Max(LineStart(t, c),
                        c - count);
                case "l": case "right":
                    return ClampNormal(t, c + count);
                case "j": case "down":
                    return LineMove(t, c, count);
                case "k": case "up":
                    return LineMove(t, c, -count);
                case "w":
                    for (int i = 0; i < count; i++)
                        c = WordStartNext(t, c);
                    return c;
                case "b":
                    for (int i = 0; i < count; i++)
                        c = WordStartPrev(t, c);
                    return c;
                case "e":
                    for (int i = 0; i < count; i++)
                        c = WordEndNext(t, c);
                    return c;
                case "0":
                    return LineStart(t, c);
                case "$":
                    return ClampNormal(t, LineEnd(t, c));
                case "G":
                    return count > 1 || _countWasTyped
                        ? LineStartOfLine(t, count - 1)
                        : LineStartOfLine(t, int.MaxValue);
                case "^":
                    return FirstNonBlank(t, c);
                default:
                    return null;
            }
        }

        // G with explicit count goes to that line;
        // count==1 ambiguous with no-count, and vim
        // treats bare G as last line -- 1G is rare
        // enough to fold into last-line here.
        private bool _countWasTyped => false;

        private VimResult Motion(EditState s, int to,
            bool visual, int count, bool linewise = false)
        {
            to = ClampNormal(s.Text, to);
            if (visual)
                return new VimResult(VisualState(s, to),
                    true);
            return new VimResult(
                new EditState(s.Text, to), true);
        }

        private EditState VisualState(EditState s, int caret)
        {
            // selection spans anchor..caret inclusive
            int anchor = _visualAnchor;
            int selEnd = caret >= anchor
                ? Math.Min(s.Text.Length, caret + 1)
                : anchor + 1;
            int selStart = Math.Min(anchor, caret);
            // encode: caret at moving end, anchor at
            // far edge so SelStart/SelEnd cover span
            return caret >= anchor
                ? new EditState(s.Text, selEnd, selStart)
                : new EditState(s.Text, selStart, selEnd);
        }

        private VimResult VisualOp(EditState s, char op)
        {
            int from = s.SelStart, to = s.SelEnd;
            Mode = VimMode.Normal;
            return OpSpan(s, op, from, to);
        }

        private VimResult LineOp(EditState s, char op,
            int count)
        {
            int from = LineStart(s.Text, s.Caret);
            int to = from;
            for (int i = 0; i < count; i++)
            {
                to = LineEnd(s.Text, to);
                if (to < s.Text.Length) to++; // newline
                else break;
            }
            if (op == 'y')
            {
                _register = s.Text.Substring(from, to - from);
                _registerLinewise = true;
                return new VimResult(new EditState(s.Text,
                    ClampNormal(s.Text, s.Caret)), true);
            }
            PushUndo(s.Text, s.Caret);
            _register = s.Text.Substring(from, to - from);
            _registerLinewise = true;
            string text = s.Text.Remove(from, to - from);
            return new VimResult(new EditState(text,
                ClampNormal(text, from)), true);
        }

        private VimResult OpSpan(EditState s, char op,
            int from, int to)
        {
            from = Math.Clamp(from, 0, s.Text.Length);
            to = Math.Clamp(to, from, s.Text.Length);
            if (to <= from)
                return new VimResult(new EditState(s.Text,
                    ClampNormal(s.Text, s.Caret)), true);
            _register = s.Text.Substring(from, to - from);
            _registerLinewise = false;
            if (op == 'y')
                return new VimResult(new EditState(s.Text,
                    ClampNormal(s.Text, from)), true);
            PushUndo(s.Text, s.Caret);
            string text = s.Text.Remove(from, to - from);
            return new VimResult(new EditState(text,
                ClampNormal(text, from)), true);
        }

        private VimResult DeleteChars(EditState s, int count)
        {
            int from = s.Caret;
            int to = Math.Min(LineEnd(s.Text, s.Caret),
                from + count);
            if (to <= from)
                return new VimResult(s, true);
            return OpSpan(s, 'd', from, to);
        }

        private VimResult Paste(EditState s, bool after,
            int count, bool visual)
        {
            if (_register == "")
                return new VimResult(s, true);
            PushUndo(s.Text, s.Caret);
            string ins = "";
            for (int i = 0; i < count; i++) ins += _register;
            string text;
            int caret;
            if (visual)
            {
                int from = s.SelStart, to = s.SelEnd;
                text = s.Text.Remove(from, to - from)
                    .Insert(from, ins);
                caret = from + ins.Length - 1;
                Mode = VimMode.Normal;
            }
            else if (_registerLinewise)
            {
                string body = ins.EndsWith("\n")
                    ? ins : ins + "\n";
                int at = after
                    ? Math.Min(s.Text.Length,
                        LineEnd(s.Text, s.Caret) + 1)
                    : LineStart(s.Text, s.Caret);
                if (after && at > s.Text.Length)
                    at = s.Text.Length;
                // pasting below last line w/o newline
                if (after && LineEnd(s.Text, s.Caret) ==
                        s.Text.Length &&
                    s.Text.Length > 0 &&
                    !s.Text.EndsWith("\n"))
                {
                    text = s.Text + "\n" +
                        body.TrimEnd('\n');
                    caret = s.Text.Length + 1;
                }
                else
                {
                    text = s.Text.Insert(at, body);
                    caret = at;
                }
            }
            else
            {
                int at = after
                    ? Math.Min(s.Text.Length, s.Caret + 1)
                    : s.Caret;
                if (s.Text.Length == 0) at = 0;
                text = s.Text.Insert(at, ins);
                caret = at + ins.Length - 1;
            }
            return new VimResult(new EditState(text,
                ClampNormal(text, caret)), true);
        }

        private void PushUndo(string text, int caret)
        {
            _undo.Push((text, caret));
            if (_undo.Count > 200)
            {
                // drop oldest: rebuild
                var arr = _undo.ToArray();
                _undo.Clear();
                for (int i = 199; i >= 0; i--)
                    _undo.Push(arr[i]);
            }
            _redo.Clear();
        }

        private EditState Undo(EditState s)
        {
            if (_undo.Count == 0) return s;
            _redo.Push((s.Text, s.Caret));
            var (text, caret) = _undo.Pop();
            return new EditState(text,
                ClampNormal(text, caret));
        }

        private EditState Redo(EditState s)
        {
            if (_redo.Count == 0) return s;
            _undo.Push((s.Text, s.Caret));
            var (text, caret) = _redo.Pop();
            return new EditState(text,
                ClampNormal(text, caret));
        }

        // ---- text geometry ----

        public static int LineStart(string t, int c)
        {
            c = Math.Clamp(c, 0, t.Length);
            int i = c == 0 ? -1
                : t.LastIndexOf('\n', c - 1);
            return i < 0 ? 0 : i + 1;
        }

        public static int LineEnd(string t, int c)
        {
            c = Math.Clamp(c, 0, t.Length);
            int i = t.IndexOf('\n', c);
            return i < 0 ? t.Length : i;
        }

        public static int FirstNonBlank(string t, int c)
        {
            int i = LineStart(t, c);
            int end = LineEnd(t, c);
            while (i < end && (t[i] == ' ' || t[i] == '\t'))
                i++;
            return i;
        }

        // normal-mode caret sits ON a char: never past
        // line end (empty line = line start)
        public static int ClampNormal(string t, int c)
        {
            if (t.Length == 0) return 0;
            c = Math.Clamp(c, 0, t.Length);
            int ls = LineStart(t, Math.Min(c, t.Length));
            int le = LineEnd(t, Math.Min(c, t.Length));
            if (c > le) c = le;
            if (c == le && le > ls) c = le - 1;
            if (c < ls) c = ls;
            // caret on a newline char itself
            if (c < t.Length && t[c] == '\n' && c > ls)
                c--;
            return c;
        }

        private static int LineMove(string t, int c,
            int lines)
        {
            int col = c - LineStart(t, c);
            int ls = LineStart(t, c);
            for (int i = 0; i < Math.Abs(lines); i++)
            {
                if (lines > 0)
                {
                    int le = LineEnd(t, ls);
                    if (le >= t.Length) break;
                    ls = le + 1;
                }
                else
                {
                    if (ls == 0) break;
                    ls = LineStart(t, ls - 1);
                }
            }
            int target = ls + col;
            return ClampNormal(t,
                Math.Min(target, LineEnd(t, ls)));
        }

        private static int LineStartOfLine(string t,
            int lineIndex)
        {
            int ls = 0, line = 0;
            while (line < lineIndex)
            {
                int le = LineEnd(t, ls);
                if (le >= t.Length) break;
                ls = le + 1;
                line++;
            }
            return FirstNonBlank(t, ls);
        }

        private enum CharClass { Word, Punct, Space }

        private static CharClass ClassOf(char c)
        {
            if (char.IsWhiteSpace(c)) return CharClass.Space;
            if (char.IsLetterOrDigit(c) || c == '_')
                return CharClass.Word;
            return CharClass.Punct;
        }

        public static int WordStartNext(string t, int c)
        {
            int i = Math.Clamp(c, 0, t.Length);
            if (i >= t.Length) return i;
            var cls = ClassOf(t[i]);
            if (cls != CharClass.Space)
                while (i < t.Length &&
                       ClassOf(t[i]) == cls) i++;
            while (i < t.Length &&
                   ClassOf(t[i]) == CharClass.Space) i++;
            return ClampNormal(t, i);
        }

        public static int WordStartPrev(string t, int c)
        {
            int i = Math.Clamp(c, 0, t.Length);
            if (i == 0) return 0;
            i--;
            while (i > 0 &&
                   ClassOf(t[i]) == CharClass.Space) i--;
            var cls = ClassOf(t[i]);
            while (i > 0 && ClassOf(t[i - 1]) == cls) i--;
            return i;
        }

        public static int WordEndNext(string t, int c)
        {
            int i = Math.Clamp(c, 0, t.Length);
            if (i >= t.Length - 1)
                return ClampNormal(t, t.Length);
            i++;
            while (i < t.Length &&
                   ClassOf(t[i]) == CharClass.Space) i++;
            if (i >= t.Length)
                return ClampNormal(t, t.Length);
            var cls = ClassOf(t[i]);
            while (i + 1 < t.Length &&
                   ClassOf(t[i + 1]) == cls) i++;
            return i;
        }
    }
}
