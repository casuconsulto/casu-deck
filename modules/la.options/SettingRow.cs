using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core.Hub;

#if CASUDECK_LINKED_UI
namespace CasuDeck.LaThemes.LinkedUi
#else
namespace CasuDeck.LaOptions
#endif
{
    // one setting, one line (oz dec 19 2026 screenshot:
    // "things should be on one line and shouldn't be
    // right up against the right border" -- the old row
    // was label 210 fixed | star control | auto badge,
    // with text/secret controls in a WrapPanel, so at
    // the ~460px row width left by the 600px window
    // minus border padding, two nested expanders
    // (padding 8 + content indent 16 each), and the
    // inner scrollbar, "set" wrapped under the input
    // and the badge sat flush on / clipped by the
    // border).
    //
    // shape now: label star (truncates with ellipsis,
    // full text in the tooltip) | control 210 fixed |
    // badge 68 fixed, 8px gaps, 12px right padding
    // inside the row so nothing touches the border or
    // scrollbar. at 460px the label gets ~162px and
    // is the only thing that ever shrinks; control and
    // badge never move. every kind is the same 32px
    // line. text/secret inputs fill the control column
    // minus their inline buttons in a grid -- no wrap
    // panel anywhere, so the buttons cannot drop to a
    // second line.
    //
    // reusable outside the options dialog (pet/theme
    // views later): the host supplies the def, the raw
    // ini value, and a save callback returning a
    // validation error string or null on success.
    // resources resolve through the passed lookup, or
    // Application.Current when none is passed. a save
    // error shows inline under this row only (the host
    // keeps its own status line too); success clears
    // it. text saves on enter or the set button, never
    // on focus loss -- a half-typed value tabbed away
    // from is not a save.
#if CASUDECK_LINKED_UI
    internal sealed class SettingRow : StackPanel
#else
    public sealed class SettingRow : StackPanel
#endif
    {
        public const double RowHeight = 38;
        public const double ControlWidth = 196;
        public const double BadgeWidth = 54;
        public const double ColumnGap = 8;
        public const double RightPadding = 12;

        public TextBlock Label { get; }
        public TextBlock DefaultText { get; }
        public Slider? ValueSlider { get; private set; }
        public Button? ResetButton { get; private set; }
        public FrameworkElement Control { get; }
        public TextBlock Badge { get; }
        public TextBlock ErrorText { get; }
        // inline affordances, for tests/hosts; null for
        // kinds without them
        public Button? StepUpButton { get; private set; }
        public Button? StepDownButton { get; private set; }
        public Button? SetButton { get; private set; }
        public Button? ClearButton { get; private set; }
        public TextBox? InputBox { get; private set; }
        public PasswordBox? SecretBox { get; private set; }

        private readonly Func<string, object?> _find;

        private Style? StyleOf(string key) =>
            _find(key) as Style;

        // shell: label | control | badge on one line,
        // error line (collapsed) underneath.
        private SettingRow(string labelText, string? labelTip,
            FrameworkElement control, string badgeText,
            string? badgeTip, Func<string, object?>? find,
            string defaultText = "")
        {
            _find = find ?? (key =>
                Application.Current?.TryFindResource(key));
            var grid = new Grid
            {
                MinHeight = RowHeight,
                Margin = new Thickness(0, 1, RightPadding, 1),
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(ControlWidth) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(BadgeWidth) });

            // labels wrap, never silently truncate
            // (oz dec 19 screenshot: "scroll intens..");
            // default value rides muted under the label
            // so every row shows what unset means
            Label = new TextBlock
            {
                Text = labelText,
                Style = StyleOf("MutedText"),
                TextTrimming = TextTrimming.None,
                TextWrapping = TextWrapping.Wrap,
                ToolTip = labelTip,
            };
            DefaultText = new TextBlock
            {
                Text = defaultText,
                Style = StyleOf("MutedText"),
                FontSize = 10,
                Opacity = 0.75,
                TextWrapping = TextWrapping.Wrap,
                Visibility = defaultText == ""
                    ? Visibility.Collapsed
                    : Visibility.Visible,
            };
            var labelStack = new StackPanel
            {
                VerticalAlignment =
                    VerticalAlignment.Center,
                Margin = new Thickness(0, 0, ColumnGap, 0),
            };
            labelStack.Children.Add(Label);
            labelStack.Children.Add(DefaultText);
            grid.Children.Add(labelStack);

            Control = control;
            control.VerticalAlignment =
                VerticalAlignment.Center;
            Grid.SetColumn(control, 1);
            grid.Children.Add(control);

            Badge = new TextBlock
            {
                Text = badgeText,
                Style = StyleOf("MutedText"),
                FontSize = 10,
                Margin = new Thickness(ColumnGap, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                ToolTip = badgeTip,
            };
            Grid.SetColumn(Badge, 2);
            grid.Children.Add(Badge);
            Children.Add(grid);

            ErrorText = new TextBlock
            {
                Style = StyleOf("MutedText"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, RightPadding, 4),
                Visibility = Visibility.Collapsed,
            };
            // error is words, never colour-only
            // (protanomaly); pink is decoration on top
            if (_find("Pink") is Brush pink)
                ErrorText.Foreground = pink;
            Children.Add(ErrorText);
        }

        public void ShowError(string? error)
        {
            if (string.IsNullOrEmpty(error))
            {
                ErrorText.Text = "";
                ErrorText.Visibility = Visibility.Collapsed;
            }
            else
            {
                ErrorText.Text = "error: " + error;
                ErrorText.Visibility = Visibility.Visible;
            }
        }

        // input fills the control column minus the
        // inline buttons, same line by construction
        private static Grid InputWithButtons(
            FrameworkElement input, params Button[] buttons)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            foreach (var _ in buttons)
                grid.ColumnDefinitions.Add(new ColumnDefinition
                    { Width = GridLength.Auto });
            input.VerticalAlignment = VerticalAlignment.Center;
            grid.Children.Add(input);
            for (var i = 0; i < buttons.Length; i++)
            {
                Grid.SetColumn(buttons[i], i + 1);
                grid.Children.Add(buttons[i]);
            }
            return grid;
        }

        public static (string Text, string Tip) BadgeFor(
            OptionApply apply) => apply switch
        {
            OptionApply.Live => ("live",
                "applies live, no restart"),
            OptionApply.DaemonReload => ("reload",
                "daemon reload: saved to ini, daemon " +
                "re-reads config now"),
            _ => ("restart",
                "saved to ini; restart to apply"),
        };

        private static string LabelTip(OptionDef def) =>
            def.Label + "\n[" + def.Section + "] " + def.Key +
            (def.Default != ""
                ? "\ndefault: " + def.Default : "") +
            (def.Help != "" ? "\n" + def.Help : "");

        private static bool IsTruthy(string raw)
        {
            var v = (raw ?? "").Trim().ToLowerInvariant();
            return v == "1" || v == "true" || v == "yes" ||
                   v == "on";
        }

        private static string? MatchChoice(
            OptionDef def, string raw)
        {
            foreach (var choice in def.Choices)
                if (string.Equals(choice, raw.Trim(),
                        StringComparison.OrdinalIgnoreCase))
                    return choice;
            return null;
        }

        // save(value) persists; value null = clear/unset.
        // returns a validation error or null. notify, if
        // given, mirrors row-local complaints (empty
        // secret) to the host status line.
        public static SettingRow ForOption(OptionDef def,
            string raw,
            Func<string?, Task<string?>> save,
            Func<string, object?>? find = null,
            Action<string>? notify = null)
        {
            // control is built after the shell exists for
            // styles, but the shell needs the control:
            // build with a placeholder, swap in. simpler:
            // resolve styles through the same lookup here.
            var lookup = find ?? (key =>
                Application.Current?.TryFindResource(key));
            Style? S(string key) => lookup(key) as Style;

            SettingRow row = null!;
            async Task Save(string? value) =>
                row.ShowError(await save(value));

            FrameworkElement control;
            Button? set = null, clear = null, reset = null;
            Button? stepUp = null, stepDown = null;
            Slider? slider = null;
            TextBox? input = null;
            PasswordBox? secret = null;
            switch (def.Kind)
            {
                case OptionKind.Bool:
                {
                    var check = new CheckBox
                    {
                        Style = S("DarkCheckBox"),
                        IsChecked = raw == ""
                            ? IsTruthy(def.Default)
                            : IsTruthy(raw),
                        VerticalAlignment =
                            VerticalAlignment.Center,
                        // stretches to the control column;
                        // the box itself sits at its left
                        HorizontalAlignment =
                            HorizontalAlignment.Stretch,
                    };
                    check.Checked += async (_, _) =>
                        await Save("true");
                    check.Unchecked += async (_, _) =>
                        await Save("false");
                    control = check;
                    break;
                }
                case OptionKind.Enum:
                {
                    var combo = new ComboBox
                    {
                        Style = S("DarkComboBox"),
                        HorizontalAlignment =
                            HorizontalAlignment.Stretch,
                        VerticalAlignment =
                            VerticalAlignment.Center,
                    };
                    foreach (var choice in def.Choices)
                        combo.Items.Add(choice);
                    // selection set before the handler is
                    // attached: building the row never saves
                    combo.SelectedItem =
                        MatchChoice(def, raw) ?? def.Default;
                    combo.SelectionChanged += async (_, _) =>
                    {
                        if (combo.SelectedItem is string picked)
                            await Save(picked);
                    };
                    control = combo;
                    break;
                }

                case OptionKind.Int:
                case OptionKind.Double:
                {
                    // slider + value box showing the
                    // effective value (oz dec 19: empty
                    // box meaning default is banned).
                    // range/step from the def, derived
                    // only where the def omits them.
                    bool isInt = def.Kind == OptionKind.Int;
                    double ParseOr(string v, double fb) =>
                        double.TryParse(v,
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out var x) ? x : fb;
                    var defVal = ParseOr(def.Default, 0);
                    var current = raw.Trim() == ""
                        ? defVal : ParseOr(raw, defVal);
                    var lo = def.Min ?? Math.Min(0, defVal);
                    var hi = def.Max ?? Math.Max(
                        lo + (isInt ? 100 : 1),
                        defVal == 0 ? (isInt ? 100 : 1)
                            : defVal * 2);
                    if (hi <= lo) hi = lo + 1;
                    current = Math.Max(lo,
                        Math.Min(hi, current));
                    var step = def.Step ??
                        (isInt ? 1 : (hi - lo) / 100);
                    string Fmt(double v) => isInt
                        ? Math.Round(v).ToString(
                            CultureInfo.InvariantCulture)
                        : v.ToString("0.###",
                            CultureInfo.InvariantCulture);
                    // slider travel is constrained
                    // (oz dec 26): def SliderMin/Max
                    // where declared, else capped at
                    // 300 steps so a nudge is a nudge
                    // even when validation range is
                    // 0..3600 or 1..65535. the box +
                    // spinner + arrow keys reach the
                    // full lo..hi.
                    var sLo = Math.Max(lo,
                        def.SliderMin ?? lo);
                    var sHi = Math.Min(hi,
                        def.SliderMax ?? sLo + step * 300);
                    if (sHi <= sLo) sHi = Math.Min(hi, sLo + step);
                    var effective = current;
                    double Peg(double v) =>
                        Math.Max(sLo, Math.Min(sHi, v));
                    slider = new Slider
                    {
                        Style = S("DarkSlider"),
                        Minimum = sLo,
                        Maximum = sHi,
                        Value = Peg(current),
                        TickFrequency = step,
                        SmallChange = step,
                        LargeChange = step * 10,
                        IsSnapToTickEnabled = isInt,
                        VerticalAlignment =
                            VerticalAlignment.Center,
                        ToolTip = "default " + Fmt(defVal) +
                            (sHi < hi || sLo > lo
                                ? "; slider " + Fmt(sLo) +
                                  ".." + Fmt(sHi) +
                                  ", type/step in the box " +
                                  "for " + Fmt(lo) + ".." +
                                  Fmt(hi)
                                : ""),
                    };
                    input = new TextBox
                    {
                        Style = S("DarkTextBox"),
                        Text = Fmt(current),
                        Width = 52,
                        Margin = new Thickness(6, 0, 0, 0),
                        ToolTip = "current value; " +
                            "default " + Fmt(defVal) +
                            "; range " + Fmt(lo) + ".." +
                            Fmt(hi) +
                            "; up/down steps, shift x10",
                    };
                    stepUp = new Button
                    {
                        Content = "\u25b2",
                        FontSize = 7,
                        Padding = new Thickness(2, 0, 2, 0),
                        ToolTip = "step up (shift x10)",
                    };
                    stepDown = new Button
                    {
                        Content = "\u25bc",
                        FontSize = 7,
                        Padding = new Thickness(2, 0, 2, 0),
                        ToolTip = "step down (shift x10)",
                    };
                    reset = new Button
                    {
                        Content = "\u21ba",
                        ToolTip = "reset to default " +
                            Fmt(defVal),
                    };
                    var sl = slider;
                    var box = input;
                    var suppress = false;
                    var debounce = new DispatcherTimer
                    {
                        Interval = TimeSpan
                            .FromMilliseconds(300),
                    };
                    debounce.Tick += async (_, _) =>
                    {
                        debounce.Stop();
                        await Save(Fmt(effective));
                    };
                    void SyncSlider()
                    {
                        suppress = true;
                        sl.Value = Peg(effective);
                        // value beyond slider travel:
                        // pegged thumb, slider disabled
                        // so a drag cannot jump it down
                        // into range; box/spinner own it
                        sl.IsEnabled = effective >= sLo &&
                            effective <= sHi;
                        suppress = false;
                    }
                    SyncSlider();
                    sl.ValueChanged += (_, _) =>
                    {
                        if (suppress) return;
                        effective = sl.Value;
                        box.Text = Fmt(effective);
                        debounce.Stop();
                        debounce.Start();
                    };
                    void StepBy(double delta)
                    {
                        var from = double.TryParse(box.Text,
                                NumberStyles.Float,
                                CultureInfo
                                    .InvariantCulture,
                                out var typed)
                            ? typed : effective;
                        effective = Math.Max(lo,
                            Math.Min(hi, from + delta));
                        box.Text = Fmt(effective);
                        SyncSlider();
                        debounce.Stop();
                        debounce.Start();
                    }
                    stepUp.Click += (_, _) => StepBy(step *
                        (Keyboard.Modifiers.HasFlag(
                            ModifierKeys.Shift) ? 10 : 1));
                    stepDown.Click += (_, _) => StepBy(-step *
                        (Keyboard.Modifiers.HasFlag(
                            ModifierKeys.Shift) ? 10 : 1));
                    async Task SaveBox()
                    {
                        if (!double.TryParse(box.Text,
                                NumberStyles.Float,
                                CultureInfo
                                    .InvariantCulture,
                                out var v))
                        {
                            row.ShowError(
                                "expected a number");
                            return;
                        }
                        effective = Math.Max(lo,
                            Math.Min(hi, v));
                        box.Text = Fmt(effective);
                        SyncSlider();
                        await Save(Fmt(effective));
                    }
                    box.KeyDown += async (_, e) =>
                    {
                        if (e.Key == Key.Enter)
                        {
                            e.Handled = true;
                            await SaveBox();
                        }
                        else if (e.Key == Key.Up ||
                                 e.Key == Key.Down ||
                                 e.Key == Key.PageUp ||
                                 e.Key == Key.PageDown)
                        {
                            e.Handled = true;
                            var mult = e.Key == Key.PageUp ||
                                e.Key == Key.PageDown ||
                                Keyboard.Modifiers.HasFlag(
                                    ModifierKeys.Shift)
                                ? 10 : 1;
                            var sign = e.Key == Key.Up ||
                                e.Key == Key.PageUp ? 1 : -1;
                            StepBy(sign * step * mult);
                        }
                    };
                    reset.Click += async (_, _) =>
                    {
                        effective = defVal;
                        box.Text = Fmt(defVal);
                        SyncSlider();
                        await Save(Fmt(defVal));
                    };
                    var spinner = new StackPanel
                    {
                        VerticalAlignment =
                            VerticalAlignment.Center,
                        Margin = new Thickness(2, 0, 0, 0),
                    };
                    spinner.Children.Add(stepUp);
                    spinner.Children.Add(stepDown);
                    var grid = new Grid();
                    grid.ColumnDefinitions.Add(
                        new ColumnDefinition
                        {
                            Width = new GridLength(1,
                                GridUnitType.Star),
                        });
                    grid.ColumnDefinitions.Add(
                        new ColumnDefinition
                        { Width = GridLength.Auto });
                    grid.ColumnDefinitions.Add(
                        new ColumnDefinition
                        { Width = GridLength.Auto });
                    grid.ColumnDefinitions.Add(
                        new ColumnDefinition
                        { Width = GridLength.Auto });
                    grid.Children.Add(sl);
                    Grid.SetColumn(box, 1);
                    grid.Children.Add(box);
                    Grid.SetColumn(spinner, 2);
                    grid.Children.Add(spinner);
                    Grid.SetColumn(reset, 3);
                    grid.Children.Add(reset);
                    control = grid;
                    break;
                }
                case OptionKind.Secret:
                {
                    secret = new PasswordBox
                    {
                        Style = S("DarkPasswordBox"),
                        ToolTip = raw != ""
                            ? "set (hidden). type to replace."
                            : "not set. type to set.",
                    };
                    var box = secret;
                    set = new Button
                    {
                        Content = raw != "" ? "replace" : "set",
                    };
                    clear = new Button { Content = "clear" };
                    set.Click += async (_, _) =>
                    {
                        if (box.Password == "")
                        {
                            row.ShowError(
                                "empty, nothing saved");
                            notify?.Invoke(def.Label +
                                ": empty, nothing saved");
                            return;
                        }
                        var error = await save(box.Password);
                        row.ShowError(error);
                        if (error == null) box.Clear();
                    };
                    secret.KeyDown += async (_, e) =>
                    {
                        if (e.Key != Key.Enter) return;
                        e.Handled = true;
                        set.RaiseEvent(new RoutedEventArgs(
                            Button.ClickEvent));
                    };
                    clear.Click += async (_, _) =>
                        await Save(null);
                    control = InputWithButtons(secret,
                        set, clear);
                    break;
                }
                default:
                {
                    input = new TextBox
                    {
                        Style = S("DarkTextBox"),
                        // effective value, never empty-
                        // meaning-default (oz dec 19)
                        Text = raw != "" ? raw : def.Default,
                        ToolTip = def.Default != ""
                            ? "default: " + def.Default
                            : "no default",
                    };
                    var box = input;
                    set = new Button { Content = "set" };
                    async Task SaveText() =>
                        await Save(box.Text.Trim());
                    input.KeyDown += async (_, e) =>
                    {
                        if (e.Key != Key.Enter) return;
                        e.Handled = true;
                        await SaveText();
                    };
                    set.Click += async (_, _) =>
                        await SaveText();
                    if (def.Default != "")
                    {
                        reset = new Button
                        {
                            Content = "\u21ba",
                            ToolTip = "reset to default " +
                                def.Default,
                        };
                        var rbox = input;
                        reset.Click += async (_, _) =>
                        {
                            rbox.Text = def.Default;
                            await Save(def.Default);
                        };
                        control = InputWithButtons(input,
                            set, reset);
                    }
                    else
                        control = InputWithButtons(input,
                            set);
                    break;
                }
            }

            var (badgeText, badgeTip) = BadgeFor(def.Apply);
            row = new SettingRow(def.Label, LabelTip(def),
                control, badgeText, badgeTip, lookup,
                def.Default != ""
                    ? "default " + def.Default : "");
            // inline buttons get the row's chip styling
            // (built bare above so the shell could own
            // resource lookup)
            foreach (var button in
                     new[] { set, clear, reset,
                         stepUp, stepDown })
            {
                if (button == null) continue;
                button.Style = row.StyleOf("ChipButton");
                button.Padding = new Thickness(6, 3, 6, 3);
                button.Margin = new Thickness(6, 0, 0, 0);
                button.VerticalAlignment =
                    VerticalAlignment.Center;
            }
            // spinner halves stay tiny after the
            // chip pass above
            foreach (var button in
                     new[] { stepUp, stepDown })
            {
                if (button == null) continue;
                button.Padding = new Thickness(3, 0, 3, 0);
                button.Margin = new Thickness(0);
                button.MinHeight = 13;
            }
            row.StepUpButton = stepUp;
            row.StepDownButton = stepDown;
            row.SetButton = set;
            row.ClearButton = clear;
            row.ResetButton = reset;
            row.ValueSlider = slider;
            row.InputBox = input;
            row.SecretBox = secret;
            return row;
        }

        // pattern add-new row (policy.* etc): same
        // one-line grid, badge column reserved empty so
        // the control column lines up with real rows.
        // add(name, value) returns an error or null.
        public static SettingRow PatternAdd(OptionDef def,
            string prefix,
            Func<string, string, Task<string?>> add,
            Func<string, object?>? find = null)
        {
            var lookup = find ?? (key =>
                Application.Current?.TryFindResource(key));
            Style? S(string key) => lookup(key) as Style;

            var nameBox = new TextBox
            {
                Style = S("DarkTextBox"),
                ToolTip = "name after " + prefix +
                    " (e.g. hub.lifecycle)",
            };
            var valueBox = new TextBox
            {
                Style = S("DarkTextBox"),
                Margin = new Thickness(6, 0, 0, 0),
                ToolTip = def.Default,
            };
            var addButton = new Button { Content = "add" };
            var control = new Grid();
            control.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            control.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            control.ColumnDefinitions.Add(new ColumnDefinition
                { Width = GridLength.Auto });
            nameBox.VerticalAlignment =
                VerticalAlignment.Center;
            valueBox.VerticalAlignment =
                VerticalAlignment.Center;
            Grid.SetColumn(valueBox, 1);
            Grid.SetColumn(addButton, 2);
            control.Children.Add(nameBox);
            control.Children.Add(valueBox);
            control.Children.Add(addButton);

            var row = new SettingRow(def.Label + " (add)",
                def.Label + " (add)\n[" + def.Section +
                "] " + def.Key +
                (def.Help != "" ? "\n" + def.Help : ""),
                control, "", null, lookup);
            addButton.Style = row.StyleOf("ChipButton");
            addButton.Padding = new Thickness(6, 3, 6, 3);
            addButton.Margin = new Thickness(6, 0, 0, 0);
            addButton.VerticalAlignment =
                VerticalAlignment.Center;
            row.SetButton = addButton;
            row.InputBox = nameBox;
            addButton.Click += async (_, _) =>
            {
                var name = nameBox.Text.Trim();
                var value = valueBox.Text.Trim();
                if (name == "" || value == "")
                {
                    row.ShowError(
                        "name and value both needed");
                    return;
                }
                row.ShowError(await add(name, value));
            };
            return row;
        }
    }
}
