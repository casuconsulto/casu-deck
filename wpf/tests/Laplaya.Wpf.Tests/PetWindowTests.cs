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

        // slice 2 particle window: fullscreen union,
        // topmost (named pet exception), click-through
        // always (WS_EX_TRANSPARENT), never activates,
        // and inside the passkey ceremony topmost-drop
        // enumeration like every deck window.
        [Fact]
        public void ParticleWindowClickThroughTopmost()
        {
            WpfTestHost.Run(() =>
            {
                var win = new PetParticleWindow();
                try
                {
                    Assert.True(win.Topmost);
                    Assert.False(win.ShowActivated);
                    Assert.False(win.ShowInTaskbar);
                    Assert.True(win.AllowsTransparency);
                    Assert.False(win.Focusable);
                    Assert.False(win.IsHitTestVisible);
                    win.Show();
                    Assert.True((win.ExStyle &
                        PetParticleWindow
                            .WsExTransparent) != 0,
                        "particles never eat clicks");
                    Assert.True((win.ExStyle &
                        PetParticleWindow
                            .WsExNoActivate) != 0);
                    var enumerated = false;
                    foreach (Window w in
                        Application.Current.Windows)
                        if (ReferenceEquals(w, win))
                            enumerated = true;
                    Assert.True(enumerated,
                        "ceremony drop includes it");
                    Assert.Equal(
                        SystemParameters
                            .VirtualScreenWidth,
                        win.Width);
                }
                finally { win.Close(); }
            });
        }

        // toy window: grabbable body exception, same
        // topmost/ceremony contract, sized by config.
        [Fact]
        public void ToyWindowDefaults()
        {
            WpfTestHost.Run(() =>
            {
                var win = new PetToyWindow();
                try
                {
                    Assert.True(win.Topmost);
                    Assert.False(win.ShowActivated);
                    Assert.False(win.ShowInTaskbar);
                    Assert.True(win.AllowsTransparency);
                    Assert.False(win.Focusable);
                    win.Place(500, 400, 56);
                    Assert.Equal(56, win.Width);
                    Assert.Equal(472, win.Left);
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
