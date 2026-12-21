using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using Laplaya.Core;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // font selector (oz dec 16 23:03 cst): bundled
    // shuretechmono/bigblueterm + system monospace,
    // body/emphasis separate, pick = live preview/apply
    // + persist [ui] font / font_emphasis, reset clears
    // both keys back to the bundled defaults.
    public partial class OptionsWindow
    {
        private string _bodyChain = DeckFonts.DefaultBody;
        private string _emphasisChain =
            DeckFonts.DefaultEmphasis;

        private void BuildFontSelectors(AppConfig cfg)
        {
            _bodyChain = cfg.UiFont;
            _emphasisChain = cfg.UiFontEmphasis;
            var families = DeckFonts.SelectorList(
                FontResources.SystemMonospace());
            FillFontCombo(BodyFontCombo, families,
                DeckFonts.Primary(_bodyChain,
                    DeckFonts.BodyFamily));
            FillFontCombo(EmphasisFontCombo, families,
                DeckFonts.Primary(_emphasisChain,
                    DeckFonts.EmphasisFamily));
            FontStatusText.Text =
                DeckFonts.Primary(_bodyChain,
                    DeckFonts.BodyFamily) + " / " +
                DeckFonts.Primary(_emphasisChain,
                    DeckFonts.EmphasisFamily) +
                (cfg.FontLock
                    ? " (locked: wins in every theme)"
                    : " (unlocked: body follows theme " +
                      "font; a pick here is local until " +
                      "the next theme change)");
        }

        private static void FillFontCombo(ComboBox combo,
            System.Collections.Generic.List<string> families,
            string selected)
        {
            combo.Items.Clear();
            foreach (var family in families)
            {
                combo.Items.Add(new ComboBoxItem
                {
                    Content = family +
                        (DeckFonts.IsBundled(family)
                            ? "  (bundled)" : ""),
                    Tag = family,
                    FontFamily = FontResources.Family(family,
                        DeckFonts.DefaultBody),
                    FontSize = 13,
                });
            }
            // current primary may be a family the mono
            // probe missed (hand-edited ini): keep it
            // selectable rather than silently swapping
            var found = false;
            foreach (ComboBoxItem item in combo.Items)
                if ((string)item.Tag == selected)
                { combo.SelectedItem = item; found = true; }
            if (!found)
            {
                var item = new ComboBoxItem
                {
                    Content = selected + "  (ini)",
                    Tag = selected,
                };
                combo.Items.Insert(0, item);
                combo.SelectedItem = item;
            }
        }

        private async void FontCombo_SelectionChanged(
            object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            await Guard(ApplyFontSelectionAsync);
        }

        private async Task ApplyFontSelectionAsync()
        {
            var body = (BodyFontCombo.SelectedItem
                as ComboBoxItem)?.Tag as string;
            var emphasis = (EmphasisFontCombo.SelectedItem
                as ComboBoxItem)?.Tag as string;
            if (body == null || emphasis == null) return;
            _bodyChain = DeckFonts.WithPrimary(_bodyChain,
                body, DeckFonts.DefaultBody);
            _emphasisChain = DeckFonts.WithPrimary(
                _emphasisChain, emphasis,
                DeckFonts.DefaultEmphasis);
            // live first, persist second: preview is the
            // whole deck repainting under the picker
            _host.ApplyFonts(_bodyChain, _emphasisChain);
            var cfg = await _services.Ini.SetManyAsync(
                new (string, string, string?)[]
                {
                    ("ui", "font", _bodyChain ==
                        DeckFonts.DefaultBody
                        ? null : _bodyChain),
                    ("ui", "font_emphasis",
                        _emphasisChain ==
                        DeckFonts.DefaultEmphasis
                        ? null : _emphasisChain),
                });
            _bodyChain = cfg.UiFont;
            _emphasisChain = cfg.UiFontEmphasis;
            FontStatusText.Text = body + " / " + emphasis +
                " saved";
        }

        private async void ResetFontsBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                var cfg = await _services.Ini.SetManyAsync(
                    new (string, string, string?)[]
                    {
                        ("ui", "font", null),
                        ("ui", "font_emphasis", null),
                    });
                _host.ApplyFonts(cfg.UiFont,
                    cfg.UiFontEmphasis);
                _loading = true;
                try { BuildFontSelectors(cfg); }
                finally { _loading = false; }
                FontStatusText.Text =
                    "defaults: shuretechmono / bigblueterm";
            });
    }
}
