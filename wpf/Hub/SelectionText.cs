using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace LaplayaWpf.Hub
{
    // selected-row text contrast (oz dec 18 13:41 cst:
    // palette selected row was white text on light
    // yellow -- the runtime accent -- unreadable).
    // selection ground is now fixed teal-blue
    // (Selection), but row children carry explicit
    // Ink/Muted foregrounds from BaseText/MutedText
    // styles, which beat the ListBoxItem Foreground
    // setter. this behavior swaps Ink->SelectionInk
    // and Muted->SelectionMuted inside a selected
    // item and restores them on deselect. other
    // foregrounds (accent keybinds, status colors)
    // are left alone. button labels are left alone
    // too: a chip carries its own near-black
    // background, so swapping its Ink label to a
    // dark SelectionInk (oz's magenta selection,
    // dec 28 2026) made black text on a black
    // button in the palette row.
    public static class SelectionText
    {
        public static readonly DependencyProperty
            EnabledProperty = DependencyProperty.RegisterAttached(
                "Enabled", typeof(bool), typeof(SelectionText),
                new PropertyMetadata(false, OnEnabledChanged));

        private static readonly DependencyProperty
            OriginalForegroundProperty =
                DependencyProperty.RegisterAttached(
                    "OriginalForeground", typeof(Brush),
                    typeof(SelectionText),
                    new PropertyMetadata(null));

        public static bool GetEnabled(DependencyObject o) =>
            (bool)o.GetValue(EnabledProperty);

        public static void SetEnabled(DependencyObject o,
            bool value) => o.SetValue(EnabledProperty, value);

        private static void OnEnabledChanged(
            DependencyObject o, DependencyPropertyChangedEventArgs e)
        {
            if (o is not ListBoxItem item) return;
            item.Selected -= OnSelected;
            item.Unselected -= OnUnselected;
            if ((bool)e.NewValue)
            {
                item.Selected += OnSelected;
                item.Unselected += OnUnselected;
                if (item.IsSelected) OnSelected(item, null);
            }
        }

        private static void OnSelected(object sender,
            RoutedEventArgs e)
        {
            if (sender is not ListBoxItem item) return;
            // content may not be presented yet when
            // Selected fires during a rebuild; walk
            // after layout settles.
            item.Dispatcher.BeginInvoke(
                DispatcherPriority.Background, new Action(() =>
                {
                    if (item.IsSelected) Apply(item, true);
                }));
        }

        private static void OnUnselected(object sender,
            RoutedEventArgs e)
        {
            if (sender is ListBoxItem item) Apply(item, false);
        }

        private static void Apply(DependencyObject node,
            bool selected, bool inButton = false)
        {
            if (node is ButtonBase) inButton = true;
            if (node is TextBlock text)
            {
                // inside a button the label sits on
                // the button's own background, not
                // the selection ground: never swap,
                // and restore any swap an older
                // build left there
                if (selected && !inButton) Swap(text);
                else Restore(text);
            }
            var count = VisualTreeHelper.GetChildrenCount(node);
            for (var i = 0; i < count; i++)
                Apply(VisualTreeHelper.GetChild(node, i),
                    selected, inButton);
        }

        private static void Swap(TextBlock text)
        {
            if (text.GetValue(OriginalForegroundProperty)
                    is Brush) return;
            if (text.Foreground is not SolidColorBrush brush)
                return;
            var ink = ResourceColor("Ink");
            var muted = ResourceColor("Muted");
            string key = brush.Color == ink ? "SelectionInk"
                : brush.Color == muted ? "SelectionMuted"
                : null;
            if (key == null) return;
            text.SetValue(OriginalForegroundProperty,
                text.Foreground);
            text.Foreground =
                (Brush)Application.Current.FindResource(key);
        }

        private static void Restore(TextBlock text)
        {
            if (text.GetValue(OriginalForegroundProperty)
                    is Brush original)
            {
                text.Foreground = original;
                text.ClearValue(OriginalForegroundProperty);
            }
        }

        private static Color ResourceColor(string key) =>
            ((SolidColorBrush)Application.Current
                .FindResource(key)).Color;
    }
}
