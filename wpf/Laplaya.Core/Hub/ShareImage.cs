using System;
using System.Collections.Generic;
using System.Text;

namespace Laplaya.Core.Hub
{
    // shareable image from an irc post (oz dec 17 14:31
    // cst): right-click a message -> themed png card
    // (nick, channel, timestamp, body) for facebook etc.
    // pure model/layout here; wpf renders pixels.
    public sealed class ShareImageCard
    {
        public string Nick = "";
        public string Channel = "";
        public string Timestamp = "";
        public string Body = "";
        public int NickColorSlot;
        public List<string> Lines = new List<string>();

        // facebook-friendly width; height follows lines
        public const int Width = 1200;
        public const int Pad = 64;
        public const int HeaderH = 92;
        public const int LineH = 58;
        public const int FooterH = 72;
        public const int MaxCharsPerLine = 44;

        public int Height =>
            Pad + HeaderH + Lines.Count * LineH +
            FooterH + Pad;

        public string AltText =>
            Nick + " in " + Channel + ": " + Body;

        public string FileName
        {
            get
            {
                var sb = new StringBuilder("irc-");
                foreach (var c in Nick.ToLowerInvariant())
                    sb.Append(char.IsLetterOrDigit(c)
                        ? c : '-');
                sb.Append(".png");
                return sb.ToString();
            }
        }

        public static ShareImageCard From(
            IrcMessage m, string channelFallback)
        {
            var body = m.IsChat ? m.Text
                : m.DisplayText();
            // strip irc formatting codes for the card
            body = StripCodes(body).Trim();
            var card = new ShareImageCard
            {
                Nick = m.Nick == "" ? "irc" : m.Nick,
                Channel = m.Channel != ""
                    ? m.Channel
                    : (channelFallback ?? ""),
                Timestamp = m.At.ToLocalTime()
                    .ToString("yyyy-MM-dd HH:mm"),
                Body = body,
                NickColorSlot = m.NickColorSlot,
            };
            if (card.Channel == "") card.Channel = "irc";
            card.Lines = Wrap(body, MaxCharsPerLine);
            if (card.Lines.Count == 0)
                card.Lines.Add("");
            return card;
        }

        public static string StripCodes(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\x03')
                {
                    // color: up to 2 digits [,2 digits]
                    int j = i + 1, n = 0;
                    while (j < s.Length && n < 2 &&
                           char.IsDigit(s[j])) { j++; n++; }
                    if (j < s.Length && s[j] == ',' &&
                        j + 1 < s.Length &&
                        char.IsDigit(s[j + 1]))
                    {
                        j++;
                        n = 0;
                        while (j < s.Length && n < 2 &&
                               char.IsDigit(s[j]))
                        { j++; n++; }
                    }
                    i = j - 1;
                    continue;
                }
                if (c < ' ' && c != '\n' && c != '\t')
                    continue;
                sb.Append(c);
            }
            return sb.ToString();
        }

