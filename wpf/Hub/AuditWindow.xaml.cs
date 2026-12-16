using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Laplaya.Core;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // live mcp readout (oz dec 14 2026): pending approval/
    // dialogue cards, agent views, and the audit tail --
    // what came in, what it wanted, what oz said, what
    // happened. ctrl+alt+win+a toggles. audit entries merge
    // append-only from the status poll (selection/scroll
    // survive, like the logs window); opening seeds deeper
    // history via the audit-list verb.
    public partial class AuditWindow : Window
    {
        private const int MaxEntries = 500;

        private readonly AppServices _services;
        private readonly Action<string> _openDialogue;
        private readonly Action<string> _openView;
        private readonly ObservableCollection<AuditEntry> _audit =
            new ObservableCollection<AuditEntry>();
        private readonly HashSet<string> _seenAudit =
            new HashSet<string>();
        private readonly ObservableCollection<Row> _pending =
            new ObservableCollection<Row>();
        private readonly ObservableCollection<Row> _views =
            new ObservableCollection<Row>();
        private string _pendingSignature = "\0";
        private string _viewsSignature = "\0";

        private sealed class Row
        {
            public string Id { get; set; } = "";
            public string Display { get; set; } = "";
        }

        public AuditWindow(AppServices services,
            Action<string> openDialogue, Action<string> openView)
        {
            InitializeComponent();
            WindowDrag.Attach(this);
            _services = services;
            ShortcutTooltip.Apply(RefreshBtn,
                "re-read audit-list from the daemon", "audit",
                _services.Binds);
            _openDialogue = openDialogue;
            _openView = openView;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); }
                    catch (InvalidOperationException) { }
                }
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { Close(); e.Handled = true; }
            };
            PendingList.ItemsSource = _pending;
            ViewsList.ItemsSource = _views;
            AuditList.ItemsSource = _audit;
            Loaded += async (_, _) => await SeedAsync();
        }

        // called from the bar's status poll while open
        public void Update(IReadOnlyList<PendingDialogue> pending,
            IReadOnlyList<AgentView> views,
            IReadOnlyList<AuditEntry> auditTail,
            IReadOnlyCollection<string> pinnedViewIds)
        {
            UpdatePending(pending);
            UpdateViews(views, pinnedViewIds);
            MergeAudit(auditTail);
            CountText.Text = pending.Count + " pending · " +
                views.Count + " views · " + _audit.Count + " audit";
        }

        private void UpdatePending(
            IReadOnlyList<PendingDialogue> pending)
        {
            var now = DateTimeOffset.Now;
            var rows = pending.Select(d => new Row
            {
                Id = d.Id,
                Display = d.IsApproval
                    ? "approval · " +
                      ApprovalsQueue.RowText(d, now)
                    : d.Kind + " · " + d.DisplayTitle +
                      (d.Origin != "" ? " · from " + d.Origin : "") +
                      CountdownSuffix(d.ExpiresAt, now),
            }).ToList();
            var signature = string.Join("\n",
                rows.Select(r => r.Id + "|" + r.Display));
            PendingEmpty.Visibility = rows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            PendingList.Visibility = rows.Count == 0
                ? Visibility.Collapsed : Visibility.Visible;
            if (signature == _pendingSignature) return;
            _pendingSignature = signature;
            ReplaceRows(_pending, rows, PendingList);
        }

        private void UpdateViews(IReadOnlyList<AgentView> views,
            IReadOnlyCollection<string> pinnedViewIds)
        {
            var now = DateTimeOffset.Now;
            var rows = views.Select(v => new Row
            {
                Id = v.ViewId,
                Display = v.DisplayTitle + " (" + v.ViewId + ")" +
                    (pinnedViewIds.Contains(v.ViewId) ? " · pinned" : "") +
                    (v.Present ? " · present" : "") +
                    CountdownSuffix(v.ExpiresAt, now),
            }).ToList();
            var signature = string.Join("\n",
                rows.Select(r => r.Id + "|" + r.Display));
            ViewsEmpty.Visibility = rows.Count == 0
                ? Visibility.Visible : Visibility.Collapsed;
            ViewsList.Visibility = rows.Count == 0
                ? Visibility.Collapsed : Visibility.Visible;
            if (signature == _viewsSignature) return;
            _viewsSignature = signature;
            ReplaceRows(_views, rows, ViewsList);
        }

        private static string CountdownSuffix(
            DateTimeOffset? expiresAt, DateTimeOffset now)
        {
            var text = Dialogue.FormatCountdown(expiresAt, now);
            return text == "" ? "" : " · " + text;
        }

        // rebuild a small list without losing the selected id
        private static void ReplaceRows(
            ObservableCollection<Row> target, List<Row> rows,
            ListBox list)
        {
            var selectedId = (list.SelectedItem as Row)?.Id;
            target.Clear();
            foreach (var row in rows) target.Add(row);
            if (selectedId != null)
            {
                foreach (var row in target)
                {
                    if (row.Id == selectedId)
                    {
                        list.SelectedItem = row;
                        break;
                    }
                }
            }
        }

        // append-only merge: status polls repeat the tail, so
        // dedupe by entry key and insert in time order (new
        // entries land at the end; a late history seed slots
        // in where it belongs). selection is by item identity
        // and survives; scroll only moves when follow is on.
        private void MergeAudit(IReadOnlyList<AuditEntry> entries)
        {
            bool added = false;
            foreach (var entry in entries)
            {
                if (!_seenAudit.Add(entry.Key)) continue;
                int at = _audit.Count;
                if (entry.At.HasValue)
                {
                    while (at > 0 && _audit[at - 1].At.HasValue &&
                           _audit[at - 1].At!.Value > entry.At.Value)
                        at--;
                }
                _audit.Insert(at, entry);
                added = true;
            }
            while (_audit.Count > MaxEntries)
            {
                _seenAudit.Remove(_audit[0].Key);
                _audit.RemoveAt(0);
            }
            if (added && FollowCheck.IsChecked == true &&
                _audit.Count > 0)
                AuditList.ScrollIntoView(_audit[_audit.Count - 1]);
        }

        // deeper history than the status tail (last 20)
        public async Task SeedAsync()
        {
            try
            {
                var resp = await _services.Protocol.SendAsync(
                    Dialogue.AuditVerb, Dialogue.AuditListArgs(200),
                    quiet: true);
                if (!resp.Ok)
                {
                    StatusText.Text = "audit-list unavailable " +
                        "(older daemon?) -- showing status tail";
                    return;
                }
                var entries = Dialogue.ParseAuditListJson(resp.Raw);
                MergeAudit(entries);
                StatusText.Text = entries.Count +
                    " history entries from daemon";
            }
            catch (Exception ex)
            {
                _services.Log.Error("audit seed", ex);
                StatusText.Text = "audit seed failed: " + ex.Message;
            }
        }

        private void PendingList_DoubleClick(object sender,
            MouseButtonEventArgs e)
        {
            if (PendingList.SelectedItem is Row row)
                _openDialogue(row.Id);
        }

        private void ViewsList_DoubleClick(object sender,
            MouseButtonEventArgs e)
        {
            if (ViewsList.SelectedItem is Row row)
                _openView(row.Id);
        }

        private void CopySelectedBtn_Click(object sender,
            RoutedEventArgs e)
        {
            var sel = AuditList.SelectedItems.Cast<AuditEntry>()
                .OrderBy(a => _audit.IndexOf(a)).ToList();
            try
            {
                Clipboard.SetText(string.Join("\n",
                    sel.Select(a => a.Display)));
                StatusText.Text = sel.Count + " lines copied";
            }
            catch (Exception ex)
            {
                StatusText.Text = "copy failed: " + ex.Message;
            }
        }

        private void RefreshBtn_Click(object sender, RoutedEventArgs e) =>
            _ = SeedAsync();

        private void CloseBtn_Click(object sender, RoutedEventArgs e) =>
            Close();
    }
}
