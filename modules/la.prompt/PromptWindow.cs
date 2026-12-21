using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Controls;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPrompt
{
    // freeform prompt element (oz dec 15 2026 ~17:01 cst):
    // double-alt opens it, field autofocused with caret,
    // type anything, ctrl+enter dispatches. layout,
    // functions, and couplings come from
    // hub-prompt.manifest.json through the manifest
    // renderer, hot-reloaded on edit with state
    // preserved by object id. dispatch
    // (docs/prompt-harness.md, oz go dec 16 2026):
    // stateless cold dispatch to 343-harness via the
    // api host; states idle -> sending (elapsed) ->
    // answered / failed (error kind verbatim) in the
    // panel below the manifest surface; cancel aborts
    // and logs cancelled. prompt text is retained
    // after dispatch for edit + re-dispatch. the reply
    // is titled harness agent · <model>, never tacitus.
    // la.prompt module (dec 20 2026 extraction,
    // sequence after la.palette): loose xaml + host
    // seam (contracts v7). the shell lends the
    // resolved config snapshot (no secrets), the
    // manifest slot snapshot + change subscription
    // (file watching/last-good shell-side), harness
    // dispatch (bootstrap/auth/http/history append
    // shell-side, provenance + title computed there),
    // window registration/pin chrome, transient focus
    // with caret preserved, window drag, vim shell,
    // and command dispatch for manifest functions
    // that are not prompt-local. the module owns this
    // window, the renderer, the composer (plain/
    // readline/vim), and the carry-context history
    // presentation. no guide/voice surface exists on
    // this window today, so no seam is invented for
    // one.
    public partial class PromptWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly Action _stateChanged;
        private PromptManifestSnapshot _manifest;
        private IDisposable? _manifestSub;
        private readonly VimEditor _vim = new VimEditor();
        private readonly ReadlineEditor _readline =
            new ReadlineEditor();
        private readonly DoubleTap _ctrlATap =
            new DoubleTap();
        private TextBox? _wiredBox;
        private ManifestView? _view;
        private bool _sized;
        // lifecycle guard (oz dec 16 2026 16:39 cst):
        // deactivated-dismiss raced closing (Close() inside
        // InternalClose threw) and the opening transient.
        private readonly TransientLifecycle _lifecycle =
            new TransientLifecycle();
        private bool _focusLogged;
        private bool _sending;
        private CancellationTokenSource? _cancel;
        private readonly Stopwatch _elapsed = new Stopwatch();
        private readonly DispatcherTimer _timer;
        private string _phase = "";
        private string? _lastPrompt;
        private string? _lastReply;
        private string _replyTitle = "";
        private string _provenance = "";
        private bool _everShown;
        private bool _drained;

        public PromptWindow(IModuleHostContext host,
            Action stateChanged)
        {
            _host = host;
            _stateChanged = stateChanged;
            _manifest = host.GetPromptManifest();
            LoadLooseXaml();
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250),
            };
            _timer.Tick += (_, _) => ShowSending();
            _host.AttachWindowDrag(this);
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    // vim owns esc (oz dec 17 14:33
                    // cst): insert/visual/command ->
                    // normal, pending -> cancel, clean
                    // normal -> Close action. no focus
                    // check: focus can sit on the
                    // window while the caret shows in
                    // the box, and that esc closed the
                    // window out of insert mode.
                    if (!_sending &&
                        EditorModeNow() == EditorMode.Vim &&
                        _wiredBox != null)
                    {
                        e.Handled = true;
                        ApplyVim(_vim.Feed("esc",
                            BoxState(_wiredBox)),
                            _wiredBox);
                        return;
                    }
                    e.Handled = true;
                    // esc during sending cancels the
                    // dispatch; otherwise it closes
                    if (_sending) _cancel?.Cancel();
                    else TryClose();
                }
            };
            _manifestSub =
                _host.SubscribePromptManifest(
                    OnManifestChanged);
            Closing += (_, _) => _lifecycle.MarkClosing();
            Closed += (_, _) =>
            {
                _lifecycle.MarkClosed();
                _manifestSub?.Dispose();
                _manifestSub = null;
                _timer.Stop();
                if (_sending) _cancel?.Cancel();
                _view?.CaptureState();
                _stateChanged();
            };
            Loaded += (_, _) =>
            {
                _everShown = true;
                _lifecycle.MarkShown(
                    DateTimeOffset.Now);
            };
            Render();
            CarryToggle.IsChecked = _host
                .GetPromptConfig()
                .CarryContextDefault;
            ShowIdle();
            // autofocus after activation settles -- focus set
            // on Loaded alone looked focused (green border)
            // with no caret (oz dec 16 2026)
            // geometry rides restart restore;
            // persist debounced module-side
            LocationChanged += (_, _) =>
                _stateChanged();
            SizeChanged += (_, _) =>
                _stateChanged();
            Loaded += (_, _) => FocusPrompt();
            ContentRendered += (_, _) => FocusPrompt();
            Activated += (_, _) =>
            {
                _lifecycle.MarkActivated();
                FocusPrompt();
            };
            // transient surface (oz dec 16): clicking
            // outside dismisses; deactivation is the signal,
            // the dismissing click itself is not eaten.
            // child owned windows keep it alive. a dispatch
            // in flight holds the window: click-outside
            // must not orphan the reply.
            Deactivated += (_, _) =>
            {
                if (_drained) return;
                // only a settled window that actually held
                // foreground can be click-outside dismissed:
                // never during closing (Close() inside
                // InternalClose throws -- oz dec 16 16:39),
                // never inside the opening grace (a failed
                // first activation must not race-close it
                // before TransientFocus retries land), never
                // while a dispatch is in flight.
                if (_lifecycle.ShouldDismissOnDeactivate(
                        DateTimeOffset.Now,
                        OwnedWindows.Count,
                        holdOpen: _sending))
                    TryClose();
            };
        }

        // idempotent close; toggle/esc/close-surface all
        // route here so a closing instance is never
        // Close()d or reshown -- next open is fresh.
        public bool TryClose()
        {
            if (!_lifecycle.TryBeginClose()) return false;
            // draft survives dismiss (esc/toggle/click-
            // outside): capture text+selection into the
            // manifest state store before close, fresh
            // instance restores it on reopen (oz dec 16
            // 20:51 cst accidental-dismiss case)
            _view?.CaptureState();
            Close();
            _stateChanged();
            return true;
        }

        public void FocusPrompt()
        {
            if (_drained || !_lifecycle.CanShow)
                return;
            // log focus state once per open (oz dec 16
            // 16:40: first open autofocused, reopen did
            // not -- the log must show which)
            bool log = !_focusLogged;
            _focusLogged = true;
            _host.FocusTransientWindow(this,
                _view?.FirstFieldBox, "prompt", log,
                preserveCaret: true);
        }

        private void OnManifestChanged(
            PromptManifestSnapshot snapshot)
        {
            // watcher thread -> ui thread; invalid edit
            // keeps last good rendered and shows the
            // banner, valid edit swaps whole with state
            // carried by object id
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_drained) return;
                _manifest = snapshot;
                if (snapshot.Ok) Render();
                ShowError(snapshot.LastError);
            }));
        }

        private void Render()
        {
            _view?.CaptureState();
            if (_manifest.Manifest is not
                    InterfaceManifest manifest ||
                _manifest.State is not
                    ManifestStateStore state)
            {
                ShowError("prompt manifest " +
                    "unavailable (host seam down)");
                return;
            }
            Title = manifest.Title;
            if (!_sized)
            {
                Width = manifest.Width;
                // manifest height caps the surface; the
                // dispatch panel rides below it
                MaxHeight = Math.Max(560,
                    manifest.Height + 400);
                _sized = true;
            }
            _view = new ManifestView(manifest, state,
                StateText, StateBool, InvokeFunction);
            SurfaceHost.Content = _view.Root;
            WireEditorBox();
            ShowError(_manifest.LastError);
        }

        // editor modes (oz dec 16 23:10 cst): plain
        // native (ctrl+a select-all), readline ctrl
        // keys, vim normal/insert/visual. double
        // ctrl+a selects all in readline/vim-insert.
        private EditorMode EditorModeNow() =>
            EditorModes.Normalize(_host
                .GetPromptConfig().EditorMode);

        private void WireEditorBox()
        {
            var box = _view?.FirstFieldBox;
            ModeText.Text =
                EditorModeNow() == EditorMode.Vim
                    ? _vim.Indicator : "";
            if (box == null ||
                ReferenceEquals(box, _wiredBox))
                return;
            _wiredBox = box;
            _vim.NormalEnterSends = _host
                .GetPromptConfig()
                .VimNormalEnterSends;
            box.PreviewKeyDown += EditorBoxKeyDown;
            box.PreviewTextInput += EditorBoxTextInput;
            // draft edits persist restart-restore
            // (debounced module-side); the draft
            // itself never logs
            box.TextChanged += (_, _) =>
                _stateChanged();
        }

        private static EditState BoxState(TextBox box) =>
            new EditState(box.Text, box.CaretIndex,
                box.SelectionStart == box.CaretIndex
                    ? box.SelectionStart +
                      box.SelectionLength
                    : box.SelectionStart);

        private static void ApplyBox(TextBox box,
            EditState s)
        {
            if (s.Text != box.Text) box.Text = s.Text;
            box.Focus();
            if (s.HasSelection)
                box.Select(s.SelStart,
                    s.SelEnd - s.SelStart);
            else
                box.CaretIndex = s.Caret;
        }

        private void ApplyVim(VimResult r, TextBox box)
        {
            if (r.Consumed) ApplyBox(box, r.State);
            ModeText.Text = _vim.Indicator;
            if (r.Message != "" &&
                r.Action != VimAction.Shell &&
                r.Action != VimAction.ShellInsert)
                StatusText.Text = r.Message;
            switch (r.Action)
            {
                case VimAction.Send: Dispatch(); break;
                case VimAction.Close: TryClose(); break;
                case VimAction.SendAndClose:
                    Dispatch(); TryClose(); break;
                case VimAction.Shell:
                    _ = RunVimShellAsync(r.Message, box, false); break;
                case VimAction.ShellInsert:
                    _ = RunVimShellAsync(r.Message, box, true); break;
            }
        }

        private async System.Threading.Tasks.Task
            RunVimShellAsync(string command, TextBox box,
                bool insert)
        {
            StatusText.Text = "!" + command + " ...";
            string output = await _host
                .RunVimShellAsync(_host
                    .GetPromptConfig().VimShell,
                    command);
            if (insert)
            {
                int at = box.CaretIndex;
                box.Text = box.Text.Insert(at, output);
                box.CaretIndex = at + output.Length;
                box.Focus();
            }
            StatusText.Text = output.Length > 400
                ? output.Substring(0,400) + "..." : output;
        }

        private bool TryCtrlABox(TextBox box)
        {
            var cfg = _host.GetPromptConfig();
            if (cfg.SelectAllDoubleCtrlA &&
                _ctrlATap.Tap(Environment.TickCount64))
            {
                box.SelectAll();
                return true;
            }
            ApplyBox(box, _readline.Apply(
                ReadlineOp.LineStart, BoxState(box)));
            return true;
        }

        private void EditorBoxKeyDown(object sender,
            KeyEventArgs e)
        {
            if (sender is not TextBox box) return;
            var mode = EditorModeNow();
            if (mode == EditorMode.Plain) return;
            var key = e.Key == Key.System
                ? e.SystemKey : e.Key;
            var mods = Keyboard.Modifiers;
            bool ctrl =
                (mods & ModifierKeys.Control) != 0;
            bool alt = (mods & ModifierKeys.Alt) != 0;
            if (alt) return;
            if (mode == EditorMode.Vim)
            {
                if (ctrl && key == Key.A &&
                    _vim.Mode == VimMode.Insert)
                {
                    e.Handled = TryCtrlABox(box);
                    return;
                }
                string? token = null;
                if (ctrl && key >= Key.A && key <= Key.Z)
                    token = "ctrl+" + char.ToLowerInvariant(
                        (char)('a' + (key - Key.A)));
                if (ctrl && key == Key.OemOpenBrackets)
                    token = "ctrl+[";
                else if (!ctrl)
                    token = key switch
                    {
                        Key.Escape => "esc",
                        Key.Enter => "enter",
                        Key.Back => "backspace",
                        Key.Delete => "delete",
                        Key.Left => "left",
                        Key.Right => "right",
                        Key.Up => "up",
                        Key.Down => "down",
                        _ => null,
                    };
                if (token == null)
                {
                    // printables feed vim via
                    // PreviewTextInput; claiming this
                    // keydown suppresses that event
                    // and traps normal mode (i/:
                    // dead, oz dec 17 15:43 cst).
                    // text-input handler marks handled
                    // so nothing inserts.
                    return;
                }
                if (_vim.Mode == VimMode.Insert &&
                    token != "esc" && token != "ctrl+[" &&
                    token != "ctrl+w" && token != "ctrl+u" &&
                    token != "ctrl+h")
                    return; // stock insert keys
                var r = _vim.Feed(token, BoxState(box));
                e.Handled = r.Consumed;
                ApplyVim(r, box);
                return;
            }
            // readline
            if (!ctrl) return;
            if (key == Key.A)
            {
                e.Handled = TryCtrlABox(box);
                return;
            }
            ReadlineOp op = key switch
            {
                Key.E => ReadlineOp.LineEnd,
                Key.B => ReadlineOp.CharBack,
                Key.K => ReadlineOp.KillToEnd,
                Key.U => ReadlineOp.KillToStart,
                Key.W => ReadlineOp.KillWordBackWs,
                Key.Y => ReadlineOp.Yank,
                Key.D => ReadlineOp.DeleteChar,
                Key.Left => ReadlineOp.WordBack,
                Key.Right => ReadlineOp.WordForward,
                Key.Back => ReadlineOp.KillWordBack,
                Key.Delete => ReadlineOp.KillWordForward,
                _ => ReadlineOp.None,
            };
            if (op == ReadlineOp.None) return;
            ApplyBox(box,
                _readline.Apply(op, BoxState(box)));
            e.Handled = true;
        }

        private void EditorBoxTextInput(object sender,
            TextCompositionEventArgs e)
        {
            if (sender is not TextBox box) return;
            if (EditorModeNow() != EditorMode.Vim ||
                _vim.Mode == VimMode.Insert)
                return;
            foreach (char c in e.Text)
            {
                if (char.IsControl(c)) continue;
                ApplyVim(_vim.Feed(c.ToString(),
                    BoxState(box)), box);
            }
            e.Handled = true;
        }

        private void ShowError(string error)
        {
            if (error == "")
            {
                ErrorBanner.Visibility = Visibility.Collapsed;
                return;
            }
            ErrorText.Text = "manifest error, last good stays up:\n" +
                error;
            ErrorBanner.Visibility = Visibility.Visible;
        }

        private string? StateText(string path) => path switch
        {
            "hub.manifest.source" => _manifest.SourceLabel,
            "hub.manifest.error" => _manifest.LastError,
            "hub.prompt.text-length" =>
                PromptText().Length.ToString(),
            _ => null,
        };

        private bool StateBool(string path) => path switch
        {
            "hub.prompt.has-text" => PromptText().Trim() != "",
            _ => false,
        };

        private string PromptText() =>
            _view?.FieldText("prompt-text") ?? "";

        // draft capture (oz dec 16 2026 21:32 cst):
        // capture the live draft + selection into the
        // manifest state store (hub/prompt-text) and
        // hand it back for the generation snapshot /
        // restart restore. seeding that same store
        // before a fresh PromptWindow opens is how
        // restore puts the draft back. the draft
        // rides snapshots/restore.json only, never
        // the log.
        internal (string Draft, int SelStart,
            int SelLength) CaptureDraft()
        {
            _view?.CaptureState();
            var s = (_manifest.State as
                    ManifestStateStore)?.Get(
                "hub", "prompt-text");
            return (s?.Text ?? PromptText(),
                s?.SelectionStart ?? 0,
                s?.SelectionLength ?? 0);
        }

        internal bool IsOpen => IsVisible;
        internal bool Sending => _sending;
        internal string? LastPrompt => _lastPrompt;
        internal string? LastReply => _lastReply;
        internal string ReplyTitleText => _replyTitle;
        internal string Provenance => _provenance;
        internal string ReplyBody => ReplyText.Text;
        internal bool ReplyVisible =>
            ReplyPanel.Visibility ==
                Visibility.Visible;
        internal bool CarryChecked =>
            CarryToggle.IsChecked == true;
        internal string StatusLine => StatusText.Text;

        // generation-swap handoff: history panel +
        // carry toggle land exactly as the old
        // generation left them (draft rides the
        // manifest store seed, module-side)
        internal void RestoreHistory(
            string? lastPrompt, string? lastReply,
            string replyTitle, string provenance,
            string replyBody, bool replyVisible,
            bool carryChecked, string statusLine)
        {
            _lastPrompt = lastPrompt;
            _lastReply = lastReply;
            _replyTitle = replyTitle;
            _provenance = provenance;
            ReplyTitle.Text = replyTitle;
            ProvenanceText.Text = provenance;
            ReplyText.Text = replyBody;
            ReplyPanel.Visibility = replyVisible
                ? Visibility.Visible
                : Visibility.Collapsed;
            CarryToggle.IsChecked = carryChecked;
            if (statusLine != "")
                StatusText.Text = statusLine;
        }

        // legacy seed landing on an already-open
        // window (launch intent opened it first):
        // draft + selection go into the live field,
        // not just the store behind it
        internal void ApplyDraft(string draft,
            int selStart, int selLength)
        {
            _view?.SetField("prompt-text", draft,
                selStart, selLength);
            _stateChanged();
        }

        internal void ApplyConfigChanged()
        {
            if (_drained) return;
            WireEditorBox();
            ModeText.Text =
                EditorModeNow() == EditorMode.Vim
                    ? _vim.Indicator : "";
            // idle line names the live route; an
            // answered/failed status is history and
            // stays until the next dispatch
            if (!_sending && !ReplyVisible)
                ShowIdle();
        }

        // generation drain: cancel any dispatch
        // (logs cancelled shell-side, draft kept
        // for re-dispatch), drop the manifest
        // subscription, and run the real close
        // path even for a never-shown window so
        // pin/registry entries release and the
        // generation can collect (la.irc zombie
        // lesson, dec 20 2026)
        internal void DrainWindow()
        {
            if (_drained) return;
            _drained = true;
            _manifestSub?.Dispose();
            _manifestSub = null;
            _timer.Stop();
            if (_sending) _cancel?.Cancel();
            _view?.CaptureState();
            if (!_everShown)
            {
                try
                {
                    Left = -10000;
                    Top = -10000;
                    Opacity = 0;
                    Show();
                }
                catch { /* close still attempted */ }
            }
            try { Close(); }
            catch { /* already closed */ }
            System.Windows.NameScope
                .SetNameScope(this, null);
            Content = null;
        }

        private void InvokeFunction(ManifestFunction fn)
        {
            switch (fn.Action)
            {
                case "close-surface":
                    TryClose();
                    break;
                case "prompt-dispatch":
                    Dispatch();
                    break;
                default:
                    // any other registered action goes
                    // through the shell dispatcher, same
                    // as palette/keybind
                    _host.DispatchCommand(fn.Action);
                    break;
            }
        }

        // idle status names the route + the boundary:
        // prompt text leaves this machine (spec safety --
        // stated in the affordance, not buried). config
        // error / disabled dispatch are named here too.
        private void ShowIdle()
        {
            var cfg = _host.GetPromptConfig();
            if (cfg.Error != "")
                StatusText.Text = cfg.Error +
                    " (ctrl+enter queues to outbox if " +
                    "outbox_fallback is on)";
            else if (!cfg.DispatchEnabled)
                StatusText.Text =
                    "dispatch disabled ([prompt] endpoint " +
                    "empty): ctrl+enter queues to the " +
                    "prompt outbox only";
            else
                StatusText.Text =
                    "ctrl+enter dispatches to 343-harness " +
                    "via " + cfg.EndpointHost +
                    " · pack " + cfg.Pack + " · tier " +
                    cfg.Tier + " · routing " +
                    cfg.RoutingClass +
                    (cfg.LocalFirst ? " local-first" : "") +
                    " · stateless, prompt text leaves " +
                    "this machine";
        }

        private void ShowSending()
        {
            if (!_sending) return;
            StatusText.Text = "sending · " + _phase + " · " +
                (_elapsed.ElapsedMilliseconds / 1000.0)
                    .ToString("0.0") + "s";
        }

        private async void Dispatch()
        {
            if (_sending) return;
            var text = PromptText();
            if (text.Trim() == "") return;
            var carry = CarryToggle.IsChecked == true &&
                _lastPrompt != null && _lastReply != null;
            _sending = true;
            _phase = "assembling bootstrap";
            _cancel = new CancellationTokenSource();
            CancelButton.Visibility = Visibility.Visible;
            _elapsed.Restart();
            _timer.Start();
            ShowSending();
            PromptDispatchResult? outcome = null;
            Exception? error = null;
            try
            {
                outcome = await _host
                    .DispatchPromptAsync(
                    text,
                    carry ? _lastPrompt : null,
                    carry ? _lastReply : null,
                    phase => Dispatcher.BeginInvoke(
                        new Action(() =>
                        {
                            _phase = phase;
                            ShowSending();
                        })),
                    _cancel.Token);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            // completion touches ui: marshal explicitly.
            // async void only resumes on the ui thread
            // when a synchronization context was captured;
            // without one (test host, off-context caller)
            // the continuation lands on the threadpool and
            // the cross-thread throw kills the process.
            void Finish()
            {
                try
                {
                    if (error != null)
                    {
                        // service maps its own failures;
                        // this is the last-resort honest
                        // surface
                        _host.Log(
                            "prompt dispatch ui error: " +
                            error.Message);
                        StatusText.Text =
                            "failed: dispatch_error — " +
                            error.Message;
                    }
                    else if (!_drained && outcome != null)
                        ShowOutcome(outcome);
                }
                finally
                {
                    _sending = false;
                    _timer.Stop();
                    _elapsed.Stop();
                    CancelButton.Visibility =
                        Visibility.Collapsed;
                    _cancel?.Dispose();
                    _cancel = null;
                    FocusPrompt();
                }
            }
            if (Dispatcher.CheckAccess()) Finish();
            else Dispatcher.BeginInvoke(
                new Action(Finish));
        }

        private void ShowOutcome(
            PromptDispatchResult outcome)
        {
            var secs = (outcome.LatencyMs / 1000.0)
                .ToString("0.0") + "s";
            switch (outcome.Status)
            {
                case "answered":
                    ClearDraft();
                    _lastPrompt = outcome.Prompt;
                    _lastReply = outcome.Reply;
                    _replyTitle = outcome.Title;
                    _provenance = outcome.Provenance;
                    ReplyTitle.Text = outcome.Title;
                    ProvenanceText.Text =
                        outcome.Provenance;
                    ReplyText.Text = outcome.Reply;
                    ReplyPanel.Visibility = Visibility.Visible;
                    StatusText.Text = "answered in " + secs +
                        " · draft cleared, " +
                        "ctrl+enter to dispatch again";
                    break;
                case "outbox_only":
                    ClearDraft();
                    StatusText.Text =
                        "queued to prompt outbox " +
                        "(dispatch disabled)";
                    break;
                case "cancelled":
                    StatusText.Text = "cancelled after " +
                        secs + " · logged as cancelled";
                    break;
                default:
                    _replyTitle = "dispatch failed";
                    _provenance = outcome.Provenance;
                    ReplyTitle.Text = "dispatch failed";
                    ProvenanceText.Text =
                        outcome.Provenance;
                    ReplyText.Text = outcome.ErrorKind +
                        ": " + outcome.ErrorDetail;
                    ReplyPanel.Visibility = Visibility.Visible;
                    StatusText.Text = "failed: " +
                        outcome.ErrorKind + " (" + secs + ")" +
                        (outcome.OutboxAppended
                            ? " · queued to outbox" : "");
                    break;
            }
        }

        // dispatch clears the draft (answered/queued);
        // failed/cancelled keep it for retry. carry-
        // context keeps _lastPrompt/_lastReply separately.
        private void ClearDraft()
        {
            _view?.ClearField("prompt-text");
            _view?.CaptureState();
            _stateChanged();
        }

        private void CancelButton_Click(object sender,
            RoutedEventArgs e) => _cancel?.Cancel();

        private void CopyButton_Click(object sender,
            RoutedEventArgs e)
        {
            if (ReplyText.Text != "")
                Clipboard.SetText(ReplyText.Text);
        }
    }
}
