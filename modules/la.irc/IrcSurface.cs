using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using Laplaya.Core.Hub;
using CasuDeck.Contracts;

namespace CasuDeck.LaIrc
{
    // la.irc surface (oz dec 16 2026 ~14:04 cst;
    // module extraction dec 20 2026, contract v4;
    // surface extraction for la.lay dec 25 2026):
    // the hostable control. one instance per host
    // (slide-out window, la.lay overlay), all bound
    // to one IrcSession -- one bouncer client, one
    // conversation state, shared draft/caret/scroll/
    // selection. never reparented, never two
    // parents. state/reducer in core Irc.cs,
    // transport in BouncerClient; this file renders.
    // the shell lends config/toast/pin/selection
    // through IModuleHostContext; no shell types
    // here. window-shaped needs (handle, close,
    // pop-out) come through IrcSurfaceHost.
    public partial class IrcSurface : UserControl
    {
        private readonly IrcSession _session;
        private readonly IrcSurfaceHost _surfaceHost;
        private IModuleHostContext _host =>
            _session.Host;
        private BouncerClient _client =>
            _session.Client;
        private IrcState _state => _session.State;
        private readonly ObservableCollection<ConvRow> _convRows =
            new ObservableCollection<ConvRow>();
        private readonly ObservableCollection<string> _userRows =
            new ObservableCollection<string>();
        // backlog prefetch gate (history-on-open): recent
        // for every conversation on open/connect, bounded
        // concurrency; cache/planner/divider live in core
        // IrcState, this only runs the fetches
        private readonly SemaphoreSlim _prefetchGate =
            new SemaphoreSlim(
                IrcState.BacklogPrefetchConcurrency);
        private readonly HashSet<string> _renderedIds =
            new HashSet<string>();
        private bool _stickToBottom
        {
            get => _session.StickToBottom;
            set => _session.StickToBottom = value;
        }
        private bool _suppressConvSelection;
        private string _connectionText
        {
            get => _session.ConnectionText;
            set => _session.ConnectionText = value;
        }
        // parity state (dec 16): archive pager, ansi mode,
        // staged uploads, slash popup, search, local rows
        private readonly ArchivePager _pager =
            new ArchivePager();
        private bool _ansiInline
        {
            get => _session.AnsiInline;
            set => _session.AnsiInline = value;
        }
        private bool _prefsLoaded
        {
            get => _session.PrefsLoaded;
            set => _session.PrefsLoaded = value;
        }
        private bool _describeImages
        {
            get => _session.DescribeImages;
            set => _session.DescribeImages = value;
        }
        private bool _preserveFilename
        {
            get => _session.PreserveFilename;
            set => _session.PreserveFilename = value;
        }
        private readonly List<string> _staged =
            new List<string>();
        private bool _sendBusy;
        private string? _slashDismissedFor;
        private List<SlashItem> _slashItems =
            new List<SlashItem>();
        private SlashCompletion? _completion;
        private bool _sigVisible;
        private bool _applyingCompletion;
        private string _lastComposerText = "";
        private int _slashIndex;
        private bool _slashOpen;
        // caret position the popup was last rendered
        // for; a selection change at this same caret is
        // the edit's own caret advance arriving after
        // TextChanged, not a caret-only move
        private int _slashCaret = -1;
        private string? _mentionNick;
        private readonly List<UIElement> _localRows =
            new List<UIElement>();
        private List<IrcMessage>? _contextMessages;
        // slice image anchor (oz dec 18 14:04 cst):
        // right-click sets the start, right-click on
        // another message exports the inclusive range
        private IrcMessage? _sliceAnchor;
        private string _sliceAnchorConv = "";
        private string _searchQuery
        {
            get => _session.SearchQuery;
            set => _session.SearchQuery = value;
        }
        private double? _searchBeforeTs;
        private bool _searchLoading;
        // notifications (oz dec 16 15:32 cst): settings from
        // ini [bouncer] notify.json, matcher/coalescer in
        // core; toast delivery is the shell's tray balloon
        // through the host seam (contract v4, click opens
        // conversation; opening the panel clears pending
        // notifications, oz dec 18 14:01 cst)
        private IrcNotifySettings _notify
        {
            get => _session.Notify;
            set => _session.Notify = value;
        }
        // pattern editor chip lists (oz dec 16 23:57 cst:
        // one at a time, enter adds, x removes); staged
        // here, committed on save like the old text boxes
        private readonly List<string> _notifyOwnEdit =
            new List<string>();
        private readonly List<string> _notifyGlobalEdit =
            new List<string>();
        private IrcNotifyCoalescer _coalescer =>
            _session.Coalescer;
        private Dictionary<string, int>
            _mentionUnread => _session.MentionUnread;
        private Dictionary<string, string>
            _lastToastText => _session.LastToastText;
        private long _helloWatermarkSeq
        {
            get => _session.HelloWatermarkSeq;
            set => _session.HelloWatermarkSeq = value;
        }
        private double _connectUnix
        {
            get => _session.ConnectUnix;
            set => _session.ConnectUnix = value;
        }
        private bool _usersHidden
        {
            get => _session.UsersHidden;
            set => _session.UsersHidden = value;
        }
        private System.Windows.Threading.DispatcherTimer?
            _coalesceTimer;

        private sealed class ConvRow : INotifyPropertyChanged
        {
            public string Key { get; set; } = "";
            public string Id { get; set; } = "";
            // grouping row (entry / group or bucket header
            // / pin divider) from core layout render
            public IrcLayoutRow Row { get; set; } =
                new IrcLayoutRow();
            public string Grip { get; set; } = "";
            public Brush TextBrush { get; set; } =
                Brushes.Transparent;
            public FontWeight TextWeight { get; set; } =
                FontWeights.Normal;
            // headers wear the emphasis font (bigblueterm
            // default), entries the body font
            public FontFamily? TextFont { get; set; }
            public Brush RowBackground { get; set; } =
                Brushes.Transparent;
            public Thickness RowMargin { get; set; }
            private Thickness _dropThickness;
            public Thickness DropThickness
            {
                get => _dropThickness;
                set
                {
                    if (_dropThickness == value) return;
                    _dropThickness = value;
                    PropertyChanged?.Invoke(this,
                        new PropertyChangedEventArgs(
                            nameof(DropThickness)));
                }
            }
            private Brush _dropBrush = Brushes.Transparent;
            public Brush DropBrush
            {
                get => _dropBrush;
                set
                {
                    if (_dropBrush == value) return;
                    _dropBrush = value;
                    PropertyChanged?.Invoke(this,
                        new PropertyChangedEventArgs(
                            nameof(DropBrush)));
                }
            }
            private string _text = "";
            private string _badge = "";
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
            public string Badge
            {
                get => _badge;
                set
                {
                    if (_badge == value) return;
                    _badge = value;
                    PropertyChanged?.Invoke(this,
                        new PropertyChangedEventArgs(nameof(Badge)));
                }
            }
            public event PropertyChangedEventHandler?
                PropertyChanged;
        }

        // theme-consistent nick palette (accent/pink family
        // extended; slot from core NickColorSlot)
        private static readonly Brush[] NickBrushes =
        {
            BrushOf("#7CFC9A"), BrushOf("#FF2EC4"),
            BrushOf("#4DD8FF"), BrushOf("#FFD24D"),
            BrushOf("#B48CFF"), BrushOf("#FF8A5C"),
            BrushOf("#5CFFD1"), BrushOf("#FF5C7A"),
        };

        private static Brush BrushOf(string hex)
        {
            var b = new SolidColorBrush(
                (Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }

        // resolved config snapshot, fresh from the
        // shell on every read (options live tier)
        private IrcConfigSnapshot Cfg =>
            _host.GetIrcConfig();

        internal IModuleHostContext Host => _host;

        // ini state writes through the host seam
        // ([bouncer] prefs/layout/notify/restore)
        internal void SaveIni(string key, string? value)
        {
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "bouncer", Key = key,
                    Value = value,
                },
            });
        }

