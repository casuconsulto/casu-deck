using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Laplaya.Core;
using System.Text.Json;
using CasuDeck.Contracts;

namespace CasuDeck.LaApprovals
{
    // one mcp approval/dialogue card (oz dec 14 2026,
    // docs/mcp-dialogues.md). topmost, alt-draggable.
    // close/esc/cancel = snooze, never an answer: the card
    // returns in ~30s while still pending; only an answer or
    // the daemon-side timeout resolves it. approval yes/no
    // submit immediately; other carries text as yes-and
    // (approve with an addition) or no-instead (deny with a
    // counter-instruction). keys: y/n/o when not typing,
    // ctrl+enter submit, esc snooze.
    // la.approvals module (dec 20 2026 extraction):
    // loose xaml + host seam (contracts v5); field
    // controls are the shell's one renderer.
    public partial class DialogueWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly PendingDialogue _dialogue;
        private readonly IApprovalFieldControls _fields;
        private readonly DispatcherTimer _countdown;
        private bool _resolved;   // answered or daemon-dropped
        private bool _sending;
        private bool _snoozeFired;

        public string DialogueId => _dialogue.Id;
        public PendingDialogue Pending => _dialogue;

        // answered ok (id); snoozed with draft answers
        // (json) to restore when the card returns
        public event Action<string>? Answered;
        public event Action<string, string>? Snoozed;

        // live draft for the generation snapshot
        // (in-memory handoff only, never persisted)
        public string DraftJson => _fields.CollectJson();

