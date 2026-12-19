using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core.Pet;

namespace CasuDeck.LaPet
{
    // pet behaviour dispatch window (oz dec 19 16:19 +
    // 16:21 cst): list every registry act, fuzzy-find,
    // preview on demand. same core entries/search seam
    // as the palette sub-mode (PetPreview) -- the
    // scorer/list component is shared, surfaces differ.
    // thought, not built: extract palette pattern as
    // reusable fuzzy-finding-over-dataset component.
    public sealed class PetPreviewWindow : Window
    {
        private readonly Func<List<PetPreviewEntry>>
            _entries;
        private readonly Func<string, bool, string>
            _preview;
        private readonly TextBox _query = new TextBox();
        private readonly ListBox _results = new ListBox();
        private readonly TextBlock _footer =
            new TextBlock();
        private List<PetPreviewEntry> _shown =
            new List<PetPreviewEntry>();

        public PetPreviewWindow(
            Func<List<PetPreviewEntry>> entries,
            Func<string, bool, string> preview)
        {
            _entries = entries;
            _preview = preview;
            Title = "la.pet behaviour dispatch";
            Width = 640;
            Height = 560;
            MinWidth = 480;
            MinHeight = 360;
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

            var heading = new TextBlock
            {
                Text = "pet preview · behaviour registry",
                FontSize = 16,
                Foreground = Brush("Ink", Colors.White),
            };
            root.Children.Add(heading);

            _query.Margin = new Thickness(0, 10, 0, 10);
            _query.Background =
                Brush("Panel", Colors.DarkGray);
            _query.Foreground =
                Brush("Ink", Colors.White);
            _query.CaretBrush =
                Brush("Accent", Colors.LimeGreen);
            _query.ToolTip =
                "fuzzy-find an act; enter previews, " +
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
            _results.MouseDoubleClick += (_, _) =>
                RunSelected((Keyboard.Modifiers &
                    ModifierKeys.Shift) != 0);
            Loaded += (_, _) =>
            {
                Refresh();
                _query.Focus();
            };
        }

        private Brush Brush(string key, Color fallback) =>
            TryFindResource(key) as Brush ??
            new SolidColorBrush(fallback);

        private void Refresh(string status = "")
        {
            int keep = _results.SelectedIndex;
            var all = _entries();
            _shown = PetPreview.Search(all, _query.Text);
            _results.Items.Clear();
            foreach (var entry in _shown)
                _results.Items.Add(Row(entry));
            if (_results.Items.Count > 0)
                _results.SelectedIndex = Math.Max(0,
                    Math.Min(keep,
                        _results.Items.Count - 1));
            _footer.Text = status != "" ? status :
                _shown.Count + " of " + all.Count +
                " acts · enter previews, shift+enter " +
                "stacks, esc closes. preview bypasses " +
                "editor/cooldown/minClicks; disabled " +
                "acts labelled, still previewable.";
        }

        private StackPanel Row(PetPreviewEntry entry)
        {
            var grid = new Grid
            {
                Margin = new Thickness(2),
            };
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                {
                    Width = new GridLength(
                        1, GridUnitType.Star),
                });
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                { Width = GridLength.Auto });
            var left = new StackPanel();
            left.Children.Add(new TextBlock
            {
                Text = entry.Behavior.Id,
                Foreground = Brush("Ink", Colors.White),
            });
            left.Children.Add(new TextBlock
            {
                Text = entry.Meta,
                FontSize = 11,
                Foreground = Brush("Muted", Colors.Gray),
            });
            grid.Children.Add(left);
            var mult = new TextBlock
            {
                Text = entry.MultiplierLabel,
                Foreground = Brush(
                    entry.Disabled ? "Pink" : "Accent",
                    Colors.LimeGreen),
                Margin = new Thickness(16, 0, 4, 0),
                VerticalAlignment =
                    VerticalAlignment.Center,
            };
            Grid.SetColumn(mult, 1);
            grid.Children.Add(mult);
            var outer = new StackPanel();
            outer.Children.Add(grid);
            return outer;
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

        private void RunSelected(bool stack)
        {
            int i = _results.SelectedIndex;
            if (i < 0 || i >= _shown.Count) return;
            var entry = _shown[i];
            var status = _preview(
                entry.Behavior.Id, stack);
            Refresh(status +
                (entry.Disabled
                    ? " · disabled in editor, " +
                      "preview bypasses"
                    : ""));
            _query.Focus();
        }
    }
}