        public static List<string> Wrap(
            string text, int maxChars)
        {
            var lines = new List<string>();
            foreach (var para in text.Split('\n'))
            {
                var words = para.Split(
                    new[] { ' ' },
                    StringSplitOptions
                        .RemoveEmptyEntries);
                if (words.Length == 0)
                {
                    lines.Add("");
                    continue;
                }
                var cur = "";
                foreach (var w in words)
                {
                    var word = w;
                    while (word.Length > maxChars)
                    {
                        if (cur != "")
                        {
                            lines.Add(cur);
                            cur = "";
                        }
                        lines.Add(word.Substring(
                            0, maxChars));
                        word = word.Substring(maxChars);
                    }
                    if (cur == "") cur = word;
                    else if (cur.Length + 1 +
                             word.Length <= maxChars)
                        cur += " " + word;
                    else
                    {
                        lines.Add(cur);
                        cur = word;
                    }
                }
                if (cur != "") lines.Add(cur);
            }
            while (lines.Count > 1 &&
                   lines[lines.Count - 1] == "")
                lines.RemoveAt(lines.Count - 1);
            return lines;
        }
    }

    // slice of messages as one image (oz dec 18 14:04
    // cst): select a range in la.irc, export the whole
    // exchange as a themed png (copy/save/upload, same
    // routes as the single-message card).
    public sealed class ShareImageSlice
    {
        public sealed class Entry
        {
            public string Time = "";
            public string Nick = "";
            public int NickColorSlot;
            public bool System;
            public List<string> Lines =
                new List<string>();
        }

        public string Channel = "";
        public string RangeText = "";
        public List<Entry> Entries = new List<Entry>();
        public bool Truncated;

        public const int Width = 1200;
        public const int Pad = 56;
        public const int HeaderH = 88;
        public const int LineH = 44;
        public const int EntryGap = 16;
        public const int FooterH = 68;
        public const int MaxCharsPerLine = 54;
        public const int MaxMessages = 100;

        public int Height
        {
            get
            {
                int h = Pad + HeaderH + FooterH + Pad;
                foreach (var e in Entries)
                    h += e.Lines.Count * LineH +
                        EntryGap;
                if (Entries.Count > 0) h -= EntryGap;
                return h;
            }
        }

        public string FileName
        {
            get
            {
                var sb = new StringBuilder("irc-");
                foreach (var c in
                    Channel.ToLowerInvariant())
                    if (char.IsLetterOrDigit(c))
                        sb.Append(c);
                if (sb.Length == 4) sb.Append("slice");
                sb.Append("-slice.png");
                return sb.ToString();
            }
        }

        public string AltText
        {
            get
            {
                var sb = new StringBuilder();
                sb.Append(Channel).Append(" slice, ")
                    .Append(Entries.Count)
                    .Append(" messages, ")
                    .Append(RangeText).Append(": ");
                foreach (var e in Entries)
                {
                    if (e.Nick != "")
                        sb.Append(e.Nick).Append(": ");
                    sb.Append(string.Join(" ",
                        e.Lines)).Append(" / ");
                }
                return sb.ToString().TrimEnd(' ', '/');
            }
        }

        // inclusive range between two messages in list
        // order, either direction; null when either end
        // is not in the list (stale anchor after reload)
        public static List<IrcMessage>? Range(
            IReadOnlyList<IrcMessage> messages,
            IrcMessage a, IrcMessage b)
        {
            int ia = IndexOf(messages, a);
            int ib = IndexOf(messages, b);
            if (ia < 0 || ib < 0) return null;
            if (ia > ib) { int t = ia; ia = ib; ib = t; }
            var outp = new List<IrcMessage>();
            for (int i = ia; i <= ib; i++)
                if (messages[i].IsDisplayable)
                    outp.Add(messages[i]);
            return outp;
        }

        private static int IndexOf(
            IReadOnlyList<IrcMessage> messages,
            IrcMessage target)
        {
            for (int i = 0; i < messages.Count; i++)
            {
                if (ReferenceEquals(messages[i], target))
                    return i;
                if (target.Id != "" &&
                    messages[i].Id == target.Id)
                    return i;
            }
            return -1;
        }

        public static ShareImageSlice From(
            IReadOnlyList<IrcMessage> messages,
            string channelFallback)
        {
            var slice = new ShareImageSlice();
            var msgs = new List<IrcMessage>();
            foreach (var m in messages)
                if (m.IsDisplayable) msgs.Add(m);
            if (msgs.Count > MaxMessages)
            {
                slice.Truncated = true;
                msgs = msgs.GetRange(0, MaxMessages);
            }
            foreach (var m in msgs)
            {
                if (slice.Channel == "" &&
                    m.Channel != "")
                    slice.Channel = m.Channel;
                var body = m.Type == "action"
                    ? "* " + m.Nick + " " + m.Text
                    : m.IsChat ? m.Text
                    : m.DisplayText();
                body = ShareImageCard.StripCodes(body)
                    .Trim();
                var entry = new Entry
                {
                    Time = m.TimeText,
                    Nick = m.IsChat &&
                        m.Type != "action" ? m.Nick : "",
                    NickColorSlot = m.NickColorSlot,
                    System = !m.IsChat,
                    Lines = ShareImageCard.Wrap(
                        body, MaxCharsPerLine),
                };
                if (entry.Lines.Count == 0)
                    entry.Lines.Add("");
                slice.Entries.Add(entry);
            }
            if (slice.Channel == "")
                slice.Channel =
                    string.IsNullOrEmpty(channelFallback)
                        ? "irc" : channelFallback;
            if (msgs.Count > 0)
            {
                var first = msgs[0].At.ToLocalTime();
                var last = msgs[msgs.Count - 1].At
                    .ToLocalTime();
                slice.RangeText =
                    first.ToString("yyyy-MM-dd HH:mm") +
                    " – " +
                    (first.Date == last.Date
                        ? last.ToString("HH:mm")
                        : last.ToString(
                            "yyyy-MM-dd HH:mm"));
            }
            return slice;
        }
    }
}
