using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CasuDeck.LaLibrary
{
    // loose-xaml fields + window shape for the
    // library browser (field set mirrors the
    // x:Name inventory in LibraryWindow.xaml;
    // shape mirrors the compiled-in window:
    // 760x560, borderless transparent, no-resize,
    // not topmost by default -- pin intent is
    // the module's ask, ceremony drop shell-
    // owned -- center screen, no taskbar).
    // handlers wire here, never in markup:
    // loose xaml has no code-behind class for
    // the parser to bind Click= to.
    public partial class LibraryWindow
    {
        private Grid Header = null!;
        private CheckBox ArtistsTab = null!;
        private CheckBox PlaylistsTab = null!;
        private TextBlock CountText = null!;
        private Button RefreshBtn = null!;
        private Button CloseBtn = null!;
        private TextBox FilterBox = null!;
        private ComboBox SortCombo = null!;
        private Button SortDirBtn = null!;
        private Grid ArtistsPanel = null!;
        private ListBox ArtistList = null!;
        private ListBox TrackList = null!;
        private MenuItem MenuPlay = null!;
        private MenuItem MenuQueueNext = null!;
        private MenuItem MenuQueueLast = null!;
        private MenuItem MenuCast = null!;
        private MenuItem MenuRemove = null!;
        private Grid PlaylistsPanel = null!;
        private ListBox PlaylistList = null!;
        private MenuItem MenuCastPlaylist = null!;
        private MenuItem MenuPlayPlaylist = null!;
        private MenuItem MenuShufflePlaylist = null!;
        private Button PlayPlaylistBtn = null!;
        private Button ShufflePlaylistBtn = null!;
        private Button QueuePlaylistNextBtn = null!;
        private Button RefreshPlaylistsBtn = null!;
        private Button PairDeviceBtn = null!;
        private TextBox SaveNameBox = null!;
        private Button SavePlaylistBtn = null!;
        private TextBox BuildQueryBox = null!;
        private Button BuildArtistBtn = null!;
        private Button BuildSearchBtn = null!;
        private Button BuildAllBtn = null!;
        private Button M3uBtn = null!;
        private TextBlock StatusText = null!;
        private Button PlayBtn = null!;
        private Button QueueNextBtn = null!;
        private Button QueueLastBtn = null!;
        private Button RemoveBtn = null!;
        private Button PlayArtistBtn = null!;
        private Button ShuffleArtistBtn = null!;
        private Button QueueSlideoutBtn = null!;
        private Button CloseBottomBtn = null!;

        private void LoadLooseXaml()
        {
            Title = "la.playa library";
            Width = 760;
            Height = 560;
            MinWidth = 760;
            MinHeight = 560;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = false;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;

            LooseXaml.Load(this,
                "CasuDeck.LaLibrary.LibraryWindow.xaml");
            Header = LooseXaml.Named<Grid>(
                this, "Header");
            ArtistsTab = LooseXaml.Named<CheckBox>(
                this, "ArtistsTab");
            PlaylistsTab = LooseXaml.Named<CheckBox>(
                this, "PlaylistsTab");
            CountText = LooseXaml.Named<TextBlock>(
                this, "CountText");
            RefreshBtn = LooseXaml.Named<Button>(
                this, "RefreshBtn");
            CloseBtn = LooseXaml.Named<Button>(
                this, "CloseBtn");
            FilterBox = LooseXaml.Named<TextBox>(
                this, "FilterBox");
            SortCombo = LooseXaml.Named<ComboBox>(
                this, "SortCombo");
            SortDirBtn = LooseXaml.Named<Button>(
                this, "SortDirBtn");
            ArtistsPanel = LooseXaml.Named<Grid>(
                this, "ArtistsPanel");
            ArtistList = LooseXaml.Named<ListBox>(
                this, "ArtistList");
            TrackList = LooseXaml.Named<ListBox>(
                this, "TrackList");
            MenuPlay = LooseXaml.Named<MenuItem>(
                this, "MenuPlay");
            MenuQueueNext = LooseXaml.Named<MenuItem>(
                this, "MenuQueueNext");
            MenuQueueLast = LooseXaml.Named<MenuItem>(
                this, "MenuQueueLast");
            MenuCast = LooseXaml.Named<MenuItem>(
                this, "MenuCast");
            MenuRemove = LooseXaml.Named<MenuItem>(
                this, "MenuRemove");
            PlaylistsPanel = LooseXaml.Named<Grid>(
                this, "PlaylistsPanel");
            PlaylistList = LooseXaml.Named<ListBox>(
                this, "PlaylistList");
            MenuCastPlaylist = LooseXaml.Named<MenuItem>(
                this, "MenuCastPlaylist");
            MenuPlayPlaylist = LooseXaml.Named<MenuItem>(
                this, "MenuPlayPlaylist");
            MenuShufflePlaylist = LooseXaml.Named<MenuItem>(
                this, "MenuShufflePlaylist");
            PlayPlaylistBtn = LooseXaml.Named<Button>(
                this, "PlayPlaylistBtn");
            ShufflePlaylistBtn = LooseXaml.Named<Button>(
                this, "ShufflePlaylistBtn");
            QueuePlaylistNextBtn = LooseXaml.Named<Button>(
                this, "QueuePlaylistNextBtn");
            RefreshPlaylistsBtn = LooseXaml.Named<Button>(
                this, "RefreshPlaylistsBtn");
            PairDeviceBtn = LooseXaml.Named<Button>(
                this, "PairDeviceBtn");
            SaveNameBox = LooseXaml.Named<TextBox>(
                this, "SaveNameBox");
            SavePlaylistBtn = LooseXaml.Named<Button>(
                this, "SavePlaylistBtn");
            BuildQueryBox = LooseXaml.Named<TextBox>(
                this, "BuildQueryBox");
            BuildArtistBtn = LooseXaml.Named<Button>(
                this, "BuildArtistBtn");
            BuildSearchBtn = LooseXaml.Named<Button>(
                this, "BuildSearchBtn");
            BuildAllBtn = LooseXaml.Named<Button>(
                this, "BuildAllBtn");
            M3uBtn = LooseXaml.Named<Button>(
                this, "M3uBtn");
            StatusText = LooseXaml.Named<TextBlock>(
                this, "StatusText");
            PlayBtn = LooseXaml.Named<Button>(
                this, "PlayBtn");
            QueueNextBtn = LooseXaml.Named<Button>(
                this, "QueueNextBtn");
            QueueLastBtn = LooseXaml.Named<Button>(
                this, "QueueLastBtn");
            RemoveBtn = LooseXaml.Named<Button>(
                this, "RemoveBtn");
            PlayArtistBtn = LooseXaml.Named<Button>(
                this, "PlayArtistBtn");
            ShuffleArtistBtn = LooseXaml.Named<Button>(
                this, "ShuffleArtistBtn");
            QueueSlideoutBtn = LooseXaml.Named<Button>(
                this, "QueueSlideoutBtn");
            CloseBottomBtn = LooseXaml.Named<Button>(
                this, "CloseBottomBtn");

            RefreshBtn.Click += RefreshBtn_Click;
            CloseBtn.Click += CloseBtn_Click;
            CloseBottomBtn.Click += CloseBtn_Click;
            SortCombo.SelectionChanged +=
                SortCombo_SelectionChanged;
            SortDirBtn.Click += SortDirBtn_Click;
            ArtistList.SelectionChanged +=
                ArtistList_SelectionChanged;
            TrackList.SelectionChanged +=
                TrackList_SelectionChanged;
            TrackList.PreviewMouseRightButtonDown +=
                TrackList_PreviewMouseRightButtonDown;
            TrackList.MouseDoubleClick +=
                TrackList_MouseDoubleClick;
            MenuPlay.Click += PlayBtn_Click;
            MenuQueueNext.Click += QueueNextBtn_Click;
            MenuQueueLast.Click += QueueBtn_Click;
            MenuCast.Click += CastTrackBtn_Click;
            MenuRemove.Click += RemoveBtn_Click;
            ArtistsTab.Click += ArtistsTab_Click;
            PlaylistsTab.Click += PlaylistsTab_Click;
            PlaylistList
                .PreviewMouseRightButtonDown +=
                PlaylistList_PreviewMouseRightButtonDown;
            PlaylistList.MouseDoubleClick +=
                PlaylistList_MouseDoubleClick;
            MenuCastPlaylist.Click +=
                CastPlaylistBtn_Click;
            MenuPlayPlaylist.Click +=
                PlayPlaylistBtn_Click;
            MenuShufflePlaylist.Click +=
                ShufflePlaylistBtn_Click;
            PlayPlaylistBtn.Click +=
                PlayPlaylistBtn_Click;
            ShufflePlaylistBtn.Click +=
                ShufflePlaylistBtn_Click;
            QueuePlaylistNextBtn.Click +=
                QueuePlaylistNextBtn_Click;
            RefreshPlaylistsBtn.Click +=
                RefreshPlaylistsBtn_Click;
            PairDeviceBtn.Click +=
                PairDeviceBtn_Click;
            SavePlaylistBtn.Click +=
                SavePlaylistBtn_Click;
            BuildArtistBtn.Click +=
                BuildArtistBtn_Click;
            BuildSearchBtn.Click +=
                BuildSearchBtn_Click;
            BuildAllBtn.Click += BuildAllBtn_Click;
            M3uBtn.Click += M3uBtn_Click;
            PlayBtn.Click += PlayBtn_Click;
            QueueNextBtn.Click += QueueNextBtn_Click;
            QueueLastBtn.Click += QueueBtn_Click;
            RemoveBtn.Click += RemoveBtn_Click;
            PlayArtistBtn.Click +=
                PlayArtistBtn_Click;
            ShuffleArtistBtn.Click +=
                ShuffleArtistBtn_Click;
            QueueSlideoutBtn.Click +=
                QueueSlideoutBtn_Click;
        }
    }
}
