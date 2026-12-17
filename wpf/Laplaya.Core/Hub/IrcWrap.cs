using System.Text;

namespace Laplaya.Core.Hub
{
    // la.irc word wrap (oz dec 17 15:48 cst): message
    // rows split words mid-word at line ends. wpf
    // TextWrapping.Wrap treats run boundaries and long
    // tokens as break opportunities anywhere, so the
    // renderer feeds it explicit unicode line-break
    // control instead:
    // - normal words get a word joiner (U+2060) between
    //   characters: no break inside, whole word moves
    //   to the next line;
    // - long tokens (urls, hashes) get zero-width space
    //   (U+200B) break opportunities after punctuation
    //   and every ChunkChars as a fallback, word joiner
    //   elsewhere, so they break gracefully at / . - _
    //   ? & = etc instead of overflowing or splitting
    //   at an arbitrary glyph;
    // - spaces stay the primary break opportunity.
    // ansi art never passes through here: art rows are
    // NoWrap monospace, preserved exactly.
    // Strip() removes both controls so copy/selection
    // text is the original message, byte for byte.
    public static class IrcWrap
    {
        public const char WordJoiner = '\u2060';
        public const char ZeroWidthSpace = '\u200b';

        // a token this long still fits a fresh line in
        // the narrowest message column, so it never
        // needs an internal break
        public const int WholeWordMax = 32;
        // fallback break spacing inside a long token
        // with no punctuation to break at
        public const int ChunkChars = 16;

        private static bool IsBreakPunct(char c) =>
            "/\\-_.?&#=:+@%~".IndexOf(c) >= 0;

        public static string SoftBreaks(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var sb = new StringBuilder(text.Length * 2);
            int i = 0;
            while (i < text.Length)
            {
                if (char.IsWhiteSpace(text[i]))
                {
                    sb.Append(text[i++]);
                    continue;
                }
                int start = i;
                while (i < text.Length &&
                       !char.IsWhiteSpace(text[i]))
                    i++;
                AppendToken(sb, text, start, i - start);
            }
            return sb.ToString();
        }

        private static void AppendToken(
            StringBuilder sb, string text,
            int start, int length)
        {
            bool whole = length <= WholeWordMax;
            int sinceBreak = 0;
            for (int k = 0; k < length; k++)
            {
                char c = text[start + k];
                sb.Append(c);
                sinceBreak++;
                if (k == length - 1) break;
                if (!whole &&
                    (IsBreakPunct(c) ||
                     sinceBreak >= ChunkChars))
                {
                    sb.Append(ZeroWidthSpace);
                    sinceBreak = 0;
                }
                else
                {
                    sb.Append(WordJoiner);
                }
            }
        }

        public static string Strip(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (text.IndexOf(WordJoiner) < 0 &&
                text.IndexOf(ZeroWidthSpace) < 0)
                return text;
            var sb = new StringBuilder(text.Length);
            foreach (var c in text)
                if (c != WordJoiner &&
                    c != ZeroWidthSpace)
                    sb.Append(c);
            return sb.ToString();
        }
    }
}
