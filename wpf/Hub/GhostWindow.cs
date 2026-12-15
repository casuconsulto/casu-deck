using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Shapes;
using Laplaya.Core;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // snap-target preview shown while alt-dragging the bar
    public sealed class GhostWindow : Window
    {
        public GhostWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            ResizeMode = ResizeMode.NoResize;
            IsHitTestVisible = false;
            var rect = new Rectangle
            {
                Stroke = (Brush)Application.Current.Resources["Accent"],
                StrokeThickness = 2,
                StrokeDashArray = new DoubleCollection { 6, 4 },
                RadiusX = 10,
                RadiusY = 10,
                Fill = new SolidColorBrush(Color.FromArgb(40, 124, 252, 154)),
            };
            Content = new Grid { Children = { rect } };
        }

        public void ShowAt(double left, double top, double width, double height)
        {
            Left = left;
            Top = top;
            Width = width;
            Height = height;
            if (!IsVisible) Show();
        }

        // physical-px placement on the drag-target monitor, so
        // the ghost previews the exact flush rect (mixed dpi)
        public void ShowAtPx(RectD rectPx, double dpiScale)
        {
            Width = rectPx.Width / dpiScale;
            Height = rectPx.Height / dpiScale;
            if (!IsVisible) Show();
            var hwnd = new WindowInteropHelper(this).Handle;
            Monitors.MoveWindowPx(hwnd, rectPx);
        }
    }
}
