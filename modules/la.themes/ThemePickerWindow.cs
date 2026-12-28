using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using CasuDeck.Contracts;
using CasuDeck.LaThemes.LinkedUi;
using Laplaya.Core.Hub;

namespace CasuDeck.LaThemes
{
    // theme picker (la.themes module, dec 20 2026
    // extraction): 24 catalogue themes, swatches from
    // tokens, selected = checkmark + bold (never
    // color alone, oz protanomaly), palette row
    // where the theme has palettes (remembered per
    // theme), texture/font material named per row.
    // click applies live + persists through the
    // module.
    //
    // pet settings live HERE (oz dec 19, restated
    // dec 21 2026 "still in the wrong place, they
    // should be in the theme window"): second tab
    // renders every [pet] registry row (SettingRow
    // linked from la.options) + the action-
    // probability editor (this module's surface over
    // la.pet's broker capability), searchable, live
    // ini writes through
    // the module. options all-settings no longer
    // carries a pet group. pet.settings / pet
    // context menu open this window on the pet tab
    // (theme-picker-pet).
    public sealed class ThemePickerWindow : Window
    {
        private readonly Func<string, string?, Task>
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
        private readonly TabControl _tabs =
            new TabControl();
        private readonly StackPanel _petRows =
            new StackPanel();
        private readonly List<(FrameworkElement Row,
            string Search)> _petSearch =
            new List<(FrameworkElement, string)>();
        private ThemeDef? _selected;
        private bool _refreshing;
        internal bool HasPetSection { get; }
        internal int PetRowCount => _petRows.Children.Count;
        internal int SelectedTab =>
            _tabs.SelectedIndex;

        public ThemePickerWindow(
            Func<string, string?, Task> apply,
            Func<string> currentId,
            Func<string> currentPalette,
            Action<ThemePickerWindow> onLoaded,
            Func<string, string?>? petRaw = null,
            Func<OptionDef, string?,
                Task<string?>>? savePet = null,
            IBrokerSession? petBroker = null)
        {
            _apply = apply;
            _currentId = currentId;
            _currentPalette = currentPalette;
            _onLoaded = onLoaded;
            Title = "themes";
            Width = 560;
            Height = 640;
            MinWidth = 460;
            MinHeight = 360;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;
            SetResourceReference(BackgroundProperty, "Bg");
            SetResourceReference(ForegroundProperty, "Ink");
            SetResourceReference(FontFamilyProperty,
                "FontMono");

            // ---- themes tab ----
            var themesRoot = new DockPanel
            {
                Margin = new Thickness(10),
            };
            var head = new TextBlock
            {
                Text = "themes — click applies live",
                FontSize = 14,
                Margin = new Thickness(0, 0, 0, 8),
            };
            head.SetResourceReference(
                TextBlock.ForegroundProperty, "Accent");
            DockPanel.SetDock(head, Dock.Top);
            themesRoot.Children.Add(head);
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
            themesRoot.Children.Add(paletteRow);
            themesRoot.Children.Add(new ScrollViewer
            {
                Content = _list,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
            });
            _tabs.Items.Add(new TabItem
            {
                Header = "themes",
                Content = themesRoot,
            });

            // ---- pet settings tab ----
            HasPetSection = petRaw != null &&
                savePet != null;
            if (HasPetSection)
            {
                var petRoot = new DockPanel
                {
                    Margin = new Thickness(10),
                };
                var petHead = new TextBlock
                {
                    Text = "pet settings — applies live",
                    FontSize = 14,
                    Margin = new Thickness(0, 0, 0, 8),
                };
                petHead.SetResourceReference(
                    TextBlock.ForegroundProperty,
                    "Accent");
                DockPanel.SetDock(petHead, Dock.Top);
                petRoot.Children.Add(petHead);
                var search = new TextBox
                {
                    Margin = new Thickness(0, 0, 0, 8),
                    ToolTip = "search pet settings",
                };
                search.TextChanged += (_, _) =>
                {
                    var q = search.Text.Trim()
                        .ToLowerInvariant();
                    foreach (var (row, text)
                             in _petSearch)
                        row.Visibility =
                            q == "" ||
                            text.Contains(q)
                                ? Visibility.Visible
                                : Visibility.Collapsed;
                };
                DockPanel.SetDock(search, Dock.Top);
                petRoot.Children.Add(search);
                foreach (var def in OptionsRegistry.All
                             .Where(o =>
                                 o.Section == "pet"))
                {
                    FrameworkElement row;
                    if (def.Key == "action_weights")
                    {
                        row = PetActionWeightsEditor
                            .Build(
                                petBroker,
                                petRaw!(def.Key) ?? "",
                                async text =>
                                {
                                    await savePet!(
                                        def, text);
                                },
                                name => (Style)
                                    FindResource(name));
                    }
                    else
                    {
                        row = SettingRow.ForOption(
                            def,
                            petRaw!(def.Key) ?? "",
                            async value =>
                                await savePet!(
                                    def, value),
                            key => TryFindResource(key));
                    }
                    _petRows.Children.Add(row);
                    _petSearch.Add((row,
                        (def.Label + " " + def.Key +
                         " " + def.Help)
                        .ToLowerInvariant()));
                }
                petRoot.Children.Add(new ScrollViewer
                {
                    Content = _petRows,
                    VerticalScrollBarVisibility =
                        ScrollBarVisibility.Auto,
                });
                _tabs.Items.Add(new TabItem
                {
                    Header = "pet settings",
                    Content = petRoot,
                });
            }
            Content = _tabs;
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

        // pet.settings / context menu entry: land on
        // the pet tab, not themes.
        internal void FocusPetSection()
        {
            if (HasPetSection)
                _tabs.SelectedIndex = 1;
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
