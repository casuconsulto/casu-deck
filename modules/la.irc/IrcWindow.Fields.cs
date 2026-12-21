using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;

namespace CasuDeck.LaIrc
{
    // loose-xaml load + named fields + event wiring
    // (la.irc extraction, dec 20 2026): the surface
    // markup ships as an embedded resource parsed by
    // XamlReader, never compiled baml -- baml roots
    // module types in the default context and pins
    // the collectible generation (docs/hot-swap.md
    // tier 2). styles/brushes/fonts resolve from
    // shell application resources at parse time
    // (StaticResource) and live (DynamicResource).
    // field set mirrors the x:Name inventory in
    // IrcWindow.xaml; a missing name is a construct-
    // time throw the module host health-checks by
    // name, never a null field discovered on click.
    public partial class IrcWindow
    {
        private Border RootBorder = null!;
        private Grid Header = null!;
        private TextBlock StatusText = null!;
        private CheckBox AnsiInlineCheck = null!;
        private Button NotifyBtn = null!;
        private Button SearchBtn = null!;
        private Button PopBtn = null!;
        private Button CloseBtn = null!;
        private Border Banner = null!;
        private TextBlock BannerText = null!;
        private ColumnDefinition UsersColumn = null!;
        private Border GroupEditPanel = null!;
        private TextBlock GroupEditTitle = null!;
        private TextBox GroupEditBox = null!;
        private Button GroupEditSaveBtn = null!;
        private Button GroupEditCancelBtn = null!;
        private ListBox ConvList = null!;
        private Border PinDropZone = null!;
        private CheckBox ShowAllCheck = null!;
        private TextBox JoinBox = null!;
        private Button JoinBtn = null!;
        private TextBlock TopicText = null!;
        private Button PartBtn = null!;
        private StackPanel ArchiveBar = null!;
        private Button OlderBtn = null!;
        private TextBlock ArchiveNote = null!;
        private Button BackToLiveBtn = null!;
        private Border SearchPanel = null!;
        private TextBox SearchBox = null!;
        private CheckBox SearchAllCheck = null!;
        private Button SearchGoBtn = null!;
        private Button SearchCloseBtn = null!;
        private TextBlock SearchStatus = null!;
        private StackPanel SearchResults = null!;
        private Button SearchMoreBtn = null!;
        private Border NotifyPanel = null!;
        private TextBlock NotifyPanelTitle = null!;
        private WrapPanel NotifyPatternChips = null!;
        private TextBox NotifyPatternInput = null!;
        private WrapPanel NotifyGlobalChips = null!;
        private TextBox NotifyGlobalInput = null!;
        private CheckBox NotifyMentionsCheck = null!;
        private TextBox NotifyTestBox = null!;
        private TextBlock NotifyTestResult = null!;
        private Button NotifySaveBtn = null!;
        private Button NotifyCloseBtn = null!;
        private TextBlock NotifyStatus = null!;
        private ScrollViewer MsgScroll = null!;
        private StackPanel MsgPanel = null!;
        private StackPanel PendingPanel = null!;
        private Button NewMsgBtn = null!;
        private StackPanel StagedPanel = null!;
        private TextBlock SendStatusText = null!;
        private Button AttachBtn = null!;
        private Border ComposerBorder = null!;
        private TextBlock ComposerPrompt = null!;
        private TextBox Composer = null!;
        private Canvas CaretLayer = null!;
        private Border CaretBlock = null!;
        private Popup SlashPopup = null!;
        private TextBlock SlashSignature = null!;
        private ScrollViewer SlashScroll = null!;
        private StackPanel SlashItems = null!;
        private Button SendBtn = null!;
        private TextBlock VimModeText = null!;
        private Grid UsersGrid = null!;
        private TextBlock UsersHeader = null!;
        private ListBox UsersList = null!;
        private Border LoginPanel = null!;
        private PasswordBox PasscodeBox = null!;
        private Button LoginBtn = null!;
        private Button PasskeyLoginBtn = null!;
        private TextBlock LoginError = null!;

