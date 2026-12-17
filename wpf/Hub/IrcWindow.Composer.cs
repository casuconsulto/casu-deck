using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core.Hub;

namespace LaplayaWpf.Windows
{
    // la.irc terminal composer (oz dec 16 22:51 cst):
    // readline editing + history + reverse search (core
    // Readline.cs), prompt glyph, Share Tech Mono
    // (bundled, OFL; config fallback chain), custom
    // halfblock/underscore/block/bar caret.
    //
    // key order in Composer_PreviewKeyDown: paste,
    // slash popup, reverse search, readline, tab, enter.
    // panel alt-nav (alt+up/down/u/1-9/j/c/n/a/m) is
    // never claimed here; alt+b/f/d/y are free.
    public partial class IrcWindow
    {
        private readonly ReadlineEditor _readline =
            new ReadlineEditor();
        private ReadlineEditor.ReverseSearch? _revSearch;
        private DispatcherTimer? _caretTimer;
        private bool _caretOn = true;
        private string _caretStyle = "halfblock";
        private double _caretGapPx = 2;
        private bool _applyingEdit;

        [DllImport("user32.dll")]
        private static extern uint GetCaretBlinkTime();

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern bool SystemParametersInfo(
            uint action, uint param, ref bool value,
            uint winIni);

        private void ApplyTerminalComposer()
        {
            var cfg = _services.Config;
            _readline.SetHistoryMax(cfg.ComposerHistoryMax);
            // enter sends; send button opt-in only
            // (oz dec 16 23:06 cst)
            SendBtn.Visibility = cfg.ComposerShowSendButton
                ? Visibility.Visible
                : Visibility.Collapsed;
            _caretGapPx = cfg.CaretGapPx;
            ComposerPrompt.Text = cfg.ComposerPrompt;
            var font = ComposerFontFamily(cfg.ComposerFont);
            Composer.FontFamily = font;
            ComposerPrompt.FontFamily = font;
            _caretStyle =
                ReadlineEditor.NormalizeCaretStyle(
                    cfg.CaretStyle);
            // custom caret replaces the native one; bar
            // style IS the native caret
            Composer.CaretBrush = _caretStyle == "bar"
                ? (Brush)FindResource("Accent")
                : Brushes.Transparent;
            StartCaretBlink(cfg.CaretBlinkMs);
            Composer.AddHandler(
                ScrollViewer.ScrollChangedEvent,
                new ScrollChangedEventHandler(
                    (_, _) => UpdateCaret()));
            Composer.SizeChanged +=
                (_, _) => UpdateCaret();
            UpdateCaret();
        }

        // bundled Share Tech Mono (Fonts/, OFL) first,
        // then the config chain for anything it lacks
        // or if the resource ever goes missing
        private static FontFamily ComposerFontFamily(
            string chain)
        {
            try
            {
                return new FontFamily(
                    new Uri("pack://application:,,,/"),
                    "./Fonts/#Share Tech Mono, " + chain);
            }
            catch
            {
                return new FontFamily(chain);
            }
        }

        private void StartCaretBlink(int configMs)
        {
            _caretTimer?.Stop();
            int ms = configMs;
            if (ms <= 0)
            {
                // system blink; INFINITE (0xffffffff)
                // means the user turned blinking off
                uint sys = 0;
                try { sys = GetCaretBlinkTime(); }
                catch { }
                ms = sys == 0 || sys == 0xffffffff
                    ? 0 : (int)sys;
                // reduce-motion: client-area animation
                // off = solid caret
                bool anim = true;
                try
                {
                    // SPI_GETCLIENTAREAANIMATION 0x1042
                    if (SystemParametersInfo(0x1042, 0,
                            ref anim, 0) && !anim)
                        ms = 0;
                }
                catch { }
            }
            _caretOn = true;
            if (ms <= 0 || _caretStyle == "bar")
            {
                UpdateCaret();
                return;
            }
            _caretTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(ms),
            };
            _caretTimer.Tick += (_, _) =>
            {
                _caretOn = !_caretOn;
                UpdateCaret();
            };
            _caretTimer.Start();
        }

        private void Composer_FocusChanged(object sender,
            RoutedEventArgs e)
        {
            ComposerBorder.BorderBrush =
                Composer.IsKeyboardFocused
                    ? (Brush)FindResource("Accent")
                    : (Brush)FindResource("Line");
            _caretOn = true;
            UpdateCaret();
        }

