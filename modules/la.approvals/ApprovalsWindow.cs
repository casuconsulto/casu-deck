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
using CasuDeck.Contracts;

namespace CasuDeck.LaApprovals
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
    // la.approvals module (dec 20 2026 extraction):
    // loose xaml + host seam (contracts v5); the
    // shell lends daemon verbs, badge/toast chrome,
    // and the proposal passkey signer.
    public partial class ApprovalsWindow : Window
    {
        private readonly IModuleHostContext _host;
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
        private readonly ObservableCollection<Row> _historyRows =
            new ObservableCollection<Row>();
        private List<ApprovalHistoryEntry> _history =
            new List<ApprovalHistoryEntry>();
        private string _historyNext = "";
        private bool _historyLoaded;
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

        public ApprovalsWindow(IModuleHostContext host,
            Func<PendingDialogue, string, string?, string?, Task> answer,
            Action<string, bool> setPaused,
            Action<string> openCard)
        {
            LoadLooseXaml();
            host.AttachWindowDrag(this);
            _host = host;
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
            host.ApplyShortcutTooltip(YesBtn, "approve",
                "approve-top");
            host.ApplyShortcutTooltip(NoBtn, "veto",
                "veto-top");
            _tick = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250),
            };
            _tick.Tick += (_, _) => RefreshCountdowns();
            _tick.Start();
            Closed += (_, _) => _tick.Stop();
            HintText.Text =
                "y / n answer selected (proposals: passkey " +
                "sign) · o other · esc closes " +
                "(timers keep running)";
            HistoryList.ItemsSource = _historyRows;
            foreach (var k in new[] { "all kinds", "approval",
                "proposal", "grant", "update", "exec",
                "ssh", "dialogue" })
                HistoryKindBox.Items.Add(k);
            HistoryKindBox.SelectedIndex = 0;
            foreach (var r in new[] { "all resolutions",
                "approved", "denied", "auto-approved",
                "expired", "refused", "timeout", "other" })
                HistoryResolutionBox.Items.Add(r);
            HistoryResolutionBox.SelectedIndex = 0;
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
            BodyHost.Content = _host.MakeReadOnlyText(
                d.DisplayBody);
            ArgsHost.Content = d.ArgsJson != "" && d.ArgsJson != "{}"
                ? _host.MakeReadOnlyText(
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
                ArgsHost.Content = _host.MakeReadOnlyText(
                    "yes/no here triggers passkey auth " +
                    "(windows hello / passkey picker) and " +
                    "signs the canonical proposal bytes. " +
                    "no plain yes.\n" +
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

        private async void ProposalYesBtn_Click(object sender,
            RoutedEventArgs e) => await SignProposalAsync(true);

        private async void ProposalNoBtn_Click(object sender,
            RoutedEventArgs e) => await SignProposalAsync(false);

        // keybind entry (ctrl+alt+win+y/n on a visible
        // proposal toast/card): same flow as the buttons --
        // canonical bytes render in the detail pane before
        // the passkey picker opens
        public Task SignSelectedProposalAsync(bool approve) =>
            SignProposalAsync(approve);

        private async Task SignProposalAsync(bool approve)
        {
            var d = Selected;
            if (d?.IsProposal != true || _sending) return;
            _sending = true;
            RefreshDetail();
            try
            {
                StatusText.Text = "fetching proposal\u2026";
                var payload = await _host
                    .FetchProposalAsync(
                        d.Id, d.ProposalKind);
                if (!payload.Ok)
                {
                    StatusText.Text = "refusing to sign: " +
                        string.Join("; ", payload.Problems);
                    return;
                }
                // what oz signs is the canonical bytes;
                // render them before the passkey picker
                // opens. the shell signer re-fetches and
                // refuses on canonical-hash mismatch, so
                // rendered bytes are signed bytes.
                ArgsHost.Content = _host.MakeReadOnlyText(
                    payload.CanonicalRender, fontSize: 11);
                StatusText.Text = "passkey auth\u2026";
                var hwnd = new System.Windows.Interop
                    .WindowInteropHelper(this).Handle;
                StatusText.Text = await _host
                    .SignProposalAsync(d.Id,
                        d.ProposalKind, approve, hwnd,
                        payload.CanonicalHash);
            }
            catch (Exception ex)
            {
                StatusText.Text = "signing failed: " +
                    ex.Message + " \u2014 approve link still works";
                _host.LogError("proposal signing", ex);
            }
            finally
            {
                _sending = false;
                RefreshDetail();
            }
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
            // universal keys in-queue too (oz dec 18
            // 15:25 cst): y/n on a selected proposal signs
            // via passkey (canonical renders first), never
            // the old silent no-op; o on a proposal has no
            // other-text, say so instead of focusing a
            // hidden box
            switch (e.Key)
            {
                case Key.Y:
                    if (Selected?.IsProposal == true)
                        _ = SignProposalAsync(true);
                    else
                        _ = AnswerAsync(Dialogue.DecisionYes);
                    e.Handled = true;
                    break;
                case Key.N:
                    if (Selected?.IsProposal == true)
                        _ = SignProposalAsync(false);
                    else
                        _ = AnswerAsync(Dialogue.DecisionNo);
                    e.Handled = true;
                    break;
                case Key.O:
                    if (Selected?.IsProposal == true)
                        StatusText.Text =
                            "proposals have no other-text -- " +
                            "y signs, n signed-denies";
                    else
                        FocusOther();
                    e.Handled = true;
                    break;
            }
        }


        // ---- history tab (docs/approval-history.md) ----
        private void PendingTabBtn_Click(object sender,
            RoutedEventArgs e) => ShowHistory(false);

        private void HistoryTabBtn_Click(object sender,
            RoutedEventArgs e) => ShowHistory(true);

        private void ShowHistory(bool history)
        {
            HistoryShowing = history;
            PendingPanel.Visibility = history
                ? Visibility.Collapsed : Visibility.Visible;
            HistoryPanel.Visibility = history
                ? Visibility.Visible : Visibility.Collapsed;
            if (history && !_historyLoaded)
                _ = LoadHistoryAsync(refresh: true, append: false);
        }

        private string HistoryFilter(ComboBox box) =>
            box.SelectedItem is string v &&
            !v.StartsWith("all ") ? v : "";

        private void HistoryFilter_Changed(object sender,
            SelectionChangedEventArgs e)
        {
            if (_historyLoaded)
                _ = LoadHistoryAsync(refresh: false,
                    append: false);
        }

        private void HistoryRefreshBtn_Click(object sender,
            RoutedEventArgs e) =>
            _ = LoadHistoryAsync(refresh: true, append: false);

        private void HistoryMoreBtn_Click(object sender,
            RoutedEventArgs e) =>
            _ = LoadHistoryAsync(refresh: false, append: true);

        private async Task LoadHistoryAsync(bool refresh,
            bool append)
        {
            try
            {
                var resp = await _host
                    .QueryDaemonVerbAsync(
                        ApprovalHistory.Verb,
                        ApprovalHistory.Args(50,
                            append ? _historyNext : "",
                            HistoryFilter(HistoryKindBox),
                            HistoryFilter(
                                HistoryResolutionBox),
                            refresh).ToJsonString());
                if (!resp.Ok)
                {
                    HistorySyncText.Text =
                        "history unavailable (older daemon?)";
                    return;
                }
                var page = ApprovalHistory.Parse(resp.RawJson);
                if (!append)
                {
                    _history.Clear();
                    _historyRows.Clear();
                }
                foreach (var entry in page.Entries)
                {
                    _history.Add(entry);
                    _historyRows.Add(new Row
                    {
                        Id = entry.Id,
                        Text = entry.RowText(),
                    });
                }
                _historyNext = page.NextBefore;
                HistoryMoreBtn.IsEnabled = _historyNext != "";
                HistorySyncText.Text = page.SyncStatus +
                    " · " + _history.Count + " shown";
                _historyLoaded = true;
                if (refresh)
                {
                    // sync runs async daemon-side; re-read
                    // once so fresh ledger entries land
                    await Task.Delay(1200);
                    await LoadHistoryAsync(refresh: false,
                        append: false);
                }
            }
            catch (Exception ex)
            {
                HistorySyncText.Text =
                    "history failed: " + ex.Message;
            }
        }

        private void HistoryList_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            var idx = HistoryList.SelectedIndex;
            HistoryDetail.Text = idx >= 0 &&
                idx < _history.Count
                ? _history[idx].Title + "\n\n" +
                  _history[idx].DetailText()
                : "select a history entry";
        }

        // generation snapshot surface: tab, other
        // draft, selection (pending cards themselves
        // are daemon-owned and re-present via feed)
        public bool HistoryShowing { get; private set; }
        public string OtherText => OtherBox.Text;
        public string OtherKind => _otherKind;

        public void RestoreQueueState(bool history,
            string otherText, string otherKind)
        {
            if (otherKind == Dialogue.OtherYesAnd ||
                otherKind == Dialogue.OtherNoInstead)
                _otherKind = otherKind;
            OtherBox.Text = otherText ?? "";
            RefreshOtherKind();
            ShowHistory(history);
        }

        // drain: stop the tick and close for real.
        // a never-shown window still gets a real
        // close so pin/registry entries release
        // (la.irc zombie lesson, dec 20 2026).
        public void DrainWindow()
        {
            _tick.Stop();
            try { Close(); } catch { }
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) =>
            Close();
    }
}
