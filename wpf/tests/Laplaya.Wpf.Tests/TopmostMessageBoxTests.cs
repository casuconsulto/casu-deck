using System.Windows;
using LaplayaWpf.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // oz jan 1 2027: keybind-triggered update confirm
    // should be modal or at least always on top. the
    // confirm is owned by this window, so pin the owner
    // topmost + invisible + taskbar-free; a regression
    // to a bare MessageBox.Show loses all three.
    public sealed class TopmostMessageBoxTests
    {
        [Fact]
        public void OwnerIsTopmostAndInvisible()
        {
            WpfTestHost.Run(() =>
            {
                var owner = TopmostMessageBox.CreateOwner();
                Assert.True(owner.Topmost);
                Assert.False(owner.ShowInTaskbar);
                Assert.Equal(WindowStyle.None,
                    owner.WindowStyle);
                Assert.Equal(1, owner.Width);
                Assert.Equal(1, owner.Height);
            });
        }
    }
}
