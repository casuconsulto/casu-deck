using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core.Hub;
using Laplaya.Core.Pet;

namespace CasuDeck.LaThemes
{
    // theme picker (la.themes module, dec 20 2026
    // extraction; moved from the shell verbatim in
    // shape): 24 catalogue themes, swatches from
    // tokens, selected = checkmark + bold (never
    // color alone, oz protanomaly), palette row
    // where the theme has palettes (remembered per
    // theme), texture/font material named per row,
    // partial label only where material is not
    // rendered (living effects). click applies
    // live + persists through the module.
    public sealed class ThemePickerWindow : Window
    {
        private readonly Func<string, string?, System.Threading.Tasks.Task>
            _apply;
        private readonly Func<string> _currentId;
        private readonly Func<string> _currentPalette;
        private readonly Action<ThemePickerWindow>
            _onLoaded;
        private readonly StackPanel _list = new StackPanel();
        private readonly ComboBox _palettes = new ComboBox
        {
            MinWidth = 180,
        };
        private ThemeDef? _selected;
        private bool _refreshing;
        // pet settings bundled inside the theme
        // picker (oz dec 19, restated dec 21
        // 2026): pet appearance lives with the
        // theme it follows -- glyph palette
        // here, full pet settings one click
        // away. null in tests = section absent.
        private readonly ComboBox? _petPalette;
        internal bool HasPetSection =>
            _petPalette != null;

        public ThemePickerWindow(
            Func<string, string?, System.Threading.Tasks.Task> apply,
            Func<string> currentId,
            Func<string> currentPalette,
            Action<ThemePickerWindow> onLoaded,
            Func<string>? petPalette = null,
            Func<string,
                System.Threading.Tasks.Task>?
                applyPetPalette = null,
            Action? openPetSettings = null)
        {
            _apply = apply;
            _currentId = currentId;
            _currentPalette = currentPalette;
            _onLoaded = onLoaded;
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
            if (petPalette != null &&
                applyPetPalette != null)
            {
                var petRow = new StackPanel
                {
                    Orientation =
                        Orientation.Horizontal,
                    Margin = new Thickness(0, 8, 0, 0),
                };
                petRow.Children.Add(new TextBlock
                {
                    Text = "pet glyph palette: ",
                    VerticalAlignment =
                        VerticalAlignment.Center,
                });
                _petPalette = new ComboBox
                {
                    MinWidth = 150,
                };
                foreach (var choice in
                    PetPalettes.Choices())
                    _petPalette.Items.Add(choice);
                _petPalette.SelectedItem =
                    petPalette();
                _petPalette.SelectionChanged +=
                    async (_, _) =>
                    {
                        if (_petPalette
                                .SelectedItem is
                            string id)
                            await applyPetPalette(id);
                    };
                petRow.Children.Add(_petPalette);
                if (openPetSettings != null)
                {
                    var all = new Button
                    {
                        Content =
                            "all pet settings",
                        Margin = new Thickness(
                            8, 0, 0, 0),
                        Padding = new Thickness(
                            8, 2, 8, 2),
                    };
                    all.Click += (_, _) =>
                        openPetSettings();
                    petRow.Children.Add(all);
                }
                DockPanel.SetDock(petRow,
                    Dock.Bottom);
                root.Children.Add(petRow);
            }
            root.Children.Add(new ScrollViewer
            {
                Content = _list,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
            });
            Content = root;
            _palettes.SelectionChanged += async (_, _) =>
            {
                // Refresh() rebuilds the combo and
                // re-sets SelectedItem, which raises
                // this again: without the guard the
                // handler re-applies + re-refreshes
                // forever (synchronous apply in tests
                // stack-overflowed ci 402; async ini
                // on device merely churned)
                if (_refreshing) return;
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
            Loaded += (_, _) => _onLoaded(this);
            Refresh();
        }

        // snapshot handoff + tests: picker state
        // is open/geometry (module-side) plus the
        // selected theme/palette shown here.
        internal string SelectedThemeId =>
            _selected?.Id ?? _currentId();
        internal int RowCount => _list.Children.Count;
        internal ComboBox PaletteBox => _palettes;
        internal StackPanel RowList => _list;

        private void Refresh()
        {
            _refreshing = true;
            try { RefreshCore(); }
            finally { _refreshing = false; }
        }

        private void RefreshCore()
        {
            _list.Children.Clear();
            foreach (var t in ThemeCatalogue.All)
            {
                var active = t.Id ==
                    _currentId();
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
                                ThemeMaterialRenderer.Parse(hex)),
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
                        " · font: " + t.FontPreferred +
                        // structure tokens named so a
                        // reskin reads deliberate:
                        // radius/border/marker from
                        // the definition; chrome stays
                        // opaque (no definition carries
                        // chrome transparency)
                        "\nstructure: radius " +
                        t.RadiusCardPx + "/" +
                        t.RadiusControlPx + "/" +
                        t.RadiusSheetPx +
                        " · border " +
                        t.BorderWidthPx + "px" +
                        (t.Marker != ""
                            ? " · marker " +
                              t.Marker.Trim()
                            : "") +
                        " · chrome opaque",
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
                _currentPalette() == ""
                    ? "(none)"
                    : _currentPalette();
            _palettes.IsEnabled = _selected != null &&
                _selected.Palettes.Count > 0;
        }
    }
}
