using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CasuDeck.Contracts;
using Laplaya.Core;
using Laplaya.Core.Hub;

namespace CasuDeck.LaOptions
{
    // font selector (oz dec 16 23:03 cst): bundled
    // shuretechmono/bigblueterm + system monospace,
    // body/emphasis separate, pick = live preview/apply
    // + persist [ui] font / font_emphasis, reset clears
    // both keys back to the bundled defaults.
    // la.options module (dec 20 2026): chains +
    // system-monospace probe arrive in the v8
    // snapshot (enumeration stays shell-side),
    // live apply + persist ride the seam/ini.
    public partial class OptionsWindow
    {
        private string _bodyChain = DeckFonts.DefaultBody;
        private string _emphasisChain =
            DeckFonts.DefaultEmphasis;

        private void BuildFontSelectors(
            OptionsSnapshot snapshot)
        {
            _bodyChain = snapshot.UiFont;
            _emphasisChain = snapshot.UiFontEmphasis;
            var families = DeckFonts.SelectorList(
                snapshot.SystemMonospace);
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
                (snapshot.FontLock
                    ? " (locked: wins in every theme)"
                    : " (unlocked: body follows theme " +
                      "font; a pick here is local until " +
                      "the next theme change)");
        }

        // bundled families resolve from the shell
        // Fonts/ pack folder (pack uri is the
        // application assembly's, module code
        // included); system entries pass through.
        // mirrors shell FontResources.Family.
        private static FontFamily FontFamilyOf(
            string? chain, string defaultChain)
        {
            var source = DeckFonts.ResolveSource(chain,
                defaultChain);
            try
            {
                return new FontFamily(
                    new Uri("pack://application:,,,/"),
                    source);
            }
            catch
            {
                return new FontFamily(source);
            }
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
                    FontFamily = FontFamilyOf(family,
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
            _host.ApplyOptionsFonts(_bodyChain,
                _emphasisChain);
            await _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "ui",
                    Key = "font",
                    Value = _bodyChain ==
                            DeckFonts.DefaultBody
                        ? null : _bodyChain,
                },
                new ModuleIniWrite
                {
                    Section = "ui",
                    Key = "font_emphasis",
                    Value = _emphasisChain ==
                            DeckFonts.DefaultEmphasis
                        ? null : _emphasisChain,
                },
            });
            _snapshot = await _host
                .GetOptionsSnapshotAsync();
            _bodyChain = _snapshot.UiFont;
            _emphasisChain = _snapshot.UiFontEmphasis;
            FontStatusText.Text = body + " / " + emphasis +
                " saved";
        }

        private async void ResetFontsBtn_Click(
            object sender, RoutedEventArgs e) =>
            await Guard(async () =>
            {
                await _host.SetIniValuesAsync(new[]
                {
                    new ModuleIniWrite
                    {
                        Section = "ui",
                        Key = "font",
                        Value = null,
                    },
                    new ModuleIniWrite
                    {
                        Section = "ui",
                        Key = "font_emphasis",
                        Value = null,
                    },
                });
                _snapshot = await _host
                    .GetOptionsSnapshotAsync();
                _host.ApplyOptionsFonts(_snapshot.UiFont,
                    _snapshot.UiFontEmphasis);
                _loading = true;
                try
                {
                    BuildFontSelectors(_snapshot);
                }
                finally { _loading = false; }
                FontStatusText.Text =
                    "defaults: shuretechmono / bigblueterm";
            });
    }
}
