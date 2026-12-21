using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core.Pet;

namespace CasuDeck.LaPet
{
    // pet behaviour registry window (oz dec 19
    // 16:19/16:21 dispatch; dec 20 14:52 cst registry
    // + settings): list every registry act, fuzzy-find
    // behaviours AND individual settings, preview on
    // demand, expand a behaviour (arrow) to its
    // settings -- enabled checkbox, probability,
    // cooldown, duration -- and edit them in place.
    // double-clicking a behaviour still only triggers
    // it; checkbox/arrow/slider never trigger;
    // double-clicking a setting row expands its
    // behaviour. probability is the existing
    // action_weights editor value, consolidated here;
    // the options pane remains as fallback.
    public sealed class PetPreviewWindow : Window
    {
        private readonly Func<string, bool, string>
            _preview;
        private readonly Action<
            Dictionary<string, double>,
            PetBehaviorOverrides, PetPerchMode> _save;
        private PetPerchMode _perchMode;
        private readonly Dictionary<string, double>
            _weights;
        private readonly PetBehaviorOverrides
            _overrides;
        private readonly HashSet<string> _expanded =
            new HashSet<string>();
        private readonly TextBox _query = new TextBox();
        private readonly ListBox _results = new ListBox();
        private readonly TextBlock _footer =
            new TextBlock();
        private List<PetRegistryRow> _shown =
            new List<PetRegistryRow>();
        private DispatcherTimer? _saveTimer;
        private bool _loading;

