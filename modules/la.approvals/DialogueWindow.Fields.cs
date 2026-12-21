using System.Windows;
using System.Windows.Controls;

namespace CasuDeck.LaApprovals
{
    // loose-xaml fields + event wiring for the
    // dialogue/approval card (field set mirrors
    // the x:Name inventory in DialogueWindow.xaml).
    public partial class DialogueWindow
    {
        private Grid Header = null!;
        private TextBlock KindText = null!;
        private TextBlock QueueText = null!;
        private TextBlock CountdownText = null!;
        private Button SnoozeCloseBtn = null!;
        private TextBlock TitleText = null!;
        private TextBlock OriginText = null!;
        private ContentControl BodyHost = null!;
        private ContentControl ArgsHost = null!;
        private ContentControl FieldsHost = null!;
        private TextBlock ErrorText = null!;
        private TextBlock HintText = null!;
        private Button SnoozeBtn = null!;
        private Button SubmitBtn = null!;

        private void LoadLooseXaml()
        {
            Title = "mcp request";
            Width = 480;
            MinWidth = 440;
            MaxHeight = 780;
            SizeToContent = SizeToContent.Height;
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
                "CasuDeck.LaApprovals.DialogueWindow.xaml");
            Header = LooseXaml.Named<Grid>(this, "Header");
            KindText = LooseXaml.Named<TextBlock>(
                this, "KindText");
            QueueText = LooseXaml.Named<TextBlock>(
                this, "QueueText");
            CountdownText = LooseXaml.Named<TextBlock>(
                this, "CountdownText");
            SnoozeCloseBtn = LooseXaml.Named<Button>(
                this, "SnoozeCloseBtn");
            TitleText = LooseXaml.Named<TextBlock>(
                this, "TitleText");
            OriginText = LooseXaml.Named<TextBlock>(
                this, "OriginText");
            BodyHost = LooseXaml.Named<ContentControl>(
                this, "BodyHost");
            ArgsHost = LooseXaml.Named<ContentControl>(
                this, "ArgsHost");
            FieldsHost = LooseXaml.Named<ContentControl>(
                this, "FieldsHost");
            ErrorText = LooseXaml.Named<TextBlock>(
                this, "ErrorText");
            HintText = LooseXaml.Named<TextBlock>(
                this, "HintText");
            SnoozeBtn = LooseXaml.Named<Button>(
                this, "SnoozeBtn");
            SubmitBtn = LooseXaml.Named<Button>(
                this, "SubmitBtn");

            SnoozeCloseBtn.Click += SnoozeBtn_Click;
            SnoozeBtn.Click += SnoozeBtn_Click;
            SubmitBtn.Click += SubmitBtn_Click;
        }
    }
}
