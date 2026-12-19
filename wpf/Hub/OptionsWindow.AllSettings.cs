using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Linq;
using System.Windows.Threading;
using Laplaya.Core.Hub;
using Laplaya.Core.Pet;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // all-settings (oz dec 16 23:38 cst: "options should be
    // configurable in the options in the app itself"): every
    // ini option from OptionsRegistry, grouped + searchable,
    // persisted to ini on change, live-applied where possible,
    // restart-needed labeled per row. secrets are write-only
    // (set/clear, never shown). pattern keys (approval
    // policy.* / surface_policy.*) list existing entries and
    // allow adding new ones.
    public partial class OptionsWindow
    {
        private readonly List<(FrameworkElement Row, Expander Group,
            string Search)> _allSettingRows =
            new List<(FrameworkElement, Expander, string)>();
        private bool _allSettingsBuilt;
        private Expander? _petGroupExpander;

        private void BuildAllSettings()
        {
            if (_allSettingsBuilt) return;
            _allSettingsBuilt = true;
            foreach (var group in OptionsRegistry.Groups)
            {
                var panel = new StackPanel();
                var expander = new Expander
                {
                    Header = group,
                    IsExpanded = group == "editor" ||
                                 group == "appearance",
                    Margin = new Thickness(0, 4, 0, 0),
                    Style = (Style)FindResource(
                        "DarkExpander"),
                    Content = panel,
                };
                foreach (var def in OptionsRegistry.All)
                {
                    if (def.Group != group) continue;
                    if (def.Key.EndsWith(".*"))
                        BuildPatternRows(def, panel, expander);
                    else if (def.Section == "pet" &&
                             def.Key == "action_weights")
                        panel.Children.Add(
                            BuildActionWeightsEditor(
                                def, expander));
                    else
                        panel.Children.Add(
                            BuildSettingRow(def, expander));
                }
                if (group == "pet")
                    _petGroupExpander = expander;
                AllSettingsPanel.Children.Add(expander);
            }
        }

        private string RawValue(OptionDef def)
        {
            var values = _services.Ini
                .SectionValuesCached(def.Section);
            return values.TryGetValue(def.Key, out var v)
                ? v : "";
        }

        private FrameworkElement BuildSettingRow(
            OptionDef def, Expander group)
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(210) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = GridLength.Auto });
            var label = new TextBlock
            {
                Text = def.Label,
                Style = (Style)FindResource("MutedText"),
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                ToolTip = "[" + def.Section + "] " + def.Key +
                    (def.Default != ""
                        ? "\ndefault: " + def.Default : "") +
                    (def.Help != "" ? "\n" + def.Help : ""),
            };
            grid.Children.Add(label);
            var badge = new TextBlock
            {
                Text = def.Apply == OptionApply.Live ? "live"
                    : def.Apply == OptionApply.DaemonReload
                        ? "daemon reload" : "restart",
                Style = (Style)FindResource("MutedText"),
                FontSize = 10,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(badge, 2);
            grid.Children.Add(badge);

            FrameworkElement control;
            var raw = RawValue(def);
            switch (def.Kind)
            {
                case OptionKind.Bool:
                {
                    var check = new CheckBox
                    {
                        Style = (Style)FindResource("DarkCheckBox"),
                        IsChecked = raw == ""
                            ? IsTruthy(def.Default)
                            : IsTruthy(raw),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    check.Checked += async (_, _) =>
                        await Guard(() => SaveSettingAsync(
                            def, "true"));
                    check.Unchecked += async (_, _) =>
                        await Guard(() => SaveSettingAsync(
                            def, "false"));
                    control = check;
                    break;
                }
                case OptionKind.Enum:
                {
                    var combo = new ComboBox
                    {
                        Style = (Style)FindResource("DarkComboBox"),
                        MinWidth = 160,
                        HorizontalAlignment = HorizontalAlignment.Left,
                    };
                    foreach (var choice in def.Choices)
                        combo.Items.Add(choice);
                    combo.SelectedItem =
                        MatchChoice(def, raw) ?? def.Default;
                    combo.SelectionChanged += async (_, _) =>
                    {
                        if (_loading) return;
                        if (combo.SelectedItem is string picked)
                            await Guard(() => SaveSettingAsync(
                                def, picked));
                    };
                    control = combo;
                    break;
                }
                case OptionKind.Secret:
                {
                    var wrap = new WrapPanel();
                    var box = new PasswordBox
                    {
                        Style = (Style)FindResource(
                            "DarkPasswordBox"),
                        Width = 180,
                        ToolTip = raw != ""
                            ? "set (hidden). type to replace."
                            : "not set. type to set.",
                    };
                    var set = new Button
                    {
                        Content = raw != "" ? "replace" : "set",
                        Margin = new Thickness(6, 0, 0, 0),
                        Style = (Style)FindResource("ChipButton"),
                    };
                    set.Click += async (_, _) => await Guard(
                        async () =>
                        {
                            if (box.Password == "")
                            {
                                SetStatus(def.Label +
                                    ": empty, nothing saved");
                                return;
                            }
                            await SaveSettingAsync(
                                def, box.Password);
                            box.Clear();
                        });
                    var clear = new Button
                    {
                        Content = "clear",
                        Margin = new Thickness(6, 0, 0, 0),
                        Style = (Style)FindResource("ChipButton"),
                    };
                    clear.Click += async (_, _) => await Guard(
                        () => SaveSettingAsync(def, null));
                    wrap.Children.Add(box);
                    wrap.Children.Add(set);
                    wrap.Children.Add(clear);
                    control = wrap;
                    break;
                }
                default:
                {
                    var wrap = new WrapPanel();
                    var box = new TextBox
                    {
                        Style = (Style)FindResource("DarkTextBox"),
                        Width = 200,
                        Text = raw,
                        ToolTip = def.Default != ""
                            ? "blank = default (" +
                              def.Default + ")"
                            : "blank = unset",
                    };
                    async System.Threading.Tasks.Task Save()
                    {
                        var text = box.Text.Trim();
                        // present-but-empty is meaningful for
                        // update_url / prompt endpoint (disables)
                        if (text == "" &&
                            def.Key != "update_url" &&
                            def.Key != "endpoint")
                            await SaveSettingAsync(def, null);
                        else
                            await SaveSettingAsync(def, text);
                    }
                    box.KeyDown += async (_, e) =>
                    {
                        if (e.Key == Key.Enter)
                        {
                            e.Handled = true;
                            await Guard(Save);
                        }
                    };
                    var set = new Button
                    {
                        Content = "set",
                        Margin = new Thickness(6, 0, 0, 0),
                        Style = (Style)FindResource("ChipButton"),
                    };
                    set.Click += async (_, _) =>
                        await Guard(Save);
                    wrap.Children.Add(box);
                    wrap.Children.Add(set);
                    control = wrap;
                    break;
                }
            }
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);
            _allSettingRows.Add((grid, group,
                (def.Group + " " + def.Label + " " +
                 def.Section + " " + def.Key + " " +
                 def.Help).ToLowerInvariant()));
            return grid;
        }


        // action probability editor (oz dec 18 19:14,
        // slice 2): nested expandable pane, 38 sliders
        // 0-300% with % readout, filter field,
        // reset-all, only changed values persist (100
        // pruned, unknown dropped -- core
        // FormatActionWeights). 0 disables everywhere
        // except explicit manual pet.poke. replaces
        // the slice 1 text-row stopgap; the registry
        // row remains for parity/search. pane scrolls
        // capped like other options panes, nothing
        // clipped. live-apply via SaveSettingAsync ->
        // RefreshFromConfig -> RefreshPetFromConfig.
        private FrameworkElement BuildActionWeightsEditor(
            OptionDef def, Expander group)
        {
            var weights = PetSettingsResolver
                .ParseActionWeights(RawValue(def));
            var sliders = new Dictionary<string, Slider>();
            var readouts = new Dictionary<string,
                TextBlock>();
            var rows = new List<(FrameworkElement Row,
                string Search)>();
            var loading = true;
            DispatcherTimer? saveTimer = null;

            void ScheduleSave()
            {
                if (loading) return;
                saveTimer ??= new DispatcherTimer
                {
                    Interval = TimeSpan
                        .FromMilliseconds(400),
                };
                saveTimer.Stop();
                saveTimer.Tick -= SaveTick;
                saveTimer.Tick += SaveTick;
                saveTimer.Start();
            }
            async void SaveTick(object? sender,
                EventArgs e)
            {
                saveTimer?.Stop();
                var current = sliders.ToDictionary(
                    kv => kv.Key, kv => kv.Value.Value);
                var text = PetSettingsResolver
                    .FormatActionWeights(current);
                await Guard(() => SaveSettingAsync(def,
                    text == "" ? null : text));
            }
            void RefreshReadout(string id)
            {
                var v = (int)Math.Round(
                    sliders[id].Value);
                // changed marker is text, never
                // colour-only (protanomaly)
                readouts[id].Text = v + "%" +
                    (v != 100 ? " *" : "");
            }

            var inner = new StackPanel();
            var topRow = new DockPanel
            {
                Margin = new Thickness(0, 2, 0, 6),
            };
            var reset = new Button
            {
                Content = "reset all",
                Style = (Style)FindResource(
                    "ChipButton"),
                Margin = new Thickness(6, 0, 0, 0),
            };
            DockPanel.SetDock(reset, Dock.Right);
            var filter = new TextBox
            {
                Style = (Style)FindResource(
                    "DarkTextBox"),
                ToolTip = "filter actions",
            };
            topRow.Children.Add(reset);
            topRow.Children.Add(filter);
            inner.Children.Add(topRow);
            inner.Children.Add(new TextBlock
            {
                Text = "100% = default weight, " +
                    "0% = never (except manual " +
                    "pet.poke), 300% = triple. " +
                    "* = changed, only changed " +
                    "values persist.",
                Style = (Style)FindResource("MutedText"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 6),
            });
            var listPanel = new StackPanel();
            foreach (var act in PetBehaviors.All)
            {
                var grid = new Grid
                {
                    Margin = new Thickness(0, 2, 0, 2),
                };
                grid.ColumnDefinitions.Add(
                    new ColumnDefinition
                    { Width = new GridLength(150) });
                grid.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(1,
                            GridUnitType.Star),
                    });
                grid.ColumnDefinitions.Add(
                    new ColumnDefinition
                    { Width = new GridLength(64) });
                var label = new TextBlock
                {
                    Text = act.Id == "explode-idle"
                        ? "explode on his own"
                        : act.Id.Replace("-", " "),
                    Style = (Style)FindResource(
                        "MutedText"),
                    VerticalAlignment =
                        VerticalAlignment.Center,
                    ToolTip = act.Id + " (registry " +
                        "weight " + act.Weight + ")",
                };
                grid.Children.Add(label);
                var slider = new Slider
                {
                    Style = (Style)FindResource(
                        "DarkSlider"),
                    Minimum = 0,
                    Maximum = 300,
                    TickFrequency = 10,
                    IsSnapToTickEnabled = true,
                    SmallChange = 10,
                    LargeChange = 50,
                    Value = weights.TryGetValue(act.Id,
                        out var w) ? w : 100,
                    VerticalAlignment =
                        VerticalAlignment.Center,
                };
                Grid.SetColumn(slider, 1);
                grid.Children.Add(slider);
                var readout = new TextBlock
                {
                    Style = (Style)FindResource(
                        "MutedText"),
                    Margin = new Thickness(8, 0, 0, 0),
                    VerticalAlignment =
                        VerticalAlignment.Center,
                };
                Grid.SetColumn(readout, 2);
                grid.Children.Add(readout);
                sliders[act.Id] = slider;
                readouts[act.Id] = readout;
                RefreshReadout(act.Id);
                var id = act.Id;
                slider.ValueChanged += (_, _) =>
                {
                    RefreshReadout(id);
                    ScheduleSave();
                };
                listPanel.Children.Add(grid);
                rows.Add((grid, (act.Id + " " +
                    label.Text).ToLowerInvariant()));
            }
            inner.Children.Add(new ScrollViewer
            {
                MaxHeight = 320,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
                Content = listPanel,
            });
            filter.TextChanged += (_, _) =>
            {
                var q = filter.Text.Trim()
                    .ToLowerInvariant();
                foreach (var (row, search) in rows)
                    row.Visibility = q == "" ||
                        search.Contains(q)
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            };
            reset.Click += (_, _) =>
            {
                foreach (var slider in sliders.Values)
                    slider.Value = 100;
                ScheduleSave();
            };
            loading = false;
            var expander = new Expander
            {
                Header = def.Label,
                IsExpanded = false,
                Margin = new Thickness(0, 4, 0, 0),
                Style = (Style)FindResource(
                    "DarkExpander"),
                Content = inner,
                ToolTip = "[pet] action_weights\n" +
                    def.Help,
            };
            _allSettingRows.Add((expander, group,
                "pet action probabilities weights " +
                string.Join(" ", PetBehaviors.All
                    .Select(b => b.Id))));
            return expander;
        }

        private void BuildPatternRows(OptionDef def,
            StackPanel panel, Expander group)
        {
            var prefix = def.Key.Substring(
                0, def.Key.Length - 1); // "policy."
            var values = _services.Ini
                .SectionValuesCached(def.Section);
            foreach (var kv in values)
            {
                if (!kv.Key.StartsWith(prefix,
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                var entry = new OptionDef
                {
                    Section = def.Section,
                    Key = kv.Key,
                    Label = def.Label + " " +
                        kv.Key.Substring(prefix.Length),
                    Group = def.Group,
                    Kind = OptionKind.Text,
                    Default = "",
                    Apply = def.Apply,
                    Help = def.Help,
                };
                panel.Children.Add(
                    BuildSettingRow(entry, group));
            }
            // add-new row: name + value
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(210) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            grid.Children.Add(new TextBlock
            {
                Text = def.Label + " (add)",
                Style = (Style)FindResource("MutedText"),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = def.Help,
            });
            var wrap = new WrapPanel();
            var nameBox = new TextBox
            {
                Style = (Style)FindResource("DarkTextBox"),
                Width = 130,
                ToolTip = "name after " + prefix +
                    " (e.g. hub.lifecycle)",
            };
            var valueBox = new TextBox
            {
                Style = (Style)FindResource("DarkTextBox"),
                Width = 130,
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = def.Default,
            };
            var add = new Button
            {
                Content = "add",
                Margin = new Thickness(6, 0, 0, 0),
                Style = (Style)FindResource("ChipButton"),
            };
            add.Click += async (_, _) => await Guard(async () =>
            {
                var name = nameBox.Text.Trim();
                if (name == "" || valueBox.Text.Trim() == "")
                {
                    SetStatus(def.Label +
                        ": name and value both needed");
                    return;
                }
                var entry = new OptionDef
                {
                    Section = def.Section,
                    Key = prefix + name,
                    Label = def.Label + " " + name,
                    Group = def.Group,
                    Kind = OptionKind.Text,
                    Apply = def.Apply,
                    Help = def.Help,
                };
                await SaveSettingAsync(
                    entry, valueBox.Text.Trim());
                SetStatus(def.Label + " " + name +
                    " saved; reopen options to edit it");
            });
            wrap.Children.Add(nameBox);
            wrap.Children.Add(valueBox);
            wrap.Children.Add(add);
            Grid.SetColumn(wrap, 1);
            grid.Children.Add(wrap);
            panel.Children.Add(grid);
            _allSettingRows.Add((grid, group,
                (def.Group + " " + def.Label + " " +
                 def.Section + " " + def.Key)
                .ToLowerInvariant()));
        }

        private async System.Threading.Tasks.Task
            SaveSettingAsync(OptionDef def, string? value)
        {
            string? normalized = value;
            if (value != null &&
                !OptionsRegistry.TryValidate(
                    def, value, out normalized, out var error))
            {
                SetStatus(def.Label + ": " + error);
                return;
            }
            await _services.Ini.SetAsync(
                def.Section, def.Key, normalized);
            _host.RefreshFromConfig();
            if (def.Section == "hub" &&
                def.Key == "start_on_login")
            {
                // live: write/remove the Run key now, not
                // at next start
                _services.Log.Write(StartOnLoginService
                    .Reconcile(
                        _services.Config.StartOnLogin,
                        Environment.ProcessPath ?? ""));
            }
            if (def.Section == "ui" && def.Key == "accent" &&
                normalized != null && normalized != "")
            {
                try { _host.ApplyAccent(normalized); }
                catch { /* invalid accent: ini kept, logged */ }
            }
            var note = def.Apply == OptionApply.Live
                ? "applied live"
                : def.Apply == OptionApply.Restart
                    ? "saved; restart to apply"
                    : "saved";
            if (def.Apply == OptionApply.DaemonReload)
            {
                var err = await _services.SendAsync(
                    "reload-config", ensureDaemon: false);
                note = err == ""
                    ? "saved; daemon reloaded config"
                    : "saved to ini; daemon reload failed (" +
                      err + ")";
            }
            SetStatus("[" + def.Section + "] " + def.Key +
                " " + note);
        }

        private void AllSettingsSearch_TextChanged(
            object sender, TextChangedEventArgs e)
        {
            var query = AllSettingsSearchBox.Text.Trim()
                .ToLowerInvariant();
            var visibleGroups = new HashSet<Expander>();
            foreach (var (row, group, search) in _allSettingRows)
            {
                var show = query == "" ||
                    search.Contains(query);
                row.Visibility = show
                    ? Visibility.Visible : Visibility.Collapsed;
                if (show) visibleGroups.Add(group);
            }
            foreach (var child in AllSettingsPanel.Children)
                if (child is Expander expander)
                {
                    expander.Visibility =
                        visibleGroups.Contains(expander)
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                    if (query != "" &&
                        visibleGroups.Contains(expander))
                        expander.IsExpanded = true;
                }
        }

        private static bool IsTruthy(string raw)
        {
            var v = (raw ?? "").Trim().ToLowerInvariant();
            return v == "1" || v == "true" || v == "yes" ||
                   v == "on";
        }

        private static string? MatchChoice(
            OptionDef def, string raw)
        {
            foreach (var choice in def.Choices)
                if (string.Equals(choice, raw.Trim(),
                        StringComparison.OrdinalIgnoreCase))
                    return choice;
            return null;
        }
    }
}
