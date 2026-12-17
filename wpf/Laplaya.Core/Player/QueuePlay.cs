namespace Laplaya.Core
{
    // queue row play decision (oz dec 17 2026 13:56 cst:
    // "double clicking a playing track in the queue should
    // resume the track not queue it as a new one"). the
    // current row is never re-queued/restarted: paused
    // resumes in place, already-playing is a no-op. a
    // stopped current track (explicit stop / ended) plays
    // from the top like any other row. daemon enforces the
    // same rule for queue-play; this is the deck-side label
    // + command choice so the status line tells the truth.
    public enum QueuePlayAction
    {
        PlayIndex,
        Resume,
        AlreadyPlaying,
    }

    public static class QueuePlay
    {
        public static QueuePlayAction Decide(
            int rowIndex, int currentIndex,
            bool isPlaying, string state)
        {
            if (rowIndex < 0 || rowIndex != currentIndex)
                return QueuePlayAction.PlayIndex;
            if (state == "stopped" || state == "empty")
                return QueuePlayAction.PlayIndex;
            return isPlaying
                ? QueuePlayAction.AlreadyPlaying
                : QueuePlayAction.Resume;
        }
    }
}
