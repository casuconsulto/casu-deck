using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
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
        private readonly IReadOnlyList<KeybindDef> _binds;
        private readonly Action<string> _dispatch;
        private List<PaletteEntry> _entries = new List<PaletteEntry>();
        private readonly TransientLifecycle _lifecycle =
            new TransientLifecycle();
        private bool _focusLogged;
        public Action<string>? LogSink { get; set; }

        public PaletteWindow(CommandRegistry registry,
            IReadOnlyList<KeybindDef> binds, Action<string> dispatch)
        {
            InitializeComponent();
            _registry = registry;
            _binds = binds;
            _dispatch = dispatch;
            WindowDrag.Attach(this);
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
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
            _entries = _registry.Search(QueryBox.Text, _binds);
            Results.Items.Clear();
            foreach (var entry in _entries)
                Results.Items.Add(Row(entry));
            if (Results.Items.Count > 0) Results.SelectedIndex = 0;
        }

        private Grid Row(PaletteEntry entry)
        {
            var grid = new Grid { Margin = new Thickness(2, 2, 2, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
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
                Text = entry.KeybindDisplay,
                Style = (Style)FindResource("BaseText"),
                Foreground = (Brush)FindResource("Accent"),
                Margin = new Thickness(16, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(keys, 1);
            grid.Children.Add(keys);
            return grid;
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
