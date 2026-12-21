using System.Windows;
using System.Windows.Controls;

namespace CasuDeck.LaOptions
{
    // module management (hot-swap tier 2, oz go dec
    // 19 2026): expandable section inside the debug
    // panel (hidden by default with it, [ui]
    // show_debug). one row per module: id / version
    // / generation / state as text (never colour
    // alone, protanomaly), source, last-good
    // version, zombie generations, last error, plus
    // reload + rollback buttons. la.options module
    // (dec 20 2026): rows arrive pre-rendered over
    // the v8 seam, reload/rollback route back by
    // id -- including la.options itself, whose
    // reload swaps this very generation (snapshot
    // handoff reopens the window expanded here).
    public partial class OptionsWindow
    {
        public void RefreshModules()
        {
            if (ModulesPanel == null) return;
            ModulesPanel.Children.Clear();
            var snapshot = _host.GetOptionsModules();
            if (!snapshot.Enabled)
            {
                ModulesPanel.Children.Add(new TextBlock
                {
                    Text = "modules disabled ([hub] " +
                        "modules_enabled=false); " +
                        "la.options absent",
                    Style = (Style)FindResource(
                        "MutedText"),
                    TextWrapping = TextWrapping.Wrap,
                });
                return;
            }
            if (snapshot.Rows.Length == 0)
            {
                ModulesPanel.Children.Add(new TextBlock
                {
                    Text = "no modules discovered " +
                        "(modules_dir + bundled empty)",
                    Style = (Style)FindResource(
                        "MutedText"),
                    TextWrapping = TextWrapping.Wrap,
                });
                return;
            }
            foreach (var row in snapshot.Rows)
            {
                var id = row.Id;
                var panel = new StackPanel
                {
                    Margin = new Thickness(0, 6, 0, 0),
                };
                panel.Children.Add(new TextBlock
                {
                    Text = row.Describe,
                    Style = (Style)FindResource(
                        "BaseText"),
                    TextWrapping = TextWrapping.Wrap,
                });
                panel.Children.Add(new TextBlock
                {
                    Text = row.Detail,
                    Style = (Style)FindResource(
                        "MutedText"),
                    TextWrapping = TextWrapping.Wrap,
                });
                var buttons = new WrapPanel
                {
                    Margin = new Thickness(0, 4, 0, 0),
                };
                var reload = new Button
                {
                    Content = "reload " + id,
                    Margin = new Thickness(0, 0, 6, 6),
                    Style = (Style)FindResource(
                        "ChipButton"),
                };
                reload.Click += (_, _) =>
                {
                    _host.ReloadOptionsModule(id);
                    // reloading la.options drains this
                    // generation; RefreshModules on a
                    // drained window is a no-op paint
                    if (!_drained) RefreshModules();
                };
                var rollback = new Button
                {
                    Content = "rollback " + id,
                    Margin = new Thickness(0, 0, 6, 6),
                    Style = (Style)FindResource(
                        "ChipButton"),
                };
                rollback.Click += (_, _) =>
                {
                    _host.RollbackOptionsModule(id);
                    if (!_drained) RefreshModules();
                };
                buttons.Children.Add(reload);
                buttons.Children.Add(rollback);
                panel.Children.Add(buttons);
                ModulesPanel.Children.Add(panel);
            }
        }
    }
}
