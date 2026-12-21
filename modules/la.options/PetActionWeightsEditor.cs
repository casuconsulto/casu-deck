using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Laplaya.Core.Pet;

#if CASUDECK_LINKED_UI
namespace CasuDeck.LaThemes.LinkedUi
#else
namespace CasuDeck.LaOptions
#endif
{
    // action probability editor component (oz dec 18
    // 19:14; dec 19 14:16 cst: pet settings' eventual
    // home is the theme view/picker outside options,
    // options pet group is interim). built component-
    // shaped on purpose: host supplies raw weights, a
    // save callback, and style lookup; nothing here
    // knows about OptionsWindow, so the pane moves
    // into the theme view without a rewrite.
#if CASUDECK_LINKED_UI
    internal static class PetActionWeightsEditor
#else
    public static class PetActionWeightsEditor
#endif
    {
    // action probability editor (oz dec 18 19:14,
    // slice 2): nested expandable pane, 51 sliders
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
    public static FrameworkElement Build(
        string rawWeights,
        Func<string?, Task> save,
        Func<string, Style> style)
    {
        var weights = PetSettingsResolver
            .ParseActionWeights(rawWeights);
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
            await save(text == "" ? null : text);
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
            Margin = new Thickness(0, 2,
                SettingRow.RightPadding, 6),
        };
        var reset = new Button
        {
            Content = "reset all",
            Style = style("ChipButton"),
            Margin = new Thickness(6, 0, 0, 0),
        };
        DockPanel.SetDock(reset, Dock.Right);
        var filter = new TextBox
        {
            Style = style("DarkTextBox"),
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
            Style = style("MutedText"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0,
                SettingRow.RightPadding, 6),
        });
        var listPanel = new StackPanel();
        foreach (var act in PetBehaviors.All)
        {
            var grid = new Grid
            {
                Margin = new Thickness(0, 2,
                    SettingRow.RightPadding, 2),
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
                Style = style("MutedText"),
                VerticalAlignment =
                    VerticalAlignment.Center,
                ToolTip = act.Id + " (registry " +
                    "weight " + act.Weight + ")",
            };
            grid.Children.Add(label);
            var slider = new Slider
            {
                Style = style("DarkSlider"),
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
                Style = style("MutedText"),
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
            Header = "action probabilities",
            IsExpanded = false,
            Margin = new Thickness(0, 4, 0, 0),
            Style = style("DarkExpander"),
            Content = inner,
            ToolTip = "[pet] action_weights",
        };
        return expander;
    }

    }
}
