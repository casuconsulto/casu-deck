using System;
using System.Runtime.InteropServices;
using Laplaya.Core.Hub;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Interop;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace CasuDeck.LaToasts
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
    // sideways dismisses this toast alone and nothing
    // else drags -- the stack is anchored (oz dec 18
    // 13:08 cst + correction; gesture math in core
    // ToastDrag), and a drag never routes as a click.
    // ShowActivated=false --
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
        private Point _dragLast;
        private bool _dragging;
        private bool _dragged;
        private ToastDragMode _dragMode;
        private double _swipeBaseLeft;
        private DispatcherTimer? _slideTimer;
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
        // true while a sideways swipe owns this toast's
        // Left; restack must not fight the pointer.
        public bool IsSwiping =>
            _dragging && _dragMode == ToastDragMode.Swipe;

        public long ToastId { get; set; }

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(
            IntPtr hWnd, int nIndex);
        [DllImport("user32.dll")]
        private static extern int SetWindowLong(
            IntPtr hWnd, int nIndex, int dwNewLong);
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
            // alt-tab hidden (oz dec 25 2026):
            // notifications are not windows to
            // switch to
            SourceInitialized += (_, _) =>
            {
                var hwnd = new WindowInteropHelper(this)
                    .Handle;
                if (hwnd == IntPtr.Zero) return;
                var style = GetWindowLong(hwnd, -20);
                var want = WindowChromeStyle
                    .ToolWindow(style);
                if (want != style)
                    SetWindowLong(hwnd, -20, want);
            };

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
                if (_settled || _slideTimer != null ||
                    IsFromButton(e.OriginalSource as
                        DependencyObject))
                    return;
                _dragStart = PointToScreen(
                    e.GetPosition(this));
                _dragLast = _dragStart;
                _dragging = true;
                _dragged = false;
                _dragMode = ToastDragMode.Undecided;
                _swipeBaseLeft = Left;
                CaptureMouse();
            };
            MouseMove += (_, e) =>
            {
                if (!_dragging ||
                    e.LeftButton !=
                        MouseButtonState.Pressed)
                    return;
                var now = PointToScreen(
                    e.GetPosition(this));
                _dragLast = now;
                var dx = now.X - _dragStart.X;
                var dy = now.Y - _dragStart.Y;
                if (Math.Abs(dx) >= ToastDrag.ClickSlopPx ||
                    Math.Abs(dy) >= ToastDrag.ClickSlopPx)
                    _dragged = true;
                if (_dragMode == ToastDragMode.Undecided)
                    _dragMode = ToastDrag.Decide(dx, dy);
                if (_dragMode != ToastDragMode.Swipe)
                    return;
                // this toast alone follows sideways; the
                // stack never moves.
                Left = _swipeBaseLeft + dx;
                Opacity = ToastDrag.SwipeOpacity(
                    dx, ActualWidth > 0
                        ? ActualWidth : Width);
            };
            MouseLeftButtonUp += (_, e) =>
            {
                if (!_dragging) return;
                _dragging = false;
                ReleaseMouseCapture();
                if (_dragMode == ToastDragMode.Swipe)
                {
                    var dx = _dragLast.X - _dragStart.X;
                    if (ToastDrag.ShouldDismiss(dx,
                            ActualWidth > 0
                                ? ActualWidth : Width))
                        SlideOutAndDismiss(dx);
                    else
                        SlideBack();
                    return;
                }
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
            Closed += (_, _) => { _expire.Stop(); _slideTimer?.Stop(); };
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

        // release past the threshold: keep travelling the
        // way it was thrown, fade out, settle dismissed.
        // only this toast leaves; the stack restacks up.
        private void SlideOutAndDismiss(double dx)
        {
            var dir = dx < 0 ? -1 : 1;
            var width = ActualWidth > 0
                ? ActualWidth : Width;
            AnimateLeftOpacity(
                _swipeBaseLeft + dir * (width + 40), 0,
                () => Settle("dismissed"));
        }

        // release short of the threshold: snap back into
        // the stack, fully opaque, still clickable.
        private void SlideBack()
        {
            AnimateLeftOpacity(_swipeBaseLeft, 1, () =>
            {
                _dragged = false;
                _dragMode = ToastDragMode.Undecided;
            });
        }

        private void AnimateLeftOpacity(double targetLeft,
            double targetOpacity, Action done)
        {
            _slideTimer?.Stop();
            var fromLeft = Left;
            var fromOpacity = Opacity;
            var started = DateTime.UtcNow;
            const double ms = 160;
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(15),
            };
            _slideTimer = timer;
            timer.Tick += (_, _) =>
            {
                var t = Math.Min(1,
                    (DateTime.UtcNow - started)
                        .TotalMilliseconds / ms);
                var ease = 1 - (1 - t) * (1 - t);
                Left = fromLeft +
                    (targetLeft - fromLeft) * ease;
                Opacity = fromOpacity +
                    (targetOpacity - fromOpacity) * ease;
                if (t < 1) return;
                timer.Stop();
                if (_slideTimer == timer)
                    _slideTimer = null;
                done();
            };
            timer.Start();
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

        // generation drain: close without settling
        // -- pending toasts ride the snapshot into
        // the next generation and their click
        // tokens must survive (contract v14)
        public void CloseSilently()
        {
            if (_settled) return;
            _settled = true;
            _expire.Stop();
            _slideTimer?.Stop();
            CloseQuietly();
        }

        private void CloseQuietly()
        {
            try { Close(); } catch { }
        }
    }
}
