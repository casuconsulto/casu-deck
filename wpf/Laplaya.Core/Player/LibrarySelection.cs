using System.Collections.Generic;

namespace Laplaya.Core.Player
{
    // library multi-select (oz dec 18 2026 14:51 cst):
    // shift range / ctrl toggle in the library track
    // list, same as queue. actions act on the selection
    // in DISPLAY order (the order oz sees), never in
    // click order -- wpf SelectedItems order is not
    // display order for ctrl-clicks.
    public static class LibrarySelection
    {
        public static List<Track> Ordered(
            IEnumerable<Track> displayed,
            IEnumerable<Track> selected)
        {
            var ids = new HashSet<string>();
            foreach (var t in selected)
                if (t != null && t.Id != "") ids.Add(t.Id);
            var out_ = new List<Track>();
            var seen = new HashSet<string>();
            foreach (var t in displayed)
                if (t != null && ids.Contains(t.Id) &&
                    seen.Add(t.Id))
                    out_.Add(t);
            return out_;
        }

        public static string PlayLabel(int n) =>
            n <= 1 ? "play track" : "play " + n + " tracks";
        public static string QueueNextLabel(int n) =>
            n <= 1 ? "queue next" : "queue " + n + " next";
        public static string QueueLastLabel(int n) =>
            n <= 1 ? "queue last" : "queue " + n + " last";
        public static string CastLabel(int n) =>
            n <= 1 ? "cast to tv 📺"
                : "cast " + n + " tracks to tv 📺";
        public static string RemoveLabel(int n) =>
            n <= 1 ? "remove from queue"
                : "remove " + n + " from queue";
    }
}
