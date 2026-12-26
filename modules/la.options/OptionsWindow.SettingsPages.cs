using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Linq;
using Laplaya.Core.Hub;
using Laplaya.Core.Pet;
using CasuDeck.Contracts;

namespace CasuDeck.LaOptions
{
    // settings pages (oz dec 26 2026): no all-options
    // section. a left rail -- search on top, one entry
    // per page -- and the main pane shows one page at
    // a time: the options page (connection, auth, bar,
    // fonts, audio, daemon, updates, keys) or one
    // settings group, module-declared groups included
    // (la.logos etc). search spans every group; rows
    // edit inline in the results, the group heading
    // jumps to that page. deep-link
    // (options-settings:<group> /
    // options-search:<query>) lands via FocusSettings,
    // pending until built. every ini option from
    // OptionsRegistry, persisted on change, secrets
    // write-only; raw values arrive in the snapshot,
    // saves go through the shell apply/persist seam.
    public partial class OptionsWindow
    {
        private readonly List<(FrameworkElement Row,
            string Group, string Search, int Index)>
            _settingRows =
            new List<(FrameworkElement, string, string,
                int)>();
        private bool _settingsBuilt;
        private readonly Dictionary<string, StackPanel>
            _groupPanels =
            new Dictionary<string, StackPanel>();
        private readonly Dictionary<string, Button>
            _pageButtons =
            new Dictionary<string, Button>();
        // "" = the options (main) page
        private string _selectedPage = "";
        private string? _pendingGroup;
        private string? _pendingSearch;

        public void FocusSettings(string? group,
            string? search)
        {
            _pendingGroup = group;
            _pendingSearch = search;
            if (_settingsBuilt) ApplyPendingSettings();
            _stateChanged();
        }

        private void ApplyPendingSettings()
        {
            if (_pendingSearch != null)
                SettingsSearchBox.Text = _pendingSearch;
            else if (_pendingGroup != null &&
                     _groupPanels.ContainsKey(
                         _pendingGroup))
                ShowPage(_pendingGroup);
            _pendingGroup = _pendingSearch = null;
        }

        internal void ShowPage(string page)
        {
            _selectedPage = page;
            if (SettingsSearchBox.Text != "")
                SettingsSearchBox.Text = "";
            else
                ApplyPage();
            _stateChanged();
        }

        private void ApplyPage()
        {
            var query = SettingsSearchBox.Text.Trim()
                .ToLowerInvariant();
            foreach (var pair in _pageButtons)
            {
                var selected = query == "" &&
                    pair.Key == _selectedPage;
                pair.Value.FontWeight = selected
                    ? FontWeights.Bold
                    : FontWeights.Normal;
                pair.Value.Content = (selected
                    ? "\u25b8 " : "") +
                    (pair.Key == "" ? "options"
                        : pair.Key);
            }
            RestoreRows();
            if (query != "")
            {
                MainPage.Visibility =
                    Visibility.Collapsed;
                SettingsPage.Visibility =
                    Visibility.Visible;
                SettingsPageHeading.Text = "search";
                SettingsPagePanel.Children.Clear();
                var any = false;
                foreach (var group in _groupPanels.Keys)
                {
                    var matches = _settingRows
                        .Where(r => r.Group == group &&
                            r.Search.Contains(query))
                        .OrderBy(r => r.Index)
                        .ToList();
                    if (matches.Count == 0) continue;
                    any = true;
                    var heading = new Button
                    {
                        Content = group,
                        Margin = new Thickness(0, 12, 0, 4),
                        HorizontalAlignment =
                            HorizontalAlignment.Left,
                        Style = (Style)FindResource(
                            "ChipButton"),
                    };
                    var captured = group;
                    heading.Click += (_, _) =>
                        ShowPage(captured);
                    SettingsPagePanel.Children.Add(
                        heading);
                    foreach (var match in matches)
                    {
                        (match.Row.Parent as Panel)
                            ?.Children.Remove(match.Row);
                        SettingsPagePanel.Children.Add(
                            match.Row);
                    }
                }
                if (!any)
                    SettingsPagePanel.Children.Add(
                        new TextBlock
                        {
                            Text = "no settings match",
                            Style = (Style)FindResource(
                                "MutedText"),
                            Margin =
                                new Thickness(0, 4, 0, 0),
                        });
            }
            else if (_selectedPage == "" ||
                     !_groupPanels.TryGetValue(
                         _selectedPage, out var panel))
            {
                _selectedPage = "";
                MainPage.Visibility =
                    Visibility.Visible;
                SettingsPage.Visibility =
                    Visibility.Collapsed;
            }
            else
            {
                MainPage.Visibility =
                    Visibility.Collapsed;
                SettingsPage.Visibility =
                    Visibility.Visible;
                SettingsPageHeading.Text =
                    _selectedPage;
                SettingsPagePanel.Children.Clear();
                SettingsPagePanel.Children.Add(panel);
            }
            OptionsScroll.ScrollToVerticalOffset(0);
        }

