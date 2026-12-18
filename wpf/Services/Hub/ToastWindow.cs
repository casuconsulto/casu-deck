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
    // x dismisses, timer expires (0 secs = persistent,
    // oz dec 17 13:52 cst). hover pauses the expiry
    // countdown with remaining time preserved; dragging
    // moves the whole stack (StackDragged delta) and a
    // drag never routes as a click. ShowActivated=false --
    // a toast never steals keyboard focus; the handler
    // (queue/card/conversation) does its own
    // BringToFront, which raises it above the appbar and
    // slide-outs in the topmost band.
    public sealed class ToastWindow : Window
    {
        private readonly DispatcherTimer _expire;
        private bool _settled;
        private TimeSpan _remaining;
        private DateTime _runningSince;
        private bool _hoverPaused;
        private Point _dragStart;
        private bool _dragging;
        private bool _dragged;
        private TextBlock? _titleBlock;
        private TextBlock? _bodyBlock;
        private StackPanel? _stack;

        public bool IsPersistent => _remaining <=
            TimeSpan.Zero && !_expire.IsEnabled &&
            DurationSecs <= 0;
        public int DurationSecs { get; }
        public bool HoverPaused => _hoverPaused;
        public double RemainingSecs =>
            _expire.IsEnabled
                ? Math.Max(0, (_remaining -
                    (DateTime.UtcNow - _runningSince))
                    .TotalSeconds)
                : _remaining.TotalSeconds;
        public event Action<ToastWindow, Vector>?
            StackDragged;

        public long ToastId { get; set; }
        public event Action<ToastWindow>? Clicked;
        public event Action<ToastWindow, string>? Settled;

        public ToastWindow(string title, string text,
            int durationSecs)
        {
            DurationSecs = durationSecs;
            Title = "casu-deck notification";
            Width = 380;
            MaxHeight = 240;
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
                TextTrimming =
                    TextTrimming.CharacterEllipsis,
                MaxHeight = 170,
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

            _titleBlock = titleBlock;
            _bodyBlock = bodyBlock;
            var grid = new Grid();
            var stack = new StackPanel();
            _stack = stack;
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

            MouseEnter += (_, _) => PauseExpiry();
            MouseLeave += (_, _) => ResumeExpiry();
            MouseLeftButtonDown += (_, e) =>
            {
                if (IsFromButton(e.OriginalSource as
                        DependencyObject))
                    return;
                _dragStart = PointToScreen(
                    e.GetPosition(this));
                _dragging = true;
                _dragged = false;
            };
            MouseMove += (_, e) =>
            {
                if (!_dragging || _dragged ||
                    e.LeftButton !=
                        MouseButtonState.Pressed)
                    return;
                var now = PointToScreen(
                    e.GetPosition(this));
                if (Math.Abs(now.X - _dragStart.X) < 6 &&
                    Math.Abs(now.Y - _dragStart.Y) < 6)
                    return;
                _dragged = true;
                var before = new Point(Left, Top);
                try { DragMove(); } catch { }
                var delta = new Vector(
                    Left - before.X, Top - before.Y);
                if (delta.Length > 0)
                    StackDragged?.Invoke(this, delta);
            };
            MouseLeftButtonUp += (_, e) =>
            {
                _dragging = false;
                if (_dragged)
                {
                    _dragged = false;
                    return;
                }
                // the x button's Click fires after
                // MouseLeftButtonUp bubbles here; a dismiss
                // must never route as a toast click
                if (IsFromButton(e.OriginalSource as
                        DependencyObject))
                    return;
                ActivateClick();
            };

            _remaining = TimeSpan.FromSeconds(
                Math.Max(0, durationSecs));
            _expire = new DispatcherTimer();
            _expire.Tick += (_, _) => Settle("expired");
            Loaded += (_, _) =>
            {
                if (_remaining > TimeSpan.Zero &&
                    !_hoverPaused)
                    StartTimer();
            };
            Closed += (_, _) => _expire.Stop();
        }

        // aggregate update (irc stack-as-one): latest
        // content wins, expiry restarts from the new
        // duration (0 = keeps dwelling).
        public void UpdateContent(string title,
            string text, int durationSecs)
        {
            if (_settled) return;
            if (_titleBlock != null)
                _titleBlock.Text = title;
            if (_bodyBlock != null && _stack != null)
            {
                _bodyBlock.Text = text;
                if (!string.IsNullOrEmpty(text) &&
                    !_stack.Children.Contains(_bodyBlock))
                    _stack.Children.Add(_bodyBlock);
            }
            _expire.Stop();
            _remaining = TimeSpan.FromSeconds(
                Math.Max(0, durationSecs));
            if (_remaining > TimeSpan.Zero &&
                !_hoverPaused && IsLoaded)
                StartTimer();
            UpdateLayout();
        }

        private void StartTimer()
        {
            _expire.Interval = _remaining;
            _runningSince = DateTime.UtcNow;
            _expire.Start();
        }

        // hover pause: freeze remaining, resume on leave.
        // persistent toasts have no timer to pause.
        public void PauseExpiry()
        {
            if (_settled || _hoverPaused) return;
            _hoverPaused = true;
            if (!_expire.IsEnabled) return;
            _expire.Stop();
            _remaining -= DateTime.UtcNow -
                _runningSince;
            if (_remaining < TimeSpan.FromMilliseconds(50))
                _remaining =
                    TimeSpan.FromMilliseconds(50);
        }

        public void ResumeExpiry()
        {
            if (_settled || !_hoverPaused) return;
            _hoverPaused = false;
            if (_remaining > TimeSpan.Zero &&
                IsLoaded)
                StartTimer();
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
