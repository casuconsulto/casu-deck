using System;
using System.Windows.Media;
using Laplaya.Core.Hub;

namespace CasuDeck.LaIrc
{
    // composer font chain -> FontFamily (extracted
    // with la.irc dec 20 2026): bundled families
    // resolve from the shell Fonts/ pack folder via
    // the application pack uri, system entries pass
    // through (core DeckFonts owns chain parsing).
    internal static class IrcFonts
    {
        public static FontFamily Family(string? chain,
            string defaultChain)
        {
            var source = DeckFonts.ResolveSource(chain,
                defaultChain);
            try
            {
                return new FontFamily(
                    new Uri("pack://application:,,,/"),
                    source);
            }
            catch
            {
                return new FontFamily(source);
            }
        }
    }
}
