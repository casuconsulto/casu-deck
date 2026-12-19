using System.Windows;
using LaplayaWpf.Pet;
using LaplayaWpf.Services;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.pet overlay contract: transparent, topmost
    // (explicit exception), never activates, no
    // taskbar entry. topmost-drop inclusion during the
    // passkey ceremony is by enumeration of
    // Application.Current.Windows (UiThreadTests pins
    // the mechanism); a shown pet window is in that
    // enumeration like every other deck window.
    public sealed class PetWindowTests
    {
        [Fact]
        public void OverlayDefaults()
        {
            WpfTestHost.Run(() =>
            {
                var services = new AppServices();
                var win = new PetWindow(services);
                try
                {
                    Assert.True(win.Topmost);
                    Assert.False(win.ShowActivated);
                    Assert.False(win.ShowInTaskbar);
                    Assert.True(win.AllowsTransparency);
                    Assert.Equal(WindowStyle.None,
                        win.WindowStyle);
                    Assert.False(win.Focusable);
                    win.Show();
                    var enumerated = false;
                    foreach (Window w in
                        Application.Current.Windows)
                        if (ReferenceEquals(w, win))
                            enumerated = true;
                    Assert.True(enumerated);
                }
                finally { win.Close(); }
            });
        }
    }
}