        public IrcSurface(IrcSession session,
            IrcSurfaceHost? surfaceHost = null)
        {
            _session = session;
            _surfaceHost = surfaceHost ??
                new IrcSurfaceHost();
            LoadLooseXaml();
            ApplyConfigKnobs();
            ApplyTerminalComposer();
            _session.Attach(this);
            ConvList.ItemsSource = _convRows;
            UsersList.ItemsSource = _userRows;
            SlashPopup.PlacementTarget = Composer;
            Composer.SelectionChanged += (_, _) =>
            {
                // caret movement alone never summons the
                // popup (dsl-ide rule); it dismisses it.
                // our own accept/placeholder moves are
                // guarded by _applyingCompletion. the
                // caret must actually have moved from
                // where the popup rendered: _lastComposerText
                // is set by UpdateSlashPopup itself, so
                // text-equality alone cannot tell a
                // caret-only move from the typed char's
                // own selection change landing after
                // TextChanged -- that ordering closed the
                // popup the instant it opened (oz dec 19
                // 2026, vim insert lost / completion).
                if (_applyingCompletion) return;
                if (Composer.Text == _lastComposerText &&
                    Composer.CaretIndex != _slashCaret &&
                    _slashOpen)
                {
                    _slashOpen = false;
                    _sigVisible = false;
                    RenderSlashPopup();
                }
            };
            PreviewKeyDown += OnPanelPreviewKeyDown;
            // right-click: an entry row selects (menu acts
            // on that conversation, as before); a group /
            // bucket header does not switch conversation --
            // the menu acts on the header
            ConvList.PreviewMouseRightButtonDown += (_, e) =>
            {
                var item = _host.ContainerFromElement(
                    ConvList, e.OriginalSource)
                    as ListBoxItem;
                if (item?.DataContext is ConvRow row)
                {
                    _menuRow = row;
                    if (row.Row.Kind ==
                            IrcLayoutRowKind.Entry &&
                        row.Id != _state.SelectedId)
                        SelectConversation(row.Id,
                            focusComposer: false);
                }
            };
            AttachLayoutDrag();
            NotifyBtn.ContextMenu = BuildNotifyMenu();
            AttachTextSelection();
            // wheel-up at the top = older intent the
            // scroll offset cannot express
            MsgScroll.PreviewMouseWheel += (_, e) =>
                OnMsgWheel(e.Delta);
            _coalesceTimer =
                new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromSeconds(5),
                };
            _coalesceTimer.Tick += (_, _) => FlushCoalesced();
            _coalesceTimer.Start();
            ConvList.ContextMenu = BuildConvMenu();
            UsersList.MouseDoubleClick += (_, _) =>
            {
                if (UsersList.SelectedItem is string u)
                    OpenDm(StripPrefix(u));
            };
            if (_surfaceHost.PopToggleRequested == null)
                PopBtn.Visibility = Visibility.Collapsed;
            ApplySharedPlace();
            LoadPrefs();
            RefreshStatus();
            RefreshConversations();
            RebuildMessages(scrollToBottom: false);
        }

        internal IrcSession Session => _session;
        internal System.Windows.Controls.Grid
            HeaderElement => Header;

        // session dispatch (IrcSession): applier surface
        // runs the reducer/toasts once, others re-render
        internal void OnSessionEnvelope(
            IrcEnvelope env, bool applier)
        {
            if (_drained) return;
            if (applier)
            {
                OnEnvelope(env);
                return;
            }
            RefreshConversations();
            RefreshStatus();
            RebuildMessages(scrollToBottom: false);
            RefreshUsers();
        }

        internal void RefreshFromSession()
        {
            if (_drained) return;
            RefreshConversations();
            RefreshStatus();
            RefreshUsers();
            RebuildMessages(scrollToBottom: false);
            ApplySharedPlace();
        }

        internal void OnSessionConnection()
        {
            if (!_drained) RefreshStatus();
        }

        internal void OnSessionNeedsPairing(
            string reason)
        {
            if (!_drained) ShowPairing(reason);
        }

        // shared draft/caret/selection/scroll mirror:
        // apply session place to this surface unless
        // the user is actively editing here
        internal void ApplySharedPlace()
        {
            if (_drained) return;
            if (!Composer.IsKeyboardFocused)
            {
                _applyingSharedPlace = true;
                try
                {
                    Composer.Text = _session.Draft;
                    _lastComposerText = _session.Draft;
                    Composer.CaretIndex = Math.Max(0,
                        Math.Min(_session.CaretIndex,
                            Composer.Text.Length));
                    if (_session.SelectionLength > 0)
                        Composer.Select(
                            Math.Max(0, Math.Min(
                                _session.SelectionStart,
                                Composer.Text.Length)),
                            Math.Max(0, Math.Min(
                                _session.SelectionLength,
                                Composer.Text.Length)));
                }
                finally
                {
                    _applyingSharedPlace = false;
                }
            }
            if (_session.StickToBottom)
                ScrollToBottomSoon();
            else if (_session.ScrollOffset > 0)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_drained)
                        MsgScroll.ScrollToVerticalOffset(
                            _session.ScrollOffset);
                }), System.Windows.Threading
                    .DispatcherPriority.Loaded);
        }

        private bool _applyingSharedPlace;

        private void NotePlaceChanged()
        {
            if (_applyingSharedPlace) return;
            _session.Draft = Composer.Text;
            _session.CaretIndex = Composer.CaretIndex;
            _session.SelectionStart =
                Composer.SelectionStart;
            _session.SelectionLength =
                Composer.SelectionLength;
            _session.ScrollOffset =
                MsgScroll.VerticalOffset;
            _session.NotePlaceChanged(this);
        }

        // click-drag selection everywhere text reads
        // (oz dec 16 21:15 cst); scopes only -- rules in
        // core IrcTextSelection, mechanics in
        // SelectableText. topic/header get selection but
        // never a message context menu.
        private void AttachTextSelection()
        {
            _host.AttachTextSelection(MsgScroll, () =>
                _host.TextBlocksUnder(MsgPanel)
                    .Concat(_host.TextBlocksUnder(
                        PendingPanel))
                    .ToList());
            _host.AttachTextSelection(TopicText,
                () => new List<object> { TopicText });
            _host.AttachTextSelection(Header, () =>
                _host.TextBlocksUnder(Header).ToList());
            _host.AttachTextSelection(UsersGrid, () =>
                _host.TextBlocksUnder(UsersGrid)
                    .ToList());
            _host.AttachTextSelection(BannerText,
                () => new List<object> { BannerText });
            _host.AttachTextSelection(SendStatusText,
                () => new List<object>
                    { SendStatusText });
            _host.AttachTextSelection(SearchResults, () =>
                _host.TextBlocksUnder(SearchResults)
                    .ToList());
            // conversations: intercept down so a drag
            // selects text instead of switching; a click
            // replays as the conversation switch
            _host.AttachTextSelection(ConvList,
                () => _host.TextBlocksUnder(ConvList)
                    .ToList(),
                interceptDown: e =>
                {
                    var item = _host.ContainerFromElement(
                        ConvList,
                        ((MouseButtonEventArgs)e)
                            .OriginalSource)
                        as ListBoxItem;
                    return item?.DataContext is ConvRow row
                        ? row : null;
                },
                clickFallback: token =>
                {
                    if (token is ConvRow row &&
                        row.Row.IsHeader)
                        ToggleCollapsed(row.Row.GroupId);
                    else if (token is ConvRow entry &&
                        entry.Row.Kind ==
                            IrcLayoutRowKind.Entry &&
                        entry.Id != _state.SelectedId)
                        SelectConversation(entry.Id,
                            focusComposer: true);
                    else
                        FocusInput();
                },
                // the grip drags the row (grouping); the
                // text drag-selects. neither eats the other.
                ignoreDown: e => IsGrip(
                    ((MouseButtonEventArgs)e)
                        .OriginalSource));
        }

        // [bouncer] user= fallback (else "": no mention
        // match, dm/join wait for hello) -- never a baked nick
        private string OwnUserOrConfigured() =>
            _state.OwnUser != "" ? _state.OwnUser
                : Cfg.BouncerUser;

        private void ApplyConfigKnobs()
        {
            var cfg = Cfg;
            _state.MaxMessagesPerConversation =
                cfg.BouncerMaxMessages;
            _coalescer.WindowSecs =
                cfg.BouncerNotifyCoalesceSecs;
        }

        private void LoadPrefs()
        {
            // prefs are session state: first surface
            // loads them, later surfaces just reflect
            if (_prefsLoaded)
            {
                AnsiInlineCheck.IsChecked = _ansiInline;
                RefreshNotifyButton();
                NoteFutureLayout();
                return;
            }
            try
            {
                var v = _host.GetIniSection("bouncer");
                string Get(string k) =>
                    v.TryGetValue(k, out var x) ? x.Trim() : "";
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    ApplyConfigKnobs();
                    _ansiInline = Get("ansi_inline") == "1";
                    _describeImages =
                        Get("describe_images") == "1";
                    _preserveFilename =
                        Get("preserve_filename") == "1";
                    AnsiInlineCheck.IsChecked = _ansiInline;
                    _notify = IrcNotifySettings.Parse(
                        Get("notify.json"));
                    // layout offline cache + local collapse
                    // state (grouping; server doc wins on
                    // hello/GET, pending flushes or 409s)
                    _layout = IrcLayoutSync.ParseCache(
                        Get("layout.json"));
                    try
                    {
                        var collapsed = System.Text.Json
                            .JsonSerializer.Deserialize<
                                List<string>>(
                                Get("layout_collapsed.json"));
                        if (collapsed != null)
                            foreach (var key in collapsed)
                                _collapsed.Add(key);
                    }
                    catch { /* junk: nothing collapsed */ }
                    _prefsLoaded = true;
                    RefreshConversations();
                    NoteFutureLayout();
                    RefreshNotifyButton();
                    RebuildMessages(scrollToBottom: false);
                }));
            }
            catch (Exception ex)
            {
                _host.LogError("irc prefs", ex);
                _prefsLoaded = true;
            }
        }

        private void SavePref(string key, bool on)
        {
            if (!_prefsLoaded) return;
            SaveIni(key, on ? "1" : "0");
        }

        private void AnsiInline_Changed(object sender,
            RoutedEventArgs e)
        {
            _ansiInline = AnsiInlineCheck.IsChecked == true;
            SavePref("ansi_inline", _ansiInline);
            if (_prefsLoaded)
                RebuildMessages(scrollToBottom: false);
        }

        // ---- show / hide / slide ----

        // hub reload: re-ensure identity instead of
        // waiting out the gate retry interval
        public System.Threading.Tasks.Task
            RefreshSessionAsync() =>
            _client.RefreshAsync();

        // host summoned this surface (slide-out shown,
        // overlay pane shown): sync + focus. the host
        // owns showing its window; this owns session
        // sync-on-open exactly as ShowPanel did.
        public void OnSummoned()
        {
            _host.NotifyIrcPanelOpened();
            _ = _client.StartAsync();
            var marker = _state.SetPanelVisible(true);
            if (marker != "")
                _client.MarkRead(_state.SelectedId, marker);
            ApplySharedPlace();
            RefreshConversations();
            RefreshStatus();
            // sync on open (oz dec 16 21:15 cst): latest
            // history + users for the open conversation,
            // topic/membership via the conversation list,
            // backlog for the rest, unread from markers
            _ = SyncPanelAsync();
            FocusInput();
            ScheduleRestorePersist();
        }

        private async Task SyncPanelAsync()
        {
            PrefetchBacklog();
            if (!_client.HasToken) return;
            var (convs, error) =
                await _client.ConversationsAsync();
            if (convs != null)
            {
                _state.SetConversations(convs);
                RefreshConversations();
                PrefetchBacklog();
            }
            else if (error != BouncerClient.PairingNeeded)
            {
                _host.Log(
                    "irc sync conversations: " + error);
            }
            if (_state.SelectedId != "")
            {
                _ = LoadRecentAsync(_state.SelectedId,
                    force: true);
                _ = LoadUsersAsync(_state.SelectedId);
            }
            // layout: pending offline edit flushes, else
            // refetch (hello also carries it; open is the
            // honest sync point)
            if (_layout.HasPending)
                _ = FlushLayoutPutAsync();
            else
                _ = FetchLayoutAsync();
        }

        // host dismissed this surface: popup down,
        // panel-invisible for unread/toast rules.
        // connection + unread live in the session.
        public void OnDismissed()
        {
            SlashPopup.IsOpen = false;
            _state.SetPanelVisible(false);
            ScheduleRestorePersist();
        }

        // esc/close/vim-close inside the surface: the
        // host decides what dismiss means (hide the
        // slide-out, dismiss the overlay pane)
        internal void RequestClose()
        {
            OnDismissed();
            _surfaceHost.CloseRequested();
        }

        // ---- ui state restore (oz dec 16 2026 21:32
        // cst): selection + composer draft + pop-out;
        // generation snapshot + ini restore.json since
        // extraction (IrcWindow.Snapshot.cs) ----
        public string SelectedConversationId =>
            _state.SelectedId;
        public string ComposerDraft => _session.Draft;

        // seed from the snapshot before ShowPanel: pop-out
        // flag + button label, selected conversation,
        // composer draft. ShowPanel then syncs (history/
        // users for the selection, backlog, unread) exactly
        // like a manual open. selection goes through
        // SelectConversation when the conversation is
        // already known; before hello/conversations land
        // the id is latched into core state and the sync
        // resolves it (history fetch keys off SelectedId).
        public void RestoreSnapshotState(
            string selected, string draft)
        {
            if (selected != "" &&
                selected != _state.SelectedId)
            {
                if (_state.VisibleConversations(true).Any(
                        c => c.Id == selected))
                {
                    SelectConversation(selected,
                        focusComposer: false);
                }
                else
                {
                    _state.Select(selected);
                    RefreshConversations();
                }
            }
            _session.Draft = draft;
            _session.CaretIndex = draft.Length;
            _session.SelectionStart = draft.Length;
            _session.SelectionLength = 0;
            ApplySharedPlace();
            if (Composer.Text != draft)
            {
                Composer.Text = draft;
                _lastComposerText = draft;
                Composer.CaretIndex = draft.Length;
            }
        }

        private void PopBtn_Click(object sender,
            RoutedEventArgs e) =>
            _surfaceHost.PopToggleRequested?.Invoke();

        internal void SetPopOutChrome(bool popOut)
        {
            PopBtn.Content = popOut
                ? "slide out" : "pop out";
            PopBtn.ToolTip = popOut
                ? "dock back to the right-edge slide-out"
                : "float as a window instead of sliding out";
        }

        private void CloseBtn_Click(object sender,
            RoutedEventArgs e) => RequestClose();

        private void FocusInput()
        {
            // autofocus lesson from the prompt window:
            // focus after show+activate, caret ready,
            // ring honest. caret lands at the shared
            // place, not always end-of-draft.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (PairPanel.Visibility ==
                        Visibility.Visible)
                {
                    PairDeviceBtn.Focus();
                }
                else
                {
                    Composer.Focus();
                    Composer.CaretIndex = Math.Max(0,
                        Math.Min(_session.CaretIndex > 0
                                ? _session.CaretIndex
                                : Composer.Text.Length,
                            Composer.Text.Length));
                }
            }), System.Windows.Threading
                .DispatcherPriority.Input);
        }

        // ---- identity gate ----

        // wheel-up at the top = load-older intent; shared
        // by MsgScroll itself and embedded blocks whose
        // wheel bubbles here (inline ansi)
        private void OnMsgWheel(int delta)
        {
            if (delta > 0 &&
                _pager.OnWheelUp(MsgScroll.VerticalOffset) &&
                _state.SelectedId != "")
                _ = LoadOlderAsync(0);
        }

        private void ScrollMessagesByWheel(int delta)
        {
            int lines = SystemParameters.WheelScrollLines;
            if (lines < 0) lines = 3;
            double step = delta / 120.0 * lines * 16.0;
            MsgScroll.ScrollToVerticalOffset(
                MsgScroll.VerticalOffset - step);
        }

        // identity gate panel: named reason + the two
        // moves that can change it -- pair (shell-owned
        // auth-pair approval) or retry ensure now.
        // auto-retry runs in the connect loop; the
        // panel hides itself when a token lands
        // (RefreshStatus / hello).
        private void ShowPairing(string reason)
        {
            PairReason.Text = reason;
            PairPanel.Visibility = Visibility.Visible;
            RefreshStatus();
            if (IsVisible) FocusInput();
        }

        private void HidePairing()
        {
            _session.PairingReason = "";
            if (PairPanel.Visibility !=
                    Visibility.Visible)
                return;
            PairPanel.Visibility = Visibility.Collapsed;
            PairReason.Text = "";
            // scoped session acts as oz: layout write
            // is own-user from here
            _ = FetchLayoutAsync();
            if (_layout.HasPending)
                ScheduleLayoutPut();
            RefreshStatus();
            if (IsVisible) FocusInput();
        }

        private void PairDeviceBtn_Click(object sender,
            RoutedEventArgs e)
        {
            PairReason.Text =
                "pairing: approval opens in your " +
                "browser -- then retry";
            _host.DispatchCommand("auth-pair");
        }

        private void PairRetryBtn_Click(object sender,
            RoutedEventArgs e)
        {
            PairReason.Text = "retrying\u2026";
            _client.ForceReconnect();
            RefreshStatus();
        }

        // force-connect (oz dec 29 2026): never a
        // wait-out-the-backoff situation
        private void ConnectNowBtn_Click(object sender,
            RoutedEventArgs e)
        {
            _client.ForceReconnect();
            RefreshStatus();
        }

        // ---- envelope handling ----

        private void OnEnvelope(IrcEnvelope env)
        {
            bool selectedChanged = _state.ApplyEnvelope(env);
            // layout doc rides hello/resync/state envelopes
            OnLayoutEnvelope(env);
            switch (env.Type)
            {
                case "hello":
                    // notify watermark: only live events after
                    // this hello (and timestamped ~now) toast;
                    // resume replay of missed messages is old
                    _helloWatermarkSeq = env.Seq;
                    _connectUnix = DateTimeOffset.UtcNow
                        .ToUnixTimeSeconds();
                    HidePairing();
                    RefreshConversations();
                    if (_state.SelectedId == "")
                    {
                        var first = NavIds().FirstOrDefault();
                        if (first != null)
                            SelectConversation(first,
                                focusComposer: false);
                    }
                    else if (_state.SelectedId != "")
                    {
                        _ = LoadRecentAsync(
                            _state.SelectedId, force: true);
                        _ = LoadUsersAsync(_state.SelectedId);
                    }
                    // history-on-open: backlog for every
                    // conversation, selected first
                    PrefetchBacklog();
                    break;
                case "conversations":
                    RefreshConversations();
                    // a conversation appearing (fresh dm
                    // now listed) gets its backlog; cached
                    // ones are skipped by the planner
                    PrefetchBacklog();
                    break;
                case "event":
                    MaybeNotify(env);
                    RefreshConversations();
                    if (selectedChanged)
                    {
                        AppendNewMessages();
                        if (_state.PanelVisible &&
                            env.Event != null &&
                            env.Event.Id != "")
                            _client.MarkRead(
                                _state.SelectedId, env.Event.Id);
                    }
                    RenderPending();
                    break;
                case "users":
                    if (env.Conversation == _state.SelectedId)
                        RefreshUsers();
                    break;
                case "status":
                    RefreshStatus();
                    break;
                case "mark_read":
                    RefreshConversations();
                    break;
                case "send_state":
                case "error":
                    RenderPending();
                    if (env.Type == "error" &&
                        env.ClientId != "")
                        SendStatusText.Text =
                            "send failed: " + env.Error;
                    break;
                case "resync":
                    _state.InvalidateHistory();
                    _ = ResyncAsync();
                    break;
                case "state":
                    // layout fan-out; OnLayoutEnvelope above
                    // already applied it (own echo ignored
                    // by rev in core sync)
                    break;
            }
            RefreshStatus();
        }

        private async Task ResyncAsync()
        {
            var (convs, error) =
                await _client.ConversationsAsync();
            if (convs != null)
            {
                _state.SetConversations(convs);
                _state.ClearResync();
                RefreshConversations();
            }
            else
            {
                _host.Log(
                    "irc resync conversations: " + error);
            }
            PrefetchBacklog();
            if (_state.SelectedId != "")
                await LoadUsersAsync(_state.SelectedId);
            // resync envelope carries layout; refetch too
            // when it did not (older daemon / gap honesty)
            if (!_layout.HasPending)
                await FetchLayoutAsync();
            else
                ScheduleLayoutPut();
        }

        // ---- conversations ----

        private bool ShowAll => ShowAllCheck.IsChecked == true;

        private void ConvList_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            if (_suppressConvSelection) return;
            if (ConvList.SelectedItem is ConvRow row &&
                row.Row.Kind == IrcLayoutRowKind.Entry &&
                row.Id != _state.SelectedId)
                SelectConversation(row.Id, focusComposer: true);
        }

        private void SelectConversation(string id,
            bool focusComposer, bool recordHistory = true)
        {
            if (recordHistory) _navHistory.Visit(id);
            EnsureEntryVisible(id);
            // unread divider snapshot: core latches it in
            // Select (before the marker advances) and
            // resolves it when the backlog lands
            _pager.Reset();
            _contextMessages = null;
            _localRows.Clear();
            _staged.Clear();
            RenderStaged();
            _mentionNick = null;
            var marker = _state.Select(id);
            _mentionUnread.Remove(id);
            if (marker != "") _client.MarkRead(id, marker);
            RefreshConversations();
            RebuildMessages();
            RefreshUsers();
            // sync on conversation open: latest history
            // (force; in-flight prefetch dedupes) + users
            _ = LoadRecentAsync(id, force: true);
            _ = LoadUsersAsync(id);
            if (focusComposer) FocusInput();
            _session.BroadcastRefresh(this);
            ScheduleRestorePersist();
        }

        private void ShowAll_Changed(object sender,
            RoutedEventArgs e) => RefreshConversations();

        private static double NowUnix() =>
            DateTimeOffset.UtcNow.ToUnixTimeSeconds();

        // history-on-open (oz dec 16): fetch recent
        // backlog for every conversation the planner
        // says needs it, bounded concurrency. triggered
        // on panel open, hello (connect/reconnect), and
        // conversations updates (fresh dm listed).
        private void PrefetchBacklog() =>
            _ = PrefetchBacklogAsync();

        private async Task PrefetchBacklogAsync()
        {
            try
            {
                var ids = _state.PlanBacklogPrefetch(
                    NowUnix());
                if (ids.Count == 0) return;
                await Task.WhenAll(ids.Select(async id =>
                {
                    await _prefetchGate.WaitAsync();
                    try { await LoadRecentAsync(id); }
                    finally { _prefetchGate.Release(); }
                }));
            }
            catch (Exception ex)
            {
                _host.LogError("irc prefetch", ex);
            }
        }

        private async Task LoadRecentAsync(
            string conversation, bool force = false)
        {
            if (!_state.TryBeginHistoryFetch(conversation,
                    NowUnix(), force))
                return;
            var (msgs, _, error) =
                await _client.RecentAsync(conversation);
            _state.CompleteHistoryFetch(conversation,
                msgs != null, msgs?.Count ?? 0, NowUnix());
            if (msgs == null)
            {
                if (error != BouncerClient.PairingNeeded)
                    _host.Log(
                        "irc recent " + conversation + ": " +
                        error);
                return;
            }
            _state.LoadMessages(conversation, msgs);
            if (conversation == _state.SelectedId)
            {
                foreach (var m in msgs)
                    _pager.NoteRendered(m.Ts);
                RebuildMessages();
                // backlog landed under the visible panel:
                // marker advances over it (divider stays
                // latched in core)
                var marker =
                    _state.MarkSelectedReadIfVisible();
                if (marker != "")
                    _client.MarkRead(conversation, marker);
            }
            // unread badges derive from loaded backlog
            RefreshConversations();
            _session.BroadcastRefresh(this);
        }

        private async Task LoadUsersAsync(string conversation)
        {
            if (conversation == "") return;
            var (users, error) =
                await _client.UsersAsync(conversation);
            if (users == null)
            {
                if (error != BouncerClient.PairingNeeded)
                    _host.Log(
                        "irc users " + conversation + ": " +
                        error);
                return;
            }
            _state.SetUsers(conversation, users);
            if (conversation == _state.SelectedId)
                RefreshUsers();
            _session.BroadcastRefresh(this);
        }

        private void RefreshUsers()
        {
            var users = _state.UsersFor(_state.SelectedId);
            _userRows.Clear();
            foreach (var u in users) _userRows.Add(u.Display);
            UsersHeader.Text = users.Count > 0
                ? "users (" + users.Count + ")" : "users";
        }

        private void RefreshArchiveBar()
        {
            bool has = _state.SelectedId != "" &&
                (_contextMessages != null ||
                 _state.MessagesFor(_state.SelectedId)
                     .Count > 0);
            ArchiveBar.Visibility = has
                ? Visibility.Visible : Visibility.Collapsed;
            OlderBtn.Visibility = _pager.BarIsButton
                ? Visibility.Visible : Visibility.Collapsed;
            OlderBtn.Content = _pager.BarText;
            ArchiveNote.Visibility = _pager.BarIsButton
                ? Visibility.Collapsed : Visibility.Visible;
            ArchiveNote.Text = _pager.BarText;
            BackToLiveBtn.Visibility = _pager.Context
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void OlderBtn_Click(object sender,
            RoutedEventArgs e) => _ = LoadOlderAsync(0);

        // lazy older paging (oz dec 16, web loadOlder):
        // near-top scroll auto-fetches, button is the
        // reliable affordance, one fetch in flight,
        // position preserved, all-duplicate pages chain
        // (capped in core), beginning marker at the end
        private async Task LoadOlderAsync(int chain)
        {
            var id = _state.SelectedId;
            if (id == "" || !_pager.TryBeginLoad()) return;
            RefreshArchiveBar();
            var before = _pager.CursorTs ??
                _state.MessagesFor(id).FirstOrDefault()?.Ts;
            if (before == null)
            {
                // nothing to page from yet: not a failure,
                // never an opening "couldn't load older"
                _pager.LoadAborted();
                RefreshArchiveBar();
                return;
            }
            var (older, hasMore, error) =
                await _client.HistoryAsync(id, before.Value);
            if (id != _state.SelectedId) return;
            if (older == null)
            {
                _pager.LoadFailed(
                    error.Contains("503") ||
                    error.Contains("unavailable"));
                SendStatusText.Text =
                    "history failed: " + error;
                RefreshArchiveBar();
                return;
            }
            var extentBefore = MsgScroll.ExtentHeight;
            var offsetBefore = MsgScroll.VerticalOffset;
            int added;
            if (_contextMessages != null)
            {
                var ids = new HashSet<string>(
                    _contextMessages.Select(m => m.Id));
                var fresh = older.Where(
                    m => !ids.Contains(m.Id)).ToList();
                _contextMessages.InsertRange(0, fresh);
                added = fresh.Count;
            }
            else
            {
                added = _state.LoadMessages(id, older);
            }
            RebuildMessages(scrollToBottom: false);
            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                var delta = MsgScroll.ExtentHeight -
                    extentBefore;
                MsgScroll.ScrollToVerticalOffset(
                    offsetBefore + Math.Max(0, delta));
            }), System.Windows.Threading
                .DispatcherPriority.Loaded);
            bool chainMore = _pager.PageLanded(older.Count,
                added, hasMore,
                older.Count > 0 ? older.Min(m => m.Ts)
                    : (double?)null, chain);
            RefreshArchiveBar();
            if (chainMore) await LoadOlderAsync(chain + 1);
        }

        private void BackToLiveBtn_Click(object sender,
            RoutedEventArgs e)
        {
            // web backToLive: full recent reload
            _pager.Context = false;
            _contextMessages = null;
            RebuildMessages();
            _ = LoadRecentAsync(_state.SelectedId,
                force: true);
            RefreshArchiveBar();
        }

        // ---- messages rendering ----

        private void RebuildMessages(
            bool scrollToBottom = true)
        {
            MsgPanel.Children.Clear();
            _renderedIds.Clear();
            if (_contextMessages != null)
            {
                RenderSegments(_contextMessages, null);
            }
            else
            {
                RenderSegments(
                    _state.MessagesFor(_state.SelectedId),
                    _state.DividerBeforeId(
                        _state.SelectedId));
            }
            foreach (var row in _localRows)
                MsgPanel.Children.Add(row);
            RenderPending();
            RefreshArchiveBar();
            if (scrollToBottom)
            {
                _stickToBottom = true;
                ScrollToBottomSoon();
            }
            else ApplyPendingScroll();
        }

        // collapsed ansi segments (oz dec 16 22:50 cst):
        // consecutive raw art lines render as one summary
        // row; divider lands before the segment holding
        // the divider message.
        private void RenderSegments(
            IEnumerable<IrcMessage> messages,
            string? dividerBeforeId)
        {
            var displayable = messages
                .Where(m => m.IsDisplayable).ToList();
            foreach (var seg in
                     IrcArtCollapse.Group(displayable))
            {
                if (dividerBeforeId != null &&
                    seg.Sources.Any(m =>
                        m.Id == dividerBeforeId))
                    MsgPanel.Children.Add(DividerRow());
                MsgPanel.Children.Add(
                    MessageRow(seg.Message));
                foreach (var m in seg.Sources)
                    if (m.Id != "") _renderedIds.Add(m.Id);
            }
        }

        private void AppendNewMessages()
        {
            if (_contextMessages != null) return;
            var msgs = _state.MessagesFor(_state.SelectedId);
            var fresh = msgs.Where(m => m.IsDisplayable &&
                (m.Id == "" ||
                 !_renderedIds.Contains(m.Id))).ToList();
            if (fresh.Count == 0) return;
            // an art line can extend/collapse a run already
            // on screen: rebuild grouped, keep stick state.
            // daemon art chunks count too -- appended raw,
            // a second chunk rendered as its own block
            // instead of merging (oz jan 2 2027)
            if (fresh.Any(IrcArtCollapse.IsArtUnit))
            {
                bool stick = _stickToBottom;
                MsgPanel.Children.Clear();
                _renderedIds.Clear();
                RenderSegments(msgs,
                    _state.DividerBeforeId(
                        _state.SelectedId));
                foreach (var row in _localRows)
                    MsgPanel.Children.Add(row);
                if (stick) ScrollToBottomSoon();
                else NewMsgBtn.Visibility =
                    Visibility.Visible;
                return;
            }
            foreach (var m in fresh)
            {
                if (m.Id != "" && m.Id ==
                    _state.DividerBeforeId(
                        _state.SelectedId))
                    MsgPanel.Children.Add(DividerRow());
                MsgPanel.Children.Add(MessageRow(m));
                if (m.Id != "") _renderedIds.Add(m.Id);
            }
            if (_stickToBottom) ScrollToBottomSoon();
            else NewMsgBtn.Visibility = Visibility.Visible;
        }

        private void RenderPending()
        {
            PendingPanel.Children.Clear();
            foreach (var p in _state.Pending.Where(
                p => p.Conversation == _state.SelectedId))
            {
                var tb = new TextBlock
                {
                    FontFamily = MonoFont(),
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 1, 0, 1),
                    Foreground = p.State == "failed"
                        ? (Brush)FindResource("Pink")
                        : (Brush)FindResource("Muted"),
                };
                tb.Inlines.Add(
                    new System.Windows.Documents.Run(
                        p.State == "failed"
                            ? "✗ failed (" + p.Error + "): "
                            : "… " + p.State + ": "));
                IrcTextRenderer.AppendFormatted(tb, p.Text,
                    linkify: true,
                    p.State == "failed"
                        ? (Brush)FindResource("Pink")
                        : (Brush)FindResource("Muted"),
                    BgBrush(), softWrap: true);
                PendingPanel.Children.Add(tb);
            }
            if (_stickToBottom) ScrollToBottomSoon();
        }

        private UIElement DividerRow() => new TextBlock
        {
            Text = "— unread —",
            Foreground = (Brush)FindResource("Pink"),
            FontFamily = MonoFont(),
            FontSize = 11,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 6, 0, 6),
        };

        private Brush InkBrush() =>
            (Brush)FindResource("Ink");
        private Brush BgBrush() =>
            (Brush)FindResource("Bg");

        // formatted row (web renderMessage parity): time,
        // prefix+nick colored, body through the irc parser
        // with per-segment linkify; action = "* nick text"
        // one line; art = summary link to popout, or inline
        // colored rows when ansi-inline toggle is on;
        // click a chat row to mention its author
        private UIElement MessageRow(IrcMessage m)
        {
            var tb = new TextBlock
            {
                FontFamily = MonoFont(),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 1, 0, 1),
            };
            tb.Inlines.Add(new System.Windows.Documents.Run(
                m.TimeText + " ")
            {
                Foreground = (Brush)FindResource("Muted"),
            });
            var artLines = IrcFormat.SanitizeArtLines(
                m.ArtLines);
            bool isArt = m.IsArt && artLines.Count > 0;
            if (m.Type == "action")
            {
                tb.Inlines.Add(
                    new System.Windows.Documents.Run(
                        "* " + m.Prefix + m.Nick + " ")
                    { Foreground = InkBrush() });
                IrcTextRenderer.AppendFormatted(tb, m.Text,
                    linkify: true, InkBrush(), BgBrush(),
                    softWrap: true);
            }
            else if (m.IsChat)
            {
                tb.Inlines.Add(
                    new System.Windows.Documents.Run(
                        (m.Prefix + m.Nick) + " ")
                    {
                        Foreground =
                            NickBrushes[m.NickColorSlot],
                        FontFamily = EmphasisFont(),
                        FontWeight = FontWeights.Bold,
                    });
                if (isArt && !_ansiInline)
                {
                    var link = new System.Windows.Documents
                        .Hyperlink();
                    var inner = new TextBlock
                    {
                        FontFamily = MonoFont(),
                        FontSize = 12,
                    };
                    IrcTextRenderer.AppendFormatted(inner,
                        m.Text, linkify: false,
                        InkBrush(), BgBrush(),
                        softWrap: true);
                    foreach (var inline in inner.Inlines
                                 .ToList())
                    {
                        inner.Inlines.Remove(inline);
                        link.Inlines.Add(inline);
                    }
                    link.ToolTip = "view ansi art";
                    link.Click += (_, _) =>
                    {
                        var viewer = new AnsiViewerWindow(
                            artLines,
                            Cfg.AnsiFontCap,
                            Cfg.AnsiFontFloor);
                        _host.AttachWindowPin(viewer,
                            "ansi");
                        var handle =
                            _host.RegisterWindow(viewer,
                            new ModuleWindowDescriptor
                            {
                                Key = "ansi",
                                Title = "ansi art",
                                DefaultPinned = false,
                                HideOnFullscreen =
                                    false,
                                ClickThrough = false,
                            });
                        viewer.Closed +=
                            (_, _) => handle.Dispose();
                        viewer.Show();
                    };
                    tb.Inlines.Add(link);
                }
                else
                {
                    IrcTextRenderer.AppendFormatted(tb,
                        m.Text, linkify: !isArt,
                        InkBrush(), BgBrush(),
                        softWrap: true);
                }
            }
            else
            {
                // system rows compose in core; text may
                // still carry codes (topic/mode) -- parse
                // the composed line so digits never leak
                var composed = m.DisplayText();
                var muted = (Brush)FindResource("Muted");
                var holder = new TextBlock
                {
                    FontFamily = MonoFont(), FontSize = 12,
                    FontStyle = FontStyles.Italic,
                };
                IrcTextRenderer.AppendFormatted(holder,
                    composed, linkify: false, muted,
                    BgBrush(), softWrap: true);
                foreach (var inline in holder.Inlines
                             .ToList())
                {
                    holder.Inlines.Remove(inline);
                    inline.FontStyle = FontStyles.Italic;
                    tb.Inlines.Add(inline);
                }
            }
            UIElement row = tb;
            if (isArt && _ansiInline)
            {
                var panel = new StackPanel();
                panel.Children.Add(tb);
                var art = new TextBlock
                {
                    FontFamily = MonoFont(),
                    FontSize = 11,
                    // unspecified art ground matches the
                    // window, no black bars (oz dec 26)
                    Background = BgBrush(),
                    Foreground = InkBrush(),
                    Padding = new Thickness(6, 4, 6, 4),
                    TextWrapping = TextWrapping.NoWrap,
                };
                for (int i = 0; i < artLines.Count; i++)
                {
                    if (i > 0)
                        art.Inlines.Add(
                            new System.Windows.Documents
                                .LineBreak());
                    IrcTextRenderer.AppendFormatted(art,
                        artLines[i], linkify: false,
                        InkBrush(), BgBrush());
                }
                var artScroll = new ScrollViewer
                {
                    Content = art,
                    HorizontalScrollBarVisibility =
                        ScrollBarVisibility.Auto,
                    VerticalScrollBarVisibility =
                        ScrollBarVisibility.Disabled,
                    Background = BgBrush(),
                };
                // plain wheel bubbles to the message list:
                // a horizontal-only embedded viewer must
                // not eat vertical scrolling (oz dec 16
                // 21:49 cst). shift+wheel is horizontal
                // intent, applied explicitly: the stock
                // viewer scrolls vertically on wheel
                // regardless of shift, so leaving it to
                // the viewer ate the gesture (oz jan 2
                // 2027 touchpad report). touchpad sideways
                // swipe (WM_MOUSEHWHEEL, no wpf event)
                // rides the hwnd hook in IrcArtScroll.
                artScroll.PreviewMouseWheel += (_, e) =>
                {
                    bool shift = (Keyboard.Modifiers &
                        ModifierKeys.Shift) != 0;
                    if (!IrcWheel.BubbleToMessageList(shift,
                            artScroll.ScrollableWidth))
                    {
                        artScroll
                            .ScrollToHorizontalOffset(
                                IrcWheel.HorizontalOffset(
                                    artScroll
                                        .HorizontalOffset,
                                    artScroll
                                        .ScrollableWidth,
                                    e.Delta,
                                    shiftWheel: true));
                        e.Handled = true;
                        return;
                    }
                    OnMsgWheel(e.Delta);
                    ScrollMessagesByWheel(e.Delta);
                    e.Handled = true;
                };
                IrcArtScroll.AttachHorizontalWheel(
                    artScroll);
                panel.Children.Add(artScroll);
                row = panel;
            }
            // right-click anywhere on the row body: copy
            // text/message + nick actions, every row kind
            // (chat, system, own echo, ansi panel)
            if (row is FrameworkElement rowEl)
            {
                rowEl.ContextMenu = BuildMsgMenu(m);
                if (_sliceAnchor != null &&
                    (ReferenceEquals(_sliceAnchor, m) ||
                     (_sliceAnchor.Id != "" &&
                      _sliceAnchor.Id == m.Id)) &&
                    rowEl is Panel or TextBlock)
                {
                    var sel = TryFindResource(
                        "Selection") as Brush;
                    if (sel != null)
                    {
                        if (rowEl is Panel p)
                            p.Background = sel;
                        else if (rowEl is TextBlock t)
                            t.Background = sel;
                    }
                }
            }
            tb.Cursor = Cursors.IBeam;
            // mention on click (web tap-to-mention); links
            // keep their own clicks, drags select text and
            // never reach this handler
            if (m.IsChat && !m.Echo && m.Nick != "" &&
                m.Nick != (_state.Status?.Nick ?? ""))
            {
                var nick = m.Nick;
                tb.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.OriginalSource is
                        System.Windows.Documents.Hyperlink)
                        return;
                    SetMention(nick);
                };
            }
            return row;
        }

        private static string StripPrefix(string display) =>
            display.TrimStart('@', '+', '%', '&', '~');

        private void SetMention(string nick)
        {
            var sel = _state.Selected;
            if (sel == null || sel.Dm) return;
            var body = Composer.Text;
            if (_mentionNick != null &&
                body.StartsWith(_mentionNick + ": "))
                body = body.Substring(
                    _mentionNick.Length + 2);
            else
                body = System.Text.RegularExpressions.Regex
                    .Replace(body, @"^[^\s:]+:\s?", "");
            if (body.TrimStart().StartsWith("/")) return;
            _mentionNick = nick;
            Composer.Text = nick + ": " + body;
            Composer.Focus();
            Composer.CaretIndex = Composer.Text.Length;
        }

        private ContextMenu BuildMsgMenu(IrcMessage m)
        {
            var menu = new ContextMenu();
            menu.Opened += (_, _) =>
            {
                menu.Items.Clear();
                void Add(string header, Action act)
                {
                    var item = new MenuItem
                        { Header = header };
                    item.Click += (_, _) => act();
                    menu.Items.Add(item);
                }
                var selection = _host.CurrentTextSelection;
                if (selection != "")
                    Add("copy selection", () =>
                        CopyToClipboard(selection));
                Add("copy text", () =>
                    CopyToClipboard(m.CopyText));
                Add("copy message", () =>
                    CopyToClipboard(m.CopyLine));
                menu.Items.Add(new Separator());
                Add("share image (copy png)", () =>
                    ShareImage(m, "copy"));
                Add("share image (save png)", () =>
                    ShareImage(m, "save"));
                Add("share image (upload, copy url)",
                    () => ShareImage(m, "upload"));
                // slice range (oz dec 18 14:04 cst)
                var range = SliceRangeTo(m);
                if (_sliceAnchor == null ||
                    _sliceAnchorConv !=
                        _state.SelectedId)
                    Add("slice image: start here", () =>
                        SetSliceAnchor(m));
                else if (range != null)
                {
                    Add("slice image to here (" +
                        range.Count +
                        " msgs, copy png)", () =>
                        ShareSlice(range, "copy"));
                    Add("slice image to here (" +
                        range.Count +
                        " msgs, save png)", () =>
                        ShareSlice(range, "save"));
                    Add("slice image to here (" +
                        range.Count +
                        " msgs, upload, copy url)",
                        () => ShareSlice(range,
                            "upload"));
                    Add("slice image: restart here",
                        () => SetSliceAnchor(m));
                    Add("slice image: clear start",
                        () => SetSliceAnchor(null));
                }
                else
                {
                    Add("slice image: start here", () =>
                        SetSliceAnchor(m));
                    Add("slice image: clear start",
                        () => SetSliceAnchor(null));
                }
                if (m.Nick != "")
                {
                    menu.Items.Add(new Separator());
                    if (m.HasNickActions(
                            _state.Status?.Nick ?? ""))
                    {
                        Add("mention " + m.Nick,
                            () => SetMention(m.Nick));
                        Add("message " + m.Nick,
                            () => OpenDm(m.Nick));
                    }
                    Add("copy nick", () =>
                        CopyToClipboard(m.Nick));
                }
            };
            return menu;
        }

        // shareable image from a post (oz dec 17 14:31
        // cst): themed png card -> clipboard / save dialog
        // / indexer upload with url on clipboard
        private void SetSliceAnchor(IrcMessage? m)
        {
            _sliceAnchor = m;
            _sliceAnchorConv =
                m == null ? "" : _state.SelectedId;
            RebuildMessages(scrollToBottom: false);
            if (m != null)
                _host.ShowToast("slice image",
                    "start set -- right-click the " +
                    "last message to export the range",
                    "irc", "irc");
        }

        private List<IrcMessage>? SliceRangeTo(
            IrcMessage m)
        {
            if (_sliceAnchor == null ||
                _sliceAnchorConv != _state.SelectedId)
                return null;
            IReadOnlyList<IrcMessage> msgs =
                _contextMessages != null
                    ? _contextMessages
                    : _state.MessagesFor(
                        _state.SelectedId);
            return ShareImageSlice.Range(
                msgs, _sliceAnchor, m);
        }

        private void ShareSlice(
            List<IrcMessage> range, string mode)
        {
            try
            {
                var slice = ShareImageSlice.From(range,
                    _state.Selected?.DisplayName ?? "");
                var bmp = ShareImageRenderer
                    .RenderSlice(slice);
                ExportShare(bmp, slice.FileName,
                    slice.AltText, mode, "slice image");
                SetSliceAnchor(null);
            }
            catch (Exception ex)
            {
                _host.LogError("slice image", ex);
                _host.ShowToast("slice image",
                    "failed: " + ex.Message,
                    "irc", "irc");
            }
        }

        private void ShareImage(IrcMessage m, string mode)
        {
            try
            {
                var card = ShareImageCard.From(m,
                    _state.Selected?.DisplayName ?? "");
                var bmp = ShareImageRenderer.Render(card);
                ExportShare(bmp, card.FileName,
                    card.AltText, mode, "share image");
            }
            catch (Exception ex)
            {
                _host.LogError("share image", ex);
                _host.ShowToast("share image",
                    "failed: " + ex.Message,
                    "irc", "irc");
            }
        }

        private void ExportShare(
            System.Windows.Media.Imaging.BitmapSource bmp,
            string fileName, string altText,
            string mode, string label)
        {
            try
            {
                if (mode == "copy")
                {
                    Clipboard.SetImage(bmp);
                    _host.ShowToast(label,
                        "png copied -- paste into facebook",
                        "irc", "irc");
                    return;
                }
                var png = ShareImageRenderer
                    .PngBytes(bmp);
                if (mode == "save")
                {
                    var dlg = new SaveFileDialog
                    {
                        FileName = fileName,
                        Filter = "png image|*.png",
                        InitialDirectory = Environment
                            .GetFolderPath(Environment
                                .SpecialFolder.MyPictures),
                    };
                    if (dlg.ShowDialog(Window.GetWindow(this)) == true)
                    {
                        File.WriteAllBytes(
                            dlg.FileName, png);
                        _host.ShowToast(label,
                            "saved " + dlg.FileName,
                            "irc", "irc");
                    }
                    return;
                }
                // upload: clipboard image first so facebook
                // paste works even if upload is unprovisioned
                Clipboard.SetImage(bmp);
                _ = Task.Run(async () =>
                {
                    var url = await _host
                        .ShareUploadAsync(png,
                            fileName, altText);
                    await Dispatcher.InvokeAsync(() =>
                    {
                        if (url != "")
                        {
                            CopyToClipboard(url);
                            // route-encoded copy
                            // target (contract v14):
                            // click copies again,
                            // shell-side
                            _host.ShowToast(
                                label, url,
                                "copy:" + url, "irc");
                        }
                        else
                            _host.ShowToast(
                                label,
                                "upload unavailable -- " +
                                "png is on clipboard",
                                "irc", "irc");
                    });
                });
            }
            catch (Exception ex)
            {
                _host.LogError(label, ex);
                _host.ShowToast(label,
                    "failed: " + ex.Message,
                    "irc", "irc");
            }
        }

        private static void CopyToClipboard(string text)
        {
            try { Clipboard.SetText(text); }
            catch { /* clipboard busy: honest no-op */ }
        }

        private ContextMenu BuildNotifyMenu()
        {
            var menu = new ContextMenu();
            menu.Opened += (_, _) =>
            {
                menu.Items.Clear();
                foreach (var item in NotifyMenuItems())
                    menu.Items.Add(item);
            };
            return menu;
        }

        // notify submenu for the selected conversation:
        // mode radio (checked = effective), default reset,
        // pattern editor, global defaults
        private List<MenuItem> NotifyMenuItems()
        {
            var items = new List<MenuItem>();
            var sel = _state.Selected;
            if (sel == null)
            {
                items.Add(new MenuItem
                {
                    Header = "pick a conversation first",
                    IsEnabled = false,
                });
                return items;
            }
            var effective = _notify.ResolveMode(sel.Id, sel.Dm);
            foreach (var mode in new[]
            {
                IrcNotifyMode.Mentions, IrcNotifyMode.All,
                IrcNotifyMode.Patterns, IrcNotifyMode.Off,
            })
            {
                var m = mode;
                var item = new MenuItem
                {
                    Header = IrcNotifySettings.ModeName(m) +
                        (m == IrcNotifyMode.Mentions
                            ? " (mention / dm)" : ""),
                    IsChecked = effective == m &&
                        _notify.HasOverride(sel.Id),
                };
                item.Click += (_, _) => SetNotifyMode(m);
                items.Add(item);
            }
            var useDefault = new MenuItem
            {
                Header = "use default (" +
                    IrcNotifySettings.ModeName(
                        new IrcNotifySettings
                        {
                            DefaultChannel =
                                _notify.DefaultChannel,
                            DefaultDm = _notify.DefaultDm,
                        }.ResolveMode(sel.Id, sel.Dm)) + ")",
                IsChecked = !_notify.HasOverride(sel.Id),
            };
            useDefault.Click += (_, _) =>
            {
                _notify.Modes.Remove(sel.Id);
                SaveNotify();
                RefreshNotifyButton();
                SendStatusText.Text = "notify " +
                    sel.DisplayName + ": default";
            };
            items.Add(useDefault);
            var patterns = new MenuItem
            { Header = "edit patterns…" };
            patterns.Click += (_, _) => OpenNotifyEditor();
            items.Add(patterns);
            var defaults = new MenuItem
            { Header = "default for channels" };
            foreach (var mode in new[]
            {
                IrcNotifyMode.Mentions, IrcNotifyMode.All,
                IrcNotifyMode.Patterns, IrcNotifyMode.Off,
            })
            {
                var m = mode;
                var item = new MenuItem
                {
                    Header =
                        IrcNotifySettings.ModeName(m),
                    IsChecked = _notify.DefaultChannel == m,
                };
                item.Click += (_, _) =>
                {
                    _notify.DefaultChannel = m;
                    SaveNotify();
                    RefreshNotifyButton();
                };
                defaults.Items.Add(item);
            }
            items.Add(defaults);
            return items;
        }

        private void OpenDm(string nick)
        {
            var server = _state.Selected?.Server ??
                _state.Status?.Server ?? "";
            var user = OwnUserOrConfigured();
            if (server == "" || user == "")
            {
                SendStatusText.Text =
                    "not connected yet";
                return;
            }
            var id = IrcWire.ConversationId(user, server,
                nick);
            // dm may not be listed yet; select anyway --
            // recent load + live events populate it, and
            // visible-conversations keeps selected shown
            // once the daemon lists it
            SelectConversation(id, focusComposer: true);
        }

        private void AddLocalRow(string text, bool dimmed)
        {
            var tb = new TextBlock
            {
                FontFamily = MonoFont(),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 1, 0, 1),
                Foreground = dimmed
                    ? (Brush)FindResource("Muted")
                    : InkBrush(),
                FontStyle = dimmed
                    ? FontStyles.Italic : FontStyles.Normal,
            };
            tb.Inlines.Add(new System.Windows.Documents.Run(
                DateTime.Now.ToString("HH:mm") + " ")
            {
                Foreground = (Brush)FindResource("Muted"),
            });
            IrcTextRenderer.AppendFormatted(tb, text,
                linkify: false,
                dimmed ? (Brush)FindResource("Muted")
                    : InkBrush(), BgBrush(),
                softWrap: true);
            _localRows.Add(tb);
            MsgPanel.Children.Add(tb);
            if (_stickToBottom) ScrollToBottomSoon();
        }

        private FontFamily MonoFont() =>
            (FontFamily)FindResource("FontMono");
        private FontFamily EmphasisFont() =>
            (FontFamily)FindResource("FontEmphasis");

        private void ScrollToBottomSoon()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                MsgScroll.ScrollToEnd();
                NewMsgBtn.Visibility = Visibility.Collapsed;
            }), System.Windows.Threading
                .DispatcherPriority.Loaded);
        }

        private void MsgScroll_ScrollChanged(object sender,
            ScrollChangedEventArgs e)
        {
            // stick only when already near the bottom; new
            // messages never yank a scrolled-up reader
            _stickToBottom = MsgScroll.VerticalOffset >=
                MsgScroll.ScrollableHeight - 40;
            if (_stickToBottom)
                NewMsgBtn.Visibility = Visibility.Collapsed;
            _session.ScrollOffset =
                MsgScroll.VerticalOffset;
            if (_pager.OnScroll(MsgScroll.VerticalOffset,
                    MsgScroll.ScrollableHeight) &&
                _state.SelectedId != "")
                _ = LoadOlderAsync(0);
        }

        private void NewMsgBtn_Click(object sender,
            RoutedEventArgs e)
        {
            _stickToBottom = true;
            ScrollToBottomSoon();
        }

        // ---- composer / join / part ----

        private void Composer_TextChanged(object sender,
            TextChangedEventArgs e)
        {
            // shared-place mirror from a sibling
            // surface: text/caret already synced, no
            // slash popup or echo back into session
            if (_applyingSharedPlace)
            {
                _lastComposerText = Composer.Text;
                UpdateCaret();
                return;
            }
            if (!_applyingEdit)
                _readline.NoteExternalEdit();
            UpdateCaret();
            if (_mentionNick != null &&
                !Composer.Text.StartsWith(
                    _mentionNick + ": "))
                _mentionNick = null;
            UpdateSlashPopup();
            NotePlaceChanged();
            ScheduleRestorePersist();
        }

        private List<string> CompletionChannels() =>
            _state.VisibleConversations(true)
                .Where(c => !c.Dm && c.Channel != "")
                .Select(c => c.Channel)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

        private List<string> CompletionNicks()
        {
            var nicks = _state.UsersFor(_state.SelectedId)
                .Select(u => u.Nick).ToList();
            foreach (var c in _state.VisibleConversations(true))
                if (c.Dm && c.Channel != "")
                    nicks.Add(c.Channel);
            return nicks
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        private void UpdateSlashPopup(bool explicitTab = false)
        {
            if (_slashDismissedFor != null &&
                Composer.Text != _slashDismissedFor)
                _slashDismissedFor = null;
            _lastComposerText = Composer.Text;
            if (Composer.Text == _slashDismissedFor &&
                !explicitTab)
            {
                _slashOpen = false;
                _sigVisible = false;
                RenderSlashPopup();
                return;
            }
            _completion = SlashComplete.Complete(
                Composer.Text, Composer.CaretIndex,
                CompletionChannels(), CompletionNicks(),
                explicitTab);
            _slashItems = _completion.Items;
            _slashOpen = _completion.Open;
            // signature strip rides with the popup, and on
            // explicit tab even when no offers exist
            // (freeform/rest arg, complete line)
            _sigVisible = _completion.Signature.Count > 0 &&
                (_slashOpen || explicitTab);
            _slashIndex = 0;
            RenderSlashPopup();
        }

        private void RenderSlashPopup()
        {
            if (_slashOpen || _sigVisible)
                _slashCaret = Composer.CaretIndex;
            SlashItems.Children.Clear();
            // signature strip, active arg accent + bold,
            // left-aligned like the suggestions
            SlashSignature.Inlines.Clear();
            if (_sigVisible && _completion != null)
            {
                foreach (var (text, active) in
                         _completion.Signature)
                {
                    var run = new System.Windows.Documents.Run(
                        text)
                    {
                        FontFamily = (FontFamily)FindResource(
                            "FontMono"),
                        FontSize = 12,
                        Foreground = active
                            ? (Brush)FindResource("Accent")
                            : (Brush)FindResource("Muted"),
                        FontWeight = active
                            ? FontWeights.Bold
                            : FontWeights.Normal,
                    };
                    SlashSignature.Inlines.Add(run);
                }
                SlashSignature.Visibility =
                    Visibility.Visible;
            }
            else
            {
                SlashSignature.Visibility =
                    Visibility.Collapsed;
            }
            for (int i = 0; i < _slashItems.Count; i++)
            {
                var item = _slashItems[i];
                var label = new TextBlock
                {
                    Text = item.Detail == "" ||
                           item.Label.Contains("—")
                        ? item.Label
                        : item.Label + "  —  " + item.Detail,
                    TextAlignment = TextAlignment.Left,
                    TextWrapping = TextWrapping.Wrap,
                };
                var row = new Button
                {
                    Style = (Style)FindResource(
                        i == _slashIndex
                            ? "PrimaryButton" : "ChipButton"),
                    // left-aligned suggestions (oz dec 16
                    // 15:34 + 16:03 correction), full width
                    HorizontalAlignment =
                        HorizontalAlignment.Stretch,
                    HorizontalContentAlignment =
                        HorizontalAlignment.Left,
                    Margin = new Thickness(2),
                    Content = label,
                };
                var picked = item;
                int index = i;
                row.Click += (_, _) =>
                    AcceptSlashItem(picked);
                // hover selects; selection scrolls into view
                // and stays there (mouse + keyboard alike)
                row.MouseEnter += (_, _) =>
                {
                    if (_slashIndex == index) return;
                    _slashIndex = index;
                    RenderSlashPopup();
                };
                SlashItems.Children.Add(row);
            }
            // overlay popup anchored above the composer: no
            // layout participation, composer stays visible +
            // focused with caret (oz dec 16 15:34 cst bug)
            SlashPopup.Width = Math.Max(320,
                Composer.ActualWidth);
            SlashPopup.IsOpen = IsVisible &&
                ((_slashOpen && _slashItems.Count > 0) ||
                 _sigVisible);
            if (SlashPopup.IsOpen &&
                _slashIndex >= 0 &&
                _slashIndex < SlashItems.Children.Count)
            {
                var selected = SlashItems
                    .Children[_slashIndex] as FrameworkElement;
                _ = Dispatcher.BeginInvoke(new Action(() =>
                    selected?.BringIntoView()),
                    System.Windows.Threading
                        .DispatcherPriority.Loaded);
            }
        }

        private void ApplyCompletionText(string text,
            int selStart, int selLen)
        {
            _applyingCompletion = true;
            try
            {
                Composer.Text = text;
                _lastComposerText = text;
                Composer.Focus();
                Composer.Select(selStart, selLen);
                if (selLen == 0)
                    Composer.CaretIndex = selStart;
            }
            finally { _applyingCompletion = false; }
        }

        private void AcceptSlashItem(SlashItem item)
        {
            if (_completion == null) return;
            _mentionNick = null;
            var (text, sel, len) = _completion.Command == null &&
                _completion.ActiveArg == -1 &&
                !Composer.Text.StartsWith("/")
                ? SlashComplete.ApplyPlainNick(
                    Composer.Text, _completion, item)
                : SlashComplete.Apply(
                    Composer.Text, _completion, item);
            _slashDismissedFor = null;
            _slashOpen = false;
            // signature follows to the next arg slot
            ApplyCompletionText(text, sel, len);
            _completion = SlashComplete.Complete(text,
                sel + len, CompletionChannels(),
                CompletionNicks(), explicitTab: false);
            _sigVisible = _completion.Signature.Count > 0 &&
                len > 0;
            _slashItems = new List<SlashItem>();
            RenderSlashPopup();
        }

        // tab: bash semantics (oz dec 16 2026 ~16:28 cst),
        // every context (slash command/channel/nick/
        // choice, plain-message nick): one candidate
        // completes fully with glue, multiple extend to
        // the longest common prefix with the popup staying
        // up, prefix == typed leaves text and shows the
        // popup, zero does nothing. tab never accepts the
        // highlighted row and never leaves the composer;
        // arrow/enter/click accept is unchanged.
        private bool TryTabComplete()
        {
            var tab = SlashComplete.TabComplete(
                Composer.Text, Composer.CaretIndex,
                CompletionChannels(), CompletionNicks());
            _slashDismissedFor = null;
            if (tab.TextChanged)
            {
                _mentionNick = null;
                ApplyCompletionText(tab.Text, tab.SelStart,
                    tab.SelLen);
            }
            _completion = tab.Completion;
            _slashItems = tab.Completion.Items;
            _slashOpen = tab.Completion.Open &&
                _slashItems.Count > 0;
            _sigVisible =
                tab.Completion.Signature.Count > 0 &&
                (_slashOpen ||
                 tab.Kind == SlashTabKind.Advance ||
                 tab.Kind == SlashTabKind.Complete ||
                 tab.Kind == SlashTabKind.None);
            _slashIndex = 0;
            RenderSlashPopup();
            return true;
        }

        private void Composer_PreviewKeyDown(object sender,
            KeyEventArgs e)
        {
            // paste files (web paste parity): ctrl+v with
            // files/image on clipboard stages them; plain
            // text paste untouched
            if (e.Key == Key.V &&
                (Keyboard.Modifiers &
                 ModifierKeys.Control) != 0 &&
                TryPasteFiles())
            {
                e.Handled = true;
                return;
            }
            if (_slashOpen && _slashItems.Count > 0 &&
                !(_editorMode == EditorMode.Vim &&
                  _vim.Mode != VimMode.Insert))
            {
                if (e.Key == Key.Down || e.Key == Key.Up)
                {
                    int step = e.Key == Key.Down ? 1 : -1;
                    _slashIndex = (_slashIndex + step +
                        _slashItems.Count) %
                        _slashItems.Count;
                    RenderSlashPopup();
                    e.Handled = true;
                    return;
                }
                // enter accepts the highlighted row; tab
                // does not (bash semantics below, oz dec 16
                // 2026 ~16:28 cst)
                if (e.Key == Key.Enter &&
                    Keyboard.Modifiers != ModifierKeys.Shift)
                {
                    AcceptSlashItem(_slashItems[_slashIndex]);
                    e.Handled = true;
                    return;
                }
                if (e.Key == Key.Escape)
                {
                    _slashDismissedFor = Composer.Text;
                    _slashOpen = false;
                    _sigVisible = false;
                    RenderSlashPopup();
                    e.Handled = true;
                    return;
                }
            }
            if (e.Key == Key.Escape && _sigVisible)
            {
                _slashDismissedFor = Composer.Text;
                _sigVisible = false;
                RenderSlashPopup();
                e.Handled = true;
                return;
            }
            // editor modes (oz dec 16 23:10 cst): plain
            // keeps native keys incl ctrl+a select-all;
            // vim normal/visual claims keys before
            // slash/tab; insert/readline after slash
            // popup, before tab/enter. alt nav untouched.
            var rkey = e.Key == Key.System ? e.SystemKey
                : e.Key;
            if (_editorMode == EditorMode.Vim &&
                _vim.Mode != VimMode.Insert &&
                TryVimKey(rkey, Keyboard.Modifiers))
            {
                e.Handled = true;
                return;
            }
            if (_editorMode != EditorMode.Plain &&
                (TryVimKey(rkey, Keyboard.Modifiers) ||
                 TryReverseSearchKey(rkey,
                    Keyboard.Modifiers) ||
                 (_editorMode == EditorMode.Readline &&
                  TryReadlineKey(rkey,
                    Keyboard.Modifiers))))
            {
                e.Handled = true;
                return;
            }
            // tab: bash completion (single completes,
            // multiple extend to lcp, zero nothing);
            // never focus-traverses out of the composer.
            // vim normal/visual keep tab (ctrl+i jump
            // territory): completion is insert/replace
            // + readline/plain only, so the popup never
            // fights motions or / search.
            if (e.Key == Key.Tab &&
                !(_editorMode == EditorMode.Vim &&
                  _vim.Mode != VimMode.Insert &&
                  _vim.Mode != VimMode.Replace) &&
                (Keyboard.Modifiers == ModifierKeys.None ||
                 Keyboard.Modifiers == ModifierKeys.Shift))
            {
                TryTabComplete();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Enter &&
                ReadlineEditor.EnterSends(
                    Keyboard.Modifiers ==
                    ModifierKeys.Shift))
            {
                _ = SendComposerAsync();
                e.Handled = true;
            }
        }

        private void SendBtn_Click(object sender,
            RoutedEventArgs e) => _ = SendComposerAsync();

        // web submit handler parity: staged files upload
        // first (links sent as messages), then text/command;
        // slash single-line only, dimmed » echo for commands,
        // /me action, /msg opens dm, /join switches,
        // /part parts or closes dm, control commands via
        // control envelope, other slash via message path
        private async Task SendComposerAsync()
        {
            if (_sendBusy) return;
            var raw = Composer.Text.Trim();
            var conversation = _state.SelectedId;
            if (conversation == "" && _staged.Count == 0)
            {
                SendStatusText.Text =
                    "pick a conversation first";
                return;
            }
            if (raw == "" && _staged.Count == 0) return;
            _readline.RecordHistory(raw);
            EndReverseSearch(accept: true);
            Composer.Text = "";
            _slashOpen = false;
            _sigVisible = false;
            RenderSlashPopup();
            var mention = _mentionNick;
            _mentionNick = null;
            var body = mention != null &&
                       raw.StartsWith(mention + ": ")
                ? raw.Substring(mention.Length + 2) : raw;
            _sendBusy = true;
            try
            {
                if (_staged.Count > 0)
                    await UploadStagedAsync(conversation);
                if (raw == "") return;
                var c = Slash.Classify(body);
                switch (c.Kind)
                {
                    case Slash.SendKind.UsageError:
                        if (c.Text != "")
                            SendStatusText.Text = c.Text;
                        return;
                    case Slash.SendKind.Join:
                        JoinBox.Text = c.Arg;
                        await JoinAsync();
                        return;
                    case Slash.SendKind.Msg:
                    {
                        OpenDm(c.Arg);
                        var dmId = _state.SelectedId;
                        await SendTextAsync(dmId, c.Text,
                            "message");
                        return;
                    }
                    case Slash.SendKind.Part:
                    {
                        var target = c.Arg;
                        if (target == "" ||
                            target == _state.Selected
                                ?.DisplayName)
                        {
                            await PartSelectedAsync();
                        }
                        else if (target.StartsWith("#") ||
                                 target.StartsWith("&"))
                        {
                            var server = _state.Selected
                                    ?.Server ??
                                _state.Status?.Server ?? "";
                            var user = OwnUserOrConfigured();
                            var id = IrcWire.ConversationId(
                                user, server, target);
                            var err = await _client
                                .PartAsync(id);
                            SendStatusText.Text = err != ""
                                ? err : "parted " + target;
                            await RefreshConversationListAsync();
                        }
                        else
                        {
                            // /part <nick> closes the dm
                            // view locally (no irc traffic)
                            AddLocalRow(
                                "» /part " + target, true);
                            SendStatusText.Text =
                                "closed dm " + target;
                        }
                        return;
                    }
                    case Slash.SendKind.TopicShow:
                        AddLocalRow("» " + body, true);
                        AddLocalRow("topic: " +
                            (_state.Selected?.Topic is
                                 { Length: > 0 } t
                                ? IrcFormat.PlainText(t)
                                : "(no topic set)"), true);
                        return;
                    case Slash.SendKind.Control:
                    {
                        var clientId = Guid.NewGuid()
                            .ToString("N");
                        var err = await _client
                            .SendControlAsync(clientId,
                                conversation, c.Arg, c.Text,
                                body);
                        if (err == "")
                            AddLocalRow("» " + body, true);
                        else SendStatusText.Text = err;
                        return;
                    }
                    case Slash.SendKind.LiteralSlash:
                        await SendTextAsync(conversation,
                            c.Text, "message");
                        return;
                    case Slash.SendKind.CommandEcho:
                    {
                        var clientId = Guid.NewGuid()
                            .ToString("N");
                        var err = await _client
                            .SendMessageAsync(clientId,
                                conversation, c.Text);
                        if (err == "")
                            AddLocalRow("» " + body, true);
                        else SendStatusText.Text = err;
                        return;
                    }
                    default:
                        // plain message keeps mention;
                        // /me text is mention-stripped
                        await SendTextAsync(conversation,
                            c.MessageKind == "action"
                                ? c.Text : raw,
                            c.MessageKind);
                        return;
                }
            }
            finally
            {
                _sendBusy = false;
                Composer.Focus();
            }
        }

        private async Task SendTextAsync(
            string conversation, string text, string kind)
        {
            var lines = text.Split('\n')
                .Select(l => l.Trim())
                .Where(l => l != "").ToList();
            foreach (var line in lines)
            {
                var sendText = kind == "action"
                    ? "/me " + line : line;
                var clientId = Guid.NewGuid().ToString("N");
                _state.AddPending(clientId, conversation,
                    sendText);
                RenderPending();
                var error = await _client.SendMessageAsync(
                    clientId, conversation, sendText);
                if (error != "")
                {
                    _state.FailPending(clientId, error);
                    RenderPending();
                    SendStatusText.Text = error;
                }
            }
            SendStatusText.Text = "";
        }

        // ---- uploads (picker / drag-drop / paste) ----

        private void AttachBtn_Click(object sender,
            RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Multiselect = true,
                Title = "attach files",
                Filter = "images/audio/video/text/json|" +
                    "*.jpg;*.jpeg;*.png;*.webp;*.gif;*.heic;" +
                    "*.mp3;*.wav;*.ogg;*.m4a;*.flac;*.wma;" +
                    "*.mp4;*.webm;*.mov;*.mkv;*.txt;*.json|" +
                    "all files|*.*",
            };
            if (dlg.ShowDialog(Window.GetWindow(this)) == true)
                StageFiles(dlg.FileNames);
        }

        private void Root_DragOver(object sender,
            DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(
                DataFormats.FileDrop)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private void Root_DragLeave(object sender,
            DragEventArgs e) { }

        private void Root_Drop(object sender,
            DragEventArgs e)
        {
            if (e.Data.GetData(DataFormats.FileDrop) is
                string[] files)
                StageFiles(files);
            e.Handled = true;
        }

        private bool TryPasteFiles()
        {
            try
            {
                if (Clipboard.ContainsFileDropList())
                {
                    var files = Clipboard
                        .GetFileDropList()
                        .Cast<string>().ToArray();
                    if (files.Length > 0)
                    {
                        StageFiles(files);
                        return true;
                    }
                }
                if (Clipboard.ContainsImage())
                {
                    var img = Clipboard.GetImage();
                    if (img == null) return false;
                    var path = Path.Combine(
                        Path.GetTempPath(),
                        "la-irc-paste-" +
                        DateTime.Now.ToString(
                            "yyyyMMdd-HHmmss") + ".png");
                    using (var fs = File.Create(path))
                    {
                        var enc = new System.Windows.Media
                            .Imaging.PngBitmapEncoder();
                        enc.Frames.Add(System.Windows.Media
                            .Imaging.BitmapFrame.Create(img));
                        enc.Save(fs);
                    }
                    StageFiles(new[] { path });
                    return true;
                }
            }
            catch (Exception ex)
            {
                _host.LogError("irc paste", ex);
            }
            return false;
        }

        private void StageFiles(IEnumerable<string> paths)
        {
            foreach (var path in paths)
            {
                var name = Path.GetFileName(path);
                long size = 0;
                try { size = new FileInfo(path).Length; }
                catch { }
                var capCfg = Cfg;
                // shared rules via broker (step 4);
                // absence refuses staging by name
                var assessed = UploadCapabilities
                    .Assess(_host.Broker,
                        new UploadAssessRequest
                        {
                            FileName = name,
                            SizeBytes = size,
                            ImageCapMb =
                                capCfg.UploadImageCapMb,
                            MediaCapMb =
                                capCfg.UploadMediaCapMb,
                            TextCapMb =
                                capCfg.UploadTextCapMb,
                        });
                if (assessed.Error != "")
                {
                    SendStatusText.Text =
                        "upload: " + assessed.Error;
                    continue;
                }
                _staged.Add(path);
            }
            RenderStaged();
            Composer.Focus();
        }

        private void RenderStaged()
        {
            StagedPanel.Children.Clear();
            StagedPanel.Visibility = _staged.Count > 0
                ? Visibility.Visible : Visibility.Collapsed;
            foreach (var path in _staged.ToList())
            {
                var row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(0, 2, 0, 2),
                };
                var kind = UploadCapabilities
                    .Assess(_host.Broker,
                        new UploadAssessRequest
                        {
                            FileName =
                                Path.GetFileName(path),
                        }).Kind;
                if (kind == UploadKind.Image)
                {
                    try
                    {
                        row.Children.Add(new Image
                        {
                            Source = new System.Windows.Media
                                .Imaging.BitmapImage(
                                    new Uri(path)),
                            Height = 44,
                            Margin = new Thickness(0, 0, 8, 0),
                        });
                    }
                    catch { /* preview is optional */ }
                }
                row.Children.Add(new TextBlock
                {
                    Text = (kind == UploadKind.Audio
                            ? "♪ " : "") +
                        Path.GetFileName(path),
                    Style = (Style)FindResource("BaseText"),
                    VerticalAlignment =
                        VerticalAlignment.Center,
                });
                var x = new Button
                {
                    Content = "×",
                    Style = (Style)FindResource(
                        "ChipButton"),
                    Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = "remove attachment",
                };
                var captured = path;
                x.Click += (_, _) =>
                {
                    _staged.Remove(captured);
                    RenderStaged();
                };
                row.Children.Add(x);
                StagedPanel.Children.Add(row);
            }
            if (_staged.Count == 0) return;
            var toggles = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 4, 0, 0),
            };
            if (_staged.Any(f => UploadCapabilities
                    .Assess(_host.Broker,
                        new UploadAssessRequest
                        {
                            FileName =
                                Path.GetFileName(f),
                        }).Kind ==
                UploadKind.Image))
            {
                var describe = new CheckBox
                {
                    Content = "describe images",
                    Style = (Style)FindResource(
                        "DarkCheckBox"),
                    IsChecked = _describeImages,
                    Margin = new Thickness(0, 0, 14, 0),
                };
                describe.Checked += (_, _) =>
                {
                    _describeImages = true;
                    SavePref("describe_images", true);
                };
                describe.Unchecked += (_, _) =>
                {
                    _describeImages = false;
                    SavePref("describe_images", false);
                };
                toggles.Children.Add(describe);
            }
            var preserve = new CheckBox
            {
                Content = "preserve filename",
                Style = (Style)FindResource("DarkCheckBox"),
                IsChecked = _preserveFilename,
            };
            preserve.Checked += (_, _) =>
            {
                _preserveFilename = true;
                SavePref("preserve_filename", true);
            };
            preserve.Unchecked += (_, _) =>
            {
                _preserveFilename = false;
                SavePref("preserve_filename", false);
            };
            toggles.Children.Add(preserve);
            StagedPanel.Children.Add(toggles);
        }

        private async Task UploadStagedAsync(
            string conversation)
        {
            var staged = _staged.ToList();
            _staged.Clear();
            RenderStaged();
            foreach (var path in staged)
            {
                var name = Path.GetFileName(path);
                AddLocalRow("uploading " + name + "…", true);
                var (text, error) = await _client.UploadAsync(
                    path, _describeImages, _preserveFilename,
                    phase =>
                    {
                        if (phase == "describing")
                            Dispatcher.BeginInvoke(
                                new Action(() =>
                                    AddLocalRow(
                                        "describing " + name +
                                        "…", true)));
                    });
                if (text == null)
                {
                    SendStatusText.Text = error;
                    AddLocalRow("upload failed: " + name,
                        true);
                    _staged.Add(path); // retry on next send
                    RenderStaged();
                    continue;
                }
                await SendTextAsync(conversation, text,
                    "message");
            }
        }

        private void JoinBox_KeyDown(object sender,
            KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _ = JoinAsync();
                e.Handled = true;
            }
        }

        private void JoinBtn_Click(object sender,
            RoutedEventArgs e) => _ = JoinAsync();

        private async Task JoinAsync()
        {
            var channel = JoinBox.Text.Trim();
            if (channel == "") return;
            if (!channel.StartsWith("#") &&
                !channel.StartsWith("&"))
                channel = "#" + channel;
            // conversation id shape is daemon-owned; build
            // from the selected/known server when possible,
            // else let /join via composer semantics decide
            var server = _state.Selected?.Server ??
                _state.Status?.Server ?? "";
            var user = OwnUserOrConfigured();
            if (server == "" || user == "")
            {
                SendStatusText.Text =
                    "not connected yet -- join after pairing";
                return;
            }
            var id = "irc:" + user + ":" + server + ":" +
                channel;
            var error = await _client.JoinAsync(id);
            if (error != "")
            {
                SendStatusText.Text = error;
                return;
            }
            JoinBox.Text = "";
            SendStatusText.Text = "joining " + channel + "…";
            var (convs, _) = await _client.ConversationsAsync();
            if (convs != null)
            {
                _state.SetConversations(convs);
                RefreshConversations();
                var joined = convs.FirstOrDefault(
                    c => c.Channel == channel);
                if (joined != null)
                    SelectConversation(joined.Id,
                        focusComposer: true);
            }
        }

        private async void PartBtn_Click(object sender,
            RoutedEventArgs e) => await PartSelectedAsync();

        private async Task PartSelectedAsync()
        {
            var sel = _state.Selected;
            if (sel == null) return;
            if (sel.Dm)
            {
                // closing a dm is local (web closeConversation)
                AddLocalRow("» /part " + sel.DisplayName,
                    true);
                SendStatusText.Text =
                    "closed dm " + sel.DisplayName;
                return;
            }
            var error = await _client.PartAsync(sel.Id);
            SendStatusText.Text = error != ""
                ? error
                : "parted " + sel.DisplayName +
                  " — rejoin with alt+j / /join " +
                  sel.DisplayName;
            await RefreshConversationListAsync();
        }

        private async Task RefreshConversationListAsync()
        {
            var (convs, _) =
                await _client.ConversationsAsync();
            if (convs != null)
            {
                _state.SetConversations(convs);
                RefreshConversations();
            }
        }

        // ---- search (web parity) ----

        private void SearchBtn_Click(object sender,
            RoutedEventArgs e)
        {
            NotifyPanel.Visibility = Visibility.Collapsed;
            SearchPanel.Visibility =
                SearchPanel.Visibility == Visibility.Visible
                    ? Visibility.Collapsed
                    : Visibility.Visible;
            if (SearchPanel.Visibility ==
                Visibility.Visible)
            {
                SearchBox.Focus();
                SearchBox.SelectAll();
            }
        }

        private void SearchClose_Click(object sender,
            RoutedEventArgs e) =>
            SearchPanel.Visibility = Visibility.Collapsed;

        private void SearchBox_KeyDown(object sender,
            KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _ = RunSearchAsync(more: false);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                SearchPanel.Visibility =
                    Visibility.Collapsed;
                e.Handled = true;
            }
        }

        private void SearchGo_Click(object sender,
            RoutedEventArgs e) =>
            _ = RunSearchAsync(more: false);

        private void SearchMore_Click(object sender,
            RoutedEventArgs e) =>
            _ = RunSearchAsync(more: true);

        private async Task RunSearchAsync(bool more)
        {
            if (_searchLoading) return;
            var q = more ? _searchQuery
                : SearchBox.Text.Trim();
            if (q == "")
            {
                SearchStatus.Text =
                    "type something to search for.";
                return;
            }
            if (!more)
            {
                _searchQuery = q;
                _searchBeforeTs = null;
                SearchResults.Children.Clear();
                SearchMoreBtn.Visibility =
                    Visibility.Collapsed;
            }
            _searchLoading = true;
            SearchStatus.Text = "searching…";
            try
            {
                var scope = SearchAllCheck.IsChecked == true
                    ? null : _state.SelectedId;
                var (results, hasMore, next, error) =
                    await _client.SearchAsync(q, scope,
                        more ? _searchBeforeTs : null);
                if (results == null)
                {
                    SearchStatus.Text =
                        error.Contains("503")
                            ? "archive unavailable — " +
                              "search needs the archive service."
                            : "search failed: " + error;
                    return;
                }
                foreach (var r in results)
                    SearchResults.Children.Add(
                        SearchResultRow(r, q));
                if (results.Count > 0)
                    _searchBeforeTs = next ??
                        results.Min(m => m.Ts);
                SearchMoreBtn.Visibility = hasMore
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                int n = SearchResults.Children.Count;
                SearchStatus.Text = n == 0
                    ? "no matches."
                    : n + (n == 1 ? " result" : " results") +
                      (hasMore ? " — more below" : "");
            }
            finally { _searchLoading = false; }
        }

        private UIElement SearchResultRow(IrcMessage r,
            string q)
        {
            var btn = new Button
            {
                Style = (Style)FindResource("ChipButton"),
                HorizontalContentAlignment =
                    HorizontalAlignment.Left,
                Margin = new Thickness(0, 2, 0, 2),
            };
            var panel = new StackPanel();
            panel.Children.Add(new TextBlock
            {
                Text = r.Channel + " · " + r.Nick + " · " +
                    r.At.ToLocalTime()
                        .ToString("MMM d HH:mm"),
                Style = (Style)FindResource("MutedText"),
                TextWrapping = TextWrapping.Wrap,
            });
            var body = new TextBlock
            {
                FontFamily = MonoFont(),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
            };
            foreach (var piece in IrcFormat.Snippet(
                         r.Text, q))
                IrcTextRenderer.AddPiece(body, piece.Segment,
                    new IrcFormat.LinkPiece
                    { Text = piece.Segment.Text },
                    InkBrush(), BgBrush(),
                    marked: piece.Marked, softWrap: true);
            panel.Children.Add(body);
            btn.Content = panel;
            btn.Click += (_, _) => _ = JumpToResultAsync(r);
            return btn;
        }

        // tap a result: archive context around it, live
        // appends held, back-to-live reloads (web parity)
        private async Task JumpToResultAsync(IrcMessage r)
        {
            var conv = _state.VisibleConversations(true)
                .FirstOrDefault(c =>
                    c.DisplayName == r.Channel)?.Id ??
                _state.SelectedId;
            if (conv == "") return;
            SearchPanel.Visibility = Visibility.Collapsed;
            if (conv != _state.SelectedId)
                SelectConversation(conv,
                    focusComposer: false);
            _pager.Context = true;
            RefreshArchiveBar();
            var (msgs, hasMore, error) =
                await _client.HistoryAsync(conv, r.Ts + 1,
                    limit: 50);
            if (msgs == null)
            {
                _pager.Context = false;
                SendStatusText.Text =
                    "couldn't load that archive context: " +
                    error;
                RefreshArchiveBar();
                return;
            }
            var context = msgs.OrderBy(m => m.Ts).ToList();
            if (!context.Any(m => m.Id == r.Id))
            {
                context.Add(r);
                context = context.OrderBy(m => m.Ts)
                    .ToList();
            }
            _contextMessages = context;
            _pager.Reset();
            _pager.Context = true;
            foreach (var m in context)
                _pager.NoteRendered(m.Ts);
            if (!hasMore)
                _pager.PageLanded(context.Count,
                    context.Count, false,
                    context.Min(m => m.Ts), 0);
            RebuildMessages(scrollToBottom: false);
            RefreshArchiveBar();
            // scroll target into view
            int idx = context.FindIndex(m => m.Id == r.Id);
            if (idx >= 0 && idx < MsgPanel.Children.Count)
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (MsgPanel.Children[idx] is
                        FrameworkElement el)
                        el.BringIntoView();
                }), System.Windows.Threading
                    .DispatcherPriority.Loaded);
        }

        // ---- notifications (oz dec 16 15:32 cst) ----

        private void SaveNotify()
        {
            if (!_prefsLoaded) return;
            SaveIni("notify.json", _notify.ToJson());
        }

        private void RefreshNotifyButton()
        {
            var sel = _state.Selected;
            if (sel == null)
            {
                NotifyBtn.Content = "notify: —";
                return;
            }
            var mode = _notify.ResolveMode(sel.Id, sel.Dm);
            NotifyBtn.Content = "notify: " +
                IrcNotifySettings.ModeName(mode) +
                (_notify.HasOverride(sel.Id) ? "" : " (default)");
        }

        private void SetNotifyMode(IrcNotifyMode mode)
        {
            var sel = _state.Selected;
            if (sel == null) return;
            _notify.Modes[sel.Id] = mode;
            SaveNotify();
            RefreshNotifyButton();
            SendStatusText.Text = "notify " +
                sel.DisplayName + ": " +
                IrcNotifySettings.ModeName(mode);
        }

        public void CycleNotifyMode()
        {
            var sel = _state.Selected;
            if (sel == null) return;
            SetNotifyMode(IrcNotifySettings.Cycle(
                _notify.ResolveMode(sel.Id, sel.Dm)));
        }

        private void NotifyBtn_Click(object sender,
            RoutedEventArgs e) => CycleNotifyMode();

        private void MaybeNotify(IrcEnvelope env)
        {
            var m = env.Event;
            if (m == null || env.Conversation == "") return;
            // user scoping (oz dec 16 21:54 cst): tacitus
            // mirror conversations never toast (or count
            // mention-unread) unless notify.tacitus=true.
            // ApplyEnvelope already drops them from state;
            // the matcher must not see them either.
            if (!IrcNotifyScope.ShouldNotify(
                    env.Conversation, env.User,
                    OwnUserOrConfigured(),
                    Cfg.BouncerNotifyTacitus))
                return;
            var conv = _state.VisibleConversations(true)
                .FirstOrDefault(c =>
                    c.Id == env.Conversation);
            bool dm = conv?.Dm ??
                !env.Conversation.Contains(":#");
            bool focused = IsVisible &&
                _state.PanelVisible &&
                env.Conversation == _state.SelectedId;
            bool live = IrcNotifyMatcher.IsLive(env.Seq,
                _helloWatermarkSeq, m.Ts, _connectUnix);
            var variants = IrcNotifyMatcher.NickVariants(
                _state.Status?.Nick ?? "",
                OwnUserOrConfigured());
            var decision = IrcNotifyMatcher.Decide(_notify,
                env.Conversation, dm, m, variants, focused,
                live);
            if (decision.IsMention && !focused && live &&
                !m.Echo)
                _mentionUnread[env.Conversation] =
                    (_mentionUnread.TryGetValue(
                        env.Conversation, out var n) ? n : 0) + 1;
            if (!decision.Notify) return;
            var name = conv?.DisplayName ??
                env.Conversation.Split(':').Last();
            var snippet = IrcFormat.PlainText(m.Text);
            if (snippet.Length > 140)
                snippet = snippet.Substring(0, 140) + "…";
            var text = m.Nick + ": " + snippet;
            _lastToastText[env.Conversation] = text;
            double now = DateTimeOffset.UtcNow
                .ToUnixTimeSeconds();
            var (show, count) = _coalescer.Offer(
                env.Conversation, now);
            if (!show) return;
            ShowToast(env.Conversation, name, text, count);
        }

        private void ShowToast(string conversation,
            string name, string text, int count)
        {
            var title = "la.irc " + name +
                (count > 1 ? " (" + count + " messages)" : "");
            var body = count > 1
                ? count + " new \u2014 latest: " + text : text;
            // route-encoded click target (contract
            // v14): shell dispatches irc-open:<conv>
            // back here; the toast survives both
            // generations' swaps unpinned
            _host.ShowToast(title, body,
                "irc:" + conversation, "irc");
        }

        // toast click target (internal action
        // irc-open:<conversation>, contract v14)
        public void OpenConversation(
            string conversation)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_surfaceHost.SummonRequested != null)
                    _surfaceHost.SummonRequested();
                else
                    OnSummoned();
                // foreign (opted-in tacitus) toast:
                // open the panel only -- the tacitus
                // view is not switchable, and
                // selecting it would put oz's
                // composer in a conversation that is
                // not his
                if (!IrcNotifyScope.IsForeign(
                        conversation, "",
                        OwnUserOrConfigured()))
                    SelectConversation(conversation,
                        focusComposer: true);
            }));
        }

        private void FlushCoalesced()
        {
            double now = DateTimeOffset.UtcNow
                .ToUnixTimeSeconds();
            foreach (var (conv, count) in
                _coalescer.FlushDue(now))
            {
                if (!IrcNotifyScope.ShouldNotify(conv, "",
                        OwnUserOrConfigured(),
                        Cfg
                            .BouncerNotifyTacitus))
                    continue;
                var name = _state.VisibleConversations(true)
                    .FirstOrDefault(c => c.Id == conv)
                    ?.DisplayName ?? conv.Split(':').Last();
                var text = _lastToastText.TryGetValue(conv,
                    out var t) ? t : "";
                ShowToast(conv, name, text, count);
            }
        }

        // pattern editor: chip lists, one pattern at a
        // time (oz dec 16 23:57 cst). plain = substring,
        // /.../ = regex, no mode flag. staged in
        // _notifyOwnEdit/_notifyGlobalEdit, save commits.
        public void OpenNotifyEditor()
        {
            var sel = _state.Selected;
            if (sel == null) return;
            SearchPanel.Visibility = Visibility.Collapsed;
            NotifyPanelTitle.Text = "notify patterns — " +
                sel.DisplayName + " (mode: " +
                IrcNotifySettings.ModeName(
                    _notify.ResolveMode(sel.Id, sel.Dm)) + ")";
            _notifyOwnEdit.Clear();
            if (_notify.Patterns.TryGetValue(sel.Id,
                    out var own))
                _notifyOwnEdit.AddRange(own);
            _notifyGlobalEdit.Clear();
            _notifyGlobalEdit.AddRange(_notify.GlobalPatterns);
            NotifyPatternInput.Text = "";
            NotifyGlobalInput.Text = "";
            NotifyMentionsCheck.IsChecked =
                _notify.PatternsIncludeMentions;
            NotifyStatus.Text = "";
            RenderNotifyChips();
            NotifyPanel.Visibility = Visibility.Visible;
            NotifyPatternInput.Focus();
            UpdateNotifyTest();
        }

        private void RenderNotifyChips()
        {
            FillChips(NotifyPatternChips, _notifyOwnEdit);
            FillChips(NotifyGlobalChips, _notifyGlobalEdit);
        }

        private void FillChips(WrapPanel panel,
            List<string> patterns)
        {
            panel.Children.Clear();
            panel.Visibility = patterns.Count > 0
                ? Visibility.Visible : Visibility.Collapsed;
            foreach (var raw in patterns)
            {
                var valid = IrcNotifyPattern.Parse(raw).Valid;
                var chip = new Border
                {
                    Background = (Brush)FindResource("Bg"),
                    BorderBrush = (Brush)FindResource(
                        valid ? "Line" : "Pink"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(9),
                    Padding = new Thickness(8, 2, 2, 2),
                    Margin = new Thickness(0, 0, 6, 6),
                    ToolTip = valid
                        ? (IrcNotifyPattern.Parse(raw).IsRegex
                            ? "regex" : "substring")
                        : "invalid: " +
                          IrcNotifyPattern.Parse(raw).Error,
                };
                var row = new StackPanel
                    { Orientation = Orientation.Horizontal };
                row.Children.Add(new TextBlock
                {
                    Text = raw,
                    Style = (Style)FindResource("BaseText"),
                    VerticalAlignment =
                        VerticalAlignment.Center,
                });
                var remove = new Button
                {
                    Content = "×",
                    Style = (Style)FindResource("ChipButton"),
                    Margin = new Thickness(6, 0, 0, 0),
                    Padding = new Thickness(5, 0, 5, 0),
                    ToolTip = "remove pattern",
                };
                var captured = raw;
                remove.Click += (_, _) =>
                {
                    IrcNotifyPatternList.Remove(
                        patterns, captured);
                    RenderNotifyChips();
                    UpdateNotifyTest();
                };
                row.Children.Add(remove);
                chip.Child = row;
                panel.Children.Add(chip);
            }
        }

        private void NotifyPatternInput_KeyDown(
            object sender, KeyEventArgs e) =>
            PatternInputKey(e, NotifyPatternInput,
                _notifyOwnEdit);

        private void NotifyGlobalInput_KeyDown(
            object sender, KeyEventArgs e) =>
            PatternInputKey(e, NotifyGlobalInput,
                _notifyGlobalEdit);

        private void PatternInputKey(KeyEventArgs e,
            TextBox input, List<string> patterns)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            if (input.Text.Trim() == "") return;
            var error = IrcNotifyPatternList.TryAdd(
                patterns, input.Text);
            if (error != "")
            {
                // validation at add time: keep the text so
                // it can be fixed, say why, add nothing
                NotifyStatus.Text = "not added: " + error;
                return;
            }
            NotifyStatus.Text = "";
            input.Text = "";
            RenderNotifyChips();
            UpdateNotifyTest();
        }

        private void NotifySave_Click(object sender,
            RoutedEventArgs e)
        {
            var sel = _state.Selected;
            if (sel == null) return;
            // un-added input text counts as a pattern the
            // user meant to add: fold it in (validated),
            // never silently drop typed text on save
            foreach (var (input, list) in new[]
                {
                    (NotifyPatternInput, _notifyOwnEdit),
                    (NotifyGlobalInput, _notifyGlobalEdit),
                })
            {
                if (input.Text.Trim() == "") continue;
                var error = IrcNotifyPatternList.TryAdd(
                    list, input.Text);
                if (error != "")
                {
                    NotifyStatus.Text =
                        "not saved: " + error;
                    input.Focus();
                    return;
                }
                input.Text = "";
            }
            var own = new List<string>(_notifyOwnEdit);
            var global = new List<string>(_notifyGlobalEdit);
            var invalid = own.Concat(global)
                .Select(IrcNotifyPattern.Parse)
                .Where(p => !p.Valid).ToList();
            if (own.Count > 0) _notify.Patterns[sel.Id] = own;
            else _notify.Patterns.Remove(sel.Id);
            _notify.GlobalPatterns.Clear();
            _notify.GlobalPatterns.AddRange(global);
            _notify.PatternsIncludeMentions =
                NotifyMentionsCheck.IsChecked == true;
            // saving patterns implies patterns mode for this
            // conversation unless it already is
            if (own.Count > 0 &&
                _notify.ResolveMode(sel.Id, sel.Dm) !=
                    IrcNotifyMode.Patterns)
                _notify.Modes[sel.Id] =
                    IrcNotifyMode.Patterns;
            SaveNotify();
            RefreshNotifyButton();
            NotifyStatus.Text = invalid.Count > 0
                ? "saved; invalid pattern(s) ignored: " +
                  string.Join(", ",
                      invalid.Select(p => p.Raw))
                : "";
            SendStatusText.Text = "notify patterns saved " +
                "for " + sel.DisplayName;
            if (invalid.Count == 0)
            {
                NotifyPanel.Visibility =
                    Visibility.Collapsed;
                FocusInput();
            }
            else RenderNotifyChips();
        }

        private void NotifyClose_Click(object sender,
            RoutedEventArgs e)
        {
            NotifyPanel.Visibility = Visibility.Collapsed;
            FocusInput();
        }

        private void NotifyTest_Changed(object sender,
            TextChangedEventArgs e) => UpdateNotifyTest();

        private void UpdateNotifyTest()
        {
            var sel = _state.Selected;
            var text = NotifyTestBox.Text.Trim();
            if (sel == null || text == "")
            {
                NotifyTestResult.Text = "";
                return;
            }
            var patterns = _notifyGlobalEdit
                .Concat(_notifyOwnEdit)
                .Select(IrcNotifyPattern.Parse).ToList();
            var bad = patterns.FirstOrDefault(p => !p.Valid);
            var hit = patterns.FirstOrDefault(
                p => p.Matches(text));
            NotifyTestResult.Text = hit != null
                ? "would notify (" + hit.Raw + ")"
                : bad != null
                    ? "invalid: " + bad.Raw
                    : "no match";
        }

        // ---- panel navigation (oz dec 16 15:33 cst) ----
        // panel-local binds only; palette commands
        // call the same public methods after
        // opening the panel.

        public void FocusJoin()
        {
            JoinBox.Focus();
            JoinBox.SelectAll();
        }

        public void FocusSearch()
        {
            NotifyPanel.Visibility = Visibility.Collapsed;
            SearchPanel.Visibility = Visibility.Visible;
            SearchBox.Focus();
            SearchBox.SelectAll();
        }

        public void FocusComposer() => FocusInput();

        public void PartCurrent() => _ = PartSelectedAsync();

        private void ToggleUsers()
        {
            _usersHidden = !_usersHidden;
            UsersGrid.Visibility = _usersHidden
                ? Visibility.Collapsed : Visibility.Visible;
            UsersColumn.Width = _usersHidden
                ? new GridLength(0) : new GridLength(150);
            UsersColumn.MinWidth = _usersHidden ? 0 : 120;
        }

        private void MarkCurrentRead()
        {
            var marker = _state.Select(_state.SelectedId);
            _mentionUnread.Remove(_state.SelectedId);
            if (marker != "")
                _client.MarkRead(_state.SelectedId, marker);
            RefreshConversations();
        }

        // esc layers: slash popup > search/notify > panel.
        // slash keys are the composer's while it is open.
        private void OnPanelPreviewKeyDown(object sender,
            KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey
                : e.Key;
            var mods = Keyboard.Modifiers;
            bool ctrl = (mods & ModifierKeys.Control) != 0;
            bool alt = (mods & ModifierKeys.Alt) != 0;
            bool shift = (mods & ModifierKeys.Shift) != 0;
            bool win = (mods & ModifierKeys.Windows) != 0;
            if (win) return; // global chord family owns win

            if (key == Key.Escape)
            {
                if (_slashOpen || _sigVisible)
                    return; // composer dismisses popup
                // vim owns esc while the composer has
                // focus (oz dec 17 14:33 cst): this
                // tunnel handler runs before the
                // composer's own keydown, so without
                // this insert-mode esc hid the panel
                // instead of dropping to normal.
                // insert/visual/command esc -> normal
                // (or cancel pending), clean normal
                // esc -> Close action hides panel:
                // that sequence IS double-esc close.
                if (Composer.IsKeyboardFocusWithin &&
                    TryVimKey(key, mods))
                {
                    e.Handled = true;
                    return;
                }
                if (GroupEditPanel.Visibility ==
                        Visibility.Visible)
                {
                    CloseGroupEditor();
                    e.Handled = true;
                    return;
                }
                if (SearchPanel.Visibility ==
                        Visibility.Visible ||
                    NotifyPanel.Visibility ==
                        Visibility.Visible)
                {
                    SearchPanel.Visibility =
                        Visibility.Collapsed;
                    NotifyPanel.Visibility =
                        Visibility.Collapsed;
                    FocusInput();
                }
                else RequestClose();
                e.Handled = true;
                return;
            }
            // slash popup navigation wins while open
            if (_slashOpen &&
                (key == Key.Up || key == Key.Down ||
                 key == Key.Enter || key == Key.Tab))
                return;

            if (ctrl && !shift && !alt && key == Key.C &&
                _host.CurrentTextSelection != "" &&
                !(Keyboard.FocusedElement is TextBox box &&
                  !box.IsReadOnly) &&
                !(Keyboard.FocusedElement is PasswordBox))
            {
                CopyToClipboard(
                    _host.CurrentTextSelection);
                e.Handled = true;
                return;
            }

            bool handled = true;
            if (ctrl && key == Key.Tab)
                NavStep(shift ? -1 : 1);
            // oz dec 16 22:15 cst: alt+up/down walks the
            // full displayed list (pinned/groups/buckets
            // incl. dms), same flattened source as
            // ctrl+tab above -- not the visited stack
            // (that stays palette irc-back/forward).
            // collapsed-group members are skipped: they
            // are not displayed.
            else if (alt && !ctrl && key == Key.Down)
                NavStep(1);
            else if (alt && !ctrl && key == Key.Up)
                NavStep(-1);
            else if (alt && !ctrl && key == Key.U)
                NavUnread();
            else if (alt && !ctrl && key >= Key.D1 &&
                     key <= Key.D9)
                NavJump(key - Key.D1 + 1);
            else if (ctrl && shift && key == Key.W)
                PartCurrent();
            else if ((alt && !ctrl && key == Key.J) ||
                     (ctrl && shift && key == Key.J))
                FocusJoin();
            else if (ctrl && !shift && key == Key.F)
                FocusSearch();
            else if ((alt && !ctrl && key == Key.C) ||
                     (ctrl && !shift && key == Key.L))
                FocusComposer();
            else if (alt && !ctrl && key == Key.N)
                CycleNotifyMode();
            else if (alt && !ctrl && key == Key.A)
            {
                AnsiInlineCheck.IsChecked =
                    AnsiInlineCheck.IsChecked != true;
            }
            else if (ctrl && shift && key == Key.U)
                ToggleUsers();
            else if (alt && !ctrl && key == Key.M)
                MarkCurrentRead();
            else if (alt && !ctrl && key == Key.End)
            {
                _stickToBottom = true;
                ScrollToBottomSoon();
            }
            else if ((key == Key.PageUp ||
                      key == Key.PageDown) &&
                     Composer.IsKeyboardFocused)
            {
                double page = Math.Max(100,
                    MsgScroll.ViewportHeight * 0.9);
                MsgScroll.ScrollToVerticalOffset(
                    MsgScroll.VerticalOffset +
                    (key == Key.PageDown ? page : -page));
            }
            else handled = false;
            if (handled) e.Handled = true;
        }

        // ---- status ----

        private void RefreshStatus()
        {
            if (_client.HasToken)
            {
                if (PairPanel.Visibility ==
                        Visibility.Visible)
                    HidePairing();
            }
            else if (_session.PairingReason != "" &&
                PairPanel.Visibility !=
                    Visibility.Visible)
            {
                PairReason.Text =
                    _session.PairingReason;
                PairPanel.Visibility =
                    Visibility.Visible;
            }
            var st = _state.Status;
            var unread = _state.TotalUnread;
            StatusText.Text = _connectionText +
                (st != null && st.Nick != ""
                    ? " · " + st.Nick +
                      (st.Server != "" ? "@" + st.Server : "") +
                      (st.Connected ? "" : " (irc down)")
                    : "") +
                (unread > 0 ? " · " + unread + " unread" : "");
            bool showBanner =
                _connectionText != "connected" &&
                PairPanel.Visibility != Visibility.Visible;
            Banner.Visibility = showBanner
                ? Visibility.Visible : Visibility.Collapsed;
            BannerText.Text = _connectionText +
                " — messages queue server-side, " +
                "nothing is lost";
        }
    }
}
