using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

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
    }
}
