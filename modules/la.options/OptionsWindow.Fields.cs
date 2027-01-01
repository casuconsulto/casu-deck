using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CasuDeck.LaOptions
{
    // loose-xaml fields + window shape for options
    // (field set mirrors the x:Name inventory in
    // OptionsWindow.xaml; shape mirrors the
    // compiled-in window: 760x700 (rail + page), borderless
    // transparent, no-resize, not topmost by
    // default -- pin intent is the module's ask,
    // ceremony drop shell-owned -- center screen,
    // no taskbar).
    public partial class OptionsWindow
    {
        private Grid Header = null!;
        private Button CloseBtn = null!;
        private ScrollViewer OptionsScroll = null!;
        private StackPanel OptionsContent = null!;
        private TextBlock ApiBaseLabel = null!;
        private TextBox ApiBaseBox = null!;
        private TextBox PlayerBaseBox = null!;
        private Button SaveConnectionBtn = null!;
        private TextBlock ResolvedApiText = null!;
        private TextBlock AuthStatusText = null!;
        private PasswordBox PasscodeBox = null!;
        private Button AuthBtn = null!;
        private Button PasskeyAuthBtn = null!;
        private Button ResetTokenBtn = null!;
        private Button AuthPairBtn = null!;
        private Button AuthStatusBtn = null!;
        private Button AuthRevokeBtn = null!;
        private ComboBox AnchorCombo = null!;
        private ComboBox ThemeCombo = null!;
        private Button ThemePickerBtn = null!;
        private TextBox AccentBox = null!;
        private Button ApplyAccentBtn = null!;
        private CheckBox AppbarCheck = null!;
        private TextBox StripWidthBox = null!;
        private Button ApplyStripWidthBtn = null!;
        private CheckBox AlwaysOnTopCheck = null!;
        private CheckBox FadeCheck = null!;
        private TextBox BarButtonsFilterBox = null!;
        private StackPanel BarButtonsPanel = null!;
        private Expander DisabledBarExpander = null!;
        private StackPanel DisabledBarButtonsPanel = null!;
        private Button SaveBarButtonsBtn = null!;
        private Button ResetBarButtonsBtn = null!;
        private TextBlock FontsHeading = null!;
        private ComboBox BodyFontCombo = null!;
        private ComboBox EmphasisFontCombo = null!;
        private TextBlock FontPreviewBody = null!;
        private TextBlock FontPreviewEmphasis = null!;
        private Button ResetFontsBtn = null!;
        private TextBlock FontStatusText = null!;
        private TextBox SettingsSearchBox = null!;
        private StackPanel PageRail = null!;
        private StackPanel MainPage = null!;
        private StackPanel SettingsPage = null!;
        private TextBlock SettingsPageHeading = null!;
        private StackPanel SettingsPagePanel = null!;
        private CheckBox CrossfadeCheck = null!;
        private Slider CrossfadeSecsSlider = null!;
        private TextBlock CrossfadeSecsText = null!;
        private CheckBox EqOnCheck = null!;
        private Button ApplyAudioBtn = null!;
        private TextBlock DebugHeading = null!;
        private CheckBox ShowDebugCheck = null!;
        private StackPanel DebugPanel = null!;
        private TextBlock DaemonPathText = null!;
        private TextBlock ConfigPathText = null!;
        private Expander DaemonStatusExpander = null!;
        private TextBox DaemonSearchBox = null!;
        private Button DaemonExpandAllBtn = null!;
        private Button DaemonCollapseBtn = null!;
        private Button DaemonCopyBtn = null!;
        private CheckBox DaemonRawToggle = null!;
        private TreeView DaemonStatusTree = null!;
        private TextBox DaemonStatusRawBox = null!;
        private Button DaemonStartBtn = null!;
        private Button DaemonStopBtn = null!;
        private Button DaemonRestartBtn = null!;
        private Button DaemonStatusBtn = null!;
        private Button DaemonHealthBtn = null!;
        private Button ViewLogsBtn = null!;
        private Button OpenWpfLogBtn = null!;
        private Button OpenDaemonLogBtn = null!;
        private Button OpenConfigFolderBtn = null!;
        private Expander ModulesExpander = null!;
        private StackPanel ModulesPanel = null!;
        private TextBlock UpdateStatusText = null!;
        private Button CheckUpdateBtn = null!;
        private Button ApplyUpdateBtn = null!;
        private Expander KeybindsExpander = null!;
        private Button OpenPaletteBtn = null!;
        private TextBox DoubleTapMsBox = null!;
        private Button SaveDoubleTapBtn = null!;
        private Button ResetHotkeysBtn = null!;
        private TextBlock StatusText = null!;

        private void LoadLooseXaml()
        {
            Title = "la.playa options";
            Width = 760;
            Height = 700;
            MinWidth = 760;
            MinHeight = 700;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = false;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;

            LooseXaml.Load(this,
                "CasuDeck.LaOptions.OptionsWindow.xaml");
            Header = LooseXaml.Named<Grid>(
                this, "Header");
            CloseBtn = LooseXaml.Named<Button>(
                this, "CloseBtn");
            OptionsScroll = LooseXaml.Named<ScrollViewer>(
                this, "OptionsScroll");
            OptionsContent = LooseXaml.Named<StackPanel>(
                this, "OptionsContent");
            ApiBaseLabel = LooseXaml.Named<TextBlock>(
                this, "ApiBaseLabel");
            ApiBaseBox = LooseXaml.Named<TextBox>(
                this, "ApiBaseBox");
            PlayerBaseBox = LooseXaml.Named<TextBox>(
                this, "PlayerBaseBox");
            SaveConnectionBtn = LooseXaml.Named<Button>(
                this, "SaveConnectionBtn");
            ResolvedApiText = LooseXaml.Named<TextBlock>(
                this, "ResolvedApiText");
            AuthStatusText = LooseXaml.Named<TextBlock>(
                this, "AuthStatusText");
            PasscodeBox = LooseXaml.Named<PasswordBox>(
                this, "PasscodeBox");
            AuthBtn = LooseXaml.Named<Button>(
                this, "AuthBtn");
            PasskeyAuthBtn = LooseXaml.Named<Button>(
                this, "PasskeyAuthBtn");
            ResetTokenBtn = LooseXaml.Named<Button>(
                this, "ResetTokenBtn");
            AuthPairBtn = LooseXaml.Named<Button>(
                this, "AuthPairBtn");
            AuthStatusBtn = LooseXaml.Named<Button>(
                this, "AuthStatusBtn");
            AuthRevokeBtn = LooseXaml.Named<Button>(
                this, "AuthRevokeBtn");
            AnchorCombo = LooseXaml.Named<ComboBox>(
                this, "AnchorCombo");
            ThemeCombo = LooseXaml.Named<ComboBox>(
                this, "ThemeCombo");
            ThemePickerBtn = LooseXaml.Named<Button>(
                this, "ThemePickerBtn");
            AccentBox = LooseXaml.Named<TextBox>(
                this, "AccentBox");
            ApplyAccentBtn = LooseXaml.Named<Button>(
                this, "ApplyAccentBtn");
            AppbarCheck = LooseXaml.Named<CheckBox>(
                this, "AppbarCheck");
            StripWidthBox = LooseXaml.Named<TextBox>(
                this, "StripWidthBox");
            ApplyStripWidthBtn = LooseXaml.Named<Button>(
                this, "ApplyStripWidthBtn");
            AlwaysOnTopCheck = LooseXaml.Named<CheckBox>(
                this, "AlwaysOnTopCheck");
            FadeCheck = LooseXaml.Named<CheckBox>(
                this, "FadeCheck");
            BarButtonsFilterBox = LooseXaml.Named<TextBox>(
                this, "BarButtonsFilterBox");
            BarButtonsPanel = LooseXaml.Named<StackPanel>(
                this, "BarButtonsPanel");
            DisabledBarExpander = LooseXaml.Named<Expander>(
                this, "DisabledBarExpander");
            DisabledBarButtonsPanel = LooseXaml.Named<StackPanel>(
                this, "DisabledBarButtonsPanel");
            SaveBarButtonsBtn = LooseXaml.Named<Button>(
                this, "SaveBarButtonsBtn");
            ResetBarButtonsBtn = LooseXaml.Named<Button>(
                this, "ResetBarButtonsBtn");
            FontsHeading = LooseXaml.Named<TextBlock>(
                this, "FontsHeading");
            BodyFontCombo = LooseXaml.Named<ComboBox>(
                this, "BodyFontCombo");
            EmphasisFontCombo = LooseXaml.Named<ComboBox>(
                this, "EmphasisFontCombo");
            FontPreviewBody = LooseXaml.Named<TextBlock>(
                this, "FontPreviewBody");
            FontPreviewEmphasis = LooseXaml.Named<TextBlock>(
                this, "FontPreviewEmphasis");
            ResetFontsBtn = LooseXaml.Named<Button>(
                this, "ResetFontsBtn");
            FontStatusText = LooseXaml.Named<TextBlock>(
                this, "FontStatusText");
            SettingsSearchBox = LooseXaml.Named<TextBox>(
                this, "SettingsSearchBox");
            PageRail = LooseXaml.Named<StackPanel>(
                this, "PageRail");
            MainPage = LooseXaml.Named<StackPanel>(
                this, "MainPage");
            SettingsPage = LooseXaml.Named<StackPanel>(
                this, "SettingsPage");
            SettingsPageHeading =
                LooseXaml.Named<TextBlock>(this,
                    "SettingsPageHeading");
            SettingsPagePanel = LooseXaml.Named<StackPanel>(
                this, "SettingsPagePanel");
            CrossfadeCheck = LooseXaml.Named<CheckBox>(
                this, "CrossfadeCheck");
            CrossfadeSecsSlider = LooseXaml.Named<Slider>(
                this, "CrossfadeSecsSlider");
            CrossfadeSecsText = LooseXaml.Named<TextBlock>(
                this, "CrossfadeSecsText");
            EqOnCheck = LooseXaml.Named<CheckBox>(
                this, "EqOnCheck");
            ApplyAudioBtn = LooseXaml.Named<Button>(
                this, "ApplyAudioBtn");
            DebugHeading = LooseXaml.Named<TextBlock>(
                this, "DebugHeading");
            ShowDebugCheck = LooseXaml.Named<CheckBox>(
                this, "ShowDebugCheck");
            DebugPanel = LooseXaml.Named<StackPanel>(
                this, "DebugPanel");
            DaemonPathText = LooseXaml.Named<TextBlock>(
                this, "DaemonPathText");
            ConfigPathText = LooseXaml.Named<TextBlock>(
                this, "ConfigPathText");
            DaemonStatusExpander = LooseXaml.Named<Expander>(
                this, "DaemonStatusExpander");
            DaemonSearchBox = LooseXaml.Named<TextBox>(
                this, "DaemonSearchBox");
            DaemonExpandAllBtn =
                LooseXaml.Named<Button>(this,
                    "DaemonExpandAllBtn");
            DaemonCollapseBtn =
                LooseXaml.Named<Button>(this,
                    "DaemonCollapseBtn");
            DaemonCopyBtn = LooseXaml.Named<Button>(
                this, "DaemonCopyBtn");
            DaemonRawToggle = LooseXaml.Named<CheckBox>(
                this, "DaemonRawToggle");
            DaemonStatusTree = LooseXaml.Named<TreeView>(
                this, "DaemonStatusTree");
            DaemonStatusRawBox = LooseXaml.Named<TextBox>(
                this, "DaemonStatusRawBox");
            DaemonStartBtn = LooseXaml.Named<Button>(
                this, "DaemonStartBtn");
            DaemonStopBtn = LooseXaml.Named<Button>(
                this, "DaemonStopBtn");
            DaemonRestartBtn = LooseXaml.Named<Button>(
                this, "DaemonRestartBtn");
            DaemonStatusBtn = LooseXaml.Named<Button>(
                this, "DaemonStatusBtn");
            DaemonHealthBtn = LooseXaml.Named<Button>(
                this, "DaemonHealthBtn");
            ViewLogsBtn = LooseXaml.Named<Button>(
                this, "ViewLogsBtn");
            OpenWpfLogBtn = LooseXaml.Named<Button>(
                this, "OpenWpfLogBtn");
            OpenDaemonLogBtn = LooseXaml.Named<Button>(
                this, "OpenDaemonLogBtn");
            OpenConfigFolderBtn = LooseXaml.Named<Button>(
                this, "OpenConfigFolderBtn");
            ModulesExpander = LooseXaml.Named<Expander>(
                this, "ModulesExpander");
            ModulesPanel = LooseXaml.Named<StackPanel>(
                this, "ModulesPanel");
            UpdateStatusText = LooseXaml.Named<TextBlock>(
                this, "UpdateStatusText");
            CheckUpdateBtn = LooseXaml.Named<Button>(
                this, "CheckUpdateBtn");
            ApplyUpdateBtn = LooseXaml.Named<Button>(
                this, "ApplyUpdateBtn");
            KeybindsExpander = LooseXaml.Named<Expander>(
                this, "KeybindsExpander");
            OpenPaletteBtn = LooseXaml.Named<Button>(
                this, "OpenPaletteBtn");
            DoubleTapMsBox = LooseXaml.Named<TextBox>(
                this, "DoubleTapMsBox");
            SaveDoubleTapBtn = LooseXaml.Named<Button>(
                this, "SaveDoubleTapBtn");
            ResetHotkeysBtn = LooseXaml.Named<Button>(
                this, "ResetHotkeysBtn");
            StatusText = LooseXaml.Named<TextBlock>(
                this, "StatusText");

            // event wiring (was xaml handler
            // attributes in the compiled-in window;
            // loose xaml cannot bind them)
            CloseBtn.Click += CloseBtn_Click;
            SaveConnectionBtn.Click +=
                SaveConnectionBtn_Click;
            AuthBtn.Click += AuthBtn_Click;
            PasskeyAuthBtn.Click +=
                PasskeyAuthBtn_Click;
            ResetTokenBtn.Click +=
                ResetTokenBtn_Click;
            AuthPairBtn.Click += AuthPairBtn_Click;
            AuthStatusBtn.Click +=
                AuthStatusBtn_Click;
            AuthRevokeBtn.Click +=
                AuthRevokeBtn_Click;
            AnchorCombo.SelectionChanged +=
                AnchorCombo_SelectionChanged;
            ThemeCombo.SelectionChanged +=
                ThemeCombo_SelectionChanged;
            ThemePickerBtn.Click +=
                ThemePickerBtn_Click;
            ApplyAccentBtn.Click +=
                ApplyAccentBtn_Click;
            AppbarCheck.Checked += AppbarCheck_Changed;
            AppbarCheck.Unchecked +=
                AppbarCheck_Changed;
            ApplyStripWidthBtn.Click +=
                ApplyStripWidthBtn_Click;
            AlwaysOnTopCheck.Checked +=
                UiCheck_Changed;
            AlwaysOnTopCheck.Unchecked +=
                UiCheck_Changed;
            FadeCheck.Checked += UiCheck_Changed;
            FadeCheck.Unchecked += UiCheck_Changed;
            BarButtonsFilterBox.TextChanged +=
                BarButtonsFilter_TextChanged;
            SaveBarButtonsBtn.Click +=
                SaveBarButtonsBtn_Click;
            ResetBarButtonsBtn.Click +=
                ResetBarButtonsBtn_Click;
            BodyFontCombo.SelectionChanged +=
                FontCombo_SelectionChanged;
            EmphasisFontCombo.SelectionChanged +=
                FontCombo_SelectionChanged;
            ResetFontsBtn.Click +=
                ResetFontsBtn_Click;
            SettingsSearchBox.TextChanged +=
                SettingsSearch_TextChanged;
            CrossfadeSecsSlider.ValueChanged +=
                CrossfadeSecsSlider_ValueChanged;
            ApplyAudioBtn.Click +=
                ApplyAudioBtn_Click;
            ShowDebugCheck.Checked +=
                ShowDebugCheck_Changed;
            ShowDebugCheck.Unchecked +=
                ShowDebugCheck_Changed;
            DaemonSearchBox.TextChanged +=
                DaemonSearchBox_TextChanged;
            DaemonExpandAllBtn.Click +=
                DaemonExpandAllBtn_Click;
            DaemonCollapseBtn.Click +=
                DaemonCollapseBtn_Click;
            DaemonCopyBtn.Click +=
                DaemonCopyBtn_Click;
            DaemonRawToggle.Checked +=
                DaemonRawToggle_Changed;
            DaemonRawToggle.Unchecked +=
                DaemonRawToggle_Changed;
            DaemonStartBtn.Click +=
                DaemonStartBtn_Click;
            DaemonStopBtn.Click +=
                DaemonStopBtn_Click;
            DaemonRestartBtn.Click +=
                DaemonRestartBtn_Click;
            DaemonStatusBtn.Click +=
                DaemonStatusBtn_Click;
            DaemonHealthBtn.Click +=
                DaemonHealthBtn_Click;
            ViewLogsBtn.Click += ViewLogsBtn_Click;
            OpenWpfLogBtn.Click +=
                OpenWpfLogBtn_Click;
            OpenDaemonLogBtn.Click +=
                OpenDaemonLogBtn_Click;
            OpenConfigFolderBtn.Click +=
                OpenConfigFolderBtn_Click;
            CheckUpdateBtn.Click +=
                CheckUpdateBtn_Click;
            ApplyUpdateBtn.Click +=
                ApplyUpdateBtn_Click;
            OpenPaletteBtn.Click +=
                OpenPaletteBtn_Click;
            SaveDoubleTapBtn.Click +=
                SaveDoubleTapBtn_Click;
            ResetHotkeysBtn.Click +=
                ResetHotkeysBtn_Click;
        }
    }
}
