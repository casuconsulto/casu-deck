using System.Windows;
using System.Windows.Controls;

namespace LaplayaWpf.Windows
{
    // module management (hot-swap tier 2, oz go dec 19
    // 2026): expandable section inside the debug panel
    // (hidden by default with it, [ui] show_debug).
    // one row per module: id / version / generation /
    // state as text (never colour alone, protanomaly),
    // source, last-good version, zombie generations,
    // last error, plus reload + rollback buttons.
    public partial class OptionsWindow
    {
        public void RefreshModules()
        {
            if (ModulesPanel == null) return;
            ModulesPanel.Children.Clear();
            if (!_host.ModulesEnabled)
            {
                ModulesPanel.Children.Add(new TextBlock
                {
                    Text = "modules disabled ([hub] " +
                        "modules_enabled=false); la.pet " +
                        "absent",
                    Style = (Style)FindResource(
                        "MutedText"),
                    TextWrapping = TextWrapping.Wrap,
                });
                return;
            }
            var states = _host.ModuleStates();
            if (states.Count == 0)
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
            foreach (var state in states)
            {
                var id = state.Id;
                var panel = new StackPanel
                {
                    Margin = new Thickness(0, 6, 0, 0),
                };
                panel.Children.Add(new TextBlock
                {
                    Text = state.Describe(),
                    Style = (Style)FindResource("BaseText"),
                    TextWrapping = TextWrapping.Wrap,
                });
                var detail = "commands " +
                    state.CommandCount +
                    (state.LastGoodVersion == ""
                        ? "; no last-good stashed yet"
                        : "; last-good v" +
                          Laplaya.Core.ComponentVersion
                              .DisplayOf(
                                  state.LastGoodVersion)) +
                    (state.HistoryUrl == ""
                        ? ""
                        : "; history " + state.HistoryUrl) +
                    (state.Sha256 == ""
                        ? ""
                        : "; sha256 " +
                          state.Sha256.Substring(0, 12) +
                          "…");
                panel.Children.Add(new TextBlock
                {
                    Text = detail,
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
                    _host.ReloadModule(id);
                    RefreshModules();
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
                    _host.RollbackModule(id);
                    RefreshModules();
                };
                buttons.Children.Add(reload);
                buttons.Children.Add(rollback);
                panel.Children.Add(buttons);
                ModulesPanel.Children.Add(panel);
            }
        }
    }
}
