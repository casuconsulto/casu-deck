using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // la.irc slide-out (oz dec 16 2026 ~14:04 cst): working
    // bouncer client against api.casuconsulto.click/bownser.
    // defaults to a right-edge slide-out panel; pop-out
    // floats it. hide (esc/close/toggle) keeps the ws
    // connection + unread counts alive; the window is
    // created once and reused. state/reducer in core Irc.cs,
    // transport in BouncerClient; this file only renders.
    public partial class IrcWindow : Window
    {
        private readonly AppServices _services;
        private readonly BouncerClient _client;
        private readonly IrcState _state = new IrcState();
        private readonly ObservableCollection<ConvRow> _convRows =
            new ObservableCollection<ConvRow>();
        private readonly ObservableCollection<string> _userRows =
            new ObservableCollection<string>();
        private readonly HashSet<string> _recentLoaded =
            new HashSet<string>();
        private readonly HashSet<string> _renderedIds =
            new HashSet<string>();
        private bool _popOut;
        private bool _stickToBottom = true;
        private bool _suppressConvSelection;
        private bool _loginBusy;
        private string _dividerBeforeId = "";
        private string _connectionText = "not connected";

        private sealed class ConvRow : INotifyPropertyChanged
        {
            public string Id { get; set; } = "";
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

        public IrcWindow(AppServices services)
        {
            InitializeComponent();
            _services = services;
            _client = new BouncerClient(services.Ini,
                services.Log);
            _client.Envelope += env =>
                Dispatcher.BeginInvoke(
                    new Action(() => OnEnvelope(env)));
            _client.ConnectionChanged += text =>
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _connectionText = text;
                    RefreshStatus();
                }));
            _client.NeedsLogin += () =>
                Dispatcher.BeginInvoke(
                    new Action(ShowLogin));
            ConvList.ItemsSource = _convRows;
            UsersList.ItemsSource = _userRows;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (!_popOut) return;
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); }
                    catch (InvalidOperationException) { }
                }
            };
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    HidePanel();
                    e.Handled = true;
                }
            };
            Closing += (_, e) =>
            {
                // hide, never close: connection + unread live
                e.Cancel = true;
                HidePanel();
            };
            RefreshStatus();
        }

        // ---- show / hide / slide ----

        public void TogglePanel()
        {
            if (IsVisible) HidePanel();
            else ShowPanel();
        }

        public void ShowPanel()
        {
            _ = _client.StartAsync();
            var marker = _state.SetPanelVisible(true);
            if (marker != "")
                _client.MarkRead(_state.SelectedId, marker);
            if (_popOut)
            {
                Show();
                Activate();
            }
            else
            {
                SlideIn();
            }
            RefreshConversations();
            RefreshStatus();
            FocusInput();
        }

        private void HidePanel()
        {
            _state.SetPanelVisible(false);
            Hide();
        }

        private void SlideIn()
        {
            var work = SystemParameters.WorkArea;
            Width = Math.Max(MinWidth,
                Math.Min(980, work.Width * 0.72));
            Height = work.Height;
            Top = work.Top;
            Left = work.Right; // start off-edge, slide in
            Show();
            Activate();
            var anim = new DoubleAnimation(
                work.Right, work.Right - Width,
                TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase
                    { EasingMode = EasingMode.EaseOut },
            };
            BeginAnimation(LeftProperty, anim);
        }

        private void PopBtn_Click(object sender,
            RoutedEventArgs e)
        {
            _popOut = !_popOut;
            PopBtn.Content = _popOut ? "slide out" : "pop out";
            PopBtn.ToolTip = _popOut
                ? "dock back to the right-edge slide-out"
                : "float as a window instead of sliding out";
            BeginAnimation(LeftProperty, null);
            if (_popOut)
            {
                var work = SystemParameters.WorkArea;
                Width = Math.Min(980, work.Width - 40);
                Height = Math.Min(720, work.Height - 40);
                Left = work.Left + (work.Width - Width) / 2;
                Top = work.Top + (work.Height - Height) / 2;
            }
            else
            {
                SlideIn();
            }
            FocusInput();
        }

        private void CloseBtn_Click(object sender,
            RoutedEventArgs e) => HidePanel();

        private void FocusInput()
        {
            // autofocus lesson from the prompt window: focus
            // after show+activate, caret ready, ring honest
            Dispatcher.BeginInvoke(new Action(() =>
            {
                Activate();
                if (LoginPanel.Visibility == Visibility.Visible)
                {
                    PasscodeBox.Focus();
                }
                else
                {
                    Composer.Focus();
                    Composer.CaretIndex = Composer.Text.Length;
                }
            }), System.Windows.Threading.DispatcherPriority
                .Input);
        }

        // ---- login ----

        private void ShowLogin()
        {
            LoginPanel.Visibility = Visibility.Visible;
            if (IsVisible) FocusInput();
        }

        private async Task LoginAsync()
        {
            if (_loginBusy) return;
            var passcode = PasscodeBox.Password;
            if (passcode == "")
            {
                LoginError.Text = "passcode required";
                PasscodeBox.Focus();
                return;
            }
            _loginBusy = true;
            LoginBtn.IsEnabled = false;
            LoginError.Text = "logging in…";
            try
            {
                var error = await _client.LoginAsync(passcode);
                PasscodeBox.Clear();
                if (error != "")
                {
                    LoginError.Text = error;
                    PasscodeBox.Focus();
                    return;
                }
                LoginError.Text = "";
                LoginPanel.Visibility = Visibility.Collapsed;
                FocusInput();
            }
            finally
            {
                _loginBusy = false;
                LoginBtn.IsEnabled = true;
            }
        }

        private void LoginBtn_Click(object sender,
            RoutedEventArgs e) => _ = LoginAsync();

        private void PasscodeBox_KeyDown(object sender,
            KeyEventArgs e)
        {
            if (e.Key == Key.Enter)
            {
                _ = LoginAsync();
                e.Handled = true;
            }
        }

        // ---- envelope handling ----

        private void OnEnvelope(IrcEnvelope env)
        {
            bool selectedChanged = _state.ApplyEnvelope(env);
            switch (env.Type)
            {
                case "hello":
                    LoginPanel.Visibility = Visibility.Collapsed;
                    RefreshConversations();
                    if (_state.SelectedId == "")
                    {
                        var first = _state
                            .VisibleConversations(ShowAll)
                            .FirstOrDefault();
                        if (first != null)
                            SelectConversation(first.Id,
                                focusComposer: false);
                    }
                    else
                    {
                        _ = LoadRecentAsync(_state.SelectedId);
                        _ = LoadUsersAsync(_state.SelectedId);
                    }
                    break;
                case "conversations":
                    RefreshConversations();
                    break;
                case "event":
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
                    _recentLoaded.Clear();
                    _ = ResyncAsync();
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
                _services.Log.Write(
                    "irc resync conversations: " + error);
            }
            if (_state.SelectedId != "")
            {
                await LoadRecentAsync(_state.SelectedId);
                await LoadUsersAsync(_state.SelectedId);
            }
        }

        // ---- conversations ----

        private bool ShowAll => ShowAllCheck.IsChecked == true;

        private void RefreshConversations()
        {
            var visible = _state.VisibleConversations(ShowAll);
            var selectedId = _state.SelectedId;
            _suppressConvSelection = true;
            try
            {
                // rebuild rows; selection restored by id,
                // arrivals never steal it
                var existing = _convRows.ToDictionary(
                    r => r.Id);
                _convRows.Clear();
                foreach (var c in visible)
                {
                    var row = existing.TryGetValue(c.Id,
                        out var old) ? old
                        : new ConvRow { Id = c.Id };
                    var unread = _state.UnreadFor(c.Id);
                    row.Text = c.DisplayName +
                        (c.Dm ? " (dm)" : "");
                    row.Badge = unread > 0
                        ? unread.ToString() : "";
                    _convRows.Add(row);
                }
                var restore = _convRows.FirstOrDefault(
                    r => r.Id == selectedId);
                if (restore != null)
                    ConvList.SelectedItem = restore;
            }
            finally { _suppressConvSelection = false; }
            var sel = _state.Selected;
            TopicText.Text = sel == null
                ? "pick a conversation"
                : sel.DisplayName +
                  (sel.Topic != "" ? " — " + sel.Topic : "") +
                  (sel.Users > 0
                      ? " · " + sel.Users + " users" : "");
            PartBtn.Visibility = sel != null && !sel.Dm
                ? Visibility.Visible : Visibility.Collapsed;
            OlderBtn.Visibility = sel != null &&
                _state.MessagesFor(sel.Id).Count > 0
                ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ConvList_SelectionChanged(object sender,
            SelectionChangedEventArgs e)
        {
            if (_suppressConvSelection) return;
            if (ConvList.SelectedItem is ConvRow row &&
                row.Id != _state.SelectedId)
                SelectConversation(row.Id, focusComposer: true);
        }

        private void SelectConversation(string id,
            bool focusComposer)
        {
            // unread divider: first unread chat line before
            // selecting clears the count
            _dividerBeforeId = "";
            var unread = _state.UnreadFor(id);
            if (unread > 0)
            {
                var chat = _state.MessagesFor(id)
                    .Where(m => m.IsChat && !m.Echo).ToList();
                if (chat.Count >= unread && unread > 0)
                    _dividerBeforeId =
                        chat[chat.Count - unread].Id;
            }
            var marker = _state.Select(id);
            if (marker != "") _client.MarkRead(id, marker);
            RefreshConversations();
            RebuildMessages();
            RefreshUsers();
            _ = LoadRecentAsync(id);
            _ = LoadUsersAsync(id);
            if (focusComposer) FocusInput();
        }

        private void ShowAll_Changed(object sender,
            RoutedEventArgs e) => RefreshConversations();

        private async Task LoadRecentAsync(string conversation)
        {
            if (conversation == "" ||
                _recentLoaded.Contains(conversation))
                return;
            _recentLoaded.Add(conversation);
            var (msgs, _, error) =
                await _client.RecentAsync(conversation);
            if (msgs == null)
            {
                _recentLoaded.Remove(conversation);
                if (error != "login needed")
                    _services.Log.Write(
                        "irc recent " + conversation + ": " +
                        error);
                return;
            }
            _state.LoadMessages(conversation, msgs);
            if (conversation == _state.SelectedId)
            {
                RebuildMessages();
                RefreshConversations();
            }
        }

        private async Task LoadUsersAsync(string conversation)
        {
            if (conversation == "") return;
            var (users, error) =
                await _client.UsersAsync(conversation);
            if (users == null)
            {
                if (error != "login needed")
                    _services.Log.Write(
                        "irc users " + conversation + ": " +
                        error);
                return;
            }
            _state.SetUsers(conversation, users);
            if (conversation == _state.SelectedId)
                RefreshUsers();
        }

        private void RefreshUsers()
        {
            var users = _state.UsersFor(_state.SelectedId);
            _userRows.Clear();
            foreach (var u in users) _userRows.Add(u.Display);
            UsersHeader.Text = users.Count > 0
                ? "users (" + users.Count + ")" : "users";
        }

        private async void OlderBtn_Click(object sender,
            RoutedEventArgs e)
        {
            var id = _state.SelectedId;
            var msgs = _state.MessagesFor(id);
            if (id == "" || msgs.Count == 0) return;
            OlderBtn.IsEnabled = false;
            try
            {
                var before = msgs[0].Ts;
                var (older, hasMore, error) =
                    await _client.HistoryAsync(id, before);
                if (older == null)
                {
                    SendStatusText.Text =
                        "history failed: " + error;
                    return;
                }
                var extentBefore = MsgScroll.ExtentHeight;
                var offsetBefore = MsgScroll.VerticalOffset;
                _state.LoadMessages(id, older);
                RebuildMessages(scrollToBottom: false);
                // keep the reading position: shift by the
                // height the prepended page added
                _ = Dispatcher.BeginInvoke(new Action(() =>
                {
                    var delta = MsgScroll.ExtentHeight -
                        extentBefore;
                    MsgScroll.ScrollToVerticalOffset(
                        offsetBefore + Math.Max(0, delta));
                }), System.Windows.Threading
                    .DispatcherPriority.Loaded);
                OlderBtn.Visibility = hasMore
                    ? Visibility.Visible : Visibility.Collapsed;
                if (older.Count == 0)
                    SendStatusText.Text =
                        "no older history in the archive";
            }
            finally { OlderBtn.IsEnabled = true; }
        }

        // ---- messages rendering ----

        private void RebuildMessages(
            bool scrollToBottom = true)
        {
            MsgPanel.Children.Clear();
            _renderedIds.Clear();
            AppendNewMessages();
            RenderPending();
            if (scrollToBottom)
            {
                _stickToBottom = true;
                ScrollToBottomSoon();
            }
        }

        private void AppendNewMessages()
        {
            var msgs = _state.MessagesFor(_state.SelectedId);
            bool appended = false;
            foreach (var m in msgs)
            {
                if (!m.IsDisplayable) continue;
                if (m.Id != "" && _renderedIds.Contains(m.Id))
                    continue;
                if (m.Id != "" && m.Id == _dividerBeforeId)
                    MsgPanel.Children.Add(DividerRow());
                MsgPanel.Children.Add(MessageRow(m));
                if (m.Id != "") _renderedIds.Add(m.Id);
                appended = true;
            }
            if (!appended) return;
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
                    Text = (p.State == "failed"
                        ? "✗ failed (" + p.Error + "): "
                        : "… " + p.State + ": ") + p.Text,
                };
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

        private UIElement MessageRow(IrcMessage m)
        {
            var tb = new TextBlock
            {
                FontFamily = MonoFont(),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 1, 0, 1),
            };
            tb.Inlines.Add(new Run(m.TimeText + " ")
            {
                Foreground = (Brush)FindResource("Muted"),
            });
            if (m.IsChat && m.Type != "action")
            {
                tb.Inlines.Add(new Run(
                    (m.Prefix + m.Nick) + " ")
                {
                    Foreground =
                        NickBrushes[m.NickColorSlot],
                    FontWeight = FontWeights.Bold,
                });
                tb.Inlines.Add(new Run(m.DisplayText())
                {
                    Foreground = (Brush)FindResource("Ink"),
                });
            }
            else
            {
                tb.Inlines.Add(new Run(m.DisplayText())
                {
                    Foreground = m.IsSystem
                        ? (Brush)FindResource("Muted")
                        : (Brush)FindResource("Ink"),
                    FontStyle = m.IsSystem
                        ? FontStyles.Italic : FontStyles.Normal,
                });
            }
            if (m.IsArt && m.ArtLines.Count > 0)
            {
                var panel = new StackPanel();
                panel.Children.Add(tb);
                panel.Children.Add(new TextBlock
                {
                    Text = string.Join("\n", m.ArtLines),
                    FontFamily = MonoFont(),
                    FontSize = 11,
                    Foreground = (Brush)FindResource("Ink"),
                    TextWrapping = TextWrapping.NoWrap,
                });
                return panel;
            }
            return tb;
        }

        private FontFamily MonoFont() =>
            (FontFamily)FindResource("FontMono");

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
        }

        private void NewMsgBtn_Click(object sender,
            RoutedEventArgs e)
        {
            _stickToBottom = true;
            ScrollToBottomSoon();
        }

        // ---- composer / join / part ----

        private void Composer_PreviewKeyDown(object sender,
            KeyEventArgs e)
        {
            if (e.Key == Key.Enter &&
                Keyboard.Modifiers != ModifierKeys.Shift)
            {
                _ = SendComposerAsync();
                e.Handled = true;
            }
        }

        private void SendBtn_Click(object sender,
            RoutedEventArgs e) => _ = SendComposerAsync();

        private async Task SendComposerAsync()
        {
            var text = Composer.Text.Trim();
            var conversation = _state.SelectedId;
            if (text == "" || conversation == "")
            {
                if (conversation == "")
                    SendStatusText.Text =
                        "pick a conversation first";
                return;
            }
            Composer.Text = "";
            var clientId = Guid.NewGuid().ToString("N");
            _state.AddPending(clientId, conversation, text);
            RenderPending();
            SendStatusText.Text = "";
            var error = await _client.SendMessageAsync(
                clientId, conversation, text);
            if (error != "")
            {
                _state.FailPending(clientId, error);
                RenderPending();
                SendStatusText.Text = error;
            }
            Composer.Focus();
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
            var user = _state.OwnUser != ""
                ? _state.OwnUser : "oz";
            if (server == "")
            {
                SendStatusText.Text =
                    "not connected yet -- join after login";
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
            RoutedEventArgs e)
        {
            var sel = _state.Selected;
            if (sel == null || sel.Dm) return;
            var error = await _client.PartAsync(sel.Id);
            SendStatusText.Text = error != ""
                ? error : "parted " + sel.DisplayName;
            var (convs, _) = await _client.ConversationsAsync();
            if (convs != null)
            {
                _state.SetConversations(convs);
                RefreshConversations();
            }
        }

        // ---- status ----

        private void RefreshStatus()
        {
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
                LoginPanel.Visibility != Visibility.Visible;
            Banner.Visibility = showBanner
                ? Visibility.Visible : Visibility.Collapsed;
            BannerText.Text = _connectionText ==
                    "login needed"
                ? "login needed"
                : _connectionText +
                  " — messages queue server-side, " +
                  "nothing is lost";
        }
    }
}
