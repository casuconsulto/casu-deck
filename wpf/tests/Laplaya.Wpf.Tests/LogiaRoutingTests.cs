using System;
using CasuDeck.Contracts;
using CasuDeck.LaLogia;
using LaplayaWpf.Services;
using Xunit;
namespace Laplaya.Wpf.Tests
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

        // step 6 seam parity: provider decision,
        // shell absence fallback, and crash
        // envelope transcription agree with the
        // module-owned rules
        [Fact]
        public void ProviderAndShellSeamAgree()
        {
            var provider =
                new LogiaRoutingProvider();
            var ask = new LogiaErrorToastRequest
            {
                Scope = "module-error",
                Module = "la.parity",
                Message = "boom parity",
                Floor = "error",
                SuppressModules = "",
            };
            var provided = provider.Decide(ask);
            Assert.True(provided.Toast);
            Assert.Equal("logia:la.parity",
                provided.Route);
            Assert.False(provider.Decide(ask).Toast);
            var suppressed =
                new LogiaErrorToastRequest
                {
                    Scope = "module-error",
                    Module = "la.parity",
                    Message = "other",
                    Floor = "error",
                    SuppressModules = "la.parity",
                };
            Assert.False(
                provider.Decide(suppressed).Toast);
            var fallback = LogiaRoutingSeam
                .Decide(null,
                    new LogiaErrorToastRequest
                    {
                        Scope = "module-error",
                        Module = "la.parity-seam",
                        Message = "boom seam",
                        Floor = "error",
                        SuppressModules = "",
                    });
            Assert.True(fallback.Toast);
            Assert.Equal("logia:la.parity-seam",
                fallback.Route);
            var when = new DateTime(2027, 1, 1,
                0, 0, 0, DateTimeKind.Utc);
            Assert.Equal(
                LogiaCrashEntry.EntryJson(
                    0xC0000005, 0x1234, "x.dmp",
                    7, when, "h"),
                LogiaRoutingSeam.CrashEntryJson(
                    0xC0000005, 0x1234, "x.dmp",
                    7, when, "h"));
            Assert.Equal(
                LogiaCrashEntry.Message(
                    0xC0000005, 0x1234, null),
                LogiaRoutingSeam.CrashMessage(
                    0xC0000005, 0x1234, null));
        }
    }
}
