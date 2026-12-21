using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // oz dec 18 13:04 cst daemon-status json wall toast
    public class ToastTextTests
    {
        [Fact]
        public void ShortTextUntouched()
        {
            Assert.Equal("daemon up",
                ToastText.ForToast("daemon up"));
            Assert.Equal("", ToastText.ForToast(null));
        }

        [Fact]
        public void LongJsonSummarizesNotWalls()
        {
            var audit = new string('x', 4000);
            var json = "{\"build\":199,\"audit_tail\":\"" +
                audit + "\",\"holder\":{\"generation\":4}}";
            var toast = ToastText.ForToast(json);
            Assert.True(toast.Length <=
                ToastText.MaxBodyChars);
            Assert.DoesNotContain(audit, toast);
            Assert.Contains("build=199", toast);
        }

        [Fact]
        public void EmptyToastGuard()
        {
            // oz dec 21 03:45 cst: empty-message
            // TypeLoadException -> ShowError("")
            // -> persistent la.playa toast, no
            // body, lone colon bar.
            Assert.True(ToastText.IsEmptyToast(
                "la.playa", ""));
            Assert.True(ToastText.IsEmptyToast(
                "la.playa", null));
            Assert.True(ToastText.IsEmptyToast(
                ":", ""));
            Assert.True(ToastText.IsEmptyToast(
                "", "  "));
            Assert.True(ToastText.IsEmptyToast(
                "casu-deck", "·"));
            Assert.False(ToastText.IsEmptyToast(
                "la.playa", "boom"));
            Assert.False(ToastText.IsEmptyToast(
                "approval: mcp request: hub-update",
                ""));
            Assert.False(ToastText.IsEmptyToast(
                ":", "real body"));
            Assert.False(ToastText.IsMeaningful(":"));
            Assert.False(ToastText.IsMeaningful(null));
            Assert.True(ToastText.IsMeaningful("a"));
            Assert.True(ToastText.IsMeaningful("3"));
        }

        [Fact]
        public void LongPlainTextTruncatesWithPointer()
        {
            var toast = ToastText.ForToast(
                new string('y', 3000));
            Assert.True(toast.Length <=
                ToastText.MaxBodyChars);
            Assert.Contains("full text in logs", toast);
            var flash = ToastText.ForFlash(
                new string('y', 3000));
            Assert.True(flash.Length <=
                ToastText.MaxFlashChars);
        }
    }
}
