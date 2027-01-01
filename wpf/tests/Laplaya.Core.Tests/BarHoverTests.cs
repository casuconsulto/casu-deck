using Laplaya.Core;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // hover follows full visual bounds (oz jan 1
    // 2027: below a certain button hover died).
    public sealed class BarHoverTests
    {
        // right strip: x 1832..1920, y 200..840
        private static readonly RectD Bar =
            new RectD(1832, 200, 88, 640);

        [Theory]
        [InlineData(1876, 220)]   // near top button
        [InlineData(1876, 820)]   // below last button
        [InlineData(1832, 840)]   // corner, inclusive
        [InlineData(1920, 200)]   // flush edge pixel
        public void InsideFullBoundsHovers(
            double x, double y) =>
            Assert.True(BarHover.Contains(Bar, x, y));

        [Theory]
        [InlineData(1831, 500)]
        [InlineData(1876, 199)]
        [InlineData(1876, 841)]
        [InlineData(100, 500)]
        public void OutsideBoundsDoesNotHover(
            double x, double y) =>
            Assert.False(BarHover.Contains(Bar, x, y));

        [Fact]
        public void EmptyBarNeverHovers() =>
            Assert.False(BarHover.Contains(
                new RectD(0, 0, 0, 0), 0, 0));
    }
}
