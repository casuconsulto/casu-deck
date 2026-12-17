using Laplaya.Core.Hub;
using LaplayaWpf.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    public sealed class ShareImageRenderTests
    {
        [Fact]
        public void RendersPngAtCardSize()
        {
            WpfTestHost.Run(() =>
            {
                var card = ShareImageCard.From(
                    new IrcMessage
                    {
                        Type = "privmsg",
                        Nick = "malcom",
                        Channel = "#tcpdirect",
                        Text = "every fuck has an " +
                            "equal and opposite find",
                        Ts = 1797539422.768,
                    }, "");
                var bmp = ShareImageRenderer
                    .Render(card);
                Assert.Equal(ShareImageCard.Width,
                    bmp.PixelWidth);
                Assert.Equal(card.Height,
                    bmp.PixelHeight);
                var png = ShareImageRenderer
                    .PngBytes(bmp);
                Assert.True(png.Length > 1000);
                // png magic
                Assert.Equal(0x89, png[0]);
                Assert.Equal((byte)'P', png[1]);
            });
        }
    }

}
