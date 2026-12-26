using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // toast durations (oz dec 17 13:52 cst): per kind,
    // persistent default, approval toasts never evicted.
    public sealed class ToastDurationTests
    {
        [Fact]
        public void PersistentByDefaultPerKindInherits()
        {
            var cfg = new AppConfig();
            Assert.Equal(0, ToastDurations.Resolve(
                cfg, "approval"));
            Assert.Equal(0, ToastDurations.Resolve(
                cfg, "irc"));
            cfg.ToastSecs = 20;
            Assert.Equal(20, ToastDurations.Resolve(
                cfg, "irc"));
            cfg.ToastIrcSecs = 5;
            cfg.ToastApprovalSecs = 0;
            Assert.Equal(5, ToastDurations.Resolve(
                cfg, "irc"));
            Assert.Equal(0, ToastDurations.Resolve(
                cfg, "approval"));
            Assert.Equal("proposal",
                ToastDurations.NormalizeKind(
                    "proposal", "approval:x:queue"));
            Assert.Equal("approval",
                ToastDurations.NormalizeKind(
                    "", "approval:x:queue"));
        }

        [Fact]
        public void ApprovalToastsNeverEvicted()
        {
            var router = new ToastRouter(cap: 2);
            var (approval, _) = router.Register(
                "approval:a:queue", () => { },
                "approval");
            router.Register("irc", () => { }, "irc");
            var (_, evicted) = router.Register(
                "screenshot", () => { }, "screenshot");
            Assert.DoesNotContain(approval, evicted);
            Assert.Equal("approval",
                router.KindOf(approval));
            Assert.Equal(new[] { approval },
                router.IdsWithRoutePrefix(
                    "approval:a:"));
            // stack of only approvals exceeds cap
            var small = new ToastRouter(cap: 1);
            small.Register("approval:1:queue",
                () => { }, "approval");
            var (_, none) = small.Register(
                "approval:2:queue", () => { },
                "approval");
            Assert.Empty(none);
            Assert.Equal(2, small.Count);
        }

        [Fact]
        public void IrcAggregatesOneDwellingApprovalsIndividual()
        {
            // oz dec 17 14:36 cst
            var router = new ToastRouter(cap: 8);
            var clicks = 0;
            var a = router.RegisterAggregate("irc",
                () => clicks += 1, "irc", "irc");
            var b = router.RegisterAggregate("irc",
                () => clicks += 10, "irc", "irc");
            var c = router.RegisterAggregate("irc",
                () => clicks += 100, "irc", "irc");
            Assert.False(a.Updated);
            Assert.True(b.Updated);
            Assert.True(c.Updated);
            Assert.Equal(a.Id, b.Id);
            Assert.Equal(3, c.Count);
            Assert.Equal(1, router.Count);
            Assert.True(router.Click(a.Id));
            Assert.Equal(100, clicks); // latest handler

            // approvals never aggregate, dwell even when
            // generic duration set
            var cfg = new AppConfig { ToastSecs = 20 };
            Assert.Equal(0, ToastDurations.Resolve(
                cfg, "approval"));
            Assert.Equal(0, ToastDurations.Resolve(
                cfg, "proposal"));
            Assert.Equal(20, ToastDurations.Resolve(
                cfg, "irc"));
            cfg.ToastApprovalSecs = 30;
            Assert.Equal(30, ToastDurations.Resolve(
                cfg, "approval"));
            var r2 = new ToastRouter(cap: 8);
            r2.Register("approval:1:queue", () => { },
                "approval");
            r2.Register("approval:2:queue", () => { },
                "approval");
            Assert.Equal(2, r2.Count);
        }

        [Fact]
        public void MaxLifetimeCapsPersistentAndLong()
        {
            // oz dec 25 2026: one cap bounds
            // any/all toasts; 0 = unlimited
            var cfg = new AppConfig();
            Assert.Equal(0, ToastDurations.Resolve(
                cfg, "irc")); // unlimited default
            cfg.ToastMaxSecs = 30;
            // persistent kinds die at the cap
            Assert.Equal(30, ToastDurations.Resolve(
                cfg, "irc"));
            Assert.Equal(30, ToastDurations.Resolve(
                cfg, "approval"));
            Assert.Equal(30, ToastDurations.Resolve(
                cfg, "error"));
            // longer resolved durations clamp,
            // shorter ones stand
            cfg.ToastSecs = 120;
            Assert.Equal(30, ToastDurations.Resolve(
                cfg, "irc"));
            cfg.ToastIrcSecs = 5;
            Assert.Equal(5, ToastDurations.Resolve(
                cfg, "irc"));
            cfg.ToastApprovalSecs = 90;
            Assert.Equal(30, ToastDurations.Resolve(
                cfg, "approval"));
            // snapshot remaining respects the cap,
            // restored persistent included
            Assert.Equal(30,
                ToastDurations.Cap(0, 30));
            Assert.Equal(30,
                ToastDurations.Cap(600, 30));
            Assert.Equal(10,
                ToastDurations.Cap(10, 30));
            Assert.Equal(0,
                ToastDurations.Cap(0, 0));
            // aggregate dwelling never extends
            // past the cap; spent cap expires
            Assert.Equal(0, ToastDurations
                .AggregateRemaining(0, 0, 999));
            Assert.Equal(20, ToastDurations
                .AggregateRemaining(0, 30, 10));
            Assert.Equal(5, ToastDurations
                .AggregateRemaining(5, 30, 10));
            Assert.Equal(1, ToastDurations
                .AggregateRemaining(0, 30, 29.5));
            Assert.Equal(-1, ToastDurations
                .AggregateRemaining(0, 30, 30));
            Assert.Equal(-1, ToastDurations
                .AggregateRemaining(5, 30, 45));
        }
    }
}
