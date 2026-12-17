using System;
using System.Collections.Generic;

namespace Laplaya.Core.Hub
{
    // la.irc composer readline editing (oz dec 16 22:51
    // cst): pure keymap logic, no wpf. the window maps
    // keys to ops and applies the returned state; slash
    // popup / tab completion / alt nav stay ahead of
    // this in the window's key order.
    //
    // state is text + caret + anchor (selection is the
    // span between them). kill ops push the kill ring;
    // consecutive kills coalesce like readline (forward
    // kills append, backward kills prepend). history is
    // session-scoped, newest last, browsed with the
    // in-progress draft preserved. reverse search is a
    // session over that history.
    public readonly struct EditState
    {
        public string Text { get; }
        public int Caret { get; }
        public int Anchor { get; }

        public EditState(string text, int caret, int anchor)
        {
            Text = text ?? "";
            Caret = Math.Clamp(caret, 0, Text.Length);
            Anchor = Math.Clamp(anchor, 0, Text.Length);
        }

        public EditState(string text, int caret)
            : this(text, caret, caret) { }

        public int SelStart => Math.Min(Caret, Anchor);
        public int SelEnd => Math.Max(Caret, Anchor);
        public bool HasSelection => Caret != Anchor;
        public string Selected =>
            HasSelection
                ? Text.Substring(SelStart, SelEnd - SelStart)
                : "";

        public EditState With(string text, int caret) =>
            new EditState(text, caret);
    }

    public enum ReadlineOp
    {
        None,
        LineStart,      // ctrl+a
        LineEnd,        // ctrl+e
        CharBack,       // ctrl+b
        CharForward,    // ctrl+f is panel search; window
                        // only routes it when free
        KillToEnd,      // ctrl+k
        KillToStart,    // ctrl+u
        KillWordBackWs, // ctrl+w (whitespace-delimited)
        KillWordBack,   // ctrl+backspace / alt+backspace
        KillWordForward,// alt+d / ctrl+delete
        WordBack,       // alt+b / ctrl+left
        WordForward,    // alt+f / ctrl+right
        Yank,           // ctrl+y
        YankPop,        // alt+y after yank
        DeleteChar,     // ctrl+d
        HistoryPrev,    // ctrl+p / up at edge
        HistoryNext,    // ctrl+n / down at edge
    }

    public sealed class ReadlineEditor
    {
        private readonly List<string> _killRing =
            new List<string>();
        private readonly List<string> _history =
            new List<string>();
        private int _historyMax;
        // -1 = not browsing; else index into _history
        private int _browse = -1;
        private string _draft = "";
        private bool _lastKill;
        private int _yankStart = -1;
        private int _yankLen;
        private int _yankRingIndex;

        public ReadlineEditor(int historyMax = 500)
        {
            _historyMax = Math.Max(1, historyMax);
        }

        public IReadOnlyList<string> KillRing => _killRing;
        public IReadOnlyList<string> History => _history;
        public bool BrowsingHistory => _browse >= 0;

        public void SetHistoryMax(int max)
        {
            _historyMax = Math.Max(1, max);
            TrimHistory();
        }

        // any non-kill edit/movement the window applies
        // itself (typing, tab completion) breaks kill
        // coalescing and yank-pop chaining.
        public void NoteExternalEdit()
        {
            _lastKill = false;
            _yankStart = -1;
        }

        public void RecordHistory(string entry)
        {
            entry = (entry ?? "").TrimEnd();
            _browse = -1;
            _draft = "";
            if (entry.Trim() == "") return;
            if (_history.Count > 0 &&
                _history[_history.Count - 1] == entry)
                return;
            _history.Add(entry);
            TrimHistory();
        }

        private void TrimHistory()
        {
            while (_history.Count > _historyMax)
                _history.RemoveAt(0);
        }

