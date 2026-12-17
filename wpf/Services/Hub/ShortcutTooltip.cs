using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplaya.Core;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Services
{
    // hover popup: label left, shortcut right-aligned (oz
    // dec 16 2026). shortcut text comes from the resolved
    // registry binds via ShortcutDisplay -- never hardcoded,
    // so a rebind in settings updates every tooltip. call
    // Apply again after rebind (MainWindow does for the bar;
    // popup windows apply at construction from AppServices.Binds).
    public static class ShortcutTooltip
    {
        public static void Apply(FrameworkElement el, string label,
            string action, IReadOnlyList<KeybindDef>? binds) =>
            ApplyText(el, label,
                ShortcutDisplay.ForAction(binds, action));

        public static void ApplyActions(FrameworkElement el,
            string label, IReadOnlyList<KeybindDef>? binds,
            params string[] actions) =>
            ApplyText(el, label,
                ShortcutDisplay.ForActions(binds, actions));

        public static void ApplyText(FrameworkElement el,
            string label, string shortcut)
        {
            if (shortcut == "")
            {
                el.ToolTip = label;
                return;
            }
            var grid = new Grid { MinWidth = 180 };
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = GridLength.Auto });
            var left = new TextBlock
            {
                Text = label,
                Margin = new Thickness(0, 0, 24, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            var right = new TextBlock
            {
                Text = shortcut,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.65,
                FontFamily = (FontFamily)Application.Current
                    .FindResource("FontMono"),
            };
            Grid.SetColumn(right, 1);
            grid.Children.Add(left);
            grid.Children.Add(right);
            el.ToolTip = grid;
        }
    }
}
