using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Windows
{
    // ansi art popout (oz dec 16 2026, web art viewer
    // parity): just the block, black ground, exact lines,
    // colored runs, fit-to-width with a floor so wide
    // blocks scroll sideways instead of shrinking to
    // illegibility; tall blocks scroll vertically. esc /
    // × closes. copy-raw copies the plain text.
    public sealed class AnsiViewerWindow : Window
    {
        private readonly TextBlock _pre;
        private readonly ScrollViewer _scroll;
        private readonly List<string> _lines;

        public AnsiViewerWindow(IEnumerable<string> lines)
        {
            _lines = IrcFormat.SanitizeArtLines(lines);
            Title = "ansi art";
            Width = 900;
            Height = 640;
            MinWidth = 420;
            MinHeight = 300;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;

            _pre = new TextBlock
            {
                FontFamily = (FontFamily)FindResource(
                    "FontMono"),
                Foreground = Brushes.White,
                Background = Brushes.Black,
                Padding = new Thickness(12),
                TextWrapping = TextWrapping.NoWrap,
            };
            for (int i = 0; i < _lines.Count; i++)
            {
                if (i > 0) _pre.Inlines.Add(new LineBreak());
                IrcTextRenderer.AppendFormatted(_pre,
                    _lines[i], linkify: false,
                    defaultFg: Brushes.White,
                    defaultBg: Brushes.Black);
            }
            _scroll = new ScrollViewer
            {
                Content = _pre,
                Background = Brushes.Black,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
            };
            var close = new Button
            {
                Content = "×",
                Style = (Style)FindResource("ChipButton"),
                MinWidth = 34,
                ToolTip = "close (esc)",
            };
            close.Click += (_, _) => Close();
            var copy = new Button
            {
                Content = "copy",
                Style = (Style)FindResource("ChipButton"),
                ToolTip = "copy plain text (formatting stripped)",
                Margin = new Thickness(0, 0, 8, 0),
            };
            copy.Click += (_, _) =>
            {
                try
                {
                    Clipboard.SetText(string.Join("\n",
                        _lines.Select(
                            IrcFormat.PlainText)));
                }
                catch { /* clipboard busy: no-op */ }
            };
            var header = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment =
                    HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 0, 8),
            };
            header.Children.Add(copy);
            header.Children.Add(close);
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition
            { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition
            { Height = new GridLength(1, GridUnitType.Star) });
            Grid.SetRow(header, 0);
            Grid.SetRow(_scroll, 1);
            grid.Children.Add(header);
            grid.Children.Add(_scroll);
            Content = new Border
            {
                Background = (Brush)FindResource("Bg"),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14),
                Child = grid,
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
            };
            Loaded += (_, _) => FitToWidth();
            SizeChanged += (_, _) => FitToWidth();
        }

        // web fitArtViewer: font size from widest visible
        // line, cap 20, floor 8 (then sideways scroll)
        private void FitToWidth()
        {
            if (_lines.Count == 0) return;
            int cols = Math.Max(1, _lines.Max(
                IrcFormat.VisibleColumns));
            double avail = Math.Max(120,
                Math.Min(ActualWidth - 24, 1100) - 32);
            double ratio = 0.6; // consolas advance ~0.55-0.6em
            double fitted = avail / (cols * ratio);
            _pre.FontSize = Math.Max(8, Math.Min(20, fitted));
        }
    }

    // shared formatted-run rendering for la.irc surfaces
    // (message rows, art inline/popout, search snippets):
    // core parser segments -> wpf runs, linkified per
    // segment like web. message content is runs only,
    // never markup.
    public static class IrcTextRenderer
    {
        private static readonly Dictionary<string, Brush>
            BrushCache = new Dictionary<string, Brush>();

        public static Brush BrushOf(string hex)
        {
            if (BrushCache.TryGetValue(hex, out var b))
                return b;
            var brush = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            BrushCache[hex] = brush;
            return brush;
        }

        public static void AppendFormatted(TextBlock tb,
            string text, bool linkify, Brush defaultFg,
            Brush defaultBg)
        {
            foreach (var seg in IrcFormat.Parse(text))
            {
                if (linkify)
                {
                    foreach (var piece in
                             IrcFormat.Linkify(seg.Text))
                        AddPiece(tb, seg, piece, defaultFg,
                            defaultBg);
                }
                else
                {
                    AddPiece(tb, seg, new IrcFormat.LinkPiece
                    { Text = seg.Text }, defaultFg, defaultBg);
                }
            }
        }

        public static void AddPiece(TextBlock tb,
            IrcSegment seg, IrcFormat.LinkPiece piece,
            Brush defaultFg, Brush defaultBg,
            bool marked = false)
        {
            if (piece.Text == "") return;
            var fg = seg.EffectiveFg != null
                ? BrushOf(IrcFormat.Palette[seg.EffectiveFg.Value])
                : seg.FgIsSwappedDefault
                    ? defaultBg : defaultFg;
            var bg = seg.EffectiveBg != null
                ? BrushOf(IrcFormat.Palette[seg.EffectiveBg.Value])
                : seg.BgIsSwappedDefault
                    ? defaultFg
                    : marked
                        ? BrushOf("#5a4a00") : null;
            Inline inline;
            if (piece.Href != "")
            {
                var link = new Hyperlink(new Run(piece.Text))
                {
                    NavigateUri = new Uri(piece.Href),
                    Foreground = seg.EffectiveFg != null
                        ? fg : BrushOf("#4DD8FF"),
                };
                link.RequestNavigate += (_, e) =>
                {
                    try
                    {
                        System.Diagnostics.Process.Start(
                            new System.Diagnostics
                                .ProcessStartInfo(e.Uri
                                    .AbsoluteUri)
                            { UseShellExecute = true });
                    }
                    catch { /* no browser: no-op */ }
                    e.Handled = true;
                };
                inline = link;
            }
            else
            {
                inline = new Run(piece.Text)
                { Foreground = fg };
            }
            if (bg != null) inline.Background = bg;
            if (seg.Bold)
                inline.FontWeight = FontWeights.Bold;
            if (seg.Italic)
                inline.FontStyle = FontStyles.Italic;
            var decorations = new TextDecorationCollection();
            if (seg.Underline)
                decorations.Add(TextDecorations.Underline[0]);
            if (seg.Strike)
                decorations.Add(
                    TextDecorations.Strikethrough[0]);
            if (decorations.Count > 0)
                inline.TextDecorations = decorations;
            if (seg.Mono)
                inline.FontFamily = new FontFamily(
                    "Consolas, Cascadia Mono, monospace");
            tb.Inlines.Add(inline);
        }
    }
}
