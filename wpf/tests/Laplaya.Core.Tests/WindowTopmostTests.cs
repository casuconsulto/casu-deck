using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    public sealed class WindowTopmostTests
    {
        [Theory]
        [InlineData("irc")]
        [InlineData("prompt")]
        [InlineData("palette")]
        public void TransientSurfacesDefaultPinned(string key)
            => Assert.True(WindowTopmost.DefaultPinned(key));

        [Theory]
        [InlineData("bar")]
        [InlineData("approvals")]
        [InlineData("dialogue")]
        [InlineData("options")]
        [InlineData("search")]
        [InlineData("library")]
        [InlineData("pond")]
        [InlineData("eq")]
        [InlineData("visualizer")]
        [InlineData("logs")]
        [InlineData("audit")]
        [InlineData("cheatsheet")]
        [InlineData("screenshots")]
        [InlineData("ansi")]
        [InlineData("view")]
        [InlineData("cast")]
        [InlineData("")]
        public void EverythingElseDefaultsUnpinned(string key)
            => Assert.False(WindowTopmost.DefaultPinned(key));
    }
}
