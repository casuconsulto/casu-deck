using System;
using Laplaya.Core.Hub;
using Xunit;
namespace Laplaya.Core.Tests
{
    public class LogiaRoutingTests
    {
        [Fact]
        public void ErrorToastsOncePerWindow()
        {
            var d = new LogiaErrorToastDedupe(
                TimeSpan.FromSeconds(60));
            var t = DateTime.UtcNow;
            Assert.True(d.ShouldToast("la.x", "boom", t));
            Assert.False(d.ShouldToast("la.x", "boom",
                t.AddSeconds(10)));
            Assert.True(d.ShouldToast("la.y", "boom",
                t.AddSeconds(10)));
            Assert.True(d.ShouldToast("la.x", "boom",
                t.AddSeconds(61)));
            Assert.Equal("logia:la.x",
                LogiaErrorToastDedupe.RouteFor("la.x"));
        }
    }
}
