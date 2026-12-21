using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CasuDeck.LaPrompt
{
    // loose-xaml fields + window shape for the
    // prompt (field set mirrors the x:Name
    // inventory in PromptWindow.xaml; shape
    // mirrors the compiled-in window: 620 wide,
    // size-to-content height capped 760,
    // borderless transparent, resize with grip,
    // topmost by pin intent (prompt is a named
    // always-on-top exception; click-outside
    // dismiss + dispatch hold-open live in the
    // window lifecycle), center
    // screen, no taskbar).
    public partial class PromptWindow
    {
        private Border ErrorBanner = null!;
        private TextBlock ErrorText = null!;
        private ContentControl SurfaceHost = null!;
        private TextBlock ModeText = null!;
        private TextBlock StatusText = null!;
        private Button CancelButton = null!;
        private StackPanel ReplyPanel = null!;
        private TextBlock ReplyTitle = null!;
        private CheckBox CarryToggle = null!;
        private Button CopyButton = null!;
        private TextBlock ProvenanceText = null!;
        private TextBox ReplyText = null!;

        private void LoadLooseXaml()
        {
            Title = "casu-deck prompt";
            Width = 620;
            SizeToContent = SizeToContent.Height;
            MaxHeight = 760;
            MinWidth = 560;
            MinHeight = 140;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;

            LooseXaml.Load(this,
                "CasuDeck.LaPrompt.PromptWindow.xaml");
            ErrorBanner = LooseXaml.Named<Border>(
                this, "ErrorBanner");
            ErrorText = LooseXaml.Named<TextBlock>(
                this, "ErrorText");
            SurfaceHost =
                LooseXaml.Named<ContentControl>(
                    this, "SurfaceHost");
            ModeText = LooseXaml.Named<TextBlock>(
                this, "ModeText");
            StatusText = LooseXaml.Named<TextBlock>(
                this, "StatusText");
            CancelButton = LooseXaml.Named<Button>(
                this, "CancelButton");
            ReplyPanel = LooseXaml.Named<StackPanel>(
                this, "ReplyPanel");
            ReplyTitle = LooseXaml.Named<TextBlock>(
                this, "ReplyTitle");
            CarryToggle = LooseXaml.Named<CheckBox>(
                this, "CarryToggle");
            CopyButton = LooseXaml.Named<Button>(
                this, "CopyButton");
            ProvenanceText =
                LooseXaml.Named<TextBlock>(
                    this, "ProvenanceText");
            ReplyText = LooseXaml.Named<TextBox>(
                this, "ReplyText");

            CancelButton.Click += CancelButton_Click;
            CopyButton.Click += CopyButton_Click;
        }
    }
}
