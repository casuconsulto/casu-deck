using LaplayaWpf.Services;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // deck-owned toast window (oz dec 16 23:04 cst):
    // shell-rendered balloon toast click never arrived.
    // the window owns its click; settle is exactly-once.
    public sealed class ToastWindowTests
    {
        [Fact]
        public void ClickSettlesExactlyOnce()
        {
            WpfTestHost.Run(() =>
            {
                var clicks = 0;
                var settled = 0;
                var toast = new ToastWindow(
                    "approval: hub-update",
                    "click to open the approvals queue", 60)
                {
                    ToastId = 7,
                };
                toast.Clicked += _ => clicks++;
                toast.Settled += (_, _) => settled++;
                toast.Show();
                try
                {
                    Assert.True(toast.Topmost);
                    Assert.False(toast.ShowActivated);
                    toast.ActivateClick();
                    toast.ActivateClick();
                    toast.Settle("expired");
                    Assert.Equal(1, clicks);
                    Assert.Equal(0, settled);
                    Assert.False(toast.IsVisible);
                }
                finally { toast.Close(); }
            });
        }

        [Fact]
        public void DismissSettlesWithoutClick()
        {
            WpfTestHost.Run(() =>
            {
                var clicks = 0;
                var how = "";
                var toast = new ToastWindow(
                    "irc", "mention", 60);
                toast.Clicked += _ => clicks++;
                toast.Settled += (_, h) => how = h;
                toast.Show();
                try
                {
                    toast.Settle("dismissed");
                    toast.ActivateClick();
                    Assert.Equal(0, clicks);
                    Assert.Equal("dismissed", how);
                }
                finally { toast.Close(); }
            });
        }
    }
}
