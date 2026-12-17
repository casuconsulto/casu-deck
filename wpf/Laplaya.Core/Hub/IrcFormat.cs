using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Laplaya.Core.Hub
{
    // irc formatting + slash + upload classification for
    // la.irc, ported faithfully from hardchats app.js
    // (~/workspace/hardchats, freshest source dec 16 2026;
    // parseIrc/ircClasses/appendLinkified/visibleColumns/
    // sanitizeArtLines, SLASH_COMMANDS + submit handler,
    // isUploadable). web semantics are the spec: codes
    // \x02 bold, \x03 fg[,bg] 1-2 digits (bare = reset,
    // >15 = default slot, digits past 2 are text, comma
    // with no bg digits stays text), \x0f reset, \x11 mono,
    // \x16 reverse, \x1d italic, \x1e strike, \x1f
    // underline; toggles flip; stray controls dropped,
    // tab kept. no \x04 hex / extended palette: web
    // parser does not do them, so neither does this.
    public sealed class IrcSegment
    {
        public string Text { get; set; } = "";
        public int? Fg { get; set; }
        public int? Bg { get; set; }
        public bool Bold { get; set; }
        public bool Italic { get; set; }
        public bool Underline { get; set; }
        public bool Strike { get; set; }
        public bool Reverse { get; set; }
        public bool Mono { get; set; }

        // reverse swaps slots (web ircClasses); a default
        // slot swapped into view resolves to the surface
        // default of the other side, named by caller
        public int? EffectiveFg => Reverse ? Bg : Fg;
        public int? EffectiveBg => Reverse ? Fg : Bg;
        public bool FgIsSwappedDefault =>
            Reverse && Bg == null;
        public bool BgIsSwappedDefault =>
            Reverse && Fg == null;

        public IrcSegment CloneWith(string text) =>
            new IrcSegment
            {
                Text = text, Fg = Fg, Bg = Bg, Bold = Bold,
                Italic = Italic, Underline = Underline,
                Strike = Strike, Reverse = Reverse,
                Mono = Mono,
            };
    }

    public static class IrcFormat
    {
        // mirc palette, hardchats style.css --irc-0..15
        public static readonly string[] Palette =
        {
            "#ffffff", "#000000", "#2b4bd8", "#00a000",
            "#ff2a2a", "#b03030", "#c030c0", "#fc7f00",
            "#ffe600", "#00e639", "#00a8a8", "#00e5ff",
            "#5b8cff", "#ff4dff", "#8a8a8a", "#d2d2d2",
        };

        public static List<IrcSegment> Parse(string? text)
        {
            var s = text ?? "";
            var segments = new List<IrcSegment>();
            var state = new IrcSegment();
            var buf = "";
            void Flush()
            {
                if (buf != "")
                    segments.Add(state.CloneWith(buf));
                buf = "";
            }
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                switch (c)
                {
                    case '\x02':
                        Flush(); state.Bold = !state.Bold; break;
                    case '\x1d':
                        Flush(); state.Italic = !state.Italic; break;
                    case '\x1f':
                        Flush();
                        state.Underline = !state.Underline; break;
                    case '\x1e':
                        Flush(); state.Strike = !state.Strike; break;
                    case '\x16':
                        Flush();
                        state.Reverse = !state.Reverse; break;
                    case '\x11':
                        Flush(); state.Mono = !state.Mono; break;
                    case '\x0f':
                        Flush(); state = new IrcSegment(); break;
                    case '\x03':
                    {
                        Flush();
                        int j = i + 1;
                        var fg = "";
                        while (j < s.Length && fg.Length < 2 &&
                               s[j] >= '0' && s[j] <= '9')
                            fg += s[j++];
                        if (fg == "")
                        {
                            state.Fg = null;
                            state.Bg = null;
                        }
                        else
                        {
                            int fgN = int.Parse(fg);
                            state.Fg = fgN <= 15 ? fgN : (int?)null;
                            if (j < s.Length && s[j] == ',' &&
                                j + 1 < s.Length &&
                                s[j + 1] >= '0' && s[j + 1] <= '9')
                            {
                                j++;
                                var bg = "";
                                while (j < s.Length &&
                                       bg.Length < 2 &&
                                       s[j] >= '0' && s[j] <= '9')
                                    bg += s[j++];
                                int bgN = int.Parse(bg);
                                state.Bg = bgN <= 15
                                    ? bgN : (int?)null;
                            }
                            i = j - 1;
                        }
                        break;
                    }
                    default:
                        if ((c < ' ' && c != '\t') || c == '\x7f')
                            continue; // stray control: drop
                        buf += c;
                        break;
                }
            }
            Flush();
            return segments;
        }

        public static string PlainText(string? text) =>
            string.Concat(Parse(text).Select(x => x.Text));

        // linkify per segment (web appendLinkified): http(s)
        // and www. only, trailing punctuation and unbalanced
        // closers stay outside the link
        private static readonly Regex UrlRe = new Regex(
            @"\b(?:https?://|www\.)[^\s<>""']+",
            RegexOptions.IgnoreCase);

        public sealed class LinkPiece
        {
            public string Text { get; set; } = "";
            public string Href { get; set; } = ""; // "" = plain
        }

        public static List<LinkPiece> Linkify(string text)
        {
            var pieces = new List<LinkPiece>();
            int last = 0;
            foreach (Match m in UrlRe.Matches(text))
            {
                var url = m.Value;
                while (url.Length > 0 &&
                       ".,;:!?".Contains(url[url.Length - 1]))
                    url = url.Substring(0, url.Length - 1);
                while (url.Length > 0)
                {
                    char c = url[url.Length - 1];
                    char open = c == ')' ? '('
                        : c == ']' ? '['
                        : c == '}' ? '{' : '\0';
                    if (open == '\0') break;
                    int opens = url.Count(x => x == open);
                    int closes = url.Count(x => x == c);
                    if (closes > opens)
                        url = url.Substring(0, url.Length - 1);
                    else break;
                }
                if (url == "") continue;
                if (m.Index > last)
                    pieces.Add(new LinkPiece
                    {
                        Text = text.Substring(last,
                            m.Index - last),
                    });
                pieces.Add(new LinkPiece
                {
                    Text = url,
                    Href = url.StartsWith("www.",
                        StringComparison.OrdinalIgnoreCase)
                        ? "https://" + url : url,
                });
                var suffix = m.Value.Substring(url.Length);
                if (suffix != "")
                    pieces.Add(new LinkPiece { Text = suffix });
                last = m.Index + m.Value.Length;
            }
            if (last < text.Length)
                pieces.Add(new LinkPiece
                {
                    Text = text.Substring(last),
                });
            return pieces;
        }

        // art block bounds (web sanitizeArtLines)
        public static List<string> SanitizeArtLines(
            IEnumerable<string>? input)
        {
            var outLines = new List<string>();
            if (input == null) return outLines;
            foreach (var line in input)
            {
                if (line == null) continue;
                outLines.Add(line.Length > 600
                    ? line.Substring(0, 600) : line);
                if (outLines.Count >= 100) break;
            }
            return outLines;
        }

        // visible columns (web visibleColumns): wide glyphs
        // 2 cells, combining/zwj 0, tab to next multiple of 8
        public static int VisibleColumns(string line)
        {
            int cols = 0;
            foreach (var rune in PlainText(line)
                         .EnumerateRunes())
            {
                int cp = rune.Value;
                if (cp == '\t')
                {
                    cols += 8 - (cols % 8);
                    continue;
                }
                if (cp == 0x200d ||
                    (cp >= 0x300 && cp <= 0x36f) ||
                    (cp >= 0xfe00 && cp <= 0xfe0f))
                    continue;
                if ((cp >= 0x1100 && cp <= 0x115f) ||
                    (cp >= 0x2e80 && cp <= 0xa4cf) ||
                    (cp >= 0xac00 && cp <= 0xd7a3) ||
                    (cp >= 0xf900 && cp <= 0xfaff) ||
                    (cp >= 0xfe30 && cp <= 0xfe6f) ||
                    (cp >= 0xff00 && cp <= 0xff60) ||
                    (cp >= 0x1f300 && cp <= 0x1faff) ||
                    (cp >= 0x20000 && cp <= 0x3fffd))
                    cols += 2;
                else cols += 1;
            }
            return cols;
        }

        // search snippet (web appendSnippet): window around
        // first visible match, segments cut at mark bounds.
        // returns pieces; Marked = inside the match
        public sealed class SnippetPiece
        {
            public IrcSegment Segment { get; set; } =
                new IrcSegment();
            public bool Marked { get; set; }
        }

        public static List<SnippetPiece> Snippet(
            string text, string query)
        {
            var segments = Parse(text);
            var visible = string.Concat(
                segments.Select(x => x.Text));
            var needle = (query ?? "").ToLowerInvariant();
            int i = needle == "" ? -1
                : visible.ToLowerInvariant().IndexOf(needle,
                    StringComparison.Ordinal);
            int start, end, markStart = -1, markEnd = -1;
            if (i < 0)
            {
                start = 0;
                end = Math.Min(visible.Length, 180);
            }
            else
            {
                start = Math.Max(0, i - 60);
                end = Math.Min(visible.Length,
                    i + needle.Length + 100);
                markStart = i;
                markEnd = i + needle.Length;
            }
            var pieces = new List<SnippetPiece>();
            if (start > 0)
                pieces.Add(new SnippetPiece
                {
                    Segment = new IrcSegment { Text = "…" },
                });
            int pos = 0;
            foreach (var seg in segments)
            {
                int segStart = pos;
                int segEnd = pos + seg.Text.Length;
                pos = segEnd;
                int from = Math.Max(start, segStart);
                int to = Math.Min(end, segEnd);
                if (from >= to) continue;
                var cuts = new List<int> { from, to };
                if (markStart > from && markStart < to)
                    cuts.Add(markStart);
                if (markEnd > from && markEnd < to)
                    cuts.Add(markEnd);
                cuts.Sort();
                for (int k = 0; k + 1 < cuts.Count; k++)
                {
                    var piece = seg.Text.Substring(
                        cuts[k] - segStart,
                        cuts[k + 1] - cuts[k]);
                    if (piece == "") continue;
                    pieces.Add(new SnippetPiece
                    {
                        Segment = seg.CloneWith(piece),
                        Marked = markStart >= 0 &&
                            cuts[k] >= markStart &&
                            cuts[k] < markEnd,
                    });
                }
            }
            if (end < visible.Length)
                pieces.Add(new SnippetPiece
                {
                    Segment = new IrcSegment { Text = "…" },
                });
            return pieces;
        }
    }

    // slash commands: registry + popup state + send
    // classification, ported from hardchats SLASH_COMMANDS,
    // slashToken/filterSlashCommands/slashPopupState and
    // the composer submit handler. daemon f32 semantics
    // preserved: known control commands go as control
    // envelopes, /ai + /np + unknown slash ride the message
    // path (daemon consumes what it knows), // is literal,
    // /me is action, /join /msg /part are client-shaped.
    public sealed class SlashCommand
    {
        public string Name { get; set; } = "";
        public string Usage { get; set; } = "";
        public string Description { get; set; } = "";
    }

    public static class Slash
    {
        public static readonly SlashCommand[] Commands =
        {
            C("ai", "/ai <question>", "deprecated — mentions tacitus in this channel instead"),
            C("np", "/np", "now playing"),
            C("me", "/me <action>", "send an action"),
            C("msg", "/msg <nick> <message>", "dm a nick"),
            C("join", "/join #channel", "join a channel"),
            C("part", "/part [#channel]", "leave this channel, or close this dm"),
            C("topic", "/topic [new topic]", "show or set the channel topic"),
            C("op", "/op <nick>", "give channel operator"),
            C("deop", "/deop <nick>", "take channel operator"),
            C("voice", "/voice <nick>", "give voice"),
            C("devoice", "/devoice <nick>", "take voice"),
            C("kick", "/kick <nick> [reason]", "kick a nick from this channel"),
            C("ban", "/ban <nick|mask>", "ban a nick or mask"),
            C("unban", "/unban <nick|mask>", "lift a ban"),
            C("mode", "/mode [#chan] <+modes> [args]", "set channel or user modes"),
            C("invite", "/invite <nick> [#chan]", "invite a nick to a channel"),
            C("whois", "/whois <nick>", "whois a nick — answer lands here"),
            C("nick", "/nick <newnick>", "change your nick"),
            C("notice", "/notice <nick> <message>", "send a notice"),
            C("away", "/away [message]", "mark yourself away"),
            C("back", "/back", "clear away"),
            C("quote", "/quote <raw irc line>", "send a raw irc line"),
        };

        private static SlashCommand C(string n, string u,
            string d) => new SlashCommand
            { Name = n, Usage = u, Description = d };

        // command-name token being typed, or null (web
        // slashToken: "/" first char, no space yet)
        public static string? Token(string value)
        {
            if (!value.StartsWith("/", StringComparison.Ordinal))
                return null;
            var token = value.Substring(1);
            return token.Any(char.IsWhiteSpace) ? null : token;
        }

        public static List<SlashCommand> Filter(string token) =>
            Commands.Where(c => c.Name.StartsWith(
                token.ToLowerInvariant(),
                StringComparison.Ordinal)).ToList();

        public static (bool Open, List<SlashCommand> Items)
            PopupState(string value, string? dismissedFor)
        {
            var token = Token(value);
            if (token == null || value == dismissedFor)
                return (false, new List<SlashCommand>());
            var items = Filter(token);
            return (items.Count > 0, items);
        }

        public enum SendKind
        {
            Message,       // plain (or /me action via Kind)
            Join,          // Arg = channel
            Msg,           // Arg = nick, Text = message
            Part,          // Arg = target or "" = current
            Control,       // Arg = action, Text = argument
            TopicShow,     // bare /topic, local answer
            LiteralSlash,  // // -> Text with one slash
            CommandEcho,   // other slash: message path + echo
            UsageError,    // Text = status line to show
        }

        public sealed class Classified
        {
            public SendKind Kind { get; set; }
            public string Arg { get; set; } = "";
            public string Text { get; set; } = "";
            public string MessageKind { get; set; } = "message";
        }

        private static readonly string[] ControlActions =
        {
            "op", "deop", "voice", "devoice", "kick", "ban",
            "unban", "mode", "invite", "whois", "nick",
            "notice", "away", "back", "quote", "topic",
        };

        // classify one composer submit (body = mention-
        // stripped, trimmed). multiline is never a command
        // except /me, exactly like web.
        public static Classified Classify(string body)
        {
            bool single = !body.Contains("\n");
            if (single && body.StartsWith("/join ",
                    StringComparison.Ordinal))
            {
                var ch = body.Substring(6).Trim();
                if (ch == "")
                    return new Classified
                    { Kind = SendKind.UsageError, Text = "" };
                var target = ch.StartsWith("#") ||
                             ch.StartsWith("&")
                    ? ch : "#" + ch;
                return new Classified
                { Kind = SendKind.Join, Arg = target };
            }
            if (single && body.StartsWith("/msg ",
                    StringComparison.Ordinal))
            {
                var m = Regex.Match(body,
                    @"^/msg\s+(\S+)\s+([\s\S]+)$");
                var nick = m.Success ? m.Groups[1].Value : "";
                var text = m.Success
                    ? m.Groups[2].Value.Trim() : "";
                if (nick == "" || text == "")
                    return new Classified
                    {
                        Kind = SendKind.UsageError,
                        Text = "usage: /msg <nick> <message>",
                    };
                if (nick.StartsWith("#") ||
                    nick.StartsWith("&"))
                    return new Classified
                    {
                        Kind = SendKind.UsageError,
                        Text = "/msg is for nicks — " +
                               "/join #chan to join a channel.",
                    };
                return new Classified
                {
                    Kind = SendKind.Msg, Arg = nick,
                    Text = text,
                };
            }
            if (single)
            {
                var pm = Regex.Match(body,
                    @"^/part(?:\s+(.+))?$");
                if (pm.Success)
                    return new Classified
                    {
                        Kind = SendKind.Part,
                        Arg = pm.Groups[1].Success
                            ? pm.Groups[1].Value.Trim() : "",
                    };
                var cm = Regex.Match(body,
                    @"^/(" + string.Join("|", ControlActions) +
                    @")(?:\s+([\s\S]*))?$",
                    RegexOptions.IgnoreCase);
                if (cm.Success)
                {
                    var action = cm.Groups[1].Value
                        .ToLowerInvariant();
                    var arg = cm.Groups[2].Success
                        ? cm.Groups[2].Value.Trim() : "";
                    if (action == "topic" && arg == "")
                        return new Classified
                        { Kind = SendKind.TopicShow };
                    return new Classified
                    {
                        Kind = SendKind.Control, Arg = action,
                        Text = arg,
                    };
                }
                if (body.StartsWith("//",
                        StringComparison.Ordinal))
                    return new Classified
                    {
                        Kind = SendKind.LiteralSlash,
                        Text = body.Substring(1),
                    };
                if (body.StartsWith("/",
                        StringComparison.Ordinal) &&
                    !body.StartsWith("/me ",
                        StringComparison.Ordinal))
                    return new Classified
                    {
                        Kind = SendKind.CommandEcho,
                        Text = body,
                    };
            }
            if (body.StartsWith("/me ",
                    StringComparison.Ordinal))
                return new Classified
                {
                    Kind = SendKind.Message,
                    MessageKind = "action",
                    Text = body.Substring(4),
                };
            return new Classified
            { Kind = SendKind.Message, Text = body };
        }
    }

    // upload classification (web isUploadable + caps).
    // caps are the up-service's: image 10mb, audio/video
    // 50mb, text/json 5mb -- enforced client-side so a
    // too-big file fails at staging with a reason, not
    // after a long upload. unknown/no type stages and the
    // service decides (web dec 9 m4a lesson), capped at
    // the largest bucket.
    public static class UploadRules
    {
        public const long ImageCap = 10L * 1024 * 1024;
        public const long MediaCap = 50L * 1024 * 1024;
        public const long TextCap = 5L * 1024 * 1024;

        public enum Kind { Image, Audio, Video, Text, Unknown, Rejected }

        public static Kind Classify(string fileName,
            string? contentType)
        {
            var t = (contentType ?? "").ToLowerInvariant();
            var name = fileName ?? "";
            if (t.StartsWith("image/") || t.Contains("image"))
                return Kind.Image;
            if (t.StartsWith("video/") || t.Contains("video"))
                return Kind.Video;
            if (t.StartsWith("audio/") || t.Contains("audio"))
                return Kind.Audio;
            if (t == "text/plain" || t == "application/json")
                return Kind.Text;
            if (Regex.IsMatch(name,
                    @"\.(txt|json)$", RegexOptions.IgnoreCase))
                return Kind.Text;
            if (Regex.IsMatch(name,
                    @"\.(mp3|wav|m4a|ogg|flac|opus|caf|aac|aiff|amr|wma)$",
                    RegexOptions.IgnoreCase))
                return Kind.Audio;
            if (Regex.IsMatch(name,
                    @"\.(mp4|webm|mov|mkv)$",
                    RegexOptions.IgnoreCase))
                return Kind.Video;
            if (Regex.IsMatch(name,
                    @"\.(jpg|jpeg|png|webp|gif|heic|heif|bmp)$",
                    RegexOptions.IgnoreCase))
                return Kind.Image;
            if (t == "") return Kind.Unknown;
            return Kind.Rejected;
        }

        public static long CapFor(Kind kind,
            long imageCap = ImageCap, long mediaCap = MediaCap,
            long textCap = TextCap) => kind switch
        {
            Kind.Image => imageCap,
            Kind.Text => textCap,
            _ => mediaCap,
        };

        public static long MbToBytes(double mb) =>
            (long)Math.Max(1, mb * 1024 * 1024);

        // "" = stageable, else honest rejection reason
        public static string Check(string fileName,
            string? contentType, long sizeBytes,
            long imageCap = ImageCap, long mediaCap = MediaCap,
            long textCap = TextCap)
        {
            var kind = Classify(fileName, contentType);
            if (kind == Kind.Rejected)
                return "only images, audio, video, text " +
                       "and json — jpeg, png, webp, gif, " +
                       "heic, mp3, wav, ogg, m4a, wma, " +
                       "mp4, webm, mov, txt, json";
            var cap = CapFor(kind, imageCap, mediaCap, textCap);
            if (sizeBytes > cap)
                return fileName + " is " +
                       (sizeBytes / (1024 * 1024)) +
                       "mb — cap for " +
                       kind.ToString().ToLowerInvariant() +
                       " is " + (cap / (1024 * 1024)) + "mb";
            return "";
        }

        public static string ContentTypeFor(string fileName)
        {
            var ext = System.IO.Path.GetExtension(
                fileName ?? "").ToLowerInvariant();
            return ext switch
            {
                ".jpg" or ".jpeg" => "image/jpeg",
                ".png" => "image/png",
                ".webp" => "image/webp",
                ".gif" => "image/gif",
                ".heic" => "image/heic",
                ".mp3" => "audio/mpeg",
                ".wav" => "audio/wav",
                ".ogg" => "audio/ogg",
                ".m4a" => "audio/mp4",
                ".flac" => "audio/flac",
                ".mp4" => "video/mp4",
                ".webm" => "video/webm",
                ".mov" => "video/quicktime",
                ".txt" => "text/plain",
                ".json" => "application/json",
                _ => "application/octet-stream",
            };
        }
    }

    // archive paging state (web freshArchive + loadOlder +
    // near-top auto-load): one fetch in flight, beginning
    // marker, auto-load disarms on fire and re-arms after
    // scrolling back down past 240px so a short page can't
    // chain-fetch to the beginning of time. chaining over
    // all-duplicate pages is capped at 5 (web).
    public sealed class ArchivePager
    {
        public bool Loading { get; private set; }
        public bool Error { get; private set; }
        public bool Unavailable { get; private set; }
        public bool Beginning { get; private set; }
        public bool Context { get; set; }
        public double? CursorTs { get; private set; }
        public bool AutoArmed { get; private set; } = true;
        private double? _lastScrollTop;

        public string BarText =>
            Loading ? "loading older…"
            : Unavailable ? "archive unavailable"
            : Beginning ? "beginning of archive"
            : Error ? "couldn't load older — tap to retry"
            : "↑ load older messages";

        public bool BarIsButton =>
            !Loading && !Unavailable && !Beginning;

        public void NoteRendered(double ts)
        {
            if (CursorTs == null || ts < CursorTs)
                CursorTs = ts;
        }

        public void Reset()
        {
            Loading = Error = Unavailable = Beginning =
                Context = false;
            CursorTs = null;
            AutoArmed = true;
            _lastScrollTop = null;
        }

        // true = caller should fetch a page now
        public bool TryBeginLoad()
        {
            if (Loading || Beginning || Unavailable)
                return false;
            Loading = true;
            Error = false;
            return true;
        }

        // page landed; returns true to chain another page
        // (all duplicates but more exists, capped)
        public bool PageLanded(int pageCount, int freshCount,
            bool hasMore, double? oldestTs, int chain)
        {
            Loading = false;
            if (oldestTs != null &&
                (CursorTs == null || oldestTs < CursorTs))
                CursorTs = oldestTs;
            if (!hasMore) Beginning = true;
            return freshCount == 0 && pageCount > 0 &&
                   hasMore && chain < 5;
        }

        public void LoadFailed(bool unavailable)
        {
            Loading = false;
            if (unavailable) Unavailable = true;
            else Error = true;
        }

        // load never started (nothing to page from): not
        // an error, the bar must not open on "couldn't
        // load older" for a conversation that simply has
        // no older page fetched yet
        public void LoadAborted() => Loading = false;

        // scroll handler: true = auto-load older now.
        // only on genuine scroll-up intent (oz dec 16
        // 21:15 cst): opening a conversation fires
        // ScrollChanged at offset 0 during layout, and a
        // short conversation sits at offset 0 forever --
        // neither is the reader asking for older, and
        // auto-firing there made "couldn't load older"
        // an opening state when that fetch failed.
        // requires: content actually scrollable, offset
        // moving up, near the top, armed.
        public bool OnScroll(double scrollTop,
            double scrollableHeight)
        {
            bool movingUp = _lastScrollTop != null &&
                scrollTop < _lastScrollTop.Value;
            _lastScrollTop = scrollTop;
            if (scrollTop > 240) AutoArmed = true;
            if (scrollTop < 120 && AutoArmed && movingUp &&
                scrollableHeight > 0)
            {
                AutoArmed = false;
                return true;
            }
            return false;
        }

        // wheel-up while already at the top: offset can't
        // move, so OnScroll never sees intent -- this is
        // the reader asking for older explicitly
        public bool OnWheelUp(double scrollTop) =>
            scrollTop < 120 && !Beginning && !Unavailable;
    }

    // click-drag text selection rules (oz dec 16 2026
    // 21:15 cst), pure so the window's hit-testing stays
    // dumb: under the threshold it is a click (mention /
    // link / ansi / list selection), past it a drag
    // selects and the click is suppressed.
    public static class IrcTextSelection
    {
        public const double DragThresholdPx = 4;

        public static bool IsDrag(double dx, double dy) =>
            Math.Abs(dx) > DragThresholdPx ||
            Math.Abs(dy) > DragThresholdPx;

        // selected rows copy as lines; blank rows at the
        // edges (drag started/ended in a gap) drop out
        public static string JoinRows(
            IEnumerable<string> rows)
        {
            var list = rows.ToList();
            while (list.Count > 0 &&
                   list[0].Trim() == "")
                list.RemoveAt(0);
            while (list.Count > 0 &&
                   list[list.Count - 1].Trim() == "")
                list.RemoveAt(list.Count - 1);
            return string.Join("\n", list);
        }
    }
}
