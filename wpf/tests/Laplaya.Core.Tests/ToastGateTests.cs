using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // fullscreen/dnd toast gate + alt-tab chrome
    // bits + approvals vanish (oz dec 25 2026).
    public sealed class ToastGateTests
    {
        [Theory]
        [InlineData("info", "info")]
        [InlineData("irc", "irc:tcpdirect")]
        [InlineData("screenshot", "screenshot:x")]
        public void NonUrgentQueuesInFullscreen(
            string kind, string route)
        {
            Assert.True(ToastGate.ShouldQueue(
                kind, route, fullscreenForeground: true,
                ToastGate.QunsAcceptsNotifications));
        }

        [Theory]
        [InlineData("approval", "approval:x:queue")]
        [InlineData("proposal", "approval:y:card")]
        [InlineData("error", "error")]
        public void UrgentNeverQueues(
            string kind, string route)
        {
            Assert.False(ToastGate.ShouldQueue(
                kind, route, fullscreenForeground: true,
                ToastGate.QunsRunningD3dFullScreen));
            Assert.False(ToastGate.ShouldQueue(
                kind, route, fullscreenForeground: false,
                ToastGate.QunsQuietTime));
        }

        [Theory]
        [InlineData(ToastGate.QunsBusy)]
        [InlineData(ToastGate.QunsRunningD3dFullScreen)]
        [InlineData(ToastGate.QunsPresentationMode)]
        [InlineData(ToastGate.QunsQuietTime)]
        [InlineData(ToastGate.QunsApp)]
        public void DndStatesQueue(int state)
        {
            Assert.True(ToastGate.ShouldQueue(
                "info", "info", false, state));
        }

        [Theory]
        [InlineData(ToastGate.QunsAcceptsNotifications)]
        [InlineData(ToastGate.QunsNotPresent)]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(99)]
        public void OpenAndUnknownFailOpen(int state)
        {
            Assert.False(ToastGate.ShouldQueue(
                "info", "info", false, state));
        }

        [Fact]
        public void DisabledGateShowsEverything()
        {
            Assert.False(ToastGate.ShouldQueue(
                "irc", "irc:x", true,
                ToastGate.QunsBusy, enabled: false));
        }

        [Fact]
        public void ToolWindowBitsSetAndAppWindowCleared()
        {
            var style = WindowChromeStyle.ToolWindow(
                WindowChromeStyle.WsExAppWindow |
                WindowChromeStyle.WsExTransparent);
            Assert.True(
                WindowChromeStyle.IsToolWindow(style));
            // unrelated bits survive
            Assert.NotEqual(0, style &
                WindowChromeStyle.WsExTransparent);
            Assert.False(WindowChromeStyle.IsToolWindow(
                WindowChromeStyle.WsExAppWindow));
        }

        [Fact]
        public void ApprovalsVanishOnlyOnEmptying()
        {
            // pending emptied under the pending tab
            Assert.True(ApprovalsQueue.ShouldVanish(
                queueVisible: true,
                historyShowing: false,
                previousPending: 2, pending: 0));
            // opened empty by hand: stays
            Assert.False(ApprovalsQueue.ShouldVanish(
                true, false, 0, 0));
            // history lookback: stays
            Assert.False(ApprovalsQueue.ShouldVanish(
                true, true, 2, 0));
            // still pending / already hidden: stays
            Assert.False(ApprovalsQueue.ShouldVanish(
                true, false, 2, 1));
            Assert.False(ApprovalsQueue.ShouldVanish(
                false, false, 2, 0));
        }
    }
}