        // search borrows rows into the results pane;
        // put every row back on its own page, in
        // build order, before showing anything.
        private void RestoreRows()
        {
            foreach (var pair in _groupPanels)
            {
                pair.Value.Children.Clear();
                foreach (var row in _settingRows
                             .Where(r =>
                                 r.Group == pair.Key)
                             .OrderBy(r => r.Index))
                {
                    (row.Row.Parent as Panel)
                        ?.Children.Remove(row.Row);
                    pair.Value.Children.Add(row.Row);
                }
            }
        }

        private void AddRailButton(string page)
        {
            var button = new Button
            {
                Content = page == "" ? "options" : page,
                Margin = new Thickness(0, 0, 0, 4),
                HorizontalAlignment =
                    HorizontalAlignment.Stretch,
                HorizontalContentAlignment =
                    HorizontalAlignment.Left,
                Style = (Style)FindResource(
                    "ChipButton"),
            };
            button.Click += (_, _) => ShowPage(page);
            _pageButtons[page] = button;
            PageRail.Children.Add(button);
        }

        private void BuildSettingsPages()
        {
            if (_settingsBuilt) return;
            _settingsBuilt = true;
            AddRailButton("");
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
                foreach (var def in allDefs)
                {
                    if (def.Group != group) continue;
                    if (def.Key.EndsWith(".*"))
                        BuildPatternRows(def, panel,
                            group);
                    else
                        panel.Children.Add(
                            BuildSettingRow(def, group));
                }
                _groupPanels[group] = panel;
                AddRailButton(group);
            }
            // pet settings live in the theme window
            // (oz dec 21 2026): a pointer page instead
            // of a duplicate surface.
            var petPanel = new StackPanel();
            var petPointer = new TextBlock
            {
                Text = "pet settings: theme window, " +
                    "pet settings tab " +
                    "(palette: pet settings)",
                Margin = new Thickness(0, 4, 0, 4),
                TextWrapping = TextWrapping.Wrap,
            };
            petPanel.Children.Add(petPointer);
            _settingRows.Add((petPointer, "pet",
                "pet settings theme window",
                _settingRows.Count));
            _groupPanels["pet"] = petPanel;
            AddRailButton("pet");
            ApplyPage();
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
            OptionDef def, string group)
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
            _settingRows.Add((row, group,
                (def.Group + " " + def.Label + " " +
                 def.Section + " " + def.Key + " " +
                 def.Help).ToLowerInvariant(),
                _settingRows.Count));
            return row;
        }


        private FrameworkElement
            BuildActionWeightsEditor(OptionDef def,
                string group)
        {
            var editor = PetActionWeightsEditor.Build(
                RawValue(def),
                async text => await Guard(
                    () => SaveSettingAsync(def, text)),
                name => (Style)FindResource(name));
            _settingRows.Add((editor, group,
                "pet action probabilities weights " +
                string.Join(" ", PetBehaviors.All
                    .Select(b => b.Id)),
                _settingRows.Count));
            return editor;
        }

        private void BuildPatternRows(OptionDef def,
            StackPanel panel, string group)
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
            _settingRows.Add((addRow, group,
                (def.Group + " " + def.Label + " " +
                 def.Section + " " + def.Key)
                .ToLowerInvariant(),
                _settingRows.Count));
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

        private void SettingsSearch_TextChanged(
            object sender, TextChangedEventArgs e)
        {
            if (_settingsBuilt) ApplyPage();
            _stateChanged();
        }


    }
}