        private void Composer_SelectionChanged(
            object sender, RoutedEventArgs e)
        {
            _caretOn = true;
            UpdateCaret();
        }

        private void UpdateCaret()
        {
            // rect is stale until layout settles after a
            // text/caret change; one deferred pass
            Dispatcher.BeginInvoke(new Action(
                UpdateCaretNow), DispatcherPriority.Loaded);
            UpdateCaretNow();
        }

        private void UpdateCaretNow()
        {
            if (_caretStyle == "bar" ||
                !Composer.IsKeyboardFocused || !_caretOn ||
                Composer.SelectionLength > 0)
            {
                CaretBlock.Visibility = Visibility.Collapsed;
                return;
            }
            Rect r;
            try
            {
                r = Composer.GetRectFromCharacterIndex(
                    Composer.CaretIndex);
            }
            catch
            {
                CaretBlock.Visibility = Visibility.Collapsed;
                return;
            }
            if (r.IsEmpty || double.IsNaN(r.X))
            {
                CaretBlock.Visibility = Visibility.Collapsed;
                return;
            }
            double charW = MeasureCharWidth();
            double h = r.Height > 0
                ? r.Height : Composer.FontSize * 1.4;
            double blockH, top;
            switch (_caretStyle)
            {
                case "underscore":
                    blockH = 2;
                    top = r.Y + h - 2;
                    break;
                case "block":
                    blockH = h;
                    top = r.Y;
                    break;
                default: // halfblock
                    blockH = h / 2;
                    top = r.Y + h / 2;
                    break;
            }
            CaretBlock.Width = Math.Max(4, charW);
            CaretBlock.Height = blockH;
            CaretBlock.Opacity =
                _caretStyle == "block" ? 0.55 : 0.9;
            // gap off the last glyph (oz dec 16 23:07
            // cst), clamped inside the composer
            double caretX = r.X + _caretGapPx;
            if (Composer.ActualWidth > 0)
                caretX = Math.Min(caretX,
                    Math.Max(r.X, Composer.ActualWidth -
                        CaretBlock.Width));
            Canvas.SetLeft(CaretBlock, caretX);
            Canvas.SetTop(CaretBlock, top);
            CaretBlock.Visibility = Visibility.Visible;
        }

        private double MeasureCharWidth()
        {
            try
            {
                var ft = new FormattedText("M",
                    System.Globalization.CultureInfo
                        .InvariantCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(Composer.FontFamily,
                        Composer.FontStyle,
                        Composer.FontWeight,
                        Composer.FontStretch),
                    Composer.FontSize, Brushes.Black,
                    VisualTreeHelper.GetDpi(this).PixelsPerDip);
                return ft.Width;
            }
            catch
            {
                return Composer.FontSize * 0.6;
            }
        }

        // ---- readline routing ----

        private EditState ComposerState() => new EditState(
            Composer.Text, Composer.CaretIndex,
            Composer.SelectionStart == Composer.CaretIndex
                ? Composer.SelectionStart +
                  Composer.SelectionLength
                : Composer.SelectionStart);

        private void ApplyEditState(EditState s)
        {
            _applyingEdit = true;
            try
            {
                if (s.Text != Composer.Text)
                    Composer.Text = s.Text;
                Composer.Focus();
                if (s.HasSelection)
                    Composer.Select(s.SelStart,
                        s.SelEnd - s.SelStart);
                else
                    Composer.CaretIndex = s.Caret;
            }
            finally { _applyingEdit = false; }
            UpdateCaret();
        }

