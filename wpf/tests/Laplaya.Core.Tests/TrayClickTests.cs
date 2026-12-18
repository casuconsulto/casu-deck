using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Core.Tests
{
    // tray icon click (oz dec 18 13:45 cst): single left
    // click toggles show/hide; right click is the menu.
    public class TrayClickTests
    {
        [Fact]
        public void LeftClickTogglesBar()
        {
            Assert.True(
                TrayClick.ShouldToggleBar(TrayButton.Left));
        }

        [Theory]
        [InlineData(TrayButton.Right)]
        [InlineData(TrayButton.Middle)]
        [InlineData(TrayButton.Other)]
        public void OtherButtonsDoNotToggle(TrayButton button)
        {
            Assert.False(TrayClick.ShouldToggleBar(button));
        }
    }
}
