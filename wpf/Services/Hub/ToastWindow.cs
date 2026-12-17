using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace LaplayaWpf.Services
{
    // deck-owned clickable toast (oz dec 16 23:04 cst:
    // clicked the update-approval notification, nothing
    // happened). winforms balloon tips become shell toasts
    // on win10/11 and BalloonTipClicked is not reliably
    // raised for them, so clickable notifications render
    // as our own topmost window: click anywhere routes to
    // exactly this toast's handler (core ToastRouter),
    // x dismisses, timer expires. ShowActivated=false --
    // a toast never steals keyboard focus; the handler
    // (queue/card/conversation) does its own
    // BringToFront, which raises it above the appbar and
    // slide-outs in the topmost band.
    public sealed class ToastWindow : Window
    {
        private readonly DispatcherTimer _expire;
        private bool _settled;

        public long ToastId { get; set; }
        public event Action<ToastWindow>? Clicked;
        public event Action<ToastWindow, string>? Settled;

        public ToastWindow(string title, string text,
            int durationSecs)
        {
            Title = "casu-deck notification";
            Width = 380;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            Cursor = Cursors.Hand;

            var titleBlock = new TextBlock
            {
                Text = title,
                TextWrapping = TextWrapping.Wrap,
                FontWeight = FontWeights.Bold,
                FontSize = 13,
                Margin = new Thickness(0, 0, 28, 0),
            };
            var bodyBlock = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                FontSize = 12,
                Margin = new Thickness(0, 4, 0, 0),
            };
            ApplyTheme(titleBlock, bodyBlock);

            var close = new Button
            {
                Content = "×",
                Width = 24,
                Height = 24,
                HorizontalAlignment =
                    HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                ToolTip = "dismiss",
                Cursor = Cursors.Hand,
            };
            if (TryFindResource("ChipButton") is Style chip)
                close.Style = chip;
            close.Click += (_, e) =>
            {
                e.Handled = true;
                Settle("dismissed");
            };

            var grid = new Grid();
            var stack = new StackPanel();
            stack.Children.Add(titleBlock);
            if (!string.IsNullOrEmpty(text))
                stack.Children.Add(bodyBlock);
            grid.Children.Add(stack);
            grid.Children.Add(close);

            Content = new Border
            {
                Background = ResourceBrush("Panel",
                    Color.FromRgb(0x12, 0x12, 0x16)),
                BorderBrush = ResourceBrush("Accent",
                    Color.FromRgb(0x7C, 0xFC, 0x9A)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(14, 10, 10, 12),
                Child = grid,
            };

            MouseLeftButtonUp += (_, e) =>
            {
                // the x button's Click fires after
                // MouseLeftButtonUp bubbles here; a dismiss
                // must never route as a toast click
                if (IsFromButton(e.OriginalSource as
                        DependencyObject))
                    return;
                ActivateClick();
            };

            _expire = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(
                    Math.Max(1, durationSecs)),
            };
            _expire.Tick += (_, _) => Settle("expired");
            Loaded += (_, _) => _expire.Start();
            Closed += (_, _) => _expire.Stop();
        }

        private static bool IsFromButton(
            DependencyObject? source)
        {
            var node = source;
            while (node != null)
            {
                if (node is Button) return true;
                node = node is Visual or Visual3D
                    ? VisualTreeHelper.GetParent(node)
                    : LogicalTreeHelper.GetParent(node);
            }
            return false;
        }

        private void ApplyTheme(TextBlock title,
            TextBlock body)
        {
            if (TryFindResource("HeadingText") is Style h)
                title.Style = h;
            if (TryFindResource("BaseText") is Style b)
                body.Style = b;
            // styles may carry size/weight of their own;
            // toast sizes win
            title.FontSize = 13;
            title.FontWeight = FontWeights.Bold;
            body.FontSize = 12;
            body.Foreground = ResourceBrush("Muted",
                Color.FromRgb(0x8A, 0x8A, 0x94));
        }

        private Brush ResourceBrush(string key, Color fallback)
        {
            return TryFindResource(key) as Brush
                ?? new SolidColorBrush(fallback);
        }

        // the click path, named so tests drive the real
        // routing instead of simulating win32 input.
        // settles exactly once: click after dismiss/expire
        // (or a double-click) is a no-op.
        public void ActivateClick()
        {
            if (_settled) return;
            _settled = true;
            _expire.Stop();
            try { Clicked?.Invoke(this); }
            finally { CloseQuietly(); }
        }

        public void Settle(string how)
        {
            if (_settled) return;
            _settled = true;
            _expire.Stop();
            try { Settled?.Invoke(this, how); }
            finally { CloseQuietly(); }
        }

        private void CloseQuietly()
        {
            try { Close(); } catch { }
        }
    }
}
