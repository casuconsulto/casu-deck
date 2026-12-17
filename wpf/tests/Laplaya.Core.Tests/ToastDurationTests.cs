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
    }
}