        private void LoadLooseXaml()
        {
            // window chrome the compiled xaml root
            // used to declare
            Title = "la.irc";
            Width = 980;
            Height = 720;
            MinWidth = 760;
            MinHeight = 480;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background =
                System.Windows.Media.Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.Manual;

            var asm = typeof(IrcWindow).Assembly;
            using var stream = asm
                .GetManifestResourceStream(
                    "CasuDeck.LaIrc.IrcWindow.xaml")
                ?? throw new InvalidOperationException(
                    "la.irc embedded xaml missing");
            var root = (Border)XamlReader.Load(stream);
            Content = root;
            // FindName on the window (tests, pin
            // chrome) resolves through the parsed
            // namescope
            var scope = NameScope.GetNameScope(root);
            if (scope != null)
                NameScope.SetNameScope(this, scope);
            Loaded += (_, _) => _everShown = true;

            RootBorder = Named<Border>("RootBorder");
            Header = Named<Grid>("Header");
            StatusText = Named<TextBlock>("StatusText");
            AnsiInlineCheck = Named<CheckBox>("AnsiInlineCheck");
            NotifyBtn = Named<Button>("NotifyBtn");
            SearchBtn = Named<Button>("SearchBtn");
            PopBtn = Named<Button>("PopBtn");
            CloseBtn = Named<Button>("CloseBtn");
            Banner = Named<Border>("Banner");
            BannerText = Named<TextBlock>("BannerText");
            UsersColumn = Named<ColumnDefinition>("UsersColumn");
            GroupEditPanel = Named<Border>("GroupEditPanel");
            GroupEditTitle = Named<TextBlock>("GroupEditTitle");
            GroupEditBox = Named<TextBox>("GroupEditBox");
            GroupEditSaveBtn = Named<Button>("GroupEditSaveBtn");
            GroupEditCancelBtn = Named<Button>("GroupEditCancelBtn");
            ConvList = Named<ListBox>("ConvList");
            PinDropZone = Named<Border>("PinDropZone");
            ShowAllCheck = Named<CheckBox>("ShowAllCheck");
            JoinBox = Named<TextBox>("JoinBox");
            JoinBtn = Named<Button>("JoinBtn");
            TopicText = Named<TextBlock>("TopicText");
            PartBtn = Named<Button>("PartBtn");
            ArchiveBar = Named<StackPanel>("ArchiveBar");
            OlderBtn = Named<Button>("OlderBtn");
            ArchiveNote = Named<TextBlock>("ArchiveNote");
            BackToLiveBtn = Named<Button>("BackToLiveBtn");
            SearchPanel = Named<Border>("SearchPanel");
            SearchBox = Named<TextBox>("SearchBox");
            SearchAllCheck = Named<CheckBox>("SearchAllCheck");
            SearchGoBtn = Named<Button>("SearchGoBtn");
            SearchCloseBtn = Named<Button>("SearchCloseBtn");
            SearchStatus = Named<TextBlock>("SearchStatus");
            SearchResults = Named<StackPanel>("SearchResults");
            SearchMoreBtn = Named<Button>("SearchMoreBtn");
            NotifyPanel = Named<Border>("NotifyPanel");
            NotifyPanelTitle = Named<TextBlock>("NotifyPanelTitle");
            NotifyPatternChips = Named<WrapPanel>("NotifyPatternChips");
            NotifyPatternInput = Named<TextBox>("NotifyPatternInput");
            NotifyGlobalChips = Named<WrapPanel>("NotifyGlobalChips");
            NotifyGlobalInput = Named<TextBox>("NotifyGlobalInput");
            NotifyMentionsCheck = Named<CheckBox>("NotifyMentionsCheck");
            NotifyTestBox = Named<TextBox>("NotifyTestBox");
            NotifyTestResult = Named<TextBlock>("NotifyTestResult");
            NotifySaveBtn = Named<Button>("NotifySaveBtn");
            NotifyCloseBtn = Named<Button>("NotifyCloseBtn");
            NotifyStatus = Named<TextBlock>("NotifyStatus");
            MsgScroll = Named<ScrollViewer>("MsgScroll");
            MsgPanel = Named<StackPanel>("MsgPanel");
            PendingPanel = Named<StackPanel>("PendingPanel");
            NewMsgBtn = Named<Button>("NewMsgBtn");
            StagedPanel = Named<StackPanel>("StagedPanel");
            SendStatusText = Named<TextBlock>("SendStatusText");
            AttachBtn = Named<Button>("AttachBtn");
            ComposerBorder = Named<Border>("ComposerBorder");
            ComposerPrompt = Named<TextBlock>("ComposerPrompt");
            Composer = Named<TextBox>("Composer");
            CaretLayer = Named<Canvas>("CaretLayer");
            CaretBlock = Named<Border>("CaretBlock");
            SlashPopup = Named<Popup>("SlashPopup");
            SlashSignature = Named<TextBlock>("SlashSignature");
            SlashScroll = Named<ScrollViewer>("SlashScroll");
            SlashItems = Named<StackPanel>("SlashItems");
            SendBtn = Named<Button>("SendBtn");
            VimModeText = Named<TextBlock>("VimModeText");
            UsersGrid = Named<Grid>("UsersGrid");
            UsersHeader = Named<TextBlock>("UsersHeader");
            UsersList = Named<ListBox>("UsersList");
            LoginPanel = Named<Border>("LoginPanel");
            PasscodeBox = Named<PasswordBox>("PasscodeBox");
            LoginBtn = Named<Button>("LoginBtn");
            PasskeyLoginBtn = Named<Button>("PasskeyLoginBtn");
            LoginError = Named<TextBlock>("LoginError");

            WireXamlEvents();
        }

