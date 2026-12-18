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
