using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CasuDeck.Contracts;
using CasuDeck.LaThemes.LinkedUi;

namespace CasuDeck.LaThemes
{
    // action probability editor (oz dec 18 19:14;
    // pet settings' home is this window's pet tab,
    // oz dec 21 2026). the surface lives here, its
    // sole live consumer; the act registry + weight
    // parse/format rules are la.pet's domain and
    // arrive through the pet.action-weights broker
    // capability (core-extraction step 2, oz dec 27
    // 2026 -- this file used to live in la.options
    // and link-compile into la.themes, the repo's
    // cross-module link-compile; la.options' own
    // copy was dead since the pet group left
    // options). pet generation down = unavailable
    // state below; the [pet] ini rows around it
    // stay editable.
    internal static class PetActionWeightsEditor
    {
    // action probability editor (oz dec 18 19:14,
    // slice 2): nested expandable pane, 51 sliders
    // 0-300% with % readout, filter field,
    // reset-all, only changed values persist (100
    // pruned, unknown dropped -- provider
    // format). 0 disables everywhere
    // except explicit manual pet.poke. replaces
    // the slice 1 text-row stopgap; the registry
    // row remains for parity/search. pane scrolls
    // capped like other options panes, nothing
    // clipped. live-apply via SaveSettingAsync ->
    // RefreshFromConfig -> RefreshPetFromConfig.
    public static FrameworkElement Build(
        IBrokerSession? broker,
        string rawWeights,
        Func<string?, Task> save,
        Func<string, Style> style)
    {
        var actsCall = broker?.Invoke(
            PetCapabilities.ActionWeights,
            PetCapabilities.ActsMethod, null);
        var parseCall = broker?.Invoke(
            PetCapabilities.ActionWeights,
            PetCapabilities.ParseMethod,
            rawWeights ?? "");
        if (actsCall == null ||
            !actsCall.Delivered ||
            parseCall == null ||
            !parseCall.Delivered)
        {
            var why = actsCall != null &&
                      !actsCall.Delivered
                ? actsCall.Error
                : parseCall?.Error ??
                  "no broker session";
            return new Expander
            {
                Header = "action probabilities",
                IsExpanded = false,
                Margin = new Thickness(0, 4, 0, 0),
                Style = style("DarkExpander"),
                ToolTip = "[pet] action_weights",
                Content = new TextBlock
                {
                    Text = "unavailable: " + why,
                    Style = style("MutedText"),
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2,
                        SettingRow.RightPadding, 6),
                },
            };
        }
        var acts = (List<PetActDto>)actsCall.Value!;
        var weights = (Dictionary<string, double>)
            parseCall.Value!;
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
            // format rules are the provider's; pet
            // swapped out mid-edit = skip this save,
            // sliders keep the values and the next
            // change retries
            var formatCall = broker!.Invoke(
                PetCapabilities.ActionWeights,
                PetCapabilities.FormatMethod,
                current);
            if (!formatCall.Delivered) return;
            var text = (string)formatCall.Value!;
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
        foreach (var act in acts)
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