        private T Named<T>(string name) where T : class
        {
            var hit = FindName(name) as T;
            if (hit != null) return hit;
            // namescope fallback: walk the logical
            // tree by FrameworkElement.Name (column
            // definitions are content elements, found
            // through their grid)
            hit = FindNamedInTree(Content, name) as T;
            return hit ?? throw new
                InvalidOperationException(
                    "la.irc xaml name missing: " + name);
        }

        private static object? FindNamedInTree(
            object? node, string name)
        {
            switch (node)
            {
                case FrameworkElement fe
                        when fe.Name == name:
                    return fe;
                case Grid grid:
                    foreach (var col in
                             grid.ColumnDefinitions)
                        if (col.Name == name)
                            return col;
                    foreach (var row in
                             grid.RowDefinitions)
                        if (row.Name == name)
                            return row;
                    break;
            }
            if (node is DependencyObject dep)
                foreach (var child in LogicalTreeHelper
                             .GetChildren(dep))
                {
                    var hit = FindNamedInTree(child,
                        name);
                    if (hit != null) return hit;
                }
            return null;
        }

        // every handler the compiled xaml used to
        // wire by attribute, wired explicitly
        private void WireXamlEvents()
        {
            RootBorder.DragEnter += Root_DragOver;
            RootBorder.DragOver += Root_DragOver;
            RootBorder.DragLeave += Root_DragLeave;
            RootBorder.Drop += Root_Drop;
            AnsiInlineCheck.Checked +=
                AnsiInline_Changed;
            AnsiInlineCheck.Unchecked +=
                AnsiInline_Changed;
            NotifyBtn.Click += NotifyBtn_Click;
            SearchBtn.Click += SearchBtn_Click;
            PopBtn.Click += PopBtn_Click;
            CloseBtn.Click += CloseBtn_Click;
            GroupEditBox.KeyDown +=
                GroupEditBox_KeyDown;
            GroupEditSaveBtn.Click +=
                GroupEditSave_Click;
            GroupEditCancelBtn.Click +=
                GroupEditCancel_Click;
            ConvList.SelectionChanged +=
                ConvList_SelectionChanged;
            ShowAllCheck.Checked += ShowAll_Changed;
            ShowAllCheck.Unchecked += ShowAll_Changed;
            JoinBox.KeyDown += JoinBox_KeyDown;
            JoinBtn.Click += JoinBtn_Click;
            PartBtn.Click += PartBtn_Click;
            OlderBtn.Click += OlderBtn_Click;
            BackToLiveBtn.Click += BackToLiveBtn_Click;
            SearchBox.KeyDown += SearchBox_KeyDown;
            SearchGoBtn.Click += SearchGo_Click;
            SearchCloseBtn.Click += SearchClose_Click;
            SearchMoreBtn.Click += SearchMore_Click;
            NotifyPatternInput.KeyDown +=
                NotifyPatternInput_KeyDown;
            NotifyGlobalInput.KeyDown +=
                NotifyGlobalInput_KeyDown;
            NotifyTestBox.TextChanged +=
                NotifyTest_Changed;
            NotifySaveBtn.Click += NotifySave_Click;
            NotifyCloseBtn.Click += NotifyClose_Click;
            MsgScroll.ScrollChanged +=
                MsgScroll_ScrollChanged;
            NewMsgBtn.Click += NewMsgBtn_Click;
            AttachBtn.Click += AttachBtn_Click;
            Composer.PreviewKeyDown +=
                Composer_PreviewKeyDown;
            Composer.PreviewTextInput +=
                Composer_PreviewTextInput;
            Composer.TextChanged +=
                Composer_TextChanged;
            Composer.SelectionChanged +=
                Composer_SelectionChanged;
            Composer.GotKeyboardFocus +=
                Composer_FocusChanged;
            Composer.LostKeyboardFocus +=
                Composer_FocusChanged;
            SendBtn.Click += SendBtn_Click;
            PasscodeBox.KeyDown +=
                PasscodeBox_KeyDown;
            LoginBtn.Click += LoginBtn_Click;
            PasskeyLoginBtn.Click +=
                PasskeyLoginBtn_Click;
        }
    }
}
