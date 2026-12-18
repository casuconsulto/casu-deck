using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Laplaya.Core;
using LaplayaWpf.Services;

namespace LaplayaWpf.Windows
{
    // dynamic renderer for dialogue fields (text / choice
    // radios / yes-no-other), shared by approval+dialogue
    // cards and agent view field blocks. the agent builds the
    // interface it needs; this renders exactly the schema --
    // declarative only, text is text, never links or code.
    public sealed class FieldControls
    {
        public StackPanel Root { get; } = new StackPanel();

        private readonly List<FieldUi> _fields = new List<FieldUi>();
        private readonly Action _onChanged;
        private readonly Action<string>? _decisionPicked;
        // other-text keyboard focus in/out (approval timer
        // pause while oz is mid-decision, oz dec 16 2026)
        public event Action<bool>? OtherFocusChanged;
        private readonly IReadOnlyList<KeybindDef>? _binds;

        private abstract class FieldUi
        {
            public DialogueField Field = new DialogueField();
            public abstract FieldAnswer? Collect();
            public abstract void Restore(FieldAnswer answer);
        }

        private sealed class TextUi : FieldUi
        {
            public TextBox Box = new TextBox();
            public override FieldAnswer? Collect() =>
                FieldAnswer.OfValue(Box.Text);
            public override void Restore(FieldAnswer a) =>
                Box.Text = a.Value ?? "";
        }

        private sealed class ChoiceUi : FieldUi
        {
            public readonly List<RadioButton> Radios =
                new List<RadioButton>();
            public override FieldAnswer? Collect()
            {
                foreach (var r in Radios)
                    if (r.IsChecked == true)
                        return FieldAnswer.OfValue(r.Tag as string);
                return null;
            }
            public override void Restore(FieldAnswer a)
            {
                foreach (var r in Radios)
                    r.IsChecked = (r.Tag as string) == a.Value;
            }
        }

        private sealed class YesNoOtherUi : FieldUi
        {
            public string Decision = "";
            // fail closed: other defaults to no-instead, same
            // as the daemon when the toggle is missing
            public string OtherKind = Dialogue.OtherNoInstead;
            public Button YesBtn = new Button();
            public Button NoBtn = new Button();
            public Button OtherBtn = new Button();
            public Button YesAndBtn = new Button();
            public Button NoInsteadBtn = new Button();
            public StackPanel OtherPanel = new StackPanel();
            public TextBox OtherBox = new TextBox();

            public override FieldAnswer? Collect() =>
                Decision == ""
                    ? null
                    : FieldAnswer.YesNoOther(Decision, OtherKind,
                        OtherBox.Text);

            public override void Restore(FieldAnswer a)
            {
                Decision = a.Decision ?? "";
                if (a.OtherKind == Dialogue.OtherYesAnd ||
                    a.OtherKind == Dialogue.OtherNoInstead)
                    OtherKind = a.OtherKind;
                OtherBox.Text = a.Text ?? "";
                Refresh();
            }

            public void Refresh()
            {
                SetSelected(YesBtn, Decision == Dialogue.DecisionYes);
                SetSelected(NoBtn, Decision == Dialogue.DecisionNo);
                SetSelected(OtherBtn,
                    Decision == Dialogue.DecisionOther);
                SetSelected(YesAndBtn,
                    OtherKind == Dialogue.OtherYesAnd);
                SetSelected(NoInsteadBtn,
                    OtherKind == Dialogue.OtherNoInstead);
                OtherPanel.Visibility =
                    Decision == Dialogue.DecisionOther
                        ? Visibility.Visible
                        : Visibility.Collapsed;
            }

            private static void SetSelected(Button btn, bool on)
            {
                btn.Style = (Style)btn.FindResource(
                    on ? "PrimaryButton" : "ChipButton");
            }
        }

        // bigDecision: approval-card sized yes/no/other.
        // decisionPicked fires on a user click of yes/no/other
        // (not on Restore/SetDecision) so approval cards can
        // submit yes/no immediately.
        public FieldControls(IReadOnlyList<DialogueField> fields,
            Action onChanged, bool bigDecision = false,
            Action<string>? decisionPicked = null,
            IReadOnlyList<KeybindDef>? binds = null)
        {
            _onChanged = onChanged;
            _decisionPicked = decisionPicked;
            _binds = binds;
            foreach (var field in fields)
            {
                var ui = Build(field, bigDecision);
                _fields.Add(ui);
            }
        }

        public Dictionary<string, FieldAnswer> Collect()
        {
            var answers = new Dictionary<string, FieldAnswer>();
            foreach (var ui in _fields)
            {
                var answer = ui.Collect();
                if (answer != null) answers[ui.Field.Id] = answer;
            }
            return answers;
        }

        public void Restore(
            IReadOnlyDictionary<string, FieldAnswer>? answers)
        {
            if (answers == null) return;
            foreach (var ui in _fields)
                if (answers.TryGetValue(ui.Field.Id, out var a))
                    ui.Restore(a);
        }