        public DialogueWindow(PendingDialogue dialogue, int queueCount,
            IModuleHostContext host,
            string? draftJson = null,
            Action<bool>? pauseChanged = null)
        {
            LoadLooseXaml();
            host.AttachWindowDrag(this);
            _host = host;
            _dialogue = dialogue;
            Title = dialogue.DisplayTitle;
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed)
                {
                    try { DragMove(); }
                    catch (InvalidOperationException) { }
                }
            };

            KindText.Text = dialogue.IsApproval
                ? "mcp approval"
                : dialogue.Kind == PendingDialogue.KindDialogue
                ? "mcp dialogue"
                : "mcp " + dialogue.Kind;
            TitleText.Text = dialogue.DisplayTitle;
            var origin = dialogue.Origin != "" ? dialogue.Origin : "mcp";
            OriginText.Text = "from " + origin +
                (dialogue.Cmd != "" ? " · " + dialogue.Cmd : "") +
                (dialogue.ApprovalClass != ""
                    ? " · " + dialogue.ApprovalClass : "") +
                (dialogue.Policy != ""
                    ? " · policy " + dialogue.Policy : "") +
                (dialogue.IsVeto
                    ? " · silence auto-approves"
                    : " · nothing runs until you answer");
            if (!dialogue.IsApproval)
                OriginText.Text = "from " + origin +
                    " · answers go back to the agent";
            BodyHost.Content = _host.MakeReadOnlyText(
                dialogue.DisplayBody);
            if (dialogue.ArgsJson != "" && dialogue.ArgsJson != "{}")
            {
                ArgsHost.Content = _host.MakeReadOnlyText(
                    "args: " + dialogue.ArgsJson, muted: true,
                    fontSize: 11);
            }
            else
            {
                ArgsHost.Visibility = Visibility.Collapsed;
            }
            HintText.Text = dialogue.IsApproval
                ? "y / n answer · o other · esc snooze"
                : "ctrl+enter submit · esc snooze";
            SubmitBtn.Content = dialogue.IsApproval ? "answer" : "submit";

            // approval with no daemon-synthesized field: render
            // the big buttons anyway under the reserved key
            var renderFields = dialogue.Fields;
            if (dialogue.IsApproval && dialogue.DecisionField == null)
            {
                renderFields = new List<DialogueField>
                {
                    new DialogueField
                    {
                        Id = Dialogue.ApprovalAnswerKey,
                        Label = "proceed?",
                        Type = DialogueField.YesNoOther,
                        Required = true,
                    },
                };
            }
            host.ApplyShortcutTooltipText(SubmitBtn,
                "send answer", "ctrl+enter");
            _fields = host.CreateFieldControls(
                renderFields,
                RefreshSubmitState,
                bigDecision: dialogue.IsApproval,
                decisionPicked: decision =>
                {
                    // approval yes/no are the whole answer:
                    // submit now (validation still gates extra
                    // required fields). other waits for its text.
                    if (_dialogue.IsApproval &&
                        decision != Dialogue.DecisionOther)
                        _ = SubmitAsync();
                });
            if (pauseChanged != null && dialogue.IsApproval)
                _fields.OtherFocusChanged += pauseChanged;
            FieldsHost.Content = _fields.Root;
            _fields.RestoreJson(draftJson);
            UpdateQueue(queueCount);
            RefreshSubmitState();

            _countdown = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250),
            };
            _countdown.Tick += (_, _) => UpdateCountdown();
            _countdown.Start();
            UpdateCountdown();
            Closed += (_, _) =>
            {
                _countdown.Stop();
                _fields.Dispose();
            };
            Closing += OnClosing;
            PreviewKeyDown += OnPreviewKeyDown;
        }

        public void UpdateQueue(int pendingCount)
        {
            QueueText.Text = pendingCount > 1
                ? pendingCount + " pending"
                : "";
        }

        // ctrl+alt+win+u: bring the card up, other text focused
        public void FocusOther()
        {
            if (!IsVisible) Show();
            Activate();
            _fields.FocusOther();
        }

        // daemon dropped it (timeout / answered elsewhere):
        // close without snoozing or answering
        public void CloseResolved()
        {
            _resolved = true;
            Close();
        }

        private void UpdateCountdown()
        {
            var text = _dialogue.IsApproval
                ? Dialogue.FormatApprovalCountdown(
                    _dialogue, DateTimeOffset.Now)
                : Dialogue.FormatCountdown(
                    _dialogue.ExpiresAt, DateTimeOffset.Now);
            CountdownText.Text = text;
            CountdownText.Foreground =
                text == "expired" || text.StartsWith("auto-approv")
                ? (Brush)FindResource("Pink")
                : (Brush)FindResource("Muted");
        }

        private Dictionary<string, FieldAnswer> Collect() =>
            JsonSerializer.Deserialize<Dictionary<string,
                FieldAnswer>>(_fields.CollectJson()) ??
            new Dictionary<string, FieldAnswer>();

        private void RefreshSubmitState()
        {
            if (_sending) return;
            var errors = Dialogue.ValidateAnswers(_dialogue,
                Collect());
            SubmitBtn.IsEnabled = errors.Count == 0;
            if (errors.Count == 0) HideError();
        }

        private void ShowError(string message)
        {
            ErrorText.Text = message;
            ErrorText.Visibility = Visibility.Visible;
        }

        private void HideError()
        {
            ErrorText.Text = "";
            ErrorText.Visibility = Visibility.Collapsed;
        }

        private async Task SubmitAsync()
        {
            if (_sending || _resolved) return;
            var answers = Collect();
            var errors = Dialogue.ValidateAnswers(_dialogue, answers);
            if (errors.Count > 0)
            {
                ShowError(string.Join("; ", errors));
                RefreshSubmitState();
                return;
            }
            _sending = true;
            SubmitBtn.IsEnabled = false;
            HideError();
            try
            {
                var args = Dialogue.BuildAnswerArgs(
                    _dialogue, answers, via: "wpf");
                // no daemon respawn from a card: if it died, the
                // dialogue died with it; surface that instead
                var error = await _host
                    .SendDaemonVerbAsync(
                        Dialogue.AnswerVerb,
                        args.ToJsonString());
                if (error != "")
                {
                    ShowError(error);
                    _sending = false;
                    RefreshSubmitState();
                    return;
                }
                _host.Log("mcp " + _dialogue.Kind +
                    " answered: " + _dialogue.DisplayTitle +
                    " (" + _dialogue.Id + ") via wpf");
                _resolved = true;
                Answered?.Invoke(_dialogue.Id);
                Close();
            }
            catch (Exception ex)
            {
                _host.LogError("dialogue answer", ex);
                ShowError(ex.Message);
                _sending = false;
                RefreshSubmitState();
            }
        }

        private void Snooze()
        {
            if (_resolved || _snoozeFired) return;
            _snoozeFired = true;
            Snoozed?.Invoke(_dialogue.Id, _fields.CollectJson());
            Close();
        }

        private void OnClosing(object? sender,
            System.ComponentModel.CancelEventArgs e)
        {
            // alt+f4 / any close that is not an answer = snooze
            if (!_resolved && !_snoozeFired)
            {
                _snoozeFired = true;
                Snoozed?.Invoke(_dialogue.Id, _fields.CollectJson());
            }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            if (ctrl && e.Key == Key.Enter)
            {
                _ = SubmitAsync();
                e.Handled = true;
                return;
            }
            if (e.Key == Key.Escape)
            {
                Snooze();
                e.Handled = true;
                return;
            }
            // y/n/o only when not typing and no modifiers held
            if (Keyboard.Modifiers != ModifierKeys.None) return;
            if (Keyboard.FocusedElement is TextBox) return;
            switch (e.Key)
            {
                case Key.Y:
                    if (_fields.SetDecision(Dialogue.DecisionYes,
                            focusOther: false) &&
                        _dialogue.IsApproval)
                        _ = SubmitAsync();
                    e.Handled = true;
                    break;
                case Key.N:
                    if (_fields.SetDecision(Dialogue.DecisionNo,
                            focusOther: false) &&
                        _dialogue.IsApproval)
                        _ = SubmitAsync();
                    e.Handled = true;
                    break;
                case Key.O:
                    _fields.FocusOther();
                    e.Handled = true;
                    break;
            }
        }

        // drain: no snooze, no answer -- the next
        // generation re-presents from the daemon
        // feed + snapshot draft. real close even
        // if never shown (la.irc zombie lesson).
        public void DrainWindow()
        {
            _resolved = true;
            _countdown.Stop();
            _fields.Dispose();
            try { Close(); } catch { }
        }

        private void SnoozeBtn_Click(object sender, RoutedEventArgs e) =>
            Snooze();

        private void SubmitBtn_Click(object sender, RoutedEventArgs e) =>
            _ = SubmitAsync();
    }
}
