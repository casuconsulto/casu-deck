using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // rendered from the same keybind table that registers the
    // hotkeys, so the list cannot drift from reality
    public partial class CheatSheetWindow : Window
    {
        public CheatSheetWindow(IReadOnlyList<KeybindDef> binds)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            };

            string group = "";
            foreach (var bind in binds)
            {
                if (bind.Group != group)
                {
                    group = bind.Group;
                    RowsPanel.Children.Add(GroupHeading(group));
                }
                RowsPanel.Children.Add(Row(bind.Display, bind.Label));
            }
            RowsPanel.Children.Add(GroupHeading("in search / bar"));
            foreach (var (display, label) in Keybinds.ContextKeys)
                RowsPanel.Children.Add(Row(display, label));
        }

        private TextBlock GroupHeading(string text) => new TextBlock
        {
            Text = text,
            Style = (Style)FindResource("HeadingText"),
            FontSize = 12,
            Margin = new Thickness(0, 14, 0, 4),
        };

        private Grid Row(string display, string label)
        {
            var grid = new Grid { Margin = new Thickness(0, 1, 0, 1) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            var keys = new TextBlock
            {
                Text = display,
                Style = (Style)FindResource("BaseText"),
                Foreground = (Brush)FindResource("Accent"),
            };
            var action = new TextBlock
            {
                Text = label,
                Style = (Style)FindResource("BaseText"),
            };
            Grid.SetColumn(action, 1);
            grid.Children.Add(keys);
            grid.Children.Add(action);
            return grid;
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) => Close();
    }
}
