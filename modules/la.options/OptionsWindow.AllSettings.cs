using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Linq;
using System.Windows.Threading;
using Laplaya.Core.Hub;
using Laplaya.Core.Pet;
using CasuDeck.Contracts;

namespace CasuDeck.LaOptions
{
    // all-settings (oz dec 16 23:38 cst: "options should be
    // configurable in the options in the app itself"): every
    // ini option from OptionsRegistry, grouped + searchable,
    // persisted to ini on change, live-applied where possible,
    // restart-needed labeled per row. secrets are write-only
    // (set/clear, never shown). pattern keys (approval
    // policy.* / surface_policy.*) list existing entries and
    // allow adding new ones. la.options module (dec
    // 20 2026): raw values arrive in the v8 snapshot
    // (secrets present/absent only -- the row gets a
    // "set" marker, never the value), saves go back
    // through the shell apply/persist seam.
    public partial class OptionsWindow
    {
        private readonly List<(FrameworkElement Row, Expander Group,
            string Search)> _allSettingRows =
            new List<(FrameworkElement, Expander, string)>();
        private bool _allSettingsBuilt;
        private Expander? _petGroupExpander;
        private readonly Dictionary<string, Expander>
            _groupExpanders =
            new Dictionary<string, Expander>();
        // tabbed groups (oz dec 26 2026): one tab per
        // group, module-declared groups included; a
        // search query spans every tab, clearing it
        // returns to the selected tab. deep-link
        // (options-settings:<group> /
        // options-search:<query>) lands here via
        // FocusSettings, pending until built.
        private readonly Dictionary<string, Button>
            _groupTabs = new Dictionary<string, Button>();
        private string _selectedGroup = "";
        private string? _pendingGroup;
        private string? _pendingSearch;

        public void FocusSettings(string? group,
            string? search)
        {
            _pendingGroup = group;
            _pendingSearch = search;
            if (_allSettingsBuilt) ApplyPendingSettings();
            _stateChanged();
        }

        private void ApplyPendingSettings()
        {
            AllSettingsExpander.IsExpanded = true;
            if (_pendingSearch != null)
                AllSettingsSearchBox.Text =
                    _pendingSearch;
            else if (_pendingGroup != null &&
                     _groupExpanders.ContainsKey(
                         _pendingGroup))
            {
                AllSettingsSearchBox.Text = "";
                SelectGroup(_pendingGroup);
            }
            _pendingGroup = _pendingSearch = null;
            AllSettingsExpander.BringIntoView();
        }

        private void SelectGroup(string group)
        {
            _selectedGroup = group;
            foreach (var pair in _groupTabs)
                pair.Value.FontWeight =
                    pair.Key == group
                        ? FontWeights.Bold
                        : FontWeights.Normal;
            ApplySettingsVisibility();
        }

        private void ApplySettingsVisibility()
        {
            var query = AllSettingsSearchBox.Text
                .Trim().ToLowerInvariant();
            var visible = new HashSet<Expander>();
            foreach (var (row, group, search) in
                     _allSettingRows)
            {
                var show = query != ""
                    ? search.Contains(query)
                    : _groupExpanders.TryGetValue(
                          _selectedGroup, out var sel) &&
                      group == sel;
                row.Visibility = show
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                if (show) visible.Add(group);
            }
            foreach (var child in
                     AllSettingsPanel.Children)
                if (child is Expander expander)
                {
                    expander.Visibility =
                        visible.Contains(expander)
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                    if (visible.Contains(expander))
                        expander.IsExpanded = true;
                }
        }

        private void BuildAllSettings()
        {
            if (_allSettingsBuilt) return;
            _allSettingsBuilt = true;
            // pet settings live in the theme window
            // (oz dec 21 2026): no pet group here, a
            // pointer instead of a duplicate surface.
            AllSettingsPanel.Children.Add(
                new TextBlock
                {
                    Text = "pet settings: theme " +
                        "window, pet settings tab " +
                        "(palette: pet settings)",
                    Margin = new Thickness(0, 4, 0, 4),
                    TextWrapping = TextWrapping.Wrap,
                });
            // static registry + module-declared rows
            // (external modules: la.logos group etc),
            // merged shell-side into the snapshot
            var allDefs = OptionsRegistry.All
                .Concat(ModuleSettings.ExtraDefs(
                    _snapshot.ModuleSettingsRows))
                .ToList();
            var groups = allDefs.Select(d => d.Group)
                .Distinct().ToList();
            foreach (var group in groups)
            {
                if (group == "pet") continue;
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
                foreach (var def in allDefs)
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
                _groupExpanders[group] = expander;
                expander.Expanded += (_, _) =>
                    _stateChanged();
                expander.Collapsed += (_, _) =>
                    _stateChanged();
                AllSettingsPanel.Children.Add(expander);
            }
            foreach (var group in groups)
            {
                if (group == "pet" ||
                    !_groupExpanders.ContainsKey(group))
                    continue;
                var tab = new Button
                {
                    Content = group,
                    Margin = new Thickness(0, 0, 6, 6),
                    Style = (Style)FindResource(
                        "ChipButton"),
                };
                var captured = group;
                tab.Click += (_, _) =>
                {
                    AllSettingsSearchBox.Text = "";
                    SelectGroup(captured);
                    _stateChanged();
                };
                _groupTabs[group] = tab;
                AllSettingsTabs.Children.Add(tab);
            }
            if (_selectedGroup == "" &&
                _groupTabs.Count > 0)
                _selectedGroup =
                    _groupTabs.Keys.First();
            SelectGroup(_selectedGroup);
            if (_pendingGroup != null ||
                _pendingSearch != null)
                ApplyPendingSettings();
        }

        private string RawValue(OptionDef def)
        {
            var id = def.Section + "\0" + def.Key;
            if (def.Kind == OptionKind.Secret)
                // presence marker only; SettingRow
                // reads non-empty as "set (hidden)"
                return _snapshot.SecretPresent
                    .Contains(id) ? "set" : "";
            return _snapshot.RawValues.TryGetValue(
                id, out var v) ? v : "";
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
            var sectionPrefix = def.Section + "\0";
            foreach (var kv in _snapshot.RawValues)
            {
                if (!kv.Key.StartsWith(sectionPrefix,
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                var entryKey = kv.Key.Substring(
                    sectionPrefix.Length);
                if (!entryKey.StartsWith(prefix,
                        StringComparison.OrdinalIgnoreCase))
                    continue;
                var entry = new OptionDef
                {
                    Section = def.Section,
                    Key = entryKey,
                    Label = def.Label + " " +
                        entryKey.Substring(prefix.Length),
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
        // status line behavior is unchanged either
        // way. validate/persist/live-apply are
        // shell-side behind the v8 seam; a secret
        // value crosses once, write-only.
        private async System.Threading.Tasks.Task<string?>
            SaveSettingAsync(OptionDef def, string? value)
        {
            var result = await _host
                .SaveOptionsSettingAsync(def.Section,
                    def.Key, value);
            if (result.Status != "")
                SetStatus(result.Status);
            return result.Error == ""
                ? null : result.Error;
        }

        private void AllSettingsSearch_TextChanged(
            object sender, TextChangedEventArgs e)
        {
            if (_allSettingsBuilt)
                ApplySettingsVisibility();
            _stateChanged();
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
            _stateChanged();
        }


    }
}