        public EditState Apply(ReadlineOp op, EditState s)
        {
            bool wasKill = _lastKill;
            _lastKill = false;
            switch (op)
            {
                case ReadlineOp.LineStart:
                    return Move(s, LineStartOf(s));
                case ReadlineOp.LineEnd:
                    return Move(s, LineEndOf(s));
                case ReadlineOp.CharBack:
                    return Move(s, s.HasSelection
                        ? s.SelStart
                        : Math.Max(0, s.Caret - 1));
                case ReadlineOp.CharForward:
                    return Move(s, s.HasSelection
                        ? s.SelEnd
                        : Math.Min(s.Text.Length,
                            s.Caret + 1));
                case ReadlineOp.WordBack:
                    return Move(s, WordBackOf(
                        s.Text, s.SelStart));
                case ReadlineOp.WordForward:
                    return Move(s, WordForwardOf(
                        s.Text, s.SelEnd));
                case ReadlineOp.KillToEnd:
                    return Kill(s, s.Caret, LineEndKillTo(s),
                        forward: true, wasKill);
                case ReadlineOp.KillToStart:
                    return Kill(s, LineStartOf(s), s.Caret,
                        forward: false, wasKill);
                case ReadlineOp.KillWordBackWs:
                    return Kill(s,
                        WsWordBackOf(s.Text, s.Caret),
                        s.Caret, forward: false, wasKill);
                case ReadlineOp.KillWordBack:
                    return Kill(s,
                        WordBackOf(s.Text, s.Caret),
                        s.Caret, forward: false, wasKill);
                case ReadlineOp.KillWordForward:
                    return Kill(s, s.Caret,
                        WordForwardOf(s.Text, s.Caret),
                        forward: true, wasKill);
                case ReadlineOp.DeleteChar:
                    if (s.HasSelection)
                        return Kill(s, s.SelStart, s.SelEnd,
                            forward: true, wasKill: false);
                    if (s.Caret >= s.Text.Length) return s;
                    return s.With(
                        s.Text.Remove(s.Caret, 1), s.Caret);
                case ReadlineOp.Yank:
                    return Yank(s, ringIndex: 0);
                case ReadlineOp.YankPop:
                    return YankPop(s);
                case ReadlineOp.HistoryPrev:
                    return HistoryStep(s, -1);
                case ReadlineOp.HistoryNext:
                    return HistoryStep(s, 1);
                default:
                    return s;
            }
        }

        private static EditState Move(EditState s, int to)
        {
            to = Math.Clamp(to, 0, s.Text.Length);
            return new EditState(s.Text, to);
        }

        private static int LineStartOf(EditState s)
        {
            int i = s.Text.LastIndexOf('\n',
                Math.Max(0, s.Caret - 1));
            return s.Caret == 0 || i < 0 ? 0 : i + 1;
        }

        private static int LineEndOf(EditState s)
        {
            int i = s.Text.IndexOf('\n', s.Caret);
            return i < 0 ? s.Text.Length : i;
        }

        // ctrl+k at end of line kills the newline itself
        private static int LineEndKillTo(EditState s)
        {
            int end = LineEndOf(s);
            if (end == s.Caret && end < s.Text.Length)
                return end + 1;
            return end;
        }

        private static bool IsWord(char c) =>
            char.IsLetterOrDigit(c) || c == '_';

        // readline backward-word: skip non-word, then word
        public static int WordBackOf(string text, int from)
        {
            int i = Math.Clamp(from, 0, text.Length);
            while (i > 0 && !IsWord(text[i - 1])) i--;
            while (i > 0 && IsWord(text[i - 1])) i--;
            return i;
        }

        public static int WordForwardOf(string text, int from)
        {
            int i = Math.Clamp(from, 0, text.Length);
            while (i < text.Length && !IsWord(text[i])) i++;
            while (i < text.Length && IsWord(text[i])) i++;
            return i;
        }

        // ctrl+w unix-word-rubout: whitespace-delimited
        public static int WsWordBackOf(string text, int from)
        {
            int i = Math.Clamp(from, 0, text.Length);
            while (i > 0 && char.IsWhiteSpace(text[i - 1]))
                i--;
            while (i > 0 && !char.IsWhiteSpace(text[i - 1]))
                i--;
            return i;
        }

        private EditState Kill(EditState s, int from, int to,
            bool forward, bool wasKill)
        {
            // a selection is what gets killed, whatever
            // the op's own span was
            if (s.HasSelection)
            {
                from = s.SelStart;
                to = s.SelEnd;
            }
            from = Math.Clamp(from, 0, s.Text.Length);
            to = Math.Clamp(to, from, s.Text.Length);
            if (to <= from) return s;
            string killed = s.Text.Substring(from, to - from);
            if (wasKill && _killRing.Count > 0)
            {
                _killRing[0] = forward
                    ? _killRing[0] + killed
                    : killed + _killRing[0];
            }
            else
            {
                _killRing.Insert(0, killed);
                if (_killRing.Count > 60)
                    _killRing.RemoveAt(_killRing.Count - 1);
            }
            _lastKill = true;
            _yankStart = -1;
            _browse = -1;
            return s.With(s.Text.Remove(from, to - from),
                from);
        }

