using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Hub
{
    // theme picker: 24 catalogue themes, swatches from
    // tokens, selected = checkmark + bold (never color
    // alone, oz protanomaly), palette row where the
    // theme has palettes (remembered per theme),
    // texture/font material named per row, partial
    // label only where material is not rendered
    // (living effects). click applies live + persists.
    public sealed class ThemePickerWindow : Window
    {
        private readonly Func<string, string?, System.Threading.Tasks.Task>
            _apply;
        private readonly StackPanel _list = new StackPanel();
        private readonly ComboBox _palettes = new ComboBox
        {
            MinWidth = 180,
        };
        private ThemeDef? _selected;

        public ThemePickerWindow(
            Func<string, string?, System.Threading.Tasks.Task> apply)
        {
            _apply = apply;
            Title = "themes";
            Width = 460;
            Height = 560;
            MinWidth = 380;
            MinHeight = 320;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;
            SetResourceReference(BackgroundProperty, "Bg");
            SetResourceReference(ForegroundProperty, "Ink");
            SetResourceReference(FontFamilyProperty,
                "FontMono");
            var root = new DockPanel { Margin =
                new Thickness(10) };
            var head = new TextBlock
            {
                Text = "themes — click applies live",
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 8),
            };
            head.SetResourceReference(
                TextBlock.ForegroundProperty, "Accent");
            DockPanel.SetDock(head, Dock.Top);
            root.Children.Add(head);
            var paletteRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 8, 0, 0),
            };
            paletteRow.Children.Add(new TextBlock
            {
                Text = "palette: ",
                VerticalAlignment =
                    VerticalAlignment.Center,
            });
            paletteRow.Children.Add(_palettes);
            DockPanel.SetDock(paletteRow, Dock.Bottom);
            root.Children.Add(paletteRow);
            root.Children.Add(new ScrollViewer
            {
                Content = _list,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
            });
            Content = root;
            _palettes.SelectionChanged += async (_, _) =>
            {
                if (_selected != null &&
                    _palettes.SelectedItem is string id)
                    await _apply(_selected.Id,
                        id == "(none)" ? "" : id);
                Refresh();
            };
            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) Close();
            };
            Loaded += (_, _) =>
            {
                ThemeService.AttachTexture(this);
                ThemeService.PlayEnter(this,
                    ThemeCatalogue.Find(
                        ThemeService.CurrentId)
                    ?? ThemeCatalogue.Default);
            };
            Refresh();
        }

        private void Refresh()
        {
            _list.Children.Clear();
            foreach (var t in ThemeCatalogue.All)
            {
                var active = t.Id ==
                    ThemeService.CurrentId;
                if (active) _selected = t;
                var row = new Button
                {
                    HorizontalContentAlignment =
                        HorizontalAlignment.Stretch,
                    Margin = new Thickness(0, 0, 0, 4),
                    Padding = new Thickness(8, 6, 8, 6),
                    Tag = t,
                };
                row.SetResourceReference(
                    BackgroundProperty, "Panel");
                row.SetResourceReference(
                    ForegroundProperty, "Ink");
                row.SetResourceReference(
                    BorderBrushProperty,
                    active ? "Accent" : "Line");
                row.BorderThickness = new Thickness(
                    active ? 2 : 1);
                var grid = new Grid();
                grid.ColumnDefinitions.Add(
                    new ColumnDefinition
                        { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(
                    new ColumnDefinition());
                var swatches = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(0, 0, 10, 0),
                };
                foreach (var token in new[]
                         { "background", "surface",
                           "positive", "highlight",
                           "text" })
                    if (t.Colors.TryGetValue(token,
                            out var hex))
                        swatches.Children.Add(new Border
                        {
                            Width = 16, Height = 16,
                            Margin = new Thickness(0, 0, 3, 0),
                            BorderThickness =
                                new Thickness(1),
                            Background = new SolidColorBrush(
                                ThemeService.Parse(hex)),
                        });
                Grid.SetColumn(swatches, 0);
                grid.Children.Add(swatches);
                var partial = ThemeMaterial
                    .PartialLabel(t);
                var label = new TextBlock
                {
                    Text = (active ? "✓ " : "  ") +
                        t.Name.ToLowerInvariant() +
                        "  [" + t.Scheme + "]" +
                        (t.Palettes.Count > 0
                            ? "  " + t.Palettes.Count +
                              " palettes" : "") +
                        (partial != ""
                            ? "  (" + partial + ")" : "") +
                        "\n" + t.Description +
                        "\ntexture: " +
                        (t.TextureKind == ""
                            ? "none" : t.TextureKind) +
                        " · font: " + t.FontPreferred,
                    FontWeight = active
                        ? FontWeights.Bold
                        : FontWeights.Normal,
                    TextWrapping = TextWrapping.Wrap,
                };
                Grid.SetColumn(label, 1);
                grid.Children.Add(label);
                row.Content = grid;
                row.Click += async (_, _) =>
                {
                    await _apply(t.Id, null);
                    Refresh();
                };
                _list.Children.Add(row);
            }
            _palettes.Items.Clear();
            _palettes.Items.Add("(none)");
            if (_selected != null)
                foreach (var p in _selected.Palettes)
                    _palettes.Items.Add(p.Id);
            _palettes.SelectedItem =
                ThemeService.CurrentPalette == ""
                    ? "(none)"
                    : ThemeService.CurrentPalette;
            _palettes.IsEnabled = _selected != null &&
                _selected.Palettes.Count > 0;
        }
    }
}
