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
}