        // returns true when the key was consumed
        private bool TryReadlineKey(Key key,
            ModifierKeys mods)
        {
            bool ctrl = (mods & ModifierKeys.Control) != 0;
            bool alt = (mods & ModifierKeys.Alt) != 0;
            bool shift = (mods & ModifierKeys.Shift) != 0;
            ReadlineOp op = ReadlineOp.None;
            if (ctrl && !alt && !shift)
            {
                switch (key)
                {
                    case Key.A: op = ReadlineOp.LineStart; break;
                    case Key.E: op = ReadlineOp.LineEnd; break;
                    case Key.B: op = ReadlineOp.CharBack; break;
                    case Key.K: op = ReadlineOp.KillToEnd; break;
                    case Key.U: op = ReadlineOp.KillToStart; break;
                    case Key.W: op = ReadlineOp.KillWordBackWs; break;
                    case Key.Y: op = ReadlineOp.Yank; break;
                    case Key.D: op = ReadlineOp.DeleteChar; break;
                    case Key.P: op = ReadlineOp.HistoryPrev; break;
                    case Key.N: op = ReadlineOp.HistoryNext; break;
                    case Key.Left: op = ReadlineOp.WordBack; break;
                    case Key.Right: op = ReadlineOp.WordForward; break;
                    case Key.Back: op = ReadlineOp.KillWordBack; break;
                    case Key.Delete: op = ReadlineOp.KillWordForward; break;
                    case Key.R:
                        BeginReverseSearch();
                        return true;
                }
            }
            else if (alt && !ctrl && !shift)
            {
                switch (key)
                {
                    case Key.B: op = ReadlineOp.WordBack; break;
                    case Key.F: op = ReadlineOp.WordForward; break;
                    case Key.D: op = ReadlineOp.KillWordForward; break;
                    case Key.Y: op = ReadlineOp.YankPop; break;
                    case Key.Back: op = ReadlineOp.KillWordBack; break;
                }
            }
            else if (!ctrl && !alt && !shift &&
                     (key == Key.Up || key == Key.Down))
            {
                // history only single-line / at the
                // multiline edge; interior lines keep
                // stock caret movement
                if (!ComposerAtHistoryEdge(key == Key.Up))
                    return false;
                op = key == Key.Up
                    ? ReadlineOp.HistoryPrev
                    : ReadlineOp.HistoryNext;
            }
            if (op == ReadlineOp.None) return false;
            ApplyEditState(_readline.Apply(op,
                ComposerState()));
            return true;
        }

        private bool ComposerAtHistoryEdge(bool up)
        {
            if (!Composer.Text.Contains("\n")) return true;
            try
            {
                int line = Composer
                    .GetLineIndexFromCharacterIndex(
                        Composer.CaretIndex);
                return up
                    ? line <= 0
                    : line >= Composer.LineCount - 1;
            }
            catch
            {
                return true;
            }
        }

        // ---- reverse search ----

        private void BeginReverseSearch()
        {
            _revSearch = _readline.BeginReverseSearch(
                ComposerState());
            RenderReverseSearch();
        }

        private void RenderReverseSearch()
        {
            if (_revSearch == null) return;
            ComposerPrompt.Text =
                (_revSearch.Failed ? "failed " : "") +
                "reverse-i-search `" + _revSearch.Query +
                "': ";
            if (_revSearch.Match != "")
                ApplyEditState(new EditState(
                    _revSearch.Match,
                    _revSearch.Match.Length));
        }

        private void EndReverseSearch(bool accept)
        {
            if (_revSearch == null) return;
            string original = _revSearch.Original;
            _revSearch = null;
            ComposerPrompt.Text =
                _services.Config.ComposerPrompt;
            if (!accept)
                ApplyEditState(new EditState(original,
                    original.Length));
            UpdateCaret();
        }

        // returns true when consumed
        private bool TryReverseSearchKey(Key key,
            ModifierKeys mods)
        {
            if (_revSearch == null) return false;
            bool ctrl = (mods & ModifierKeys.Control) != 0;
            if (ctrl && key == Key.R)
            {
                _revSearch.Step(-1);
                RenderReverseSearch();
                return true;
            }
            if (ctrl && key == Key.S)
            {
                _revSearch.Step(1);
                RenderReverseSearch();
                return true;
            }
            if (key == Key.Back && !ctrl)
            {
                _revSearch.Backspace();
                RenderReverseSearch();
                return true;
            }
            if (key == Key.Enter || key == Key.Escape ||
                (ctrl && key == Key.G))
            {
                EndReverseSearch(key == Key.Enter);
                return true;
            }
            // any other ctrl/alt chord ends search and
            // falls through to its normal meaning
            if (ctrl || (mods & ModifierKeys.Alt) != 0)
                EndReverseSearch(accept: true);
            return false;
        }

        private void Composer_PreviewTextInput(
            object sender, TextCompositionEventArgs e)
        {
            if (_revSearch == null) return;
            foreach (char c in e.Text)
                if (!char.IsControl(c))
                    _revSearch.Type(c);
            RenderReverseSearch();
            e.Handled = true;
        }
    }
}
