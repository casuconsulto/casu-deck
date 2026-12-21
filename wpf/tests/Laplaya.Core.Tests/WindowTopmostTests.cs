using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    public sealed class WindowTopmostTests
    {
        [Theory]
        [InlineData("irc")]
        [InlineData("prompt")]
        [InlineData("palette")]
        [InlineData("cast")]
        [InlineData("pet")]
        public void TransientSurfacesDefaultPinned(string key)
            => Assert.True(WindowTopmost.DefaultPinned(key));

        [Theory]
        [InlineData("bar")]
        [InlineData("approvals")]
        [InlineData("dialogue")]
        [InlineData("options")]
        [InlineData("search")]
        [InlineData("library")]
        [InlineData("pond")]
        [InlineData("eq")]
        [InlineData("visualizer")]
        [InlineData("logs")]
        [InlineData("audit")]
        [InlineData("cheatsheet")]
        [InlineData("screenshots")]
        [InlineData("ansi")]
        [InlineData("view")]
        [InlineData("")]
        public void EverythingElseDefaultsUnpinned(string key)
            => Assert.False(WindowTopmost.DefaultPinned(key));

        // ---- reassert state machine (oz dec 20 2026
        // 18:11 cst: pet hidden behind maximized Dia;
        // topmost was set once and never reasserted) ----

        private static WindowTopmostAction Decide(
            bool pinned = true, bool visible = true,
            bool ceremony = false, bool fullscreen = false)
            => WindowTopmost.Decide(pinned, visible,
                ceremony, fullscreen);

        [Fact]
        public void NormalPinnedVisibleReasserts()
        {
            // the behind-Dia case: pinned intent + visible
            // + nothing gating = reassert every poll, no
            // matter how it fell out of the topmost band
            Assert.Equal(WindowTopmostAction.Reassert,
                Decide());
        }

        [Theory]
        [InlineData(false, true, false, false)]
        [InlineData(true, false, false, false)]
        [InlineData(true, true, true, false)]
        [InlineData(true, true, false, true)]
        public void AnyGateSuppressesReassert(
            bool pinned, bool visible, bool ceremony,
            bool fullscreen)
            => Assert.Equal(WindowTopmostAction.None,
                Decide(pinned, visible, ceremony,
                    fullscreen));

        [Fact]
        public void CeremonySuppressesThenResumes()
        {
            // drop: no reassert over the picker, however
            // many polls run mid-ceremony (incl. a window
            // registered mid-ceremony, outside the restore
            // set); first poll after: reassert resumes
            Assert.Equal(WindowTopmostAction.None,
                Decide(ceremony: true));
            Assert.Equal(WindowTopmostAction.None,
                Decide(ceremony: true));
            Assert.Equal(WindowTopmostAction.Reassert,
                Decide(ceremony: false));
        }

        [Fact]
        public void FullscreenHideThenShowReasserts()
        {
            // true fullscreen: pet hidden (visible=false,
            // fullscreen-hidden=true), no reassert; ends:
            // module shows it, same-tick poll reasserts
            Assert.Equal(WindowTopmostAction.None,
                Decide(visible: false, fullscreen: true));
            Assert.Equal(WindowTopmostAction.None,
                Decide(fullscreen: true));
            Assert.Equal(WindowTopmostAction.Reassert,
                Decide(visible: true, fullscreen: false));
        }

        [Fact]
        public void SwapRegisterAndSetPinnedReassert()
        {
            // register/SetPinned(true) use the same
            // decision immediately: a shown pinned window
            // (new generation after swap/handoff) raises
            // at once; before Show it waits for the poll;
            // explicit unpin is intent, never reasserted
            Assert.Equal(WindowTopmostAction.Reassert,
                Decide());
            Assert.Equal(WindowTopmostAction.None,
                Decide(visible: false));
            Assert.Equal(WindowTopmostAction.Reassert,
                Decide(visible: true));
            Assert.Equal(WindowTopmostAction.None,
                Decide(pinned: false));
        }

        [Fact]
        public void ReassertNeverActivates()
        {
            // SWP_NOACTIVATE is load-bearing: reasserting
            // must not steal focus from the foreground
            // app; nomove/nosize keep geometry untouched
            Assert.Equal(0x0010u,
                WindowTopmost.SwpNoActivate);
            Assert.True((WindowTopmost.ReassertFlags &
                WindowTopmost.SwpNoActivate) != 0);
            Assert.True((WindowTopmost.ReassertFlags &
                WindowTopmost.SwpNoMove) != 0);
            Assert.True((WindowTopmost.ReassertFlags &
                WindowTopmost.SwpNoSize) != 0);
            Assert.Equal(
                WindowTopmost.SwpNoMove |
                WindowTopmost.SwpNoSize |
                WindowTopmost.SwpNoActivate,
                WindowTopmost.ReassertFlags);
        }

        // ---- fullscreen verdict: maximized is not
        // fullscreen ----

        [Fact]
        public void MaximizedCoveringMonitorIsNotFullscreen()
        {
            // the Dia case exactly: covers the monitor,
            // IsZoomed true -> not fullscreen, pet stays
            Assert.False(WindowTopmost
                .IsFullscreenForeground(
                    coversMonitor: true, maximized: true,
                    isOwnWindow: false));
        }

        [Fact]
        public void TrueFullscreenStillCounts()
        {
            // video/F11/game: covers, not maximized, not
            // ours -> fullscreen, pet hides as before
            Assert.True(WindowTopmost
                .IsFullscreenForeground(
                    coversMonitor: true, maximized: false,
                    isOwnWindow: false));
            Assert.False(WindowTopmost
                .IsFullscreenForeground(
                    coversMonitor: false, maximized: false,
                    isOwnWindow: false));
            Assert.False(WindowTopmost
                .IsFullscreenForeground(
                    coversMonitor: true, maximized: false,
                    isOwnWindow: true));
        }

        [Fact]
        public void CoversMonitorEdges()
        {
            Assert.True(WindowTopmost.CoversMonitor(
                0, 0, 1920, 1080, 0, 0, 1920, 1080));
            // fullscreen overshoot still covers
            Assert.True(WindowTopmost.CoversMonitor(
                -1, -1, 1921, 1081, 0, 0, 1920, 1080));
            // maximized-with-taskbar / windowed: short
            // on the bottom edge, not covering
            Assert.False(WindowTopmost.CoversMonitor(
                0, 0, 1920, 1040, 0, 0, 1920, 1080));
            // second monitor coordinates
            Assert.True(WindowTopmost.CoversMonitor(
                1920, 0, 3840, 1080,
                1920, 0, 3840, 1080));
            Assert.False(WindowTopmost.CoversMonitor(
                1920, 0, 3839, 1080,
                1920, 0, 3840, 1080));
        }
    }
}