        public PetPreviewWindow(
            Dictionary<string, double> weights,
            PetBehaviorOverrides overrides,
            PetPerchMode perchMode,
            Func<string, bool, string> preview,
            Action<Dictionary<string, double>,
                PetBehaviorOverrides, PetPerchMode> save)
        {
            _weights = new Dictionary<string, double>(
                weights);
            _overrides = overrides;
            _perchMode = perchMode;
            _preview = preview;
            _save = save;
            Title = "la.pet behaviour registry";
            Width = 680;
            Height = 600;
            MinWidth = 520;
            MinHeight = 380;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;
            Background = Brush("Bg", Colors.Black);
            Foreground = Brush("Ink", Colors.White);
            FontFamily = new FontFamily("Consolas");

            var root = new Grid
            {
                Margin = new Thickness(16),
            };
            root.RowDefinitions.Add(new RowDefinition
                { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition
                { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition
                { Height = new GridLength(
                    1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition
                { Height = GridLength.Auto });

            var top = new DockPanel();
            var heading = new TextBlock
            {
                Text = "pet preview · behaviour registry",
                FontSize = 16,
                Foreground = Brush("Ink", Colors.White),
            };
            top.Children.Add(heading);
            var resetAll = new Button
            {
                Content = "reset all",
                Margin = new Thickness(12, 0, 0, 0),
                Padding = new Thickness(8, 2, 8, 2),
                ToolTip = "every behaviour back to " +
                    "registry defaults (enabled, " +
                    "probability/cooldown/duration 100%)",
            };
            DockPanel.SetDock(resetAll, Dock.Right);
            resetAll.Click += (_, _) =>
            {
                _weights.Clear();
                _overrides.Disabled.Clear();
                _overrides.Params.Clear();
                _perchMode = PetPerchMode.Window;
                ScheduleSave();
                Refresh("all behaviours reset to " +
                    "registry defaults");
            };
            top.Children.Add(resetAll);
            root.Children.Add(top);

            _query.Margin = new Thickness(0, 10, 0, 10);
            _query.Background =
                Brush("Panel", Colors.DarkGray);
            _query.Foreground =
                Brush("Ink", Colors.White);
            _query.CaretBrush =
                Brush("Accent", Colors.LimeGreen);
            _query.ToolTip =
                "fuzzy-find a behaviour or a setting " +
                "(e.g. explode-idle.probability); " +
                "enter/double-click previews, " +
                "shift+enter stacks, esc closes";
            Grid.SetRow(_query, 1);
            root.Children.Add(_query);

            _results.Background =
                Brush("Panel", Colors.DarkGray);
            _results.Foreground =
                Brush("Ink", Colors.White);
            _results.BorderThickness =
                new Thickness(0);
            ScrollViewer.SetHorizontalScrollBarVisibility(
                _results, ScrollBarVisibility.Disabled);
            Grid.SetRow(_results, 2);
            root.Children.Add(_results);

            _footer.Margin = new Thickness(0, 10, 0, 0);
            _footer.TextWrapping = TextWrapping.Wrap;
            _footer.Foreground =
                Brush("Muted", Colors.Gray);
            Grid.SetRow(_footer, 3);
            root.Children.Add(_footer);

            Content = root;
            _query.TextChanged += (_, _) => Refresh();
            _query.PreviewKeyDown += OnQueryKey;
            _results.MouseDoubleClick += OnDoubleClick;
            Loaded += (_, _) =>
            {
                Refresh();
                _query.Focus();
            };
        }

        private Brush Brush(string key, Color fallback) =>
            TryFindResource(key) as Brush ??
            new SolidColorBrush(fallback);

        private void ScheduleSave()
        {
            _saveTimer ??= new DispatcherTimer
            {
                Interval = TimeSpan
                    .FromMilliseconds(400),
            };
            _saveTimer.Stop();
            _saveTimer.Tick -= SaveTick;
            _saveTimer.Tick += SaveTick;
            _saveTimer.Start();
        }

        private void SaveTick(object? sender,
            EventArgs e)
        {
            _saveTimer?.Stop();
            _save(new Dictionary<string, double>(
                _weights), _overrides, _perchMode);
        }

        private void Refresh(string status = "",
            string? selectId = null)
        {
            _loading = true;
            int keep = _results.SelectedIndex;
            _shown = PetBehaviorRegistry.Search(
                _weights, _overrides, _query.Text,
                _perchMode);
            _results.Items.Clear();
            foreach (var row in _shown)
                _results.Items.Add(row.IsSetting
                    ? SettingRow(row)
                    : BehaviorRow(row.Behavior));
            if (_results.Items.Count > 0)
            {
                int sel = selectId != null
                    ? _shown.FindIndex(r =>
                        !r.IsSetting &&
                        r.Behavior.Id == selectId)
                    : keep;
                _results.SelectedIndex = Math.Max(0,
                    Math.Min(sel,
                        _results.Items.Count - 1));
                if (selectId != null)
                    _results.ScrollIntoView(
                        _results.Items[
                            _results.SelectedIndex]);
            }
            _footer.Text = status != "" ? status :
                _shown.Count + " rows · enter/" +
                "double-click previews, shift+enter " +
                "stacks, ▶ expands settings, checkbox " +
                "enables/disables, esc closes. " +
                "preview bypasses probability/cooldown; " +
                "disabled acts labelled, still " +
                "previewable. explode-idle registry " +
                "weight 0.25 -- raise its probability " +
                "to see it more.";
            _loading = false;
        }

        private StackPanel BehaviorRow(
            PetBehavior act)
        {
            var enabled = _overrides.IsEnabled(act.Id);
            var mult = PetBehaviorOverrides
                    .IsModuleDeclared(act.Id)
                ? _overrides.Param(act.Id,
                    "probability")
                : _weights.TryGetValue(act.Id,
                    out var w) ? w : 100;
            var entry = new PetPreviewEntry
            {
                Behavior = act, Multiplier = mult,
            };
            var grid = new Grid
            {
                Margin = new Thickness(2),
            };
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                    { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                    { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                {
                    Width = new GridLength(
                        1, GridUnitType.Star),
                });
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                    { Width = GridLength.Auto });

            var check = new CheckBox
            {
                IsChecked = enabled,
                VerticalAlignment =
                    VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 6, 0),
                ToolTip = enabled
                    ? "enabled -- uncheck to disable " +
                      act.Id
                    : "disabled -- check to enable " +
                      act.Id,
            };
            check.Checked += (_, _) =>
                SetEnabled(act.Id, true);
            check.Unchecked += (_, _) =>
                SetEnabled(act.Id, false);
            grid.Children.Add(check);

            var arrow = new Button
            {
                Content = _expanded.Contains(act.Id)
                    ? "▼" : "▶",
                Padding = new Thickness(4, 0, 4, 0),
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment =
                    VerticalAlignment.Center,
                ToolTip = "expand settings for " +
                    act.Id,
            };
            arrow.Click += (_, _) =>
            {
                if (!_expanded.Remove(act.Id))
                    _expanded.Add(act.Id);
                Refresh(selectId: act.Id);
            };
            Grid.SetColumn(arrow, 1);
            grid.Children.Add(arrow);

            var left = new StackPanel();
            left.Children.Add(new TextBlock
            {
                Text = act.Id +
                    (enabled ? "" : "  [disabled]"),
                Foreground = Brush("Ink", Colors.White),
            });
            left.Children.Add(new TextBlock
            {
                // viz dur in core meta is the old
                // registry range; module sampled
                // range (oz dec 21) rides along so
                // preview shows the real stay
                Text = entry.Meta +
                    (PetVizDurations.IsViz(act.Id)
                        ? " · viz dur " +
                          PetVizDurations.RangeLabel(
                              act.Id, _overrides) +
                          " sampled (defaults " +
                          "tacitus inference)"
                        : act.Id ==
                            PetExamine.BehaviorId
                        ? " · approach/stare/tap/" +
                          "rub/knock at a content " +
                          "block edge, geometry " +
                          "only"
                        : ""),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("Muted", Colors.Gray),
            });
            Grid.SetColumn(left, 2);
            grid.Children.Add(left);

            var multLabel = new TextBlock
            {
                Text = !enabled ? "disabled"
                    : entry.MultiplierLabel,
                Foreground = Brush(
                    !enabled || entry.Disabled
                        ? "Pink" : "Accent",
                    Colors.LimeGreen),
                Margin = new Thickness(16, 0, 4, 0),
                VerticalAlignment =
                    VerticalAlignment.Center,
            };
            Grid.SetColumn(multLabel, 3);
            grid.Children.Add(multLabel);

            var outer = new StackPanel();
            outer.Children.Add(grid);
            if (_expanded.Contains(act.Id))
                outer.Children.Add(
                    SettingsPanel(act));
            return outer;
        }

        private StackPanel SettingRow(
            PetRegistryRow row)
        {
            var s = row.Setting!;
            var panel = new StackPanel
            {
                Margin = new Thickness(28, 2, 2, 2),
            };
            panel.Children.Add(new TextBlock
            {
                Text = "⚙ " + s.Id + " = " +
                    s.ValueLabel,
                Foreground = Brush("Accent",
                    Colors.LimeGreen),
            });
            panel.Children.Add(new TextBlock
            {
                Text = s.Help +
                    " · enter/double-click expands " +
                    row.Behavior.Id,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("Muted", Colors.Gray),
            });
            return panel;
        }

        private StackPanel SettingsPanel(
            PetBehavior act)
        {
            var panel = new StackPanel
            {
                Margin = new Thickness(52, 2, 8, 8),
            };
            foreach (var s in PetBehaviorRegistry
                .SettingsFor(act, _weights, _overrides,
                    _perchMode))
            {
                if (s.Key == "enabled") continue;
                var grid = new Grid
                {
                    Margin = new Thickness(0, 2, 0, 2),
                };
                grid.ColumnDefinitions.Add(
                    new ColumnDefinition
                        { Width = new GridLength(110) });
                grid.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(
                            1, GridUnitType.Star),
                    });
                grid.ColumnDefinitions.Add(
                    new ColumnDefinition
                        { Width = new GridLength(64) });
                var label = new TextBlock
                {
                    Text = s.Label,
                    ToolTip = s.Id + " -- " + s.Help,
                    Foreground = Brush("Muted",
                        Colors.Gray),
                    VerticalAlignment =
                        VerticalAlignment.Center,
                };
                grid.Children.Add(label);
                var slider = new Slider
                {
                    Minimum = s.Min,
                    Maximum = s.Max,
                    TickFrequency = s.Step,
                    IsSnapToTickEnabled = true,
                    SmallChange = s.Step,
                    LargeChange = s.Step * 5,
                    Value = s.Value,
                    ToolTip = s.Id + " -- " + s.Help,
                    VerticalAlignment =
                        VerticalAlignment.Center,
                };
                Grid.SetColumn(slider, 1);
                grid.Children.Add(slider);
                var readout = new TextBlock
                {
                    Text = s.ValueLabel,
                    Margin = new Thickness(8, 0, 0, 0),
                    Foreground = Brush("Ink",
                        Colors.White),
                    VerticalAlignment =
                        VerticalAlignment.Center,
                };
                Grid.SetColumn(readout, 2);
                grid.Children.Add(readout);
                var setting = s;
                slider.ValueChanged += (_, _) =>
                {
                    if (_loading) return;
                    ApplySetting(setting,
                        slider.Value);
                    readout.Text =
                        PetBehaviorRegistry.SettingsFor(
                            act, _weights, _overrides,
                            _perchMode)
                            .First(x => x.Key ==
                                setting.Key)
                            .ValueLabel;
                    ScheduleSave();
                };
                panel.Children.Add(grid);
            }
            var reset = new Button
            {
                Content = "reset " + act.Id,
                Padding = new Thickness(8, 2, 8, 2),
                HorizontalAlignment =
                    HorizontalAlignment.Left,
                Margin = new Thickness(0, 4, 0, 0),
                ToolTip = "enabled + probability/" +
                    "cooldown/duration back to defaults",
            };
            reset.Click += (_, _) =>
            {
                _weights.Remove(act.Id);
                _overrides.ResetBehavior(act.Id);
                ScheduleSave();
                Refresh(act.Id + " reset",
                    selectId: act.Id);
            };
            panel.Children.Add(reset);
            return panel;
        }

        private void ApplySetting(
            PetBehaviorSetting s, double value)
        {
            switch (s.Key)
            {
                case "probability":
                    value = Math.Round(value);
                    if (PetBehaviorOverrides
                        .IsModuleDeclared(
                            s.BehaviorId))
                        // module-declared act: params
                        // persist it, action_weights
                        // parsing would drop the id
                        _overrides.SetParam(
                            s.BehaviorId, s.Key, value,
                            s.Default);
                    else if (value == 100)
                        _weights.Remove(s.BehaviorId);
                    else
                        _weights[s.BehaviorId] = value;
                    break;
                case "surface_perching":
                    _perchMode = (PetPerchMode)
                        Math.Max(0, Math.Min(2,
                            (int)Math.Round(value)));
                    break;
                case "cooldown":
                case "duration":
                case "duration_min":
                case "duration_max":
                case "distance":
                case "legs":
                case "speed":
                case "loaf":
                case "tail":
                case "taps":
                case "rub":
                case "knock":
                    _overrides.SetParam(
                        s.BehaviorId, s.Key, value,
                        s.Default);
                    break;
            }
        }

        private void SetEnabled(string id, bool on)
        {
            if (_loading) return;
            _overrides.SetEnabled(id, on);
            ScheduleSave();
            Refresh(id + (on ? " enabled"
                : " disabled (manual preview " +
                  "still works)"), selectId: id);
        }

        private void OnQueryKey(object sender,
            KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    Close();
                    e.Handled = true;
                    break;
                case Key.Enter:
                    RunSelected((Keyboard.Modifiers &
                        ModifierKeys.Shift) != 0);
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
            if (_results.Items.Count == 0) return;
            int next = Math.Max(0, Math.Min(
                _results.Items.Count - 1,
                _results.SelectedIndex + delta));
            _results.SelectedIndex = next;
            _results.ScrollIntoView(
                _results.Items[next]);
        }

        private void OnDoubleClick(object sender,
            MouseButtonEventArgs e)
        {
            // controls own their clicks: checkbox,
            // arrow, slider, buttons never trigger
            var onControl = e.OriginalSource is
                DependencyObject d && HasControlAncestor(d);
            int i = _results.SelectedIndex;
            if (i < 0 || i >= _shown.Count) return;
            var action = PetBehaviorRegistry
                .DoubleClickAction(_shown[i], onControl);
            if (action == "preview")
                RunSelected((Keyboard.Modifiers &
                    ModifierKeys.Shift) != 0);
            else if (action == "expand")
                ExpandTo(_shown[i].Behavior.Id);
        }

        private bool HasControlAncestor(
            DependencyObject d)
        {
            while (d != null && d != _results)
            {
                if (d is CheckBox || d is Button ||
                    d is Slider || d is TextBox)
                    return true;
                d = VisualTreeHelper.GetParent(d);
            }
            return false;
        }

        private void ExpandTo(string actId)
        {
            _expanded.Add(actId);
            _query.Text = "";
            Refresh(selectId: actId);
            _query.Focus();
        }

        private void RunSelected(bool stack)
        {
            int i = _results.SelectedIndex;
            if (i < 0 || i >= _shown.Count) return;
            var row = _shown[i];
            if (row.IsSetting)
            {
                ExpandTo(row.Behavior.Id);
                return;
            }
            var status = _preview(
                row.Behavior.Id, stack);
            var disabled = !_overrides.IsEnabled(
                row.Behavior.Id);
            Refresh(status + (disabled
                ? " · disabled, preview bypasses"
                : ""), selectId: row.Behavior.Id);
            _query.Focus();
        }
    }
}
