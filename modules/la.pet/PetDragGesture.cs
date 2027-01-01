using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace CasuDeck.LaPet
{
    // drag-select disambiguation (oz dec 30 2026
    // 23:11 cst: overlay passthrough "fine how it
    // is" but "i definitely can't start a
    // click+drag to select if he is over text").
    //
    // a left-down on the body is ambiguous: poke,
    // carry-the-cat, or the start of a text
    // selection in the app beneath. decision:
    // - quick release, no real movement: poke
    //   (unchanged; click never lands beneath).
    // - movement past threshold before the hold
    //   time: the user is drag-selecting. the
    //   original mouse-down is replayed to the
    //   app beneath at the original point, then
    //   the cursor is replayed to its current
    //   point, so selection starts exactly where
    //   the press started (PetDragForward).
    // - held still for HoldMs, then dragged:
    //   grab the cat by the scruff (carry home).
    //   the hold shows progress (squash ramp +
    //   cursor) so the gesture teaches itself;
    //   oz jan 1 2027 could not drag him at all:
    //   a natural quick drag forwarded as select
    //   and the 300ms still-hold was invisible.
    // - press on the scruff (top of the body
    //   ellipse): grab immediately, drag at once.
    // - alt+left-drag: grab immediately.
    // - inside the room terrarium: grab
    //   immediately (nothing beneath to select).
    //
    // tradeoff, named: a very slow drag-select
    // that stays under the threshold for HoldMs
    // reads as a hold and grabs the cat instead.
    // synthesis limits, named: SendInput input is
    // flagged injected -- normal text selection
    // accepts it; elevated (UIPI) windows and
    // apps that reject injected input will not
    // see the replayed press. there is no
    // non-synthetic route that keeps both
    // "click on cat does not land beneath" and
    // "drag from cat selects from the press
    // point": the press must be withheld until
    // intent is known, then delivered.
    public enum PetDragDecision
    {
        Pending,
        Poke,
        GrabCat,
        ForwardSelect,
    }

    public static class PetDragGesture
    {
        // 180ms: long enough that a drag-select
        // press-and-move beats it, short enough
        // that press-pause-drag feels like one
        // gesture. threshold 12dip gives the hold
        // slack; the forwarded press replays from
        // the original point, so selection loses
        // nothing to the wider threshold.
        public const double HoldMs = 180;
        public const double ThresholdDip = 12;

        // scruff band: top of the hit ellipse,
        // normalized y at or above this grabs
        // immediately. tradeoff, named: a
        // drag-select starting on the top of him
        // carries the cat instead; the rest of
        // the body still forwards.
        public const double ScruffNormalizedY = -0.3;

        public static bool IsScruff(
            double normalizedY) =>
            normalizedY <= ScruffNormalizedY;

        // 0..1 hold progress for the visible cue.
        public static double HoldProgress(
            double elapsedMs) =>
            Math.Max(0, Math.Min(1,
                elapsedMs / HoldMs));

        public static PetDragDecision Decide(
            double elapsedMs, double movedDip,
            bool alt, bool inRoom, bool released,
            bool scruff = false)
        {
            if (inRoom || alt || scruff)
                return PetDragDecision.GrabCat;
            if (released)
                return PetDragDecision.Poke;
            if (elapsedMs >= HoldMs)
                return PetDragDecision.GrabCat;
            if (movedDip > ThresholdDip)
                return PetDragDecision.ForwardSelect;
            return PetDragDecision.Pending;
        }
    }

    // replay a withheld left-press to the window
    // beneath the pet. while Forwarding, every
    // pet window answers HTTRANSPARENT
    // (PetPassThrough), so the synthesized press
    // cannot land on body/mirror/toy. the flag
    // clears when the physical button comes up
    // (the app beneath owns capture by then and
    // receives the real release), with a hard
    // timeout so a missed release cannot leave
    // the pet permanently click-transparent.
    public static class PetDragForward
    {
        public static bool Forwarding { get; private set; }

        private static DispatcherTimer? _poll;
        private static DateTime _until;

        // startPx/currentPx: physical screen px.
        // returns false when SendInput delivered
        // nothing (blocked); caller logs, pet is
        // simply not dragged and no selection
        // starts -- never a stuck capture.
        public static bool Forward(
            Point startPx, Point currentPx)
        {
            Forwarding = true;
            var inputs = new[]
            {
                Move(startPx),
                Button(leftDown: true),
                Move(currentPx),
            };
            var sent = SendInput((uint)inputs.Length,
                inputs, Marshal.SizeOf<Input>());
            if (sent == 0)
            {
                Forwarding = false;
                return false;
            }
            _until = DateTime.UtcNow.AddSeconds(60);
            _poll ??= new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(50),
            };
            _poll.Tick -= OnPoll;
            _poll.Tick += OnPoll;
            _poll.Start();
            return true;
        }

        private static void OnPoll(
            object? sender, EventArgs e)
        {
            var down = (GetAsyncKeyState(0x01)
                & 0x8000) != 0;
            if (down && DateTime.UtcNow < _until)
                return;
            Forwarding = false;
            _poll?.Stop();
        }

        // absolute coords normalize over the
        // virtual screen, 0..65535.
        public static int Normalize(
            double px, double virtualOrigin,
            double virtualSize)
        {
            if (virtualSize <= 1) return 0;
            var t = (px - virtualOrigin) /
                (virtualSize - 1);
            t = Math.Max(0, Math.Min(1, t));
            return (int)Math.Round(t * 65535);
        }

        private static Input Move(Point px)
        {
            var left = GetSystemMetrics(76); // SM_XVIRTUALSCREEN
            var top = GetSystemMetrics(77); // SM_YVIRTUALSCREEN
            var width = GetSystemMetrics(78); // SM_CXVIRTUALSCREEN
            var height = GetSystemMetrics(79); // SM_CYVIRTUALSCREEN
            return new Input
            {
                Type = 0, // INPUT_MOUSE
                Mouse = new MouseInput
                {
                    Dx = Normalize(px.X, left, width),
                    Dy = Normalize(px.Y, top, height),
                    Flags = 0x0001 // MOVE
                        | 0x8000 // ABSOLUTE
                        | 0x4000, // VIRTUALDESK
                },
            };
        }

        private static Input Button(bool leftDown) =>
            new()
            {
                Type = 0,
                Mouse = new MouseInput
                {
                    Flags = leftDown
                        ? 0x0002u // LEFTDOWN
                        : 0x0004u, // LEFTUP
                },
            };

        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            public uint Type;
            public MouseInput Mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            public int Dx;
            public int Dy;
            public uint MouseData;
            public uint Flags;
            public uint Time;
            public IntPtr ExtraInfo;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(
            uint count, Input[] inputs, int size);
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(
            int index);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(
            int vKey);
    }
}
