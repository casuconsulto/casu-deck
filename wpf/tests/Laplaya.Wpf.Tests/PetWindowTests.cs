using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using CasuDeck.Contracts;
using CasuDeck.LaPet;
using Laplaya.Core;
using Laplaya.Core.Hub;
using CasuDeck.LaPet;
using LaplayaWpf.Hub;
using System.Windows.Controls;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.pet overlay contract: transparent, topmost
    // (explicit exception), never activates, no
    // taskbar entry. topmost-drop inclusion during the
    // passkey ceremony is by enumeration of
    // Application.Current.Windows (UiThreadTests pins
    // the mechanism); a shown pet window is in that
    // enumeration like every other deck window.
    public sealed class PetWindowTests
    {
        // tier 2: pet windows live in the la.pet module
        // assembly and take the host context, not shell
        // services. fake context records registrations
        // (shell topmost/ceremony/fullscreen tracking).
        private sealed class FakeHost :
            IModuleHostContext
        {
            public string ModuleId => "la.pet";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => "";
            public List<string> Registered { get; } =
                new List<string>();
            public Dictionary<string, string> PetIni
                { get; } = new Dictionary<string, string>();
            public List<string> Logs { get; } =
                new List<string>();
            public Action<KeycapEvent>? KeycapCallback;
            public Action<bool>? CeremonyCallback;
            public int KeycapSubscriptions;
            public bool Ceremony;
            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) { }
            public string? GetIniValue(string section,
                string key) => null;
            public IReadOnlyDictionary<string, string>
                GetIniSection(string section) =>
                section == "pet"
                    ? PetIni
                    : new Dictionary<string, string>();
            public Task SetIniValuesAsync(
                IReadOnlyList<ModuleIniWrite> writes) =>
                Task.CompletedTask;
            public IModuleWindowHandle RegisterWindow(
                object window,
                ModuleWindowDescriptor descriptor,
                Action<bool>? onFullscreenChanged = null)
            {
                Registered.Add(descriptor.Key);
                // shell applies the topmost ask
                if (window is Window w)
                    w.Topmost = descriptor.DefaultPinned;
                return new DeadHandle(descriptor.Key);
            }
            public void RequestOptions(string focusGroup)
                { }
            public void RequestPalette(string mode)
                { }
            public IDisposable SubscribeAudio(
                Action<CasuDeck.Contracts.AudioBandsFrame> cb) =>
                new NoopDisposable();
            public bool CeremonyActive => Ceremony;
            public IDisposable SubscribeKeycaps(
                Action<KeycapEvent> cb,
                Action<bool> ceremony)
            {
                KeycapCallback = cb;
                CeremonyCallback = ceremony;
                KeycapSubscriptions++;
                return new NoopDisposable();
            }
            private sealed class NoopDisposable :
                IDisposable
            {
                public void Dispose() { }
            }
            public void ShowInfo(string message) { }
            public void ShowError(string message) { }
            private sealed class DeadHandle :
                IModuleWindowHandle
            {
                public DeadHandle(string key) => Key = key;
                public string Key { get; }
                public bool IsFullscreenHidden => false;
                public void SetPinned(bool pinned) { }
                public void Dispose() { }
            }
        }

        [Fact]
        public void PetVersionIsItsOwnArtifactHistory()
        {
            // oz ruling dec 19 2026: la.pet is not on the
            // deck build. version is its own semver epoch
            // 0.4.<pet-input-commit-count> stamped
            // +build.<n>.<input-sha> by ci (dev builds read
            // the 0.4.0 default), never a deck snapshot.
            var version = new PetModule().Version;
            Assert.StartsWith("0.4.", version);
            Assert.DoesNotContain("snapshot", version);
        }

        [Fact]
        public void OverlayDefaults()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var win = new PetWindow(host);
                Assert.Contains("pet", host.Registered);
                try
                {
                    Assert.True(win.Topmost);
                    Assert.False(win.ShowActivated);
                    Assert.False(win.ShowInTaskbar);
                    Assert.True(win.AllowsTransparency);
                    Assert.Equal(WindowStyle.None,
                        win.WindowStyle);
                    Assert.False(win.Focusable);
                    win.Show();
                    // alt-tab hidden (oz dec 25
                    // 2026): explicit toolwindow
                    Assert.True(
                        win.ToolWindowStyleApplied);
                    var enumerated = false;
                    foreach (Window w in
                        Application.Current.Windows)
                        if (ReferenceEquals(w, win))
                            enumerated = true;
                    Assert.True(enumerated);
                }
                finally { win.ClosePet(); }
            });
        }

        // pass clicks count + land underneath
        // (oz dec 25 2026): click-through style on
        // the body, observer hook installed only
        // while on + visible, gone when off/closed.
        [Fact]
        public void PassClickHookFollowsClickThrough()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var win = new PetWindow(host);
                try
                {
                    win.Show();
                    Assert.False(
                        win.PassClickHookInstalled);
                    var settings = win.Settings.Clone();
                    settings.ClickThrough = true;
                    win.ApplySettings(settings);
                    Assert.True(
                        win.ClickThroughStyleApplied);
                    Assert.True(
                        win.PassClickHookInstalled);
                    Assert.True(
                        win.ToolWindowStyleApplied);
                    settings = win.Settings.Clone();
                    settings.ClickThrough = false;
                    win.ApplySettings(settings);
                    Assert.False(
                        win.ClickThroughStyleApplied);
                    Assert.False(
                        win.PassClickHookInstalled);
                }
                finally { win.ClosePet(); }
                Assert.False(
                    win.PassClickHookInstalled);
            });
        }

        // oz dec 30 2026 click passthrough: glyph
        // pixels outside the hit ellipse ate clicks
        // (per-pixel alpha). WM_NCHITTEST must answer
        // HTTRANSPARENT outside the ellipse and
        // HTCLIENT inside it, body + mirror + toy;
        // toy mirror carries WS_EX_TRANSPARENT.
        [System.Runtime.InteropServices.DllImport(
            "user32.dll")]
        private static extern IntPtr SendMessage(
            IntPtr hwnd, int msg, IntPtr wParam,
            IntPtr lParam);

        private static int NcHitTest(Window win,
            double dipX, double dipY)
        {
            var screen = win.PointToScreen(
                new Point(dipX, dipY));
            var lParam = new IntPtr(
                ((int)screen.Y << 16) |
                ((int)screen.X & 0xFFFF));
            var hwnd = new System.Windows.Interop
                .WindowInteropHelper(win).Handle;
            return SendMessage(hwnd,
                PetPassThrough.WmNcHitTest,
                IntPtr.Zero, lParam).ToInt32();
        }

        [Fact]
        public void ClicksPassThroughOutsideHitShape()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var win = new PetWindow(host);
                var mirror = new PetMirrorWindow();
                var toy = new PetToyWindow();
                var toyMirror = new PetToyWindow
                {
                    ClickThroughMirror = true,
                    IsHitTestVisible = false,
                };
                try
                {
                    win.Show();
                    // corner of the field margin:
                    // glyphs paint here, clicks pass
                    Assert.Equal(
                        PetPassThrough.HtTransparent,
                        NcHitTest(win, 4, 4));
                    // body centre: poke/drag land
                    Assert.Equal(
                        PetPassThrough.HtClient,
                        NcHitTest(win, win.Width / 2,
                            win.Height / 2));
                    mirror.Place(400, 300,
                        win.Width, win.Height);
                    mirror.Show();
                    Assert.Equal(
                        PetPassThrough.HtTransparent,
                        NcHitTest(mirror, 4, 4));
                    toy.Place(400, 500, 64);
                    toy.Show();
                    Assert.Equal(
                        PetPassThrough.HtTransparent,
                        NcHitTest(toy, 2, 2));
                    Assert.Equal(
                        PetPassThrough.HtClient,
                        NcHitTest(toy, 32, 32));
                    toyMirror.Place(600, 500, 64);
                    toyMirror.Show();
                    Assert.True(toyMirror
                        .ClickThroughStyleApplied);
                    Assert.Equal(
                        PetPassThrough.HtTransparent,
                        NcHitTest(toyMirror, 32, 32));
                }
                finally
                {
                    win.ClosePet();
                    mirror.Close();
                    toy.Close();
                    toyMirror.Close();
                }
            });
        }

        // drag-select disambiguation (oz dec 30
        // 2026): quick drag from the body forwards
        // the press beneath for text selection;
        // click pokes; hold/alt/room grabs the cat.
        [Fact]
        public void DragGestureDecisions()
        {
            // quick drag past threshold: select
            Assert.Equal(
                PetDragDecision.ForwardSelect,
                PetDragGesture.Decide(80, 20,
                    alt: false, inRoom: false,
                    released: false));
            // still under threshold, early: pending
            Assert.Equal(
                PetDragDecision.Pending,
                PetDragGesture.Decide(80, 3,
                    alt: false, inRoom: false,
                    released: false));
            // click: poke, never lands beneath
            Assert.Equal(
                PetDragDecision.Poke,
                PetDragGesture.Decide(120, 2,
                    alt: false, inRoom: false,
                    released: true));
            // held still past hold time: scruff grab
            Assert.Equal(
                PetDragDecision.GrabCat,
                PetDragGesture.Decide(
                    PetDragGesture.HoldMs + 50, 2,
                    alt: false, inRoom: false,
                    released: false));
            // alt-drag and room drag grab at once
            Assert.Equal(
                PetDragDecision.GrabCat,
                PetDragGesture.Decide(0, 0,
                    alt: true, inRoom: false,
                    released: false));
            Assert.Equal(
                PetDragDecision.GrabCat,
                PetDragGesture.Decide(0, 0,
                    alt: false, inRoom: true,
                    released: false));
            // scruff band (top of body) grabs at
            // once, so a natural drag from the top
            // of him carries (oz jan 1 2027:
            // "why can i not drag la.pet around")
            Assert.Equal(
                PetDragDecision.GrabCat,
                PetDragGesture.Decide(0, 0,
                    alt: false, inRoom: false,
                    released: false, scruff: true));
            Assert.True(PetDragGesture.IsScruff(-1));
            Assert.True(PetDragGesture.IsScruff(
                PetDragGesture.ScruffNormalizedY));
            Assert.False(PetDragGesture.IsScruff(0));
            Assert.False(PetDragGesture.IsScruff(1));
            // hold is short + progress cue ramps
            // 0..1 across it, clamped outside
            Assert.True(PetDragGesture.HoldMs <= 200);
            Assert.Equal(0,
                PetDragGesture.HoldProgress(0));
            Assert.Equal(0.5,
                PetDragGesture.HoldProgress(
                    PetDragGesture.HoldMs / 2), 6);
            Assert.Equal(1,
                PetDragGesture.HoldProgress(
                    PetDragGesture.HoldMs * 3));
            // replay coords normalize over the
            // virtual screen, clamped at the edges
            Assert.Equal(0, PetDragForward.Normalize(
                -1920, -1920, 3840));
            Assert.Equal(65535,
                PetDragForward.Normalize(
                    1919, -1920, 3840));
            Assert.Equal(0, PetDragForward.Normalize(
                -9999, -1920, 3840));
            Assert.Equal(65535,
                PetDragForward.Normalize(
                    9999, -1920, 3840));
        }

        // slice 2 particle window: bounds-sized
        // (dec 21 2026 dnd fix: never virtual-
        // screen/monitor-covering), topmost (named
        // pet exception), click-through always
        // (WS_EX_TRANSPARENT), never activates,
        // tool window, and inside the passkey
        // ceremony topmost-drop enumeration like
        // every deck window.
        [Fact]
        public void ParticleWindowClickThroughTopmost()
        {
            WpfTestHost.Run(() =>
            {
                var win = new PetParticleWindow();
                try
                {
                    Assert.True(win.Topmost);
                    Assert.False(win.ShowActivated);
                    Assert.False(win.ShowInTaskbar);
                    Assert.True(win.AllowsTransparency);
                    Assert.False(win.Focusable);
                    Assert.False(win.IsHitTestVisible);
                    win.Show();
                    Assert.True((win.ExStyle &
                        PetParticleWindow
                            .WsExTransparent) != 0,
                        "particles never eat clicks");
                    Assert.True((win.ExStyle &
                        PetParticleWindow
                            .WsExNoActivate) != 0);
                    Assert.True((win.ExStyle &
                        PetParticleWindow
                            .WsExToolWindow) != 0);
                    var enumerated = false;
                    foreach (Window w in
                        Application.Current.Windows)
                        if (ReferenceEquals(w, win))
                            enumerated = true;
                    Assert.True(enumerated,
                        "ceremony drop includes it");
                    // bounds-sized, not the screen:
                    // a monitor-covering topmost
                    // window trips windows dnd
                    Assert.True(win.Width <
                        SystemParameters
                            .VirtualScreenWidth);
                    win.PlaceOver(new PetRect(
                        100, 100, 240, 192));
                    Assert.Equal(240, win.Width);
                    Assert.Equal(100, win.Left);
                }
                finally { win.Close(); }
            });
        }

        // toy window: grabbable body exception, same
        // topmost/ceremony contract, sized by config.
        [Fact]
        public void ToyWindowDefaults()
        {
            WpfTestHost.Run(() =>
            {
                var win = new PetToyWindow();
                try
                {
                    Assert.True(win.Topmost);
                    Assert.False(win.ShowActivated);
                    Assert.False(win.ShowInTaskbar);
                    Assert.True(win.AllowsTransparency);
                    Assert.False(win.Focusable);
                    win.Place(500, 400, 56);
                    Assert.Equal(56, win.Width);
                    Assert.Equal(472, win.Left);
                    // shrunk floor size (40% of 56) keeps
                    // the same centre; carried is a
                    // shape cue flag, off by default
                    win.Place(500, 400, 22.4);
                    Assert.Equal(22.4, win.Width, 3);
                    Assert.Equal(500,
                        win.Left + win.Width / 2, 3);
                    Assert.False(win.Canvas.Carried);
                    win.Place(500, 400, 56);
                    win.Show();
                    var enumerated = false;
                    foreach (Window w in
                        Application.Current.Windows)
                        if (ReferenceEquals(w, win))
                            enumerated = true;
                    Assert.True(enumerated);
                }
                finally { win.Close(); }
            });
        }

        // regression (oz dec 21 2026): click /
        // right-click sometimes nothing. canvas never
        // drew the spec's near-invisible body ellipse,
        // so clicks between glyphs fell through the
        // per-pixel-alpha window; right-click also
        // used a smaller radius than left. one ellipse
        // now, painted alpha-1, both buttons test it.
        [Fact]
        public void HitEllipseSharedAndPainted()
        {
            // body 150 in a 240 window (FieldSpan 1.6):
            // x offset 75 = 0.5 body -- inside the old
            // left radius, outside the old right one
            Assert.True(PetHitArea.ContainsWindowPoint(
                120 + 75, 120, 240, 240));
            Assert.True(PetHitArea.ContainsWindowPoint(
                120, 120, 240, 240));
            // corners stay click-through
            Assert.False(PetHitArea.ContainsWindowPoint(
                4, 4, 240, 240));
            Assert.False(PetHitArea.ContainsWindowPoint(
                236, 120, 240, 240));
            // dec 21 retune: tail fringe passes
            // through (0.58 body was inside the old
            // 0.64 ellipse, outside body-core 0.50)
            Assert.False(PetHitArea.ContainsWindowPoint(
                120 + 87, 120, 240, 240));
            // shrink act (scale 0.28) floors the target
            var (rx, ry) = PetHitArea.Radii(150, 0.28);
            Assert.True(rx >= 150 * 0.32);
            Assert.True(ry >= 150 * 0.29);

            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var win = new PetWindow(host);
                try
                {
                    win.ShowPet();
                    var canvas =
                        (PetCanvas)win.Content;
                    canvas.InvalidateVisual();
                    win.UpdateLayout();
                    var deadline = DateTime.UtcNow
                        .AddSeconds(5);
                    while (canvas.HitRadiusX <= 0 &&
                           DateTime.UtcNow < deadline)
                    {
                        var frame = new System.Windows
                            .Threading.DispatcherFrame();
                        win.Dispatcher.BeginInvoke(
                            System.Windows.Threading
                                .DispatcherPriority
                                .Background,
                            new Action(() =>
                                frame.Continue = false));
                        System.Windows.Threading
                            .Dispatcher.PushFrame(frame);
                        canvas.InvalidateVisual();
                    }
                    Assert.True(canvas.HitRadiusX > 0,
                        "hit ellipse painted");
                    Assert.True(PetHitArea.Contains(
                        canvas.HitCentreX,
                        canvas.HitCentreY,
                        canvas.HitCentreX,
                        canvas.HitCentreY,
                        canvas.HitRadiusX,
                        canvas.HitRadiusY));
                }
                finally { win.ClosePet(); }
            });
        }

        // regression (oz dec 21 2026): grows moving,
        // normal when stopped. float_size is
        // intentional while out, but desktop snapped
        // it at behaviour start and popped back at
        // dock. web eases both legs; so does desktop.
        [Fact]
        public void FloatScaleEasesBothLegs()
        {
            Assert.Equal(1.5, PetFloatScale.Target(
                floating: true, wantFloat: true, 150));
            // return leg: still floating, nothing wants
            // float -> target normal before dock
            Assert.Equal(1.0, PetFloatScale.Target(
                floating: true, wantFloat: false, 150));
            Assert.Equal(1.0, PetFloatScale.Target(
                floating: false, wantFloat: true, 150));

            var s = 1.0;
            var prev = s;
            for (var i = 0; i < 200 && s < 1.5; i++)
            {
                s = PetFloatScale.Step(s, 1.5, 2,
                    reducedMotion: false);
                Assert.True(s > prev && s <= 1.5,
                    "monotonic, no overshoot/pop");
                Assert.True(s - prev < 0.11,
                    "one frame never jumps the gap");
                prev = s;
            }
            Assert.Equal(1.5, s);
            // and back down the same way
            for (var i = 0; i < 200 && s > 1.0; i++)
                s = PetFloatScale.Step(s, 1.0, 2,
                    reducedMotion: false);
            Assert.Equal(1.0, s);
            // reduced motion: no size animation
            Assert.Equal(1.5, PetFloatScale.Step(
                1.0, 1.5, 2, reducedMotion: true));

            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                host.PetIni["float_size"] = "150";
                var win = new PetWindow(host);
                try
                {
                    // at home: normal size despite
                    // float_size 150
                    Assert.Equal(1.0, win.FloatScale);
                    Assert.Equal(
                        win.Settings.SizePx *
                            PetForms.FieldSpan,
                        win.Width, 3);
                    // generation swap mid-float lands
                    // at float size, no re-grow
                    win.RestoreState(500, 400,
                        floating: true, toyPlaced: false,
                        0, 0);
                    Assert.Equal(1.5, win.FloatScale);
                    Assert.Equal(
                        win.Settings.SizePx * 1.5 *
                            PetForms.FieldSpan,
                        win.Width, 3);
                }
                finally { win.ClosePet(); }
            });
        }

        // keyboard transform (oz dec 19): opt-in
        // default off = no subscription at all (shell
        // observer unregistered, no key observation);
        // opt-in on = subscribe + badge; a typing
        // burst transforms; ceremony ends it and
        // kills the badge; logs carry no key data.
        [Fact]
        public void KeyboardOptInBurstCeremony()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var win = new PetWindow(host);
                try
                {
                    win.ShowPet();
                    Assert.Equal(0,
                        host.KeycapSubscriptions);
                    Assert.False(
                        win.KeyboardIndicatorVisible);
                    Assert.False(win.Keyboard.Active);

                    // opt in at probability 100
                    var on = win.Settings.Clone();
                    on.KeyboardTransform = true;
                    on.KeyboardProbability = 100;
                    win.ApplySettings(on);
                    Assert.Equal(1,
                        host.KeycapSubscriptions);
                    Assert.True(
                        win.KeyboardIndicatorVisible);
                    Assert.NotNull(host.KeycapCallback);

                    // typing burst: 6 fresh key-downs
                    foreach (var scan in new[]
                        { 0x23, 0x16, 0x31, 0x14,
                          0x12, 0x13 })
                        host.KeycapCallback!(
                            new KeycapEvent
                            {
                                ScanCode = scan,
                                Down = true,
                            });
                    // coalesced: frame drain feeds
                    // the burst (dec 20 pause fix)
                    win.DrainKeycaps();
                    Assert.True(win.Keyboard.Active);

                    // ceremony: form ends, badge dies
                    host.Ceremony = true;
                    host.CeremonyCallback!(true);
                    Assert.False(win.Keyboard.Active);
                    Assert.False(
                        win.KeyboardIndicatorVisible);
                    host.Ceremony = false;
                    host.CeremonyCallback!(false);
                    Assert.True(
                        win.KeyboardIndicatorVisible);

                    // opt back out: reset, no badge
                    var off = win.Settings.Clone();
                    off.KeyboardTransform = false;
                    win.ApplySettings(off);
                    Assert.False(
                        win.KeyboardIndicatorVisible);
                    Assert.False(win.Keyboard.Active);

                    // no log line carries key identity
                    foreach (var line in host.Logs)
                    {
                        Assert.DoesNotContain("0x23",
                            line);
                        Assert.DoesNotContain("35",
                            line.Replace(
                                "keyboard", ""));
                    }
                }
                finally { win.ClosePet(); }
            });
        }

        // regression (oz dec 21 2026): pet
        // settings float size toasted "thread
        // owns object" -- options apply reached
        // ApplySettings on a threadpool thread
        // (ini SetAsync ConfigureAwait(false)
        // -> RefreshFromConfig ->
        // NotifyConfigChanged) and ApplySize
        // touched Width/Height. apply must
        // marshal to the ui thread from any
        // caller and still land.
        [Fact]
        public void ApplySettingsFromWorkerThread()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                var win = new PetWindow(host);
                try
                {
                    win.ShowPet();
                    var resized = win.Settings
                        .Clone();
                    resized.FloatSize = 150;
                    resized.SizePx = 200;
                    var before = win.Width;
                    var applied = Task.Run(() =>
                        win.ApplySettings(resized));
                    applied.Wait(TimeSpan
                        .FromSeconds(10));
                    Assert.True(applied
                        .IsCompletedSuccessfully,
                        "no thread-owns-object");
                    // pump the dispatcher until the
                    // marshaled apply lands
                    var deadline = DateTime.UtcNow
                        .AddSeconds(10);
                    while (win.Settings.FloatSize !=
                               150 &&
                           DateTime.UtcNow < deadline)
                    {
                        var frame = new System
                            .Windows.Threading
                            .DispatcherFrame();
                        win.Dispatcher.BeginInvoke(
                            System.Windows.Threading
                                .DispatcherPriority
                                .Background,
                            new Action(() =>
                                frame.Continue =
                                    false));
                        System.Windows.Threading
                            .Dispatcher.PushFrame(
                                frame);
                    }
                    Assert.Equal(150,
                        win.Settings.FloatSize);
                    Assert.NotEqual(before,
                        win.Width);
                }
                finally { win.ClosePet(); }
            });
        }
    }
}
