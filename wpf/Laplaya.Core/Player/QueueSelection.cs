using System.Collections.Generic;

namespace Laplaya.Core
{
    // queue multi-select delete (oz dec 17 2026 14:05 cst:
    // "in the queue maybe shift or ctrl click to select
    // multiple, and delete removes"). selection itself is
    // the listbox's extended mode (shift range / ctrl
    // toggle, native); this is the pure decision layer:
    // which selected indices actually get removed. the
    // currently playing track is protected -- a bulk
    // delete that sweeps over it must not kill playback;
    // it stays selected-but-kept and the status line says
    // so. a paused/stopped current track is removable
    // like any other row. daemon enforces the same rule
    // server-side for queue-remove-many.
    public static class QueueSelection
    {
        public sealed class Plan
        {
            public List<int> Remove = new List<int>();
            public bool KeptCurrentPlaying;
        }

        public static Plan Decide(
            IEnumerable<int> selectedIndices,
            int currentIndex, bool isPlaying)
        {
            var plan = new Plan();
            var seen = new HashSet<int>();
            foreach (var i in selectedIndices)
            {
                if (i < 0 || !seen.Add(i)) continue;
                if (isPlaying && i == currentIndex)
                {
                    plan.KeptCurrentPlaying = true;
                    continue;
                }
                plan.Remove.Add(i);
            }
            plan.Remove.Sort();
            return plan;
        }

        public static string RemoveLabel(int selectedCount) =>
            selectedCount <= 1
                ? "remove selected"
                : "remove " + selectedCount + " selected";

        public static string RemovedMessage(
            int removedCount, bool keptCurrentPlaying)
        {
            string msg = removedCount == 1
                ? "removed 1 track from queue"
                : "removed " + removedCount +
                  " tracks from queue";
            if (keptCurrentPlaying)
                msg += " (kept current playing track)";
            return msg;
        }
    }
}
