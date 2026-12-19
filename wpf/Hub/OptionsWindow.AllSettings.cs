using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Linq;
using System.Windows.Threading;
using Laplaya.Core.Hub;
using Laplaya.Core.Pet;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // all-settings (oz dec 16 23:38 cst: "options should be
    // configurable in the options in the app itself"): every
    // ini option from OptionsRegistry, grouped + searchable,
    // persisted to ini on change, live-applied where possible,
    // restart-needed labeled per row. secrets are write-only
    // (set/clear, never shown). pattern keys (approval
    // policy.* / surface_policy.*) list existing entries and
    // allow adding new ones.
    public partial class OptionsWindow
    {
        private readonly List<(FrameworkElement Row, Expander Group,
            string Search)> _allSettingRows =
            new List<(FrameworkElement, Expander, string)>();
        private bool _allSettingsBuilt;
        private Expander? _petGroupExpander;

        private void BuildAllSettings()
        {
            if (_allSettingsBuilt) return;
            _allSettingsBuilt = true;
            foreach (var group in OptionsRegistry.Groups)
            {
                var panel = new StackPanel();
                var expander = new Expander
                {
                    Header = group,
                    IsExpanded = group == "editor" ||
                                 group == "appearance",
                    Margin = new Thickness(0, 4, 0, 0),
                    Style = (Style)FindResource(
                        "DarkExpander"),
                    Content = panel,
                };
                foreach (var def in OptionsRegistry.All)
                {
                    if (def.Group != group) continue;
                    if (def.Key.EndsWith(".*"))
                        BuildPatternRows(def, panel, expander);
                    else if (def.Section == "pet" &&
                             def.Key == "action_weights")
                        panel.Children.Add(
                            BuildActionWeightsEditor(
                                def, expander));
                    else
                        panel.Children.Add(
                            BuildSettingRow(def, expander));
                }
                if (group == "pet")
                    _petGroupExpander = expander;
                AllSettingsPanel.Children.Add(expander);
            }
        }

        private string RawValue(OptionDef def)
        {
            var values = _services.Ini
                .SectionValuesCached(def.Section);
            return values.TryGetValue(def.Key, out var v)
                ? v : "";
        }

        // row shape lives in SettingRow (one line,
        // label truncates, control+badge fixed, right
        // padding); this host only supplies the raw
        // value + save semantics. blank text clears
        // the key, except update_url / endpoint where
        // present-but-empty is meaningful (disables).
        private FrameworkElement BuildSettingRow(
            OptionDef def, Expander group)
        {
            var row = SettingRow.ForOption(def,
                RawValue(def),
                async value =>
                {
                    string? error = null;
                    await Guard(async () =>
                    {
                        var v = value;
                        if (def.Kind != OptionKind.Secret &&
                            v == "" &&
                            def.Key != "update_url" &&
                            def.Key != "endpoint")
                            v = null;
                        error = await SaveSettingAsync(
                            def, v);
                    });
                    return error;
                },
                key => FindResource(key),
                SetStatus);
            _allSettingRows.Add((row, group,
                (def.Group + " " + def.Label + " " +
                 def.Section + " " + def.Key + " " +
                 def.Help).ToLowerInvariant()));
            return row;
        }


        private FrameworkElement
            BuildActionWeightsEditor(OptionDef def,
                Expander group)
        {
            var editor = PetActionWeightsEditor.Build(
                RawValue(def),
                async text => await Guard(
                    () => SaveSettingAsync(def, text)),
                name => (Style)FindResource(name));
            _allSettingRows.Add((editor, group,
                "pet action probabilities weights " +
                string.Join(" ", PetBehaviors.All
                    .Select(b => b.Id))));
            return editor;
        }

        private void BuildPatternRows(OptionDef def,
            StackPanel panel, Expander group)
        {
            var prefix = def.Key.Substring(
                0, def.Key.Length - 1); // "policy."
            var values = _services.Ini
                .SectionValuesCached(def.Section);
            foreach (var kv in values)
            {
                if (!kv.Key.StartsWith(prefix,
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                var entry = new OptionDef
                {
                    Section = def.Section,
                    Key = kv.Key,
                    Label = def.Label + " " +
                        kv.Key.Substring(prefix.Length),
                    Group = def.Group,
                    Kind = OptionKind.Text,
                    Default = "",
                    Apply = def.Apply,
                    Help = def.Help,
                };
                panel.Children.Add(
                    BuildSettingRow(entry, group));
            }
            // add-new row: same one-line SettingRow
            // grid, badge column reserved for alignment
            var addRow = SettingRow.PatternAdd(def,
                prefix,
                async (name, value) =>
                {
                    var entry = new OptionDef
                    {
                        Section = def.Section,
                        Key = prefix + name,
                        Label = def.Label + " " + name,
                        Group = def.Group,
                        Kind = OptionKind.Text,
                        Apply = def.Apply,
                        Help = def.Help,
                    };
                    string? error = null;
                    await Guard(async () =>
                        error = await SaveSettingAsync(
                            entry, value));
                    if (error == null)
                        SetStatus(def.Label + " " + name +
                            " saved; reopen options " +
                            "to edit it");
                    return error;
                },
                key => FindResource(key));
            panel.Children.Add(addRow);
            _allSettingRows.Add((addRow, group,
                (def.Group + " " + def.Label + " " +
                 def.Section + " " + def.Key)
                .ToLowerInvariant()));
        }

        // returns the validation error for the row's
        // inline error line, or null on success; the
        // status line behavior is unchanged either way
        private async System.Threading.Tasks.Task<string?>
            SaveSettingAsync(OptionDef def, string? value)
        {
            string? normalized = value;
            if (value != null &&
                !OptionsRegistry.TryValidate(
                    def, value, out normalized, out var error))
            {
                SetStatus(def.Label + ": " + error);
                return error;
            }
            await _services.Ini.SetAsync(
                def.Section, def.Key, normalized);
            _host.RefreshFromConfig();
            if (def.Section == "hub" &&
                def.Key == "start_on_login")
            {
                // live: write/remove the Run key now, not
                // at next start
                _services.Log.Write(StartOnLoginService
                    .Reconcile(
                        _services.Config.StartOnLogin,
                        Environment.ProcessPath ?? ""));
            }
            if (def.Section == "ui" && def.Key == "accent" &&
                normalized != null && normalized != "")
            {
                try { _host.ApplyAccent(normalized); }
                catch { /* invalid accent: ini kept, logged */ }
            }
            var note = def.Apply == OptionApply.Live
                ? "applied live"
                : def.Apply == OptionApply.Restart
                    ? "saved; restart to apply"
                    : "saved";
            if (def.Apply == OptionApply.DaemonReload)
            {
                var err = await _services.SendAsync(
                    "reload-config", ensureDaemon: false);
                note = err == ""
                    ? "saved; daemon reloaded config"
                    : "saved to ini; daemon reload failed (" +
                      err + ")";
            }
            SetStatus("[" + def.Section + "] " + def.Key +
                " " + note);
            return null;
        }

        private void AllSettingsSearch_TextChanged(
            object sender, TextChangedEventArgs e)
        {
            var query = AllSettingsSearchBox.Text.Trim()
                .ToLowerInvariant();
            var visibleGroups = new HashSet<Expander>();
            foreach (var (row, group, search) in _allSettingRows)
            {
                var show = query == "" ||
                    search.Contains(query);
                row.Visibility = show
                    ? Visibility.Visible : Visibility.Collapsed;
                if (show) visibleGroups.Add(group);
            }
            foreach (var child in AllSettingsPanel.Children)
                if (child is Expander expander)
                {
                    expander.Visibility =
                        visibleGroups.Contains(expander)
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                    if (query != "" &&
                        visibleGroups.Contains(expander))
                        expander.IsExpanded = true;
                }
        }


    }
}
