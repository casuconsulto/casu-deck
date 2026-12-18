using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;
using Laplaya.Core;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Hub
{
    // hub-owned command palette (oz dec 15 2026): type the
    // thing instead of remembering its keybind. a view of the
    // command registry -- modules register commands, the
    // palette never hardcodes a list. running a command hands
    // its action back to the shell dispatcher, same path a
    // keybind takes.
    public partial class PaletteWindow : Window
    {
        private readonly CommandRegistry _registry;
        private IReadOnlyList<KeybindDef> _binds;
        private readonly Action<string> _dispatch;
        // keybind editing lives here now (oz dec 18 2026
        // 13:06 cst): expand a command, capture actual keys,
        // persist [keybinds] ini + rebind live via shell.
        private readonly Func<string, string?,
            Task<(string, IReadOnlyList<KeybindDef>)>>? _applyBind;
        private readonly Action? _suspendHotkeys;
        private readonly Func<Task>? _resumeHotkeys;
        private readonly int _doubleTapMs;
        private string? _expandedAction;
        private string? _captureSlug;
        private KeyCaptureSession? _capture;
        private DispatcherTimer? _captureTimer;
        private string _status = "";
        private List<PaletteEntry> _entries = new List<PaletteEntry>();
        private readonly TransientLifecycle _lifecycle =
            new TransientLifecycle();
        private bool _focusLogged;
        public Action<string>? LogSink { get; set; }

        public PaletteWindow(CommandRegistry registry,
            IReadOnlyList<KeybindDef> binds, Action<string> dispatch,
            Func<string, string?,
                Task<(string, IReadOnlyList<KeybindDef>)>>? applyBind = null,
            Action? suspendHotkeys = null,
            Func<Task>? resumeHotkeys = null,
            int doubleTapMs = DoubleTapDetector.DefaultWindowMs)
        {
            InitializeComponent();
            _registry = registry;
            _binds = binds;
            _dispatch = dispatch;
            _applyBind = applyBind;
            _suspendHotkeys = suspendHotkeys;
            _resumeHotkeys = resumeHotkeys;
            _doubleTapMs = doubleTapMs;
            WindowDrag.Attach(this);
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (_capture != null)
                { FeedCapture(e, true); e.Handled = true; }
            };
            PreviewKeyUp += (_, e) =>
            {
                if (_capture != null)
                { FeedCapture(e, false); e.Handled = true; }
            };
            Closed += (_, _) => { if (_capture != null) EndCapture(); };
            QueryBox.TextChanged += (_, _) => Refresh();
            QueryBox.PreviewKeyDown += QueryBox_PreviewKeyDown;
            Results.MouseDoubleClick += (_, _) => RunSelected();
            Loaded += (_, _) => _lifecycle.MarkShown(
                DateTimeOffset.Now);
            Loaded += (_, _) => { FocusQuery(); Refresh(); };
            ContentRendered += (_, _) => FocusQuery();
            Activated += (_, _) =>
            {
                _lifecycle.MarkActivated();
                FocusQuery();
            };
            Closing += (_, _) => _lifecycle.MarkClosing();
            Closed += (_, _) => _lifecycle.MarkClosed();
            // transient surface (oz dec 16): click outside
            // dismisses via deactivation, click not eaten;
            // owned child windows keep it alive
            Deactivated += (_, _) =>
            {
                // settled + activated only; never during
                // closing/opening transient (oz dec 16
                // 2026 prompt lifecycle race, same shape)
                if (_lifecycle.ShouldDismissOnDeactivate(
                        DateTimeOffset.Now,
                        OwnedWindows.Count))
                    TryClose();
            };
        }

        public bool TryClose()
        {
            if (!_lifecycle.TryBeginClose()) return false;
            Close();
            return true;
        }

        public void FocusQuery()
        {
            if (!_lifecycle.CanShow) return;
            var log = _focusLogged ? null : LogSink;
            _focusLogged = true;
            TransientFocus.Ensure(this, QueryBox, log,
                "palette");
        }

        private void Refresh()
        {
            int keep = Results.SelectedIndex;
            _entries = _registry.Search(QueryBox.Text, _binds);
            Results.Items.Clear();
            foreach (var entry in _entries)
                Results.Items.Add(Row(entry));
            if (Results.Items.Count > 0)
                Results.SelectedIndex = Math.Max(0, Math.Min(
                    keep, Results.Items.Count - 1));
            FooterText.Text = _status != "" ? _status :
                "up/down picks, enter runs, right expands keybind " +
                "editing, esc closes. search by name or keybind " +
                "(ctrl+alt+win+p, win+p, p, unbound).";
        }

        private StackPanel Row(PaletteEntry entry)
        {
            var grid = new Grid { Margin = new Thickness(2, 2, 2, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = GridLength.Auto });

            var left = new StackPanel();
            left.Children.Add(new TextBlock
            {
                Text = entry.Command.Module + " · " +
                       entry.Command.Title,
                Style = (Style)FindResource("BaseText"),
            });
            left.Children.Add(new TextBlock
            {
                Text = entry.Command.Description,
                Style = (Style)FindResource("MutedText"),
                FontSize = 11,
            });
            grid.Children.Add(left);

            var keys = new TextBlock
            {
                Text = entry.KeybindDisplay == ""
                    ? "(unbound)" : entry.KeybindDisplay,
                Style = (Style)FindResource("BaseText"),
                Foreground = (Brush)FindResource("Accent"),
                Margin = new Thickness(16, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(keys, 1);
            grid.Children.Add(keys);

            bool expanded = _expandedAction == entry.Command.Action;
            var toggle = new Button
            {
                Content = expanded ? "keybind ▾" : "keybind ▸",
                Style = (Style)FindResource("ChipButton"),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "bind this command to a key",
            };
            var action = entry.Command.Action;
            toggle.Click += (_, e) =>
            {
                _expandedAction = expanded ? null : action;
                _status = "";
                Refresh();
                e.Handled = true;
            };
            Grid.SetColumn(toggle, 2);
            grid.Children.Add(toggle);

            var outer = new StackPanel();
            outer.Children.Add(grid);
            if (expanded) outer.Children.Add(BindPanel(entry));
            return outer;
        }

        // expandable keybind editor for one command: one row
        // per bind slug (aliases included), click spec to
        // capture actual keys, clear removes the override.
        private StackPanel BindPanel(PaletteEntry entry)
        {
            var panel = new StackPanel
            {
                Margin = new Thickness(18, 4, 4, 8),
            };
            foreach (var (def, current) in KeybindEdit.RowsFor(
                         _registry, _binds, entry.Command.Action))
            {
                var row = new WrapPanel
                    { Margin = new Thickness(0, 2, 0, 2) };
                row.Children.Add(new TextBlock
                {
                    Text = def.Slug +
                        (def.Display == "" ? " (no default)"
                            : " (default " + def.Display + ")"),
                    Style = (Style)FindResource("MutedText"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0),
                });
                bool capturing = _captureSlug == def.Slug;
                var spec = new Button
                {
                    Content = capturing
                        ? (_capture?.Preview ?? "press keys…")
                        : (current == "" ? "(unbound) — click to bind"
                            : current + " — click to rebind"),
                    Style = (Style)FindResource("ChipButton"),
                    ToolTip = "click, then press the actual keys: " +
                        "chord, modifier-only, or double-tap. " +
                        "esc cancels, backspace clears override",
                };
                var slug = def.Slug;
                spec.Click += (_, e) =>
                {
                    if (_captureSlug == slug) CancelCapture();
                    else StartCapture(slug);
                    e.Handled = true;
                };
                row.Children.Add(spec);
                var clear = new Button
                {
                    Content = "clear",
                    Style = (Style)FindResource("ChipButton"),
                    Margin = new Thickness(6, 0, 0, 0),
                    ToolTip = "remove override (default or " +
                        "unbound returns)",
                };
                clear.Click += async (_, e) =>
                {
                    e.Handled = true;
                    await ApplyBindAsync(slug, null);
                };
                row.Children.Add(clear);
                panel.Children.Add(row);
            }
            return panel;
        }

        private void StartCapture(string slug)
        {
            if (_capture != null) EndCapture();
            _captureSlug = slug;
            _capture = new KeyCaptureSession(_doubleTapMs);
            _suspendHotkeys?.Invoke();
            _status = "capturing " + slug + ": press a chord, " +
                "modifier-only combo, or double-tap. esc " +
                "cancels, backspace clears. global hotkeys " +
                "suspended while listening.";
            _captureTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(30),
            };
            _captureTimer.Tick += (_, _) =>
            {
                if (_capture != null)
                    ApplyCaptureResult(
                        _capture.Tick(Environment.TickCount64));
            };
            _captureTimer.Start();
            Refresh();
            FocusQuery();
        }

        private void FeedCapture(KeyEventArgs e, bool isDown)
        {
            if (_capture == null) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk == 0) return;
            ApplyCaptureResult(_capture.Feed(
                vk, isDown, Environment.TickCount64));
        }

        private void ApplyCaptureResult(CaptureResult result)
        {
            if (_captureSlug == null) return;
            var slug = _captureSlug;
            switch (result.Outcome)
            {
                case CaptureOutcome.Pending:
                case CaptureOutcome.Rejected:
                    if (result.Note != "") _status = result.Note;
                    Refresh();
                    break;
                case CaptureOutcome.Cancelled:
                    EndCapture();
                    _status = "capture cancelled; " + slug +
                        " unchanged";
                    Refresh();
                    break;
                case CaptureOutcome.Cleared:
                    EndCapture();
                    _ = ApplyBindAsync(slug, null);
                    break;
                case CaptureOutcome.Captured:
                    EndCapture();
                    _ = ApplyBindAsync(slug, result.Spec);
                    break;
            }
        }

        private void CancelCapture()
        {
            var slug = _captureSlug;
            EndCapture();
            _status = "capture cancelled; " + slug + " unchanged";
            Refresh();
        }

        private void EndCapture()
        {
            _capture = null;
            _captureSlug = null;
            _captureTimer?.Stop();
            _captureTimer = null;
            if (_resumeHotkeys != null)
                _ = _resumeHotkeys();
        }

        private async Task ApplyBindAsync(string slug,
            string? spec)
        {
            var plan = KeybindEdit.Plan(_registry, _binds,
                slug, spec);
            if (!plan.Ok)
            {
                _status = slug + " not saved: " +
                    string.Join("; ", plan.Errors);
                Refresh();
                return;
            }
            if (_applyBind == null)
            {
                _status = "keybind editing unavailable here";
                Refresh();
                return;
            }
            var (message, binds) =
                await _applyBind(slug, plan.IniValue);
            _binds = binds;
            _status = slug + " = " +
                (plan.EffectiveSpec == "" ? "(unbound)"
                    : plan.EffectiveSpec) + ". " + message +
                (plan.Warnings.Count > 0
                    ? "\n" + string.Join("\n", plan.Warnings)
                    : "");
            Refresh();
        }

        private void QueryBox_PreviewKeyDown(object sender,
            KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    TryClose();
                    e.Handled = true;
                    break;
                case Key.Enter:
                    RunSelected();
                    e.Handled = true;
                    break;
                case Key.Right:
                    if (Results.SelectedIndex >= 0 &&
                        Results.SelectedIndex < _entries.Count)
                    {
                        _expandedAction = _entries[
                            Results.SelectedIndex].Command.Action;
                        Refresh();
                    }
                    e.Handled = true;
                    break;
                case Key.Left:
                    _expandedAction = null;
                    Refresh();
                    e.Handled = true;
                    break;
                case Key.Down:
                    Move(1);
                    e.Handled = true;
                    break;
                case Key.Up:
                    Move(-1);
                    e.Handled = true;
                    break;
            }
        }

        private void Move(int delta)
        {
            if (Results.Items.Count == 0) return;
            int next = Math.Max(0, Math.Min(Results.Items.Count - 1,
                Results.SelectedIndex + delta));
            Results.SelectedIndex = next;
            Results.ScrollIntoView(Results.Items[next]);
        }

        private void RunSelected()
        {
            int i = Results.SelectedIndex;
            if (i < 0 || i >= _entries.Count) return;
            string action = _entries[i].Command.Action;
            TryClose();
            _dispatch(action);
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) =>
            TryClose();
    }
}
