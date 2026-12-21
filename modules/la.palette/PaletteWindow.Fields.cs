using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CasuDeck.LaPalette
{
    // loose-xaml fields + window shape for the
    // palette (field set mirrors the x:Name
    // inventory in PaletteWindow.xaml; shape
    // mirrors the compiled-in window: 620x520,
    // borderless transparent, topmost by pin
    // intent, center screen, no taskbar).
    public partial class PaletteWindow
    {
        private Grid Header = null!;
        private TextBlock HeadingText = null!;
        private Button CloseBtn = null!;
        private TextBox QueryBox = null!;
        private ListBox Results = null!;
        private TextBlock FooterText = null!;

        private void LoadLooseXaml()
        {
            Title = "casu-deck command palette";
            Width = 620;
            Height = 520;
            MinWidth = 620;
            MinHeight = 520;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;

            LooseXaml.Load(this,
                "CasuDeck.LaPalette.PaletteWindow.xaml");
            Header = LooseXaml.Named<Grid>(
                this, "Header");
            HeadingText = LooseXaml.Named<TextBlock>(
                this, "HeadingText");
            CloseBtn = LooseXaml.Named<Button>(
                this, "CloseBtn");
            QueryBox = LooseXaml.Named<TextBox>(
                this, "QueryBox");
            Results = LooseXaml.Named<ListBox>(
                this, "Results");
            FooterText = LooseXaml.Named<TextBlock>(
                this, "FooterText");

            CloseBtn.Click += CloseBtn_Click;
        }
    }
}