        // in-card y/n keys + keybind other-focus: act on the
        // first yes-no-other field. false = none on this card.
        public bool SetDecision(string decision, bool focusOther)
        {
            foreach (var ui in _fields)
            {
                if (ui is YesNoOtherUi yno)
                {
                    yno.Decision = decision;
                    yno.Refresh();
                    _onChanged();
                    if (focusOther ||
                        decision == Dialogue.DecisionOther)
                    {
                        yno.OtherBox.Focus();
                        yno.OtherBox.CaretIndex =
                            yno.OtherBox.Text.Length;
                    }
                    return true;
                }
            }
            return false;
        }

        public bool FocusOther()
        {
            foreach (var ui in _fields)
            {
                if (ui is YesNoOtherUi yno)
                {
                    if (yno.Decision != Dialogue.DecisionOther)
                    {
                        yno.Decision = Dialogue.DecisionOther;
                        yno.Refresh();
                        _onChanged();
                    }
                    yno.OtherBox.Focus();
                    yno.OtherBox.CaretIndex = yno.OtherBox.Text.Length;
                    return true;
                }
            }
            // no yes-no-other: focus the first text box instead
            foreach (var ui in _fields)
            {
                if (ui is TextUi text)
                {
                    text.Box.Focus();
                    text.Box.CaretIndex = text.Box.Text.Length;
                    return true;
                }
            }
            return false;
        }

        // focus preservation across surface re-renders
        // (immediate-mode updates must not steal the caret
        // out of a field oz is typing in)
        public (string? FieldId, int Caret) CaptureFocus()
        {
            foreach (var ui in _fields)
            {
                if (ui is TextUi text && text.Box.IsKeyboardFocused)
                    return (ui.Field.Id, text.Box.CaretIndex);
                if (ui is YesNoOtherUi yno &&
                    yno.OtherBox.IsKeyboardFocused)
                    return (ui.Field.Id, yno.OtherBox.CaretIndex);
            }
            return (null, 0);
        }

        public bool RestoreFocus(string? fieldId, int caret)
        {
            if (fieldId == null) return false;
            foreach (var ui in _fields)
            {
                if (ui.Field.Id != fieldId) continue;
                TextBox? box = ui is TextUi text ? text.Box
                    : ui is YesNoOtherUi yno ? yno.OtherBox
                    : null;
                if (box == null) return false;
                box.Focus();
                box.CaretIndex = Math.Min(caret, box.Text.Length);
                return true;
            }
            return false;
        }

        private FieldUi Build(DialogueField field, bool bigDecision)
        {
            var panel = new StackPanel
            {
                Margin = new Thickness(0, 0, 0, 12),
            };
            panel.Children.Add(Label(field));
            FieldUi ui;
            switch (field.Type)
            {
                case DialogueField.Choice:
                    ui = BuildChoice(field, panel);
                    break;
                case DialogueField.YesNoOther:
                    ui = BuildYesNoOther(field, panel, bigDecision);
                    break;
                default:
                    ui = BuildText(field, panel);
                    break;
            }
            ui.Field = field;
            Root.Children.Add(panel);
            return ui;
        }

        private TextBlock Label(DialogueField field)
        {
            var text = field.Label != "" ? field.Label : field.Id;
            if (field.Required) text += " *";
            return new TextBlock
            {
                Text = text,
                Style = (Style)Root.FindResource("BaseText"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 5),
            };
        }

        private TextUi BuildText(DialogueField field, StackPanel panel)
        {
            var box = new TextBox
            {
                Style = (Style)Root.FindResource("DarkTextBox"),
                AcceptsReturn = field.Multiline,
                TextWrapping = field.Multiline
                    ? TextWrapping.Wrap
                    : TextWrapping.NoWrap,
            };
            if (field.Multiline)
            {
                box.Height = 76;
                box.VerticalContentAlignment = VerticalAlignment.Top;
                box.VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto;
            }
            box.TextChanged += (_, _) => _onChanged();

            if (field.Placeholder != "")
            {
                // watermark overlay: placeholder is a hint,
                // never a submittable value
                var hint = new TextBlock
                {
                    Text = field.Placeholder,
                    Style = (Style)Root.FindResource("MutedText"),
                    FontSize = 12,
                    Margin = field.Multiline
                        ? new Thickness(10, 6, 0, 0)
                        : new Thickness(10, 0, 0, 0),
                    IsHitTestVisible = false,
                    VerticalAlignment = field.Multiline
                        ? VerticalAlignment.Top
                        : VerticalAlignment.Center,
                };
                var grid = new Grid();
                grid.Children.Add(box);
                grid.Children.Add(hint);
                box.TextChanged += (_, _) =>
                    hint.Visibility = box.Text == ""
                        ? Visibility.Visible
                        : Visibility.Collapsed;
                panel.Children.Add(grid);
            }
            else
            {
                panel.Children.Add(box);
            }
            return new TextUi { Box = box };
        }

