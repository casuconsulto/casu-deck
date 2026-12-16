using System;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // transient lifecycle guard (oz dec 16 2026 16:38-
    // 16:40 cst): deactivated-dismiss must not Close
    // during closing/opening transient; toggle state
    // consistent, next double-alt is a fresh instance;
    // open-close-open sequence.
    public sealed class TransientLifecycleTests
    {
        private static readonly DateTimeOffset T0 =
            new DateTimeOffset(2026, 12, 16, 16, 39, 0,
                TimeSpan.Zero);

        private static TransientLifecycle Opened()
        {
            var l = new TransientLifecycle();
            l.MarkShown(T0);
            l.MarkActivated();
            return l;
        }

        [Fact]
        public void DismissAfterGraceWhenActivated()
        {
            var l = Opened();
            Assert.True(l.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromSeconds(2), 0));
            // owned child windows keep it alive
            Assert.False(l.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromSeconds(2), 1));
            // hold-open (dispatch in flight)
            Assert.False(l.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromSeconds(2), 0,
                holdOpen: true));
        }

        [Fact]
        public void NoDismissDuringOpeningGrace()
        {
            var l = Opened();
            Assert.False(l.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromMilliseconds(50), 0));
            Assert.False(l.ShouldDismissOnDeactivate(
                T0 + TransientLifecycle.OpeningGrace -
                TimeSpan.FromMilliseconds(1), 0));
        }

        [Fact]
        public void NoDismissBeforeActivation()
        {
            var l = new TransientLifecycle();
            l.MarkShown(T0);
            Assert.False(l.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromSeconds(5), 0));
        }

        [Fact]
        public void NoDismissWhileClosingOrClosed()
        {
            // the 16:39:57 crash: Deactivated during
            // InternalClose called Close() again
            var l = Opened();
            l.MarkClosing();
            Assert.False(l.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromSeconds(5), 0));
            Assert.False(l.CanShow);
            l.MarkClosed();
            Assert.False(l.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromSeconds(5), 0));
            Assert.False(l.CanShow);
        }

        [Fact]
        public void CloseIsIdempotent()
        {
            var l = Opened();
            Assert.True(l.TryBeginClose());
            Assert.False(l.TryBeginClose());
            l.MarkClosed();
            Assert.False(l.TryBeginClose());
        }

        [Fact]
        public void OpenCloseOpenFreshInstance()
        {
            // first open: focus/dismiss lifecycle normal
            var first = Opened();
            Assert.True(first.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromSeconds(1), 0));
            Assert.True(first.TryBeginClose());
            first.MarkClosed();
            // reopen is a fresh instance with clean state:
            // can show, grace applies again, activation
            // required again
            var second = new TransientLifecycle();
            Assert.True(second.CanShow);
            second.MarkShown(T0 + TimeSpan.FromSeconds(3));
            Assert.False(second.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromSeconds(9), 0));
            second.MarkActivated();
            Assert.False(second.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromSeconds(3) +
                TimeSpan.FromMilliseconds(100), 0));
            Assert.True(second.ShouldDismissOnDeactivate(
                T0 + TimeSpan.FromSeconds(4), 0));
        }
    }
}
