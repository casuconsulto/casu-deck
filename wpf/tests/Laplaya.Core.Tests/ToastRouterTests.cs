using System.Collections.Generic;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 16 23:04 cst: clicked the update-approval
    // notification toast, nothing happened. balloon-tip
    // click never arrived, and the single click slot meant
    // a newer toast could steal the target anyway. routing
    // is per-toast id now; these pin that contract.
    public sealed class ToastRouterTests
    {
        [Fact]
        public void ClickFiresOnlyThatToastsHandlerOnce()
        {
            var router = new ToastRouter();
            var fired = new List<string>();
            var (approval, _) = router.Register(
                "approval:abc:queue",
                () => fired.Add("approval"));
            var (irc, _) = router.Register(
                "irc", () => fired.Add("irc"));

            // newer toast registered after must not steal
            // the older toast's click (old single-slot bug)
            Assert.True(router.Click(approval));
            Assert.Equal(new[] { "approval" }, fired);

            // second click on the same toast: no-op
            Assert.False(router.Click(approval));
            Assert.Equal(new[] { "approval" }, fired);

            Assert.True(router.Click(irc));
            Assert.Equal(new[] { "approval", "irc" }, fired);
            Assert.Equal(0, router.Count);
        }

        [Fact]
        public void DismissedOrUnknownToastNeverFires()
        {
            var router = new ToastRouter();
            var fired = 0;
            var (id, _) = router.Register(
                "approval:xyz:card", () => fired++);
            Assert.True(router.Remove(id));
            Assert.False(router.Click(id));
            Assert.False(router.Click(9999));
            Assert.Equal(0, fired);
        }

        [Fact]
        public void CapEvictsOldestWithoutFiring()
        {
            var router = new ToastRouter(cap: 2);
            var fired = new List<string>();
            var (first, _) = router.Register(
                "a", () => fired.Add("a"));
            var (second, _) = router.Register(
                "b", () => fired.Add("b"));
            var (third, evicted) = router.Register(
                "c", () => fired.Add("c"));

            Assert.Equal(new[] { first }, evicted);
            Assert.False(router.Click(first));
            Assert.True(router.Click(second));
            Assert.True(router.Click(third));
            Assert.Equal(new[] { "b", "c" }, fired);
        }

        [Fact]
        public void RouteLabelSurvivesUntilClick()
        {
            var router = new ToastRouter();
            var (id, _) = router.Register(
                "approval:e9e1:queue", () => { });
            Assert.Equal("approval:e9e1:queue",
                router.RouteOf(id));
            Assert.True(router.Click(id));
            Assert.Equal("", router.RouteOf(id));
        }

        // oz dec 18 14:01 cst: opening irc clears pending
        // irc notifications -- exactly the aggregate
        // message toast, not share-image/approval toasts.
        [Fact]
        public void AggregateKeySelectsOnlyIrcMessages()
        {
            var router = new ToastRouter();
            var (agg, _, _, _) = router.RegisterAggregate(
                "irc", () => { }, "irc", "irc");
            var (agg2, _, updated, count) =
                router.RegisterAggregate(
                    "irc", () => { }, "irc", "irc");
            var (share, _) = router.Register(
                "irc", () => { }, "irc");
            var (approval, _) = router.Register(
                "approval:x:queue", () => { }, "approval");

            Assert.True(updated);
            Assert.Equal(agg, agg2);
            Assert.Equal(2, count);
            Assert.Equal(new[] { agg },
                router.IdsWithAggregateKey("irc"));
            Assert.Empty(router.IdsWithAggregateKey(""));
            Assert.Empty(
                router.IdsWithAggregateKey("nope"));

            // clearing settles it without firing; the
            // others remain clickable
            Assert.True(router.Remove(agg));
            Assert.Empty(router.IdsWithAggregateKey("irc"));
            Assert.True(router.Click(share));
            Assert.True(router.Click(approval));
        }
    }
}