        private EditState Yank(EditState s, int ringIndex)
        {
            if (_killRing.Count == 0) return s;
            ringIndex = Math.Clamp(ringIndex, 0,
                _killRing.Count - 1);
            string text = _killRing[ringIndex];
            int from = s.SelStart;
            string next = s.Text
                .Remove(from, s.SelEnd - from)
                .Insert(from, text);
            _yankStart = from;
            _yankLen = text.Length;
            _yankRingIndex = ringIndex;
            _browse = -1;
            return s.With(next, from + text.Length);
        }

        private EditState YankPop(EditState s)
        {
            if (_yankStart < 0 || _killRing.Count < 2)
                return s;
            int next = (_yankRingIndex + 1) %
                _killRing.Count;
            var yanked = new EditState(s.Text,
                _yankStart, _yankStart + _yankLen);
            return Yank(yanked, next);
        }

        private EditState HistoryStep(EditState s, int step)
        {
            if (_history.Count == 0) return s;
            if (_browse < 0)
            {
                if (step > 0) return s;
                _draft = s.Text;
                _browse = _history.Count - 1;
            }
            else
            {
                _browse += step;
                if (_browse >= _history.Count)
                {
                    _browse = -1;
                    return s.With(_draft, _draft.Length);
                }
                if (_browse < 0) _browse = 0;
            }
            string entry = _history[_browse];
            return s.With(entry, entry.Length);
        }

        // ---- reverse search (ctrl+r) ----

        public sealed class ReverseSearch
        {
            private readonly ReadlineEditor _editor;
            public string Query { get; private set; } = "";
            public string Original { get; }
            // index into history, -1 = no match
            public int MatchIndex { get; private set; } = -1;

            internal ReverseSearch(ReadlineEditor editor,
                string original)
            {
                _editor = editor;
                Original = original;
            }

            public string Match => MatchIndex >= 0
                ? _editor._history[MatchIndex] : "";

            public bool Failed => Query != "" &&
                MatchIndex < 0;

            public void Type(char c)
            {
                Query += c;
                Search(from: _editor._history.Count - 1,
                    dir: -1);
            }

            public void Backspace()
            {
                if (Query == "") return;
                Query = Query.Substring(0, Query.Length - 1);
                if (Query == "")
                {
                    MatchIndex = -1;
                    return;
                }
                Search(from: _editor._history.Count - 1,
                    dir: -1);
            }

            // ctrl+r again: older match; ctrl+s: newer
            public void Step(int dir)
            {
                if (Query == "") return;
                int from = MatchIndex < 0
                    ? (dir < 0
                        ? _editor._history.Count - 1 : 0)
                    : MatchIndex + dir;
                Search(from, dir);
            }

            private void Search(int from, int dir)
            {
                for (int i = from;
                     i >= 0 && i < _editor._history.Count;
                     i += dir)
                {
                    if (_editor._history[i].IndexOf(Query,
                            StringComparison
                                .OrdinalIgnoreCase) >= 0)
                    {
                        MatchIndex = i;
                        return;
                    }
                }
                // no (further) match: keep showing the
                // last one, readline-style, unless the
                // query itself never matched
                if (dir > 0 || MatchIndex >= 0 &&
                    _editor._history[MatchIndex].IndexOf(
                        Query, StringComparison
                            .OrdinalIgnoreCase) >= 0)
                    return;
                MatchIndex = -1;
            }
        }

        public ReverseSearch BeginReverseSearch(
            EditState s) => new ReverseSearch(this, s.Text);

        // caret style names (config [ui] caret_style)
        // composer enter semantics (oz dec 16 23:06
        // cst): enter sends, shift+enter is a newline
        // (falls through to AcceptsReturn)
        public static bool EnterSends(bool shiftDown) =>
            !shiftDown;

        public static string NormalizeCaretStyle(string raw)
        {
            switch ((raw ?? "").Trim().ToLowerInvariant())
            {
                case "underscore": return "underscore";
                case "block": return "block";
                case "bar": return "bar";
                default: return "halfblock";
            }
        }
    }
}
