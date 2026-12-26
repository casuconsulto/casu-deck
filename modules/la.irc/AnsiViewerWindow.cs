using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core.Hub;

namespace CasuDeck.LaIrc
{
    // ansi art popout (oz dec 16 2026, web art viewer
    // parity): just the block, exact lines, colored
    // runs. window matched to the size of the art:
    // dimensions + font from core AnsiViewerSize --
    // small art small window, big art font scales down
    // to fit whole (oz dec 26: no scrollbars, fully
    // displayed; content scales with manual resize
    // too). unspecified art ground is the window theme
    // background, not black bars. esc / × closes.
    // copy-raw copies the plain text.
    //
    // multiple viewers coexist (oz dec 16 15:15 cst):
    // opening another art never closes/replaces existing
    // ones, new ones cascade offset. clicking outside
    // closes them EXCEPT clicks in the la.irc chat panel
    // (that's how more get opened) or in another viewer.
    // rule: deactivation to anything that is neither a
    // viewer nor the irc panel closes ALL open viewers --
    // they're transients. esc closes the focused viewer,
    // × its own. alt+left-drag anywhere moves a viewer.
    public sealed class AnsiViewerWindow : Window
    {
        private static readonly List<AnsiViewerWindow>
            Open = new List<AnsiViewerWindow>();
        private static int _cascade;

        private readonly TextBlock _pre;
        private readonly Viewbox _view;
        private readonly List<string> _lines;
        private bool _closing;

