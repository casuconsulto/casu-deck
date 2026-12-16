using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // one agent-presented view panel (oz dec 14 ~14:06,
    // docs/mcp-dialogues.md). content is agent-owned and
    // declarative only -- text/progress/table/buttons/field
    // rendered verbatim, no links, no code. layout is oz's:
    // pin + position + size persist per view_id in ini, and
    // re-posts replace blocks in place without moving the
    // window or eating field drafts. buttons/field submits
    // report via view-action; a view executes nothing itself.
    public partial class ViewWindow : Window
    {
        private readonly AppServices _services;
        private AgentView _view;
        private readonly List<FieldControls> _fieldControls =
            new List<FieldControls>();
        private readonly DispatcherTimer _layoutDebounce;
        private string _renderSignature = "";
        private int _renderedBlocks;
        private bool _placed;      // initial layout applied
        private bool _gone;        // daemon closed/expired it
        private bool _sending;

        public string ViewId => _view.ViewId;
        public AgentView View => _view;
        public bool Pinned { get; private set; }

        // pin toggled (viewId, pinned); layout moved/resized
        // (viewId, layout); oz closed the panel (viewId)
        public event Action<string, bool>? PinChanged;
        public event Action<string, ViewLayout>? LayoutChanged;
        public event Action<string>? Dismissed;

        public ViewWindow(AgentView view, ViewLayout layout,
            AppServices services)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            _services = services;
            _view = view;
            Pinned = layout.Pinned;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed &&
                    !IsOnButton(e.OriginalSource as DependencyObject))
                {
                    try { DragMove(); }
                    catch (InvalidOperationException) { }
                }
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape &&
                    !(Keyboard.FocusedElement is TextBox))
                {
                    Close();
                    e.Handled = true;
                }
            };
            _layoutDebounce = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(600),
            };
            _layoutDebounce.Tick += (_, _) =>
            {
                _layoutDebounce.Stop();
                if (_placed && !_gone)
                    LayoutChanged?.Invoke(ViewId, CurrentLayout());
            };
            LocationChanged += (_, _) => QueueLayoutSave();
            SizeChanged += (_, _) => QueueLayoutSave();
            Closed += (_, _) =>
            {
                _layoutDebounce.Stop();
                if (!_gone) Dismissed?.Invoke(ViewId);
            };
            ApplyLayout(layout);
            Render(view, draft: null);
            RefreshPinButton();
        }

        // agent re-posted / status poll repeat. immediate-
        // mode compositing (dec 14 ~14:17): unchanged surface
        // = no re-render at all (polls repeat it ~1/s; focus
        // and caret are sacred), append = composite only the
        // new blocks onto the open panel, replace = redraw
        // in place. pin/position/size never move either way;
        // scroll follows only if oz was already at the bottom.
        public void Update(AgentView view)
        {
            if (view.RenderSignature() == _renderSignature)
            {
                _view = view;
                UpdateMeta(view);
                return;
            }
            bool atBottom = Scroller.VerticalOffset >=
                Scroller.ScrollableHeight - 4;
            if (view.Title == _view.Title &&
                _renderedBlocks == _view.Blocks.Count &&
                AgentViews.IsAppend(_view.Blocks, view.Blocks))
            {
                for (int i = _view.Blocks.Count;
                     i < view.Blocks.Count; i++)
                {
                    var element = RenderBlock(view.Blocks[i]);
                    if (element != null)
                        BlocksPanel.Children.Add(element);
                }
                _view = view;
                _renderSignature = view.RenderSignature();
                _renderedBlocks = view.Blocks.Count;
                UpdateMeta(view);
                if (atBottom) ScrollToEndSoon();
                return;
            }
            var draft = CollectAnswers();
            var (focusId, caret) = CaptureFocus();
            double scroll = Scroller.VerticalOffset;
            _view = view;
            Render(view, draft);
            RestoreFocus(focusId, caret);
            RestoreScroll(scroll, atBottom);
        }

        private (string? FieldId, int Caret) CaptureFocus()
        {
            foreach (var fc in _fieldControls)
            {
                var captured = fc.CaptureFocus();
                if (captured.FieldId != null) return captured;
            }
            return (null, 0);
        }

        private void RestoreFocus(string? fieldId, int caret)
        {
            if (fieldId == null) return;
            foreach (var fc in _fieldControls)
                if (fc.RestoreFocus(fieldId, caret)) return;
        }

        private void ScrollToEndSoon() =>
            _ = Dispatcher.BeginInvoke(new Action(() =>
                Scroller.ScrollToEnd()), DispatcherPriority.Loaded);

        private void RestoreScroll(double offset, bool atBottom)
        {
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (atBottom) Scroller.ScrollToEnd();
                else if (offset > 0)
                    Scroller.ScrollToVerticalOffset(Math.Min(
                        offset, Scroller.ScrollableHeight));
            }), DispatcherPriority.Loaded);
        }

        // daemon closed/expired the view: panel goes away
        // without counting as oz dismissing it
        public void CloseGone()
        {
            _gone = true;
            Close();
        }

        public void SetPinned(bool pinned)
        {
            Pinned = pinned;
            RefreshPinButton();
        }

        private ViewLayout CurrentLayout() => new ViewLayout
        {
            Pinned = Pinned,
            X = Left,
            Y = Top,
            W = Width,
            H = Height,
        };

        private void ApplyLayout(ViewLayout layout)
        {
            if (layout.HasSize)
            {
                Width = layout.W!.Value;
                Height = layout.H!.Value;
                WindowStartupLocation = WindowStartupLocation.Manual;
            }
            if (layout.HasPosition)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                // clamp into the virtual screen so a remembered
                // spot on a now-missing monitor stays reachable
                double maxX = SystemParameters.VirtualScreenLeft +
                    SystemParameters.VirtualScreenWidth - 120;
                double maxY = SystemParameters.VirtualScreenTop +
                    SystemParameters.VirtualScreenHeight - 80;
                Left = Math.Min(Math.Max(layout.X!.Value,
                    SystemParameters.VirtualScreenLeft), maxX);
                Top = Math.Min(Math.Max(layout.Y!.Value,
                    SystemParameters.VirtualScreenTop), maxY);
            }
            Loaded += (_, _) => _placed = true;
        }

        private void QueueLayoutSave()
        {
            if (!_placed) return;
            _layoutDebounce.Stop();
            _layoutDebounce.Start();
        }

        private void RefreshPinButton()
        {
            PinBtn.Content = Pinned ? "pinned" : "pin";
            PinBtn.Style = (Style)FindResource(
                Pinned ? "PrimaryButton" : "ChipButton");
        }

        private void PinBtn_Click(object sender, RoutedEventArgs e)
        {
            Pinned = !Pinned;
            RefreshPinButton();
            PinChanged?.Invoke(ViewId, Pinned);
            LayoutChanged?.Invoke(ViewId, CurrentLayout());
            StatusText.Text = Pinned
                ? "pinned -- kept across updates/restarts, " +
                  "position/size remembered"
                : "unpinned";
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) =>
            Close();

        private static bool IsOnButton(DependencyObject? source)
        {
            while (source != null)
            {
                if (source is Button) return true;
                source = VisualTreeHelper.GetParent(source);
            }
            return false;
        }

        // ---- rendering ----

        private void Render(AgentView view,
            IReadOnlyDictionary<string, FieldAnswer>? draft)
        {
            Title = view.DisplayTitle;
            TitleText.Text = view.DisplayTitle;
            UpdateMeta(view);
            _renderSignature = view.RenderSignature();
            _renderedBlocks = view.Blocks.Count;

            BlocksPanel.Children.Clear();
            _fieldControls.Clear();
            foreach (var block in view.Blocks)
            {
                var element = RenderBlock(block);
                if (element != null)
                    BlocksPanel.Children.Add(element);
            }
            if (draft != null)
                foreach (var fc in _fieldControls)
                    fc.Restore(draft);
        }

        private void UpdateMeta(AgentView view)
        {
            var meta = "mcp view · " + view.ViewId;
            if (view.Origin != "") meta += " · from " + view.Origin;
            var expiry = Dialogue.FormatCountdown(
                view.ExpiresAt, DateTimeOffset.Now);
            if (expiry != "") meta += " · " + expiry;
            MetaText.Text = meta;
        }

        private FrameworkElement? RenderBlock(ViewBlock block)
        {
            switch (block.Type)
            {
                case ViewBlock.Text:
                    return Wrap(FieldControls.MakeReadOnlyText(
                        block.TextValue));
                case ViewBlock.Progress:
                    return RenderProgress(block);
                case ViewBlock.Table:
                    return RenderTable(block);
                case ViewBlock.Buttons:
                    return RenderButtons(block);
                case ViewBlock.Field:
                    return RenderField(block);
                default:
                    return null; // validated out in core already
            }
        }

        private static FrameworkElement Wrap(FrameworkElement inner)
        {
            inner.Margin = new Thickness(0, 0, 0, 12);
            return inner;
        }

        private FrameworkElement RenderProgress(ViewBlock block)
        {
            var panel = new StackPanel
            {
                Margin = new Thickness(0, 0, 0, 12),
            };
            panel.Children.Add(new TextBlock
            {
                Text = block.ProgressText,
                Style = (Style)FindResource("BaseText"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 5),
            });
            double f = block.ProgressFraction;
            var bar = new Grid { Height = 10 };
            bar.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(f, GridUnitType.Star),
            });
            bar.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1 - f, GridUnitType.Star),
            });
            var track = new Border
            {
                Background = (Brush)FindResource("Panel2"),
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(5),
            };
            Grid.SetColumnSpan(track, 2);
            bar.Children.Add(track);
            if (f > 0)
            {
                var fill = new Border
                {
                    Background = (Brush)FindResource("Accent"),
                    CornerRadius = new CornerRadius(5),
                };
                Grid.SetColumn(fill, 0);
                bar.Children.Add(fill);
            }
            panel.Children.Add(bar);
            return panel;
        }

        private FrameworkElement RenderTable(ViewBlock block)
        {
            var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            int cols = Math.Max(1, block.Columns.Count);
            for (int c = 0; c < cols; c++)
                grid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                });
            int rowIndex = 0;
            if (block.Columns.Count > 0)
            {
                grid.RowDefinitions.Add(new RowDefinition
                    { Height = GridLength.Auto });
                for (int c = 0; c < block.Columns.Count; c++)
                {
                    var cell = Cell(block.Columns[c], header: true);
                    Grid.SetRow(cell, 0);
                    Grid.SetColumn(cell, c);
                    grid.Children.Add(cell);
                }
                rowIndex = 1;
            }
            foreach (var row in block.Rows)
            {
                grid.RowDefinitions.Add(new RowDefinition
                    { Height = GridLength.Auto });
                for (int c = 0; c < row.Count && c < cols; c++)
                {
                    var cell = Cell(row[c], header: false,
                        stripe: rowIndex % 2 == 0);
                    Grid.SetRow(cell, rowIndex);
                    Grid.SetColumn(cell, c);
                    grid.Children.Add(cell);
                }
                rowIndex++;
            }
            return grid;
        }

        private Border Cell(string text, bool header,
            bool stripe = false)
        {
            return new Border
            {
                Background = header || stripe
                    ? (Brush)FindResource("Panel2")
                    : Brushes.Transparent,
                BorderBrush = (Brush)FindResource("Line"),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(7, 4, 7, 4),
                Child = new TextBlock
                {
                    Text = text,
                    Style = (Style)FindResource("BaseText"),
                    FontSize = 11.5,
                    FontWeight = header
                        ? FontWeights.Bold
                        : FontWeights.Normal,
                    Foreground = header
                        ? (Brush)FindResource("Accent")
                        : (Brush)FindResource("Ink"),
                    TextWrapping = TextWrapping.Wrap,
                },
            };
        }

        private FrameworkElement RenderButtons(ViewBlock block)
        {
            var row = new WrapPanel
            {
                Margin = new Thickness(0, 0, 0, 12),
            };
            foreach (var btn in block.ButtonList)
            {
                var button = new Button
                {
                    Content = btn.Label,
                    Tag = btn.Id,
                    Style = (Style)FindResource("ChipButton"),
                    Margin = new Thickness(0, 0, 8, 6),
                    Padding = new Thickness(14, 7, 14, 7),
                    FontSize = 12,
                    Cursor = Cursors.Hand,
                };
                if (btn.Danger)
                    button.Foreground = (Brush)FindResource("Pink");
                var id = btn.Id;
                button.Click += (_, _) => _ = SendActionAsync(id);
                row.Children.Add(button);
            }
            return row;
        }

        private FrameworkElement RenderField(ViewBlock block)
        {
            var panel = new StackPanel();
            if (block.FieldDef == null) return panel;
            var controls = new FieldControls(
                new[] { block.FieldDef }, () => { },
                binds: _services.Binds);
            _fieldControls.Add(controls);
            panel.Children.Add(controls.Root);
            var submit = new Button
            {
                Content = "submit",
                Style = (Style)FindResource("PrimaryButton"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 12),
                Cursor = Cursors.Hand,
            };
            submit.Click += (_, _) => _ = SendActionAsync(null);
            panel.Children.Add(submit);
            return panel;
        }

        private Dictionary<string, FieldAnswer> CollectAnswers()
        {
            var answers = new Dictionary<string, FieldAnswer>();
            foreach (var fc in _fieldControls)
                foreach (var kv in fc.Collect())
                    answers[kv.Key] = kv.Value;
            return answers;
        }

        private async Task SendActionAsync(string? buttonId)
        {
            if (_sending) return;
            var answers = CollectAnswers();
            var errors = AgentViews.ValidateAction(
                _view, buttonId, answers);
            if (errors.Count > 0)
            {
                StatusText.Foreground = (Brush)FindResource("Pink");
                StatusText.Text = string.Join("; ", errors);
                return;
            }
            _sending = true;
            try
            {
                var args = AgentViews.BuildActionArgs(
                    _view, buttonId, answers, via: "wpf");
                var error = await _services.SendAsync(
                    AgentViews.ActionVerb, args, ensureDaemon: false);
                if (error != "")
                {
                    StatusText.Foreground =
                        (Brush)FindResource("Pink");
                    StatusText.Text = error;
                    return;
                }
                _services.Log.Write("mcp view action: " + ViewId +
                    " button=" + (buttonId ?? "(field submit)"));
                StatusText.Foreground = (Brush)FindResource("Muted");
                StatusText.Text = "sent" +
                    (buttonId != null ? ": " + buttonId : "") +
                    " -- agent has it";
            }
            catch (Exception ex)
            {
                _services.Log.Error("view action", ex);
                StatusText.Foreground = (Brush)FindResource("Pink");
                StatusText.Text = ex.Message;
            }
            finally { _sending = false; }
        }
    }
}
