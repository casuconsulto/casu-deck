using System;

namespace Laplaya.Core.Hub
{
    // transient window lifecycle guard (oz dec 16 2026
    // 16:38-16:40 cst): prompt/palette deactivated-dismiss
    // raced window closing -- Deactivated fired during
    // InternalClose and the handler called Close() again
    // ("Cannot set Visibility/Show while Window is
    // closing", PromptWindow ctor handler), and a
    // deactivation inside the opening transient could
    // dismiss a window that had not settled. pure state
    // machine so the sequence is testable: a fresh
    // instance per open (toggle recreates), dismiss only
    // after real activation + opening grace, never while
    // closing/closed, close idempotent.
    public sealed class TransientLifecycle
    {
        public static readonly TimeSpan OpeningGrace =
            TimeSpan.FromMilliseconds(350);

        public DateTimeOffset ShownAt { get; private set; }
        public bool EverActivated { get; private set; }
        public bool Closing { get; private set; }
        public bool Closed { get; private set; }

        public void MarkShown(DateTimeOffset now) =>
            ShownAt = now;

        public void MarkActivated() => EverActivated = true;

        public void MarkClosing() => Closing = true;

        public void MarkClosed()
        {
            Closing = true;
            Closed = true;
        }

        // click-outside dismiss decision on Deactivated
        public bool ShouldDismissOnDeactivate(
            DateTimeOffset now, int ownedWindows,
            bool holdOpen = false) =>
            EverActivated && !Closing && !Closed &&
            ownedWindows == 0 && !holdOpen &&
            ShownAt != default &&
            now - ShownAt >= OpeningGrace;

        // idempotent close: second Close() while closing
        // is the crash; callers ask first
        public bool TryBeginClose()
        {
            if (Closing || Closed) return false;
            Closing = true;
            return true;
        }

        // Show/Visibility guard: a closing/closed instance
        // is never reshown; toggle recreates fresh
        public bool CanShow => !Closing && !Closed;
    }
}
