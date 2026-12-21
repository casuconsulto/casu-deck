using System.Windows;
using System.Windows.Controls;

namespace CasuDeck.LaApprovals
{
    // loose-xaml fields + event wiring for the
    // approvals queue (field set mirrors the
    // x:Name inventory in ApprovalsWindow.xaml).
    public partial class ApprovalsWindow
    {
        private Grid Header = null!;
        private TextBlock CountText = null!;
        private Button CloseBtn = null!;
        private Button PendingTabBtn = null!;
        private Button HistoryTabBtn = null!;
        private Grid HistoryPanel = null!;
        private ComboBox HistoryKindBox = null!;
        private ComboBox HistoryResolutionBox = null!;
        private Button HistoryRefreshBtn = null!;
        private Button HistoryMoreBtn = null!;
        private ListBox HistoryList = null!;
        private TextBlock HistoryDetail = null!;
        private TextBlock HistorySyncText = null!;
        private Grid PendingPanel = null!;
        private ListBox QueueList = null!;
        private TextBlock QueueEmpty = null!;
        private StackPanel DetailPanel = null!;
        private TextBlock DetailTitle = null!;
        private TextBlock DetailMeta = null!;
        private ContentControl BodyHost = null!;
        private ContentControl ArgsHost = null!;
        private WrapPanel ProposalPanel = null!;
        private Button ProposalYesBtn = null!;
        private Button ProposalNoBtn = null!;
        private Button OpenApproveBtn = null!;
        private Button CopyApproveBtn = null!;
        private WrapPanel AnswerPanel = null!;
        private Button YesBtn = null!;
        private Button NoBtn = null!;
        private Button PauseBtn = null!;
        private Button CardBtn = null!;
        private TextBlock OtherLabel = null!;
        private WrapPanel OtherKindPanel = null!;
        private Button YesAndBtn = null!;
        private Button NoInsteadBtn = null!;
        private TextBox OtherBox = null!;
        private WrapPanel OtherSubmitPanel = null!;
        private Button OtherSubmitBtn = null!;
        private TextBlock HintText = null!;
        private TextBlock StatusText = null!;

        private void LoadLooseXaml()
        {
            Title = "casu-deck approvals";
            Width = 920;
            Height = 620;
            MinWidth = 720;
            MinHeight = 480;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background =
                System.Windows.Media.Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Topmost = false;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;

            LooseXaml.Load(this,
                "CasuDeck.LaApprovals.ApprovalsWindow.xaml");
            Header = LooseXaml.Named<Grid>(this, "Header");
            CountText = LooseXaml.Named<TextBlock>(
                this, "CountText");
            CloseBtn = LooseXaml.Named<Button>(
                this, "CloseBtn");
            PendingTabBtn = LooseXaml.Named<Button>(
                this, "PendingTabBtn");
            HistoryTabBtn = LooseXaml.Named<Button>(
                this, "HistoryTabBtn");
            HistoryPanel = LooseXaml.Named<Grid>(
                this, "HistoryPanel");
            HistoryKindBox = LooseXaml.Named<ComboBox>(
                this, "HistoryKindBox");
            HistoryResolutionBox =
                LooseXaml.Named<ComboBox>(
                    this, "HistoryResolutionBox");
            HistoryRefreshBtn = LooseXaml.Named<Button>(
                this, "HistoryRefreshBtn");
            HistoryMoreBtn = LooseXaml.Named<Button>(
                this, "HistoryMoreBtn");
            HistoryList = LooseXaml.Named<ListBox>(
                this, "HistoryList");
            HistoryDetail = LooseXaml.Named<TextBlock>(
                this, "HistoryDetail");
            HistorySyncText = LooseXaml.Named<TextBlock>(
                this, "HistorySyncText");
            PendingPanel = LooseXaml.Named<Grid>(
                this, "PendingPanel");
            QueueList = LooseXaml.Named<ListBox>(
                this, "QueueList");
            QueueEmpty = LooseXaml.Named<TextBlock>(
                this, "QueueEmpty");
            DetailPanel = LooseXaml.Named<StackPanel>(
                this, "DetailPanel");
            DetailTitle = LooseXaml.Named<TextBlock>(
                this, "DetailTitle");
            DetailMeta = LooseXaml.Named<TextBlock>(
                this, "DetailMeta");
            BodyHost = LooseXaml.Named<ContentControl>(
                this, "BodyHost");
            ArgsHost = LooseXaml.Named<ContentControl>(
                this, "ArgsHost");
            ProposalPanel = LooseXaml.Named<WrapPanel>(
                this, "ProposalPanel");
            ProposalYesBtn = LooseXaml.Named<Button>(
                this, "ProposalYesBtn");
            ProposalNoBtn = LooseXaml.Named<Button>(
                this, "ProposalNoBtn");
            OpenApproveBtn = LooseXaml.Named<Button>(
                this, "OpenApproveBtn");
            CopyApproveBtn = LooseXaml.Named<Button>(
                this, "CopyApproveBtn");
            AnswerPanel = LooseXaml.Named<WrapPanel>(
                this, "AnswerPanel");
            YesBtn = LooseXaml.Named<Button>(this, "YesBtn");
            NoBtn = LooseXaml.Named<Button>(this, "NoBtn");
            PauseBtn = LooseXaml.Named<Button>(
                this, "PauseBtn");
            CardBtn = LooseXaml.Named<Button>(
                this, "CardBtn");
            OtherLabel = LooseXaml.Named<TextBlock>(
                this, "OtherLabel");
            OtherKindPanel = LooseXaml.Named<WrapPanel>(
                this, "OtherKindPanel");
            YesAndBtn = LooseXaml.Named<Button>(
                this, "YesAndBtn");
            NoInsteadBtn = LooseXaml.Named<Button>(
                this, "NoInsteadBtn");
            OtherBox = LooseXaml.Named<TextBox>(
                this, "OtherBox");
            OtherSubmitPanel =
                LooseXaml.Named<WrapPanel>(
                    this, "OtherSubmitPanel");
            OtherSubmitBtn = LooseXaml.Named<Button>(
                this, "OtherSubmitBtn");
            HintText = LooseXaml.Named<TextBlock>(
                this, "HintText");
            StatusText = LooseXaml.Named<TextBlock>(
                this, "StatusText");

            CloseBtn.Click += CloseBtn_Click;
            PendingTabBtn.Click += PendingTabBtn_Click;
            HistoryTabBtn.Click += HistoryTabBtn_Click;
            HistoryKindBox.SelectionChanged +=
                HistoryFilter_Changed;
            HistoryResolutionBox.SelectionChanged +=
                HistoryFilter_Changed;
            HistoryRefreshBtn.Click +=
                HistoryRefreshBtn_Click;
            HistoryMoreBtn.Click += HistoryMoreBtn_Click;
            HistoryList.SelectionChanged +=
                HistoryList_SelectionChanged;
            QueueList.SelectionChanged +=
                QueueList_SelectionChanged;
            ProposalYesBtn.Click += ProposalYesBtn_Click;
            ProposalNoBtn.Click += ProposalNoBtn_Click;
            OpenApproveBtn.Click += OpenApproveBtn_Click;
            CopyApproveBtn.Click += CopyApproveBtn_Click;
            YesBtn.Click += YesBtn_Click;
            NoBtn.Click += NoBtn_Click;
            PauseBtn.Click += PauseBtn_Click;
            CardBtn.Click += CardBtn_Click;
            YesAndBtn.Click += YesAndBtn_Click;
            NoInsteadBtn.Click += NoInsteadBtn_Click;
            OtherSubmitBtn.Click += OtherSubmitBtn_Click;
        }
    }
}
