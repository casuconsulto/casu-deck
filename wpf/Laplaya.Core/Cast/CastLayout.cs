using System;
using System.Collections.Generic;

namespace Laplaya.Core.Cast
{
    // custom cast ui definition (oz dec 18): [cast]
    // layout is an opt-in, ordered element list for the
    // cast popout. empty/absent = every element in the
    // default order. naming elements opts into exactly
    // those, in that order -- a remote-only or
    // finder-only popout is one ini line. app launcher
    // + hdmi input are dropdowns at the bottom (oz dec
    // 18 13:51 cst), after remote/volume in default order. unknown names
    // are dropped, duplicates collapse, "pair" (tv
    // association) is always present first: a cast
    // window that cannot associate is the dec 18 bug.
    public static class CastLayout
    {
        // oz dec 18 13:43 cst redesign: remote-shaped,
        // minimal text -- library songs cast from the
        // library right-click menu, current song from
        // the player icon; no song/channel boxes. the
        // type-on-tv keyboard came back dec 18 14:24
        // cst ("type keyboard to tv would be useful to
        // have still"), under the remote.
        public static readonly string[] Elements =
        {
            "pair", "omnibox", "remote", "keyboard",
            "volume", "channel", "inputs",
        };

        public static IReadOnlyList<string> Parse(
            string? raw)
        {
            var known = new HashSet<string>(Elements);
            var seen = new HashSet<string>();
            var out_ = new List<string> { "pair" };
            seen.Add("pair");
            if (!string.IsNullOrWhiteSpace(raw))
            {
                foreach (var part in raw.Split(','))
                {
                    var name = part.Trim()
                        .ToLowerInvariant();
                    // pre-redesign layouts: youtube/search
                    // merge into the omnibox, text is the
                    // restored keyboard; library is gone
                    // (right-click / player icon)
                    if (name == "youtube" ||
                        name == "search") name = "omnibox";
                    if (name == "text") name = "keyboard";
                    if (known.Contains(name) &&
                        seen.Add(name))
                        out_.Add(name);
                }
                if (out_.Count > 1) return out_;
            }
            foreach (var e in Elements)
                if (seen.Add(e)) out_.Add(e);
            return out_;
        }
    }
}
