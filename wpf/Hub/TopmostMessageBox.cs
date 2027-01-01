using System.Windows;

namespace LaplayaWpf.Hub
{
    // modal confirm that cannot hide behind other windows
    // (oz jan 1 2027: keybind-triggered update confirm
    // should be modal or at least always on top). a bare
    // MessageBox.Show has no owner, so it opens wherever
    // windows puts it and other windows cover it. owning
    // it to a shown topmost window makes it modal to that
    // owner and keeps it in the topmost band.
    public static class TopmostMessageBox
    {
        // invisible 1x1 owner, centered on the primary
        // work area so the owned box centers there too
        public static Window CreateOwner()
        {
            var area = SystemParameters.WorkArea;
            return new Window
            {
                Width = 1,
                Height = 1,
                Left = area.Left + area.Width / 2,
                Top = area.Top + area.Height / 2,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = System.Windows.Media.Brushes.Transparent,
                Topmost = true,
                ShowInTaskbar = false,
                ShowActivated = true,
                ResizeMode = ResizeMode.NoResize,
            };
        }

        public static MessageBoxResult ShowYesNo(
            string text, string caption)
        {
            var owner = CreateOwner();
            owner.Show();
            try
            {
                owner.Activate();
                return MessageBox.Show(
                    owner, text, caption,
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
            }
            finally
            {
                owner.Close();
            }
        }
    }
}