        public AnsiViewerWindow(IEnumerable<string> lines,
            double fontCap = AnsiViewerSize.FontCap,
            double fontFloor = AnsiViewerSize.FontFloor)
        {
            _lines = IrcFormat.SanitizeArtLines(lines);
            var work = SystemParameters.WorkArea;
            var size = AnsiViewerSize.Compute(
                _lines, work.Width, work.Height,
                fontCap, fontFloor);
            Title = "ansi art";
            Width = size.Width;
            Height = size.Height;
            MinWidth = AnsiViewerSize.MinWidth;
            MinHeight = AnsiViewerSize.MinHeight;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Topmost = false;
            ShowInTaskbar = false;
            // centered, cascaded so coexisting viewers
            // don't stack exactly; clamped on screen
            WindowStartupLocation =
                WindowStartupLocation.Manual;
            int step = (_cascade++ % 8) * 28;
            Left = Math.Max(work.Left, Math.Min(
                work.Left + (work.Width - Width) / 2 + step,
                work.Right - Width));
            Top = Math.Max(work.Top, Math.Min(
                work.Top + (work.Height - Height) / 2 + step,
                work.Bottom - Height));

            _pre = new TextBlock
            {
                FontFamily = (FontFamily)FindResource(
                    "FontMono"),
                FontSize = size.FontSize,
                // line height pinned to the core sizing
                // math so matched height is exact
                LineHeight = size.FontSize *
                    AnsiViewerSize.LineRatio,
                LineStackingStrategy =
                    LineStackingStrategy.BlockLineHeight,
                Foreground = (Brush)FindResource("Ink"),
                Background = (Brush)FindResource("Bg"),
                Padding = new Thickness(12),
                TextWrapping = TextWrapping.NoWrap,
            };
            for (int i = 0; i < _lines.Count; i++)
            {
                if (i > 0) _pre.Inlines.Add(new LineBreak());
                IrcTextRenderer.AppendFormatted(_pre,
                    _lines[i], linkify: false,
                    defaultFg: (Brush)FindResource("Ink"),
                    defaultBg: (Brush)FindResource("Bg"));
            }
            // scale-to-fit, never scroll (oz dec 26):
            // uniform both ways so manual resize keeps
            // the whole block visible; any letterbox is
            // theme background, same as the window.
            _view = new Viewbox
            {
                Child = _pre,
                Stretch = Stretch.Uniform,
                StretchDirection =
                    StretchDirection.Both,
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
            Grid.SetRow(_view, 1);
            grid.Children.Add(header);
            grid.Children.Add(_view);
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
            // alt+left-drag anywhere moves the viewer;
            // plain click focuses/selects as before
            PreviewMouseLeftButtonDown += (_, e) =>
            {
                if ((Keyboard.Modifiers &
                     ModifierKeys.Alt) != 0)
                {
                    e.Handled = true;
                    DragMove();
                }
            };
            Open.Add(this);
            Closing += (_, _) => _closing = true;
            Closed += (_, _) => Open.Remove(this);
            Deactivated += (_, _) =>
            {
                // let the newly-clicked window activate
                // first, then judge where focus went:
                // viewer or irc chat panel = stay open,
                // anything else (other app, desktop,
                // other deck surface) = close all
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (Open.Count == 0) return;
                    foreach (Window w in
                             Application.Current.Windows)
                    {
                        if (!w.IsActive) continue;
                        if (w is AnsiViewerWindow ||
                            w is IrcWindow ||
                            w.Content is IrcSurface)
                            return;
                        break;
                    }
                    foreach (var v in Open.ToList())
                        if (!v._closing) v.Close();
                }), System.Windows.Threading
                    .DispatcherPriority.Background);
            };
            // manual resize stands; the viewbox refits
            // content to whatever size oz leaves
        }

        // generation drain: viewers are module windows;
        // closing them drops the static open list so
        // the collectible context can die.
        internal static void CloseAll()
        {
            foreach (var v in Open.ToList())
                if (!v._closing) v.Close();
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

        // softWrap (oz dec 17 15:48 cst): message
        // surfaces wrap at word boundaries via core
        // IrcWrap break control; ansi art callers leave
        // it off so art lines stay byte-exact NoWrap.
        public static void AppendFormatted(TextBlock tb,
            string text, bool linkify, Brush defaultFg,
            Brush defaultBg, bool softWrap = false)
        {
            var pieces = new List<(
                IrcSegment Seg, IrcFormat.LinkPiece Piece)>();
            foreach (var seg in IrcFormat.Parse(text))
            {
                if (linkify)
                {
                    foreach (var piece in
                             IrcFormat.Linkify(seg.Text))
                        pieces.Add((seg, piece));
                }
                else
                {
                    pieces.Add((seg,
                        new IrcFormat.LinkPiece
                        { Text = seg.Text }));
                }
            }
            for (int i = 0; i < pieces.Count; i++)
            {
                // a color/link boundary inside a word is
                // not a break opportunity either
                bool joinNext = softWrap &&
                    i + 1 < pieces.Count &&
                    pieces[i].Piece.Text.Length > 0 &&
                    pieces[i + 1].Piece.Text.Length > 0 &&
                    !char.IsWhiteSpace(pieces[i].Piece
                        .Text[pieces[i].Piece.Text.Length - 1]) &&
                    !char.IsWhiteSpace(
                        pieces[i + 1].Piece.Text[0]);
                AddPiece(tb, pieces[i].Seg, pieces[i].Piece,
                    defaultFg, defaultBg,
                    softWrap: softWrap, joinNext: joinNext);
            }
        }

        public static void AddPiece(TextBlock tb,
            IrcSegment seg, IrcFormat.LinkPiece piece,
            Brush defaultFg, Brush defaultBg,
            bool marked = false, bool softWrap = false,
            bool joinNext = false)
        {
            if (piece.Text == "") return;
            var display = softWrap
                ? IrcWrap.SoftBreaks(piece.Text) +
                  (joinNext
                      ? IrcWrap.WordJoiner.ToString() : "")
                : piece.Text;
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
                var link = new Hyperlink(new Run(display))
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
                inline = new Run(display)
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
                inline.FontFamily =
                    (FontFamily)Application.Current
                        .FindResource("FontMono");
            tb.Inlines.Add(inline);
        }
    }
}