        private ChoiceUi BuildChoice(DialogueField field,
            StackPanel panel)
        {
            var ui = new ChoiceUi();
            var group = "choice-" + field.Id + "-" +
                Guid.NewGuid().ToString("N");
            foreach (var option in field.Options)
            {
                var radio = new RadioButton
                {
                    Content = option,
                    Tag = option,
                    GroupName = group,
                    FontFamily = (FontFamily)Root.FindResource("FontMono"),
                    FontSize = 12,
                    Foreground = (Brush)Root.FindResource("Ink"),
                    Margin = new Thickness(2, 2, 0, 2),
                    Cursor = System.Windows.Input.Cursors.Hand,
                };
                radio.Checked += (_, _) => _onChanged();
                ui.Radios.Add(radio);
                panel.Children.Add(radio);
            }
            return ui;
        }

        private YesNoOtherUi BuildYesNoOther(DialogueField field,
            StackPanel panel, bool big)
        {
            var ui = new YesNoOtherUi();
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
            };
            ui.YesBtn = DecisionButton("yes", big);
            ui.NoBtn = DecisionButton("no", big);
            ui.OtherBtn = DecisionButton("other…", big);
            // hover: label left, registry shortcut right
            ShortcutTooltip.Apply(ui.YesBtn, "approve",
                "approve-top", _binds);
            ShortcutTooltip.Apply(ui.NoBtn, "veto",
                "veto-top", _binds);
            ShortcutTooltip.Apply(ui.OtherBtn,
                "other: yes-and / no-instead",
                "other-focus-top", _binds);
            ui.YesBtn.Click += (_, _) => Pick(ui, Dialogue.DecisionYes);
            ui.NoBtn.Click += (_, _) => Pick(ui, Dialogue.DecisionNo);
            ui.OtherBtn.Click += (_, _) =>
                Pick(ui, Dialogue.DecisionOther);
            row.Children.Add(ui.YesBtn);
            row.Children.Add(ui.NoBtn);
            row.Children.Add(ui.OtherBtn);
            panel.Children.Add(row);

            ui.YesAndBtn = DecisionButton("yes, and:", false);
            ui.NoInsteadBtn = DecisionButton("no, instead:", false);
            ui.YesAndBtn.Click += (_, _) =>
            {
                ui.OtherKind = Dialogue.OtherYesAnd;
                ui.Refresh();
                _onChanged();
                ui.OtherBox.Focus();
            };
            ui.NoInsteadBtn.Click += (_, _) =>
            {
                ui.OtherKind = Dialogue.OtherNoInstead;
                ui.Refresh();
                _onChanged();
                ui.OtherBox.Focus();
            };
            var toggleRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 8, 0, 6),
            };
            toggleRow.Children.Add(ui.YesAndBtn);
            toggleRow.Children.Add(ui.NoInsteadBtn);
            ui.OtherPanel.Children.Add(toggleRow);

            ui.OtherBox = new TextBox
            {
                Style = (Style)Root.FindResource("DarkTextBox"),
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 64,
                VerticalContentAlignment = VerticalAlignment.Top,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            };
            ui.OtherBox.TextChanged += (_, _) => _onChanged();
            ui.OtherBox.GotKeyboardFocus += (_, _) =>
                OtherFocusChanged?.Invoke(true);
            ui.OtherBox.LostKeyboardFocus += (_, _) =>
                OtherFocusChanged?.Invoke(false);
            ui.OtherPanel.Children.Add(ui.OtherBox);
            panel.Children.Add(ui.OtherPanel);
            ui.Refresh();
            return ui;
        }

        private void Pick(YesNoOtherUi ui, string decision)
        {
            ui.Decision = decision;
            ui.Refresh();
            _onChanged();
            if (decision == Dialogue.DecisionOther)
            {
                ui.OtherBox.Focus();
                ui.OtherBox.CaretIndex = ui.OtherBox.Text.Length;
            }
            _decisionPicked?.Invoke(decision);
        }

        private Button DecisionButton(string label, bool big)
        {
            var btn = new Button
            {
                Content = label,
                Style = (Style)Root.FindResource("ChipButton"),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = System.Windows.Input.Cursors.Hand,
            };
            if (big)
            {
                btn.FontSize = 16;
                btn.FontWeight = FontWeights.Bold;
                btn.Padding = new Thickness(26, 10, 26, 10);
                btn.MinWidth = 104;
            }
            return btn;
        }

        // plain selectable text (card body, view text blocks):
        // verbatim, copyable, never a link
        public static TextBox MakeReadOnlyText(string text,
            bool muted = false, double fontSize = 12)
        {
            return new TextBox
            {
                Text = text,
                IsReadOnly = true,
                IsReadOnlyCaretVisible = false,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = (Brush)Application.Current.Resources[
                    muted ? "Muted" : "Ink"],
                FontFamily = (FontFamily)Application.Current
                    .Resources["FontMono"],
                FontSize = fontSize,
                TextWrapping = TextWrapping.Wrap,
                SelectionBrush = (Brush)Application.Current
                    .Resources["Selection"],
                SelectionTextBrush = (Brush)Application.Current
                    .Resources["SelectionInk"],
                Padding = new Thickness(0),
            };
        }
    }
}
