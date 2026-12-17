using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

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

    public enum VimMode { Normal, Insert, Visual, VisualLine, Replace, Command }

    public enum VimAction { None, Send, Close, SendAndClose, Shell, ShellInsert }

    public readonly struct VimResult
    {
        public EditState State { get; }
        public bool Consumed { get; }
        public VimAction Action { get; }
        public string Message { get; }
        public VimResult(EditState s, bool consumed,
            VimAction a = VimAction.None, string message = "")
        {
            State = s; Consumed = consumed; Action = a;
            Message = message;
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
        private int _visualCaret;
        private int _visualFrom; private int _visualTo;
        private string _insertEntryText = "";
        private int _insertEntryCaret;
        private readonly Dictionary<char,(string,bool)> _regs = new();
        private char _pendingRegister;
        private char _activeRegister;
        private char _pendingChar; // f F t T r
        private char _pendingTextObj; // i a after operator/visual
        private char _pendingMark; // m ' `
        private string _pendingGOp = ""; // gu gU g~
        private string _pendingGOpObj = "";
        private bool _pendingZ;
        private int _opCount;
        private char _lastFindKind; private char _lastFindChar;
        private string _search = ""; private bool _searchForward = true;
        private string _cmd = ""; private char _cmdKind = ':';
        private readonly Dictionary<char,int> _marks = new();
        private List<string> _lastChange = new();
        private List<string> _recording = new();
        private bool _replaying;
        public string CommandLine => Mode == VimMode.Command ? _cmdKind + _cmd : "";
        public string LastMessage { get; private set; } = "";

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
            VimMode.VisualLine => "-- VISUAL LINE --",
            VimMode.Replace => "-- REPLACE --",
            VimMode.Command => _cmdKind + _cmd,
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
            if (!_replaying && Mode != VimMode.Command)
                _recording.Add(token);
            VimResult r;
            if (Mode == VimMode.Command)
                r = FeedCommand(token, s);
            else if (Mode == VimMode.Insert ||
                     Mode == VimMode.Replace)
                r = FeedInsert(token, s);
            else
                r = FeedNormalVisual(token, s);
            if (r.Message != "") LastMessage = r.Message;
            return r;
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
                if (!_replaying && _recording.Count > 0)
                { _lastChange = new List<string>(_recording); _recording.Clear(); }
                int caret = ClampNormal(s.Text,
                    s.Caret - 1);
                return new VimResult(
                    new EditState(s.Text, caret), true);
            }
            if (token == "ctrl+[" || token == "ctrl+c")
                return FeedInsert("esc", s);
            if (Mode == VimMode.Replace && token.Length == 1)
            {
                int at = Math.Min(s.Caret, s.Text.Length);
                string t = at < s.Text.Length && s.Text[at] != '\n'
                    ? s.Text.Remove(at,1).Insert(at,token)
                    : s.Text.Insert(at,token);
                return new VimResult(new EditState(t, at+1), true);
            }
            if (token == "ctrl+w" || token == "ctrl+u" ||
                token == "ctrl+h")
            {
                int from = token == "ctrl+u" ? LineStart(s.Text,s.Caret)
                    : token == "ctrl+h" ? Math.Max(LineStart(s.Text,s.Caret),s.Caret-1)
                    : WordStartPrev(s.Text,s.Caret);
                return new VimResult(new EditState(
                    s.Text.Remove(from, s.Caret-from), from), true);
            }
            // typing etc. is the textbox's job
            return new VimResult(s, false);
        }

        private VimResult FeedNormalVisual(string token,
            EditState s)
        {
            bool visual = Mode == VimMode.Visual || Mode == VimMode.VisualLine;
            bool vline = Mode == VimMode.VisualLine;
            if (visual && s.HasSelection)
                s = new EditState(s.Text, _visualCaret, s.Anchor);
            if (token == "esc" || token == "ctrl+[" ||
                token == "ctrl+c")
            {
                bool wasVisual = visual;
                bool hadPending = _pendingOp != 0 || _pendingG ||
                    _count != 0 || _pendingChar != 0 ||
                    _pendingRegister != 0 || _pendingZ;
                Mode = VimMode.Normal;
                _pendingOp = (char)0; _pendingG = false;
                _count = 0; _pendingChar = (char)0;
                _pendingRegister = (char)0; _pendingZ = false;
                _pendingTextObj = (char)0; _pendingMark = (char)0;
                _pendingGOp = "";
                var st = new EditState(s.Text,
                    ClampNormal(s.Text, s.Caret));
                // double escape closes (oz dec 17):
                // insert->normal is first, normal esc
                // with nothing pending is second
                if (!wasVisual && !hadPending)
                    return new VimResult(st, true, VimAction.Close);
                return new VimResult(st, true);
            }
            // pending single-char arguments
            if (_pendingChar != 0 && token.Length == 1)
            {
                char kind = _pendingChar; _pendingChar = (char)0;
                int cnt = _count == 0 ? 1 : _count; _count = 0;
                if (kind == 'r')
                {
                    if (s.Caret >= s.Text.Length) return new VimResult(s,true);
                    PushUndo(s.Text,s.Caret); FinishChange();
                    string t = s.Text.Remove(s.Caret,1).Insert(s.Caret,token);
                    return new VimResult(new EditState(t,s.Caret),true);
                }
                _lastFindKind = kind; _lastFindChar = token[0];
                int? ft = FindChar(s, kind, token[0], cnt);
                if (_pendingOp != 0)
                {
                    char op = _pendingOp; _pendingOp = (char)0;
                    if (ft == null) return new VimResult(s,true);
                    int from=Math.Min(s.Caret,ft.Value), to=Math.Max(s.Caret,ft.Value);
                    if (kind=='f'||kind=='t') to=Math.Min(s.Text.Length,to+1);
                    return ApplyOp(s,op,from,to);
                }
                return ft==null ? new VimResult(s,true)
                    : Motion(s,ft.Value,visual,1);
            }
            if (_pendingRegister != 0 && token.Length == 1)
            { _activeRegister = token[0]; _pendingRegister = (char)0;
              return new VimResult(s,true); }
            if (_pendingMark != 0 && token.Length == 1)
            {
                char mk = _pendingMark; _pendingMark = (char)0;
                if (mk == 'm') { _marks[token[0]] = s.Caret; return new VimResult(s,true); }
                if (!_marks.TryGetValue(token[0], out int at))
                    return new VimResult(s,true,message:"mark not set: "+token);
                if (mk == '\'') at = FirstNonBlank(s.Text,at);
                if (_pendingOp != 0)
                { char op=_pendingOp; _pendingOp=(char)0;
                  return ApplyOp(s,op,Math.Min(s.Caret,at),Math.Max(s.Caret,at)); }
                return Motion(s,at,visual,1);
            }
            if (_pendingTextObj != 0 && token.Length == 1)
            {
                char io = _pendingTextObj; _pendingTextObj = (char)0;
                var span = TextObject(s, io, token[0]);
                if (span == null) return new VimResult(s,true);
                if (_pendingGOpObj != "")
                { string g=_pendingGOpObj; _pendingGOpObj="";
                  return CaseSpan(s,g,span.Value.from,span.Value.to); }
                if (_pendingOp != 0)
                { char op=_pendingOp; _pendingOp=(char)0;
                  return ApplyOp(s,op,span.Value.from,span.Value.to); }
                _visualAnchor = span.Value.from;
                Mode = VimMode.Visual;
                return new VimResult(new EditState(s.Text,
                    span.Value.to, span.Value.from),true);
            }
            if (_pendingZ && token.Length == 1)
            {
                _pendingZ = false;
                if (token=="Z") return new VimResult(s,true,VimAction.SendAndClose);
                if (token=="Q") return new VimResult(s,true,VimAction.Close);
                return new VimResult(s,true);
            }
            if (token == ":" || token == "/" || token == "?")
            {
                _cmdKind = token[0]; _cmd = "";
                if (visual && token == ":") _cmd = "'<,'>";
                Mode = VimMode.Command;
                return new VimResult(s,true);
            }
            if (token == "\"")
            { _pendingRegister = '\"'; return new VimResult(s,true); }
            if (token == "m" && _pendingOp == 0)
            { _pendingMark = 'm'; return new VimResult(s,true); }
            if ((token == "'" || token == "`"))
            { _pendingMark = token[0]; return new VimResult(s,true); }
            if (token == "Z" && _pendingOp == 0)
            { _pendingZ = true; return new VimResult(s,true); }
            if (token == "." && _pendingOp == 0 && !visual)
                return RepeatChange(s);
            if ((token=="f"||token=="F"||token=="t"||token=="T"||
                 token=="r") && !visual)
            { _pendingChar = token[0]; return new VimResult(s,true); }
            if ((token=="i"||token=="a") &&
                (_pendingOp != 0 || visual))
            { _pendingTextObj = token[0]; return new VimResult(s,true); }
            if (token == "enter")
            {
                if (!visual && NormalEnterSends)
                    return new VimResult(s, true,
                        VimAction.Send);
                return new VimResult(s, true);
            }
            if (token == "ctrl+r")
                return new VimResult(Redo(s), true);
            if (token.StartsWith("ctrl+"))
            {
                int lines = token switch {
                    "ctrl+d" => 10, "ctrl+u" => -10,
                    "ctrl+f" => 20, "ctrl+b" => -20,
                    "ctrl+e" => 1, "ctrl+y" => -1, _ => 0 };
                if (lines != 0)
                    return Motion(s, LineMove(s.Text,s.Caret,lines), visual, 1);
                if (token == "ctrl+g")
                    return new VimResult(s,true,message:
                        $"line {LineIndex(s.Text,s.Caret)+1}/{LineCount(s.Text)} col {s.Caret-LineStart(s.Text,s.Caret)+1}");
                if (token == "ctrl+v")
                { Mode = VimMode.Visual; _visualAnchor=s.Caret;
                  return new VimResult(VisualState(s,s.Caret),true); }
                return new VimResult(s,true);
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
            if (_pendingGOp != "")
            {
                string gop = _pendingGOp;
                if (token=="i"||token=="a")
                { _pendingTextObj=token[0]; _pendingGOpObj=gop;
                  _pendingGOp=""; return new VimResult(s,true); }
                _pendingGOp = "";
                if (token == gop.Substring(1))
                    return LineCase(s, gop, count);
                int? gt = MotionTarget(token,s,count);
                if (gt == null) return new VimResult(s,true);
                int gf=Math.Min(s.Caret,gt.Value), gto=Math.Max(s.Caret,gt.Value);
                if (token=="e"||token=="$") gto=Math.Min(s.Text.Length,gto+1);
                return CaseSpan(s,gop,gf,gto);
            }
            if (_pendingG)
            {
                _pendingG = false;
                if (_pendingOp != 0)
                {
                    char op=_pendingOp; _pendingOp=(char)0;
                    if (token=="g") return ApplyOp(s,op,0,LineEnd(s.Text,s.Caret));
                    if (token=="e") { int at=WordEndPrev(s.Text,s.Caret);
                        return ApplyOp(s,op,at,s.Caret); }
                    return new VimResult(s,true);
                }
                switch (token)
                {
                    case "g": return Motion(s, FirstNonBlank(s.Text,0), visual, 1);
                    case "e": return Motion(s, WordEndPrev(s.Text,s.Caret), visual, 1);
                    case "E": return Motion(s, WordEndPrevBig(s.Text,s.Caret), visual, 1);
                    case "_": return Motion(s, LastNonBlank(s.Text,s.Caret), visual, 1);
                    case "u": case "U": case "~":
                        if (visual) return VisualCase(s,"g"+token);
                        _pendingGOp = "g"+token; _count = count>1?count:0;
                        return new VimResult(s,true);
                    case "J": return JoinLines(s,count,space:false);
                    case "v": Mode=VimMode.Visual; _visualAnchor=s.Caret;
                        return new VimResult(VisualState(s,s.Caret),true);
                    case "I": return EnterInsert(s, LineStart(s.Text,s.Caret));
                    default: return new VimResult(s,true);
                }
            }
            if (token == "g")
            {
                _pendingG = true;
                if (count > 1) _count = count;
                return new VimResult(s, true);
            }

            // operator pending: dd yy, or op+motion
            if (_pendingOp != 0)
            {
                char op = _pendingOp;
                _pendingOp = (char)0;
                count *= Math.Max(1,_opCount); _opCount = 0;
                if (token.Length == 1 && token[0] == op)
                {
                    if (op=='>'||op=='<')
                        return IndentSpan(s, op=='>'?1:-1,
                            LineStart(s.Text,s.Caret),
                            LineEnd(s.Text,s.Caret));
                    var lr = LineOp(s, op, count);
                    return op=='c' ? EnterInsert(lr.State,
                        LineStart(lr.State.Text,lr.State.Caret)) : lr;
                }
                if (token=="w" && op=='c')
                {
                    int cwTo = WordEndNext(s.Text,s.Caret)+1;
                    var cr = ApplyOp(s,'c',s.Caret,Math.Min(s.Text.Length,cwTo));
                    return cr;
                }
                if (token == "g")
                {
                    // dgg / ygg: to start, linewise-ish
                    return ApplyOp(s, op, 0,
                        LineEnd(s.Text, s.Caret));
                }
                int? target = MotionTarget(token, s, count);
                if (target == null)
                    return new VimResult(s, true);
                int from = Math.Min(s.Caret, target.Value);
                int to = Math.Max(s.Caret, target.Value);
                // inclusive motions (e, $) include the
                // char landed on
                if (token == "e" || token == "$" || token == "%")
                    to = Math.Min(s.Text.Length, to + 1);
                return ApplyOp(s, op, from, to);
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
                    _visualAnchor = s.Caret; _visualCaret = s.Caret;
                    return new VimResult(VisualState(s,
                        s.Caret), true);
                case "x":
                    return visual
                        ? VisualOp(s, 'd')
                        : DeleteChars(s, count);
                case "d":
                    return visual
                        ? VisualOp(s, 'd')
                        : Pending(s, 'd', count);
                case "y":
                    return visual
                        ? VisualOp(s, 'y')
                        : Pending(s, 'y', count);
                case "p":
                    return Paste(s, after: true, count,
                        visual);
                case "P":
                    return Paste(s, after: false, count,
                        visual);
                case "D":
                    return ApplyOp(s, 'd', s.Caret,
                        LineEnd(s.Text, s.Caret));
                case "C":
                {
                    var r = ApplyOp(s, 'c', s.Caret,
                        LineEnd(s.Text, s.Caret));
                    return EnterInsert(r.State, r.State.Caret);
                }
                case "c":
                    return visual ? VisualOp(s,'c') : Pending(s,'c',count);
                case ">":
                    return visual ? VisualIndent(s,1)
                        : Pending(s,'>',count);
                case "<":
                    return visual ? VisualIndent(s,-1)
                        : Pending(s,'<',count);
                case "s":
                    if (visual) return VisualOp(s,'c');
                    { var dr=DeleteChars(s,count);
                      return EnterInsert(dr.State,dr.State.Caret); }
                case "S":
                    { var lr=LineOp(s,'c',count);
                      return EnterInsert(lr.State,LineStart(lr.State.Text,lr.State.Caret)); }
                case "R":
                    PushUndo(s.Text,s.Caret);
                    Mode=VimMode.Replace;
                    _insertEntryText=s.Text; _insertEntryCaret=s.Caret;
                    return new VimResult(s,true);
                case "V":
                    if (vline) { Mode=VimMode.Normal;
                        return new VimResult(new EditState(s.Text,ClampNormal(s.Text,s.Caret)),true); }
                    Mode=VimMode.VisualLine; _visualAnchor=s.Caret; _visualCaret=s.Caret;
                    return new VimResult(VisualLineState(s,s.Caret),true);
                case "X":
                    { int from=Math.Max(LineStart(s.Text,s.Caret),s.Caret-count);
                      return ApplyOp(s,'d',from,s.Caret); }
                case "Y":
                    return LineOp(s,'y',count);
                case "~":
                    return visual ? VisualCase(s,"g~") : ToggleCase(s,count);
                case "u":
                    if (visual) return VisualCase(s,"gu");
                    return new VimResult(Undo(s),true);
                case "U":
                    if (visual) return VisualCase(s,"gU");
                    return new VimResult(Redo(s),true);
                case "J":
                    return JoinLines(s,count,space:true);
                case "n":
                    return SearchJump(s,_searchForward,count,visual);
                case "N":
                    return SearchJump(s,!_searchForward,count,visual);
                case ";":
                    if (_lastFindKind==0) return new VimResult(s,true);
                    { int? ft=FindChar(s,_lastFindKind,_lastFindChar,count);
                      return ft==null?new VimResult(s,true):Motion(s,ft.Value,visual,1); }
                case ",":
                    if (_lastFindKind==0) return new VimResult(s,true);
                    { char rev=_lastFindKind=='f'?'F':_lastFindKind=='F'?'f':
                               _lastFindKind=='t'?'T':'t';
                      int? ft=FindChar(s,rev,_lastFindChar,count);
                      return ft==null?new VimResult(s,true):Motion(s,ft.Value,visual,1); }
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

        private VimResult Pending(EditState s, char op, int count=1)
        {
            _pendingOp = op; _opCount = count;
            return new VimResult(s, true);
        }
        private void FinishChange()
        {
            if (!_replaying && _recording.Count>0)
            { _lastChange=new List<string>(_recording); _recording.Clear(); }
        }
        private VimResult RepeatChange(EditState s)
        {
            if (_lastChange.Count==0) return new VimResult(s,true);
            _replaying=true;
            var cur=s; VimResult last=new VimResult(s,true);
            foreach(var tok in _lastChange)
            { last=Feed(tok,cur); cur=last.State; }
            _replaying=false;
            return last;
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
                case "W":
                    for(int i=0;i<count;i++) c=WordStartNextBig(t,c);
                    return c;
                case "B":
                    for(int i=0;i<count;i++) c=WordStartPrevBig(t,c);
                    return c;
                case "E":
                    for(int i=0;i<count;i++) c=WordEndNextBig(t,c);
                    return c;
                case "%":
                    return MatchBracket(t,c);
                case "{":
                    for(int i=0;i<count;i++) c=Paragraph(t,c,-1);
                    return c;
                case "}":
                    for(int i=0;i<count;i++) c=Paragraph(t,c,1);
                    return c;
                case "(":
                    for(int i=0;i<count;i++) c=Sentence(t,c,-1);
                    return c;
                case ")":
                    for(int i=0;i<count;i++) c=Sentence(t,c,1);
                    return c;
                case "+": case "\r":
                    return FirstNonBlank(t, LineMove(t,c,count));
                case "-":
                    return FirstNonBlank(t, LineMove(t,c,-count));
                case "_":
                    return FirstNonBlank(t, LineMove(t,c,count-1));
                case "|":
                    return Math.Min(LineEnd(t,c), LineStart(t,c)+count-1);
                case "H":
                    return FirstNonBlank(t, LineStartOfLine(t,count-1));
                case "M":
                    return FirstNonBlank(t, LineStartOfLine(t,LineCount(t)/2));
                case "L":
                    return FirstNonBlank(t, LineStartOfLine(t,Math.Max(0,LineCount(t)-count)));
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
            _visualCaret = to;
            if (Mode == VimMode.VisualLine)
                return new VimResult(VisualLineState(s,to),true);
            if (visual)
                return new VimResult(VisualState(s, to),
                    true);
            return new VimResult(
                new EditState(s.Text, to), true);
        }

        private EditState VisualState(EditState s, int caret)
        {
            _visualFrom = Math.Min(_visualAnchor, caret);
            _visualTo = Math.Min(s.Text.Length,
                Math.Max(_visualAnchor, caret) + 1);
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
            int from = _visualFrom, to = _visualTo;
            bool wasLine = Mode == VimMode.VisualLine;
            Mode = VimMode.Normal;
            if (wasLine && (op=='d'||op=='y'||op=='c'))
            {
                WriteRegister(s.Text.Substring(from,
                    Math.Min(to,s.Text.Length)-from), true);
                if (op=='y') return new VimResult(new EditState(
                    s.Text, ClampNormal(s.Text,from)), true);
                PushUndo(s.Text,s.Caret); FinishChange();
                string text = s.Text.Remove(from,
                    Math.Min(to,s.Text.Length)-from);
                var r = new VimResult(new EditState(text,
                    ClampNormal(text,from)), true);
                return op=='c' ? EnterInsert(r.State,
                    LineStart(r.State.Text,r.State.Caret)) : r;
            }
            return ApplyOp(s, op, from, to);
        }

        private VimResult LineOp(EditState s, char op,
            int count)
        {
            if (op == 'c')
            {
                int cf = LineStart(s.Text, s.Caret);
                int ct = LineEnd(s.Text, s.Caret);
                PushUndo(s.Text, s.Caret);
                WriteRegister(s.Text.Substring(cf, ct-cf), true);
                string ctext = s.Text.Remove(cf, ct-cf);
                return new VimResult(new EditState(ctext, cf), true);
            }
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
                WriteRegister(s.Text.Substring(from,to-from),true);
                return new VimResult(new EditState(s.Text,
                    ClampNormal(s.Text, s.Caret)), true);
            }
            PushUndo(s.Text, s.Caret); FinishChange();
            WriteRegister(s.Text.Substring(from,to-from),true);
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
            WriteRegister(s.Text.Substring(from,to-from),false);
            if (op == 'y')
                return new VimResult(new EditState(s.Text,
                    ClampNormal(s.Text, from)), true);
            PushUndo(s.Text, s.Caret); FinishChange();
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
            string reg=_register; bool regLine=_registerLinewise;
            if(_activeRegister!=0)
            { if(_regs.TryGetValue(char.ToLowerInvariant(_activeRegister),out var rv))
                { reg=rv.Item1; regLine=rv.Item2; }
              else reg="";
              _activeRegister=(char)0; }
            if (reg == "")
                return new VimResult(s, true);
            PushUndo(s.Text, s.Caret);
            string ins = "";
            for (int i = 0; i < count; i++) ins += reg;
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
            else if (regLine)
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

        private void WriteRegister(string text,bool linewise)
        {
            char r=_activeRegister; _activeRegister=(char)0;
            if(r=='_') return;
            if(r!=0)
            {
                if(char.IsUpper(r) && _regs.TryGetValue(char.ToLowerInvariant(r),out var old))
                    text=old.Item1+text;
                _regs[char.ToLowerInvariant(r)]=(text,linewise);
            }
            _register=text; _registerLinewise=linewise;
        }
        private VimResult ApplyOp(EditState s, char op, int from, int to)
        {
            if (op == '>' || op == '<')
                return IndentSpan(s, op == '>' ? 1 : -1, from, to);
            var r = OpSpan(s, op == 'c' ? 'd' : op, from, to);
            if (op == 'c')
                return EnterInsert(r.State, r.State.Caret);
            if (op == 'd') FinishChange();
            return r;
        }
        private EditState VisualLineState(EditState s, int caret)
        {
            int a = LineStart(s.Text, _visualAnchor);
            int b = LineEnd(s.Text, caret);
            int a2 = LineStart(s.Text, caret);
            int b2 = LineEnd(s.Text, _visualAnchor);
            int from = Math.Min(a, a2);
            int to = Math.Max(b, b2);
            if (to < s.Text.Length) to++;
            _visualFrom = from; _visualTo = to;
            return new EditState(s.Text, to, from);
        }
        private VimResult VisualIndent(EditState s, int dir)
        {
            Mode = VimMode.Normal;
            return IndentSpan(s, dir, _visualFrom, _visualTo);
        }
        private VimResult IndentSpan(EditState s, int dir, int from, int to)
        {
            PushUndo(s.Text, s.Caret); FinishChange();
            int ls = LineStart(s.Text, Math.Min(from, s.Text.Length));
            int le = LineEnd(s.Text, Math.Max(ls, Math.Min(to, s.Text.Length) - 1));
            string[] lines = s.Text.Substring(ls, le - ls).Split('\n');
            for (int i = 0; i < lines.Length; i++)
                lines[i] = dir > 0 ? "  " + lines[i]
                    : lines[i].StartsWith("  ") ? lines[i].Substring(2)
                    : lines[i].StartsWith(" ") || lines[i].StartsWith("\t")
                        ? lines[i].Substring(1) : lines[i];
            string text = s.Text.Remove(ls, le - ls)
                .Insert(ls, string.Join("\n", lines));
            return new VimResult(new EditState(text,
                FirstNonBlank(text, ls)), true);
        }
        private VimResult VisualCase(EditState s, string gop)
        {
            Mode = VimMode.Normal;
            return CaseSpan(s, gop, _visualFrom, _visualTo);
        }
        private VimResult LineCase(EditState s, string gop, int count)
        {
            int from = LineStart(s.Text, s.Caret);
            int to = from;
            for (int i = 0; i < count; i++)
            { to = LineEnd(s.Text, to); if (to < s.Text.Length) to++; }
            return CaseSpan(s, gop, from, to);
        }
        private VimResult CaseSpan(EditState s, string gop, int from, int to)
        {
            from = Math.Clamp(from,0,s.Text.Length);
            to = Math.Clamp(to,from,s.Text.Length);
            PushUndo(s.Text,s.Caret); FinishChange();
            char[] ch = s.Text.ToCharArray();
            for (int i=from;i<to;i++)
                ch[i] = gop=="gu" ? char.ToLowerInvariant(ch[i])
                    : gop=="gU" ? char.ToUpperInvariant(ch[i])
                    : char.IsUpper(ch[i]) ? char.ToLowerInvariant(ch[i])
                    : char.ToUpperInvariant(ch[i]);
            string text = new string(ch);
            return new VimResult(new EditState(text,
                ClampNormal(text,from)),true);
        }
        private VimResult ToggleCase(EditState s, int count)
        {
            int to = Math.Min(LineEnd(s.Text,s.Caret), s.Caret+count);
            var r = CaseSpan(s,"g~",s.Caret,to);
            return new VimResult(new EditState(r.State.Text,
                ClampNormal(r.State.Text,to)),true);
        }
        private VimResult JoinLines(EditState s, int count, bool space)
        {
            PushUndo(s.Text,s.Caret); FinishChange();
            string text = s.Text; int caret = s.Caret;
            for (int i=0;i<Math.Max(1,count);i++)
            {
                int le = LineEnd(text,caret);
                if (le >= text.Length) break;
                int next = le+1;
                while (next<text.Length && (text[next]==' '||text[next]=='\t')) next++;
                string ins = space && le>LineStart(text,caret) &&
                    text[le-1]!=' ' ? " " : "";
                text = text.Remove(le, next-le).Insert(le, ins);
                caret = le;
            }
            return new VimResult(new EditState(text,
                ClampNormal(text,caret)),true);
        }
        private int? FindChar(EditState s, char kind, char ch, int count)
        {
            string t=s.Text; int ls=LineStart(t,s.Caret), le=LineEnd(t,s.Caret);
            int at=s.Caret;
            for(int n=0;n<count;n++)
            {
                if(kind=='f'||kind=='t')
                { int i=t.IndexOf(ch, Math.Min(le,at+1), Math.Max(0,le-at-1));
                  if(i<0) return null; at=i; }
                else
                { int i=at>ls?t.LastIndexOf(ch,at-1,at-ls):-1;
                  if(i<0) return null; at=i; }
            }
            if(kind=='t') at=Math.Max(ls,at-1);
            if(kind=='T') at=Math.Min(le,at+1);
            return ClampNormal(t,at);
        }
        private VimResult SearchJump(EditState s, bool fwd, int count, bool visual)
        {
            if(_search=="") return new VimResult(s,true,message:"no previous search");
            int at=s.Caret;
            for(int i=0;i<count;i++)
            {
                int found;
                try{
                    var rx=new Regex(_search,RegexOptions.IgnoreCase);
                    if(fwd){ var m=rx.Match(s.Text,Math.Min(s.Text.Length,at+1));
                        if(!m.Success) m=rx.Match(s.Text,0);
                        if(!m.Success) return new VimResult(s,true,message:"pattern not found: "+_search);
                        found=m.Index; }
                    else { var ms=rx.Matches(s.Text); found=-1;
                        foreach(Match m in ms) if(m.Index<at) found=m.Index;
                        if(found<0 && ms.Count>0) found=ms[ms.Count-1].Index;
                        if(found<0) return new VimResult(s,true,message:"pattern not found: "+_search); }
                }catch{ return new VimResult(s,true,message:"bad pattern: "+_search); }
                at=found;
            }
            return Motion(s,at,visual,1);
        }
        private (int from,int to)? TextObject(EditState s,char io,char kind)
        {
            string t=s.Text; int c=Math.Clamp(s.Caret,0,Math.Max(0,t.Length-1));
            bool inner=io=='i';
            if(kind=='w'||kind=='W')
            {
                if(t.Length==0) return null;
                var cls=kind=='W'?(char.IsWhiteSpace(t[c])?CharClass.Space:CharClass.Word):ClassOf(t[c]);
                int a=c,b=c;
                while(a>0&&(kind=='W'?!char.IsWhiteSpace(t[a-1]):ClassOf(t[a-1])==cls))a--;
                while(b<t.Length&&(kind=='W'?!char.IsWhiteSpace(t[b]):ClassOf(t[b])==cls))b++;
                if(!inner){ while(b<t.Length&&t[b]==' ')b++; }
                return (a,b);
            }
            if(kind=='p')
            {
                int a=Paragraph(t,c,-1), b=Paragraph(t,c,1);
                return (a, inner?Math.Max(a,b-1):b);
            }
            if(kind=='s')
            {
                int a=Sentence(t,c,-1), b=Sentence(t,c,1);
                return (a,b);
            }
            char open=kind, close=kind;
            if(kind=='b'||kind=='('||kind==')'){open='(';close=')';}
            else if(kind=='B'||kind=='{'||kind=='}'){open='{';close='}';}
            else if(kind=='['||kind==']'){open='[';close=']';}
            else if(kind=='<'||kind=='>'){open='<';close='>';}
            else if(kind=='"'||kind=='\''||kind=='`'){open=close=kind;}
            else return null;
            int ls=LineStart(t,c), le=LineEnd(t,c);
            if(open==close)
            {
                int a=t.LastIndexOf(open,Math.Max(ls,c),c-ls+1);
                int b=t.IndexOf(close,Math.Min(le,c+1),Math.Max(0,le-c-1));
                if(a<0||b<0) return null;
                return inner?(a+1,b):(a,b+1);
            }
            int depth=0, start=-1;
            for(int i=c;i>=0;i--){ if(t[i]==close)depth++;
                else if(t[i]==open){ if(depth==0){start=i;break;} depth--; } }
            if(start<0) return null;
            depth=0;
            for(int i=start;i<t.Length;i++){ if(t[i]==open)depth++;
                else if(t[i]==close){ depth--; if(depth==0)
                    return inner?(start+1,i):(start,i+1); } }
            return null;
        }
        private VimResult FeedCommand(string token, EditState s)
        {
            if(token=="esc"||token=="ctrl+["||token=="ctrl+c")
            { Mode=VimMode.Normal; _cmd=""; return new VimResult(s,true); }
            if(token=="backspace")
            { if(_cmd.Length>0)_cmd=_cmd.Substring(0,_cmd.Length-1);
              else Mode=VimMode.Normal;
              return new VimResult(s,true); }
            if(token=="ctrl+u"){ _cmd=""; return new VimResult(s,true); }
            if(token=="ctrl+w")
            { int i=_cmd.TrimEnd().LastIndexOf(' ');
              _cmd=i<0?"":_cmd.Substring(0,i+1); return new VimResult(s,true); }
            if(token=="enter")
            {
                string cmd=_cmd; char kind=_cmdKind;
                _cmd=""; Mode=VimMode.Normal;
                if(kind=='/'||kind=='?')
                { if(cmd!=""){ _search=cmd; _searchForward=kind=='/'; }
                  return SearchJump(s,_searchForward,1,false); }
                return ExCommand(cmd,s);
            }
            if(token.Length==1) _cmd+=token;
            return new VimResult(s,true);
        }
        private VimResult ExCommand(string raw, EditState s)
        {
            string cmd=raw.Trim();
            // visual range prefix
            int rangeFrom=-1, rangeTo=-1; bool all=false;
            if(cmd.StartsWith("'<,'>")){ rangeFrom=s.SelStart; rangeTo=s.SelEnd; cmd=cmd.Substring(5).Trim(); }
            else if(cmd.StartsWith("%")){ all=true; cmd=cmd.Substring(1).Trim(); }
            string name=cmd, arg="";
            int sp=cmd.IndexOf(' ');
            if(sp>0){ name=cmd.Substring(0,sp); arg=cmd.Substring(sp+1).Trim(); }
            // :s/pat/rep/flags and :%s/...
            if(name.StartsWith("s/")||name=="s"&&arg.StartsWith("/"))
            {
                string spec=name.StartsWith("s/")?name.Substring(1):arg;
                var parts=spec.Split('/');
                if(parts.Length<3) return Msg(s,"bad substitute");
                string pat=parts[1], rep=parts[2];
                string flags=parts.Length>3?parts[3]:"";
                int from=all?0:rangeFrom>=0?rangeFrom:LineStart(s.Text,s.Caret);
                int to=all?s.Text.Length:rangeTo>=0?rangeTo:LineEnd(s.Text,s.Caret);
                try{
                    var rx=new Regex(pat,RegexOptions.IgnoreCase);
                    string seg=s.Text.Substring(from,to-from);
                    string done=flags.Contains("g")?rx.Replace(seg,rep.Replace("&","$0"))
                        :rx.Replace(seg,rep.Replace("&","$0"),1);
                    PushUndo(s.Text,s.Caret);
                    string text=s.Text.Remove(from,to-from).Insert(from,done);
                    return new VimResult(new EditState(text,ClampNormal(text,from)),true,
                        message:"substituted");
                }catch(Exception ex){ return Msg(s,"bad pattern: "+ex.Message); }
            }
            switch(name)
            {
                case "w": case "write": case "send":
                    return new VimResult(s,true,VimAction.Send);
                case "q": case "quit": case "q!": case "quit!":
                    return new VimResult(s,true,VimAction.Close);
                case "wq": case "x": case "xit": case "wq!":
                    return new VimResult(s,true,VimAction.SendAndClose);
                case "e": case "edit":
                    return Msg(s,"already editing composer");
                case "set":
                    return Msg(s,arg==""?"editor_mode=vim":("set "+arg+" (session only)"));
                case "help": case "h":
                    return Msg(s,":w send :q close :wq send+close :s/a/b/g :d :y :pu :!cmd :r !cmd");
                case "d": case "delete":
                    { var r=LineOp(s,'d',1); return r; }
                case "y": case "yank":
                    return LineOp(s,'y',1);
                case "pu": case "put":
                    return Paste(s,true,1,false);
                case "normal": case "norm":
                    { var cur=s; _replaying=true;
                      foreach(char ch in arg){ var r=Feed(ch.ToString(),cur); cur=r.State; }
                      _replaying=false;
                      return new VimResult(cur,true); }
                case "g": case "global":
                    return Msg(s,"global not supported in composer");
                case "noh": case "nohlsearch":
                    return Msg(s,"");
                case "r": case "read":
                    if(arg.StartsWith("!"))
                        return new VimResult(s,true,VimAction.ShellInsert,arg.Substring(1).Trim());
                    return Msg(s,"read file not supported; :r !cmd inserts output");
                default:
                    if(name.StartsWith("!"))
                    {
                        string shell=(name.Substring(1)+" "+arg).Trim();
                        return new VimResult(s,true,VimAction.Shell,shell);
                    }
                    if(int.TryParse(name,out int ln))
                        return Motion(s,LineStartOfLine(s.Text,ln-1),false,1);
                    if(name=="$") return Motion(s,LineStartOfLine(s.Text,int.MaxValue),false,1);
                    return Msg(s,"not an editor command: "+name);
            }
        }
        private static VimResult Msg(EditState s,string m)=>
            new VimResult(s,true,message:m);
        public static int LineIndex(string t,int c)
        { int n=0; for(int i=0;i<Math.Min(c,t.Length);i++) if(t[i]=='\n')n++; return n; }
        public static int LineCount(string t)
        { int n=1; foreach(char ch in t) if(ch=='\n')n++; return n; }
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

        public static int LastNonBlank(string t,int c)
        { int i=LineEnd(t,c)-1; int ls=LineStart(t,c);
          while(i>ls&&(t[i]==' '||t[i]=='\t'))i--;
          return Math.Max(ls,i); }
        public static int WordStartNextBig(string t,int c)
        { int i=Math.Clamp(c,0,t.Length);
          while(i<t.Length&&!char.IsWhiteSpace(t[i]))i++;
          while(i<t.Length&&char.IsWhiteSpace(t[i]))i++;
          return ClampNormal(t,i); }
        public static int WordStartPrevBig(string t,int c)
        { int i=Math.Clamp(c,0,t.Length); if(i==0)return 0; i--;
          while(i>0&&char.IsWhiteSpace(t[i]))i--;
          while(i>0&&!char.IsWhiteSpace(t[i-1]))i--;
          return i; }
        public static int WordEndNextBig(string t,int c)
        { int i=Math.Clamp(c,0,t.Length); if(i>=t.Length-1)return ClampNormal(t,t.Length);
          i++; while(i<t.Length&&char.IsWhiteSpace(t[i]))i++;
          while(i+1<t.Length&&!char.IsWhiteSpace(t[i+1]))i++;
          return Math.Min(i,Math.Max(0,t.Length-1)); }
        public static int WordEndPrev(string t,int c)
        { int i=Math.Clamp(c,0,t.Length); if(i==0)return 0;
          if(char.IsWhiteSpace(t[i-1]))
          { i--; while(i>0&&char.IsWhiteSpace(t[i]))i--; return i; }
          i--; var cls=ClassOf(t[i]);
          while(i>0&&ClassOf(t[i-1])==cls)i--;
          if(i==0)return 0;
          i--; while(i>0&&char.IsWhiteSpace(t[i]))i--;
          return i; }
        public static int WordEndPrevBig(string t,int c)
        { int i=Math.Clamp(c,0,t.Length); if(i==0)return 0; i--;
          while(i>0&&char.IsWhiteSpace(t[i]))i--;
          while(i>0&&!char.IsWhiteSpace(t[i-1]))i--;
          return Math.Max(0,i-1); }
        public static int MatchBracket(string t,int c)
        { if(c>=t.Length)return c;
          const string opens="([{<", closes=")]}>";
          int oi=opens.IndexOf(t[c]), ci=closes.IndexOf(t[c]);
          if(oi>=0){ int d=0; for(int i=c;i<t.Length;i++){
              if(t[i]==opens[oi])d++; else if(t[i]==closes[oi]){d--; if(d==0)return i;} } }
          if(ci>=0){ int d=0; for(int i=c;i>=0;i--){
              if(t[i]==closes[ci])d++; else if(t[i]==opens[ci]){d--; if(d==0)return i;} } }
          // jump to next bracket on line
          int le=LineEnd(t,c);
          for(int i=c;i<le;i++) if(opens.Contains(t[i])||closes.Contains(t[i]))
              return MatchBracket(t,i);
          return c; }
        public static int Paragraph(string t,int c,int dir)
        { string[] lines=t.Split('\n'); int cur=LineIndex(t,c);
          int i=cur+dir;
          while(i>=0&&i<lines.Length&&lines[i].Trim()!="")i+=dir;
          i=Math.Clamp(i,0,lines.Length-1);
          return LineStartOfLine(t,i); }
        public static int Sentence(string t,int c,int dir)
        { if(dir>0){ for(int i=c+1;i<t.Length;i++)
              if((t[i-1]=='.'||t[i-1]=='!'||t[i-1]=='?')&&char.IsWhiteSpace(t[i]))
                  return Math.Min(t.Length-1,i+1);
            return ClampNormal(t,t.Length); }
          for(int i=c-2;i>=0;i--)
              if((t[i]=='.'||t[i]=='!'||t[i]=='?')&&i+1<t.Length&&char.IsWhiteSpace(t[i+1]))
                  return Math.Min(t.Length-1,i+2);
          return 0; }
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
