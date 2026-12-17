using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // approvals queue (oz dec 16 2026 ~02:21 cst): the hub
    // view every pending approval goes to. canonical list +
    // detail with class, policy, countdown, requested-at;
    // yes/no/other per selected entry. new approvals land
    // here and surface via toast + tray count instead of
    // popping a focus-stealing card (dialogues still pop).
    // closing the queue does NOT pause veto timers -- lapsing
    // unseen is the point for updates; focusing/typing in
    // other-text does pause, and the paused state shows.
    public partial class ApprovalsWindow : Window
    {
        private readonly AppServices _services;
        private readonly Func<PendingDialogue, string, string?,
            string?, Task> _answer;
        private readonly Action<string, bool> _setPaused;
        private readonly Action<string> _openCard;
        private readonly ObservableCollection<Row> _rows =
            new ObservableCollection<Row>();
        private List<PendingDialogue> _approvals =
            new List<PendingDialogue>();
        private string _otherKind = Dialogue.OtherNoInstead;
        private bool _sending;
        private readonly DispatcherTimer _tick;

        private sealed class Row : INotifyPropertyChanged
        {
            public string Id { get; set; } = "";
            private string _text = "";
            public string Text
            {
                get => _text;
                set
                {
                    if (_text == value) return;
                    _text = value;
                    PropertyChanged?.Invoke(this,
                        new PropertyChangedEventArgs(nameof(Text)));
                }
            }
            public event PropertyChangedEventHandler? PropertyChanged;
        }

        public ApprovalsWindow(AppServices services,
            Func<PendingDialogue, string, string?, string?, Task> answer,
            Action<string, bool> setPaused,
            Action<string> openCard)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            _services = services;
            _answer = answer;
            _setPaused = setPaused;
            _openCard = openCard;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); }
                    catch (InvalidOperationException) { }
                }
            };
            PreviewKeyDown += OnPreviewKeyDown;
            QueueList.ItemsSource = _rows;
            QueueList.AddHandler(
                ScrollViewer.ScrollChangedEvent,
                new ScrollChangedEventHandler((_, _) =>
                    RefreshVisibleIds()));
            LayoutUpdated += (_, _) => RefreshVisibleIds();
            OtherBox.GotKeyboardFocus += (_, _) =>
            {
                if (Selected != null)
                    _setPaused(Selected.Id, true);
            };
            OtherBox.LostKeyboardFocus += (_, _) =>
            {
                if (Selected != null)
                    _setPaused(Selected.Id, false);
            };
            ShortcutTooltip.Apply(YesBtn, "approve",
                "approve-top", _services.Binds);
            ShortcutTooltip.Apply(NoBtn, "veto",
                "veto-top", _services.Binds);
            _tick = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250),
            };
            _tick.Tick += (_, _) => RefreshCountdowns();
            _tick.Start();
            Closed += (_, _) => _tick.Stop();
            HintText.Text =
                "y / n answer the selected entry · o other · " +
                "esc closes (timers keep running)";
            RefreshDetail();
        }

        public PendingDialogue? Selected =>
            QueueList.SelectedItem is Row row
                ? _approvals.FirstOrDefault(d => d.Id == row.Id)
                : null;

        public string SelectedId => Selected?.Id ?? "";

        // entries whose rows are actually inside the list
        // viewport right now -- the visible-only guard input
        public HashSet<string> VisibleIds { get; } =
            new HashSet<string>();

        public bool QueueOnScreen =>
            IsVisible && WindowState != WindowState.Minimized;

        // called from the status poll while open (and once on
        // open): rebuild rows, keep selection by id, never
        // steal selection for a new arrival
        public void Update(IReadOnlyList<PendingDialogue> pending)
        {
            _approvals = ApprovalsQueue.QueueEntries(
                pending.ToList());
            var selectedId = SelectedId;
            var now = DateTimeOffset.Now;
            _rows.Clear();
            foreach (var d in _approvals)
                _rows.Add(new Row
                {
                    Id = d.Id,
                    Text = ApprovalsQueue.RowText(d, now),
                });
            QueueEmpty.Visibility = _rows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            QueueList.Visibility = _rows.Count == 0
                ? Visibility.Collapsed : Visibility.Visible;
            CountText.Text =
                ApprovalsQueue.CountLabel(_approvals.Count);
            var restore = _rows.FirstOrDefault(
                r => r.Id == selectedId) ?? _rows.FirstOrDefault();
            if (restore != null &&
                !ReferenceEquals(QueueList.SelectedItem, restore))
                QueueList.SelectedItem = restore;
            RefreshDetail();
            RefreshVisibleIds();
        }

        private void RefreshCountdowns()
        {
            var now = DateTimeOffset.Now;
            foreach (var row in _rows)
            {
                var d = _approvals.FirstOrDefault(x => x.Id == row.Id);
                if (d != null)
                    row.Text = ApprovalsQueue.RowText(d, now);
            }
            if (Selected != null)
                DetailMeta.Text = ApprovalsQueue.DetailMeta(
                    Selected, now);
        }

        private void RefreshVisibleIds()
        {
            VisibleIds.Clear();
            if (!QueueOnScreen) return;
            var viewport = new Rect(0, 0,
                QueueList.ActualWidth, QueueList.ActualHeight);
            foreach (var row in _rows)
            {
                if (QueueList.ItemContainerGenerator
                        .ContainerFromItem(row) is not FrameworkElement el)
                    continue;
                if (!el.IsVisible) continue;
                try
                {
                    var bounds = el.TransformToAncestor(QueueList)
                        .TransformBounds(new Rect(0, 0,
                            el.ActualWidth, el.ActualHeight));
                    if (viewport.IntersectsWith(bounds))
                        VisibleIds.Add(row.Id);
                }
                catch (InvalidOperationException)
                {
                    // container mid-layout; next tick re-checks
                }
            }
        }

        private void RefreshDetail()
        {
            var d = Selected;
            DetailPanel.IsEnabled = d != null && !_sending;
            if (d == null)
            {
                DetailTitle.Text = "nothing waiting";
                DetailMeta.Text =
                    "approvals land here with their policy and " +
                    "countdown; veto entries auto-approve at " +
                    "lapse unless you say no";
                BodyHost.Content = null;
                ArgsHost.Content = null;
                return;
            }
            DetailTitle.Text = d.DisplayTitle;
            DetailMeta.Text = ApprovalsQueue.DetailMeta(
                d, DateTimeOffset.Now);
            BodyHost.Content = FieldControls.MakeReadOnlyText(
                d.DisplayBody);
            ArgsHost.Content = d.ArgsJson != "" && d.ArgsJson != "{}"
                ? FieldControls.MakeReadOnlyText(
                    "args: " + d.ArgsJson, muted: true, fontSize: 11)
                : null;
            PauseBtn.Content = d.Paused
                ? "resume timer" : "pause timer";
            var proposal = d.IsProposal;
            ProposalPanel.Visibility = proposal
                ? Visibility.Visible : Visibility.Collapsed;
            AnswerPanel.Visibility = proposal
                ? Visibility.Collapsed : Visibility.Visible;
            OtherLabel.Visibility = proposal
                ? Visibility.Collapsed : Visibility.Visible;
            OtherKindPanel.Visibility = proposal
                ? Visibility.Collapsed : Visibility.Visible;
            OtherBox.Visibility = proposal
                ? Visibility.Collapsed : Visibility.Visible;
            OtherSubmitPanel.Visibility = proposal
                ? Visibility.Collapsed : Visibility.Visible;
            if (proposal)
                ArgsHost.Content = FieldControls.MakeReadOnlyText(
                    "signing happens on your phone passkey " +
                    "approve page. deck is notification-only.\n" +
                    d.ApproveUrl, muted: true, fontSize: 11);
            RefreshOtherKind();
        }

        private void RefreshOtherKind()
        {
            bool yesAnd = _otherKind == Dialogue.OtherYesAnd;
            YesAndBtn.Opacity = yesAnd ? 1.0 : 0.55;
            NoInsteadBtn.Opacity = yesAnd ? 0.55 : 1.0;
        }

        public void FocusOther()
        {
            if (!IsVisible) Show();
            Activate();
            OtherBox.Focus();
            OtherBox.CaretIndex = OtherBox.Text.Length;
        }

        public void Select(string id)
        {
            var row = _rows.FirstOrDefault(r => r.Id == id);
            if (row == null) return;
            QueueList.SelectedItem = row;
            QueueList.ScrollIntoView(row);
            RefreshVisibleIds();
        }

        private void OpenApproveBtn_Click(object sender,
            RoutedEventArgs e)
        {
            if (Selected?.IsProposal != true ||
                Selected.ApproveUrl == "") return;
            try
            {
                Process.Start(new ProcessStartInfo(
                    Selected.ApproveUrl) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                StatusText.Text = "open failed: " + ex.Message;
            }
        }

        private void CopyApproveBtn_Click(object sender,
            RoutedEventArgs e)
        {
            if (Selected?.IsProposal != true ||
                Selected.ApproveUrl == "") return;
            Clipboard.SetText(Selected.ApproveUrl);
            StatusText.Text = "approve link copied";
        }

        private async Task AnswerAsync(string decision,
            string? otherKind = null, string? text = null)
        {
            var d = Selected;
            if (d == null || d.IsProposal || _sending) return;
            _sending = true;
            RefreshDetail();
            try
            {
                await _answer(d, decision, otherKind, text);
                OtherBox.Text = "";
                StatusText.Text = "answered: " + d.DisplayTitle;
            }
            finally
            {
                _sending = false;
                RefreshDetail();
            }
        }

        private void QueueList_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            RefreshDetail();
            RefreshVisibleIds();
        }

        private void YesBtn_Click(object sender, RoutedEventArgs e) =>
            _ = AnswerAsync(Dialogue.DecisionYes);

        private void NoBtn_Click(object sender, RoutedEventArgs e) =>
            _ = AnswerAsync(Dialogue.DecisionNo);

        private void PauseBtn_Click(object sender, RoutedEventArgs e)
        {
            if (Selected == null) return;
            _setPaused(Selected.Id, !Selected.Paused);
        }

        private void CardBtn_Click(object sender, RoutedEventArgs e)
        {
            if (Selected != null) _openCard(Selected.Id);
        }

        private void YesAndBtn_Click(object sender, RoutedEventArgs e)
        {
            _otherKind = Dialogue.OtherYesAnd;
            RefreshOtherKind();
            OtherBox.Focus();
        }

        private void NoInsteadBtn_Click(object sender, RoutedEventArgs e)
        {
            _otherKind = Dialogue.OtherNoInstead;
            RefreshOtherKind();
            OtherBox.Focus();
        }

        private void OtherSubmitBtn_Click(object sender,
            RoutedEventArgs e)
        {
            var text = OtherBox.Text.Trim();
            if (text == "")
            {
                StatusText.Text = "other needs its text";
                OtherBox.Focus();
                return;
            }
            _ = AnswerAsync(Dialogue.DecisionOther, _otherKind, text);
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
                return;
            }
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            if (Keyboard.FocusedElement is TextBox) return;
            switch (e.Key)
            {
                case Key.Y:
                    _ = AnswerAsync(Dialogue.DecisionYes);
                    e.Handled = true;
                    break;
                case Key.N:
                    _ = AnswerAsync(Dialogue.DecisionNo);
                    e.Handled = true;
                    break;
                case Key.O:
                    FocusOther();
                    e.Handled = true;
                    break;
            }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) =>
            Close();
    }
}
