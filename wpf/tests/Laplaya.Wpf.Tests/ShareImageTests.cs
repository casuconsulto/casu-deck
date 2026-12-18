using System.Collections.Generic;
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

        [Fact]
        public void RendersSlicePngAtSliceSize()
        {
            WpfTestHost.Run(() =>
            {
                var msgs = new List<IrcMessage>();
                for (int i = 0; i < 6; i++)
                    msgs.Add(new IrcMessage
                    {
                        Id = i.ToString(),
                        Type = "privmsg",
                        Nick = i % 2 == 0
                            ? "malcom" : "oz",
                        Channel = "#tcpdirect",
                        Text = "message number " + i +
                            " with enough words to " +
                            "wrap onto a second line " +
                            "of the slice card body",
                        Ts = 1797539422 + i * 60,
                    });
                var slice = ShareImageSlice.From(
                    msgs, "");
                var bmp = ShareImageRenderer
                    .RenderSlice(slice);
                Assert.Equal(ShareImageSlice.Width,
                    bmp.PixelWidth);
                Assert.Equal(slice.Height,
                    bmp.PixelHeight);
                var png = ShareImageRenderer
                    .PngBytes(bmp);
                Assert.True(png.Length > 1000);
                Assert.Equal(0x89, png[0]);
            });
        }
    }

}
