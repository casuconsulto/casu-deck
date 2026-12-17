using System;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Hub
{
    // freeform prompt element (oz dec 15 2026 ~17:01 cst):
    // double-alt opens it, field autofocused with caret,
    // type anything, ctrl+enter dispatches. layout,
    // functions, and couplings come from
    // hub-prompt.manifest.json through the hub renderer,
    // hot-reloaded on edit with state preserved by object
    // id. dispatch (docs/prompt-harness.md, oz go dec 16
    // 2026): stateless cold dispatch to 343-harness via
    // the api host; states idle -> sending (elapsed) ->
    // answered / failed (error kind verbatim) in the
    // hub-owned panel below the manifest surface; cancel
    // aborts and logs cancelled. prompt text is retained
    // after dispatch for edit + re-dispatch. the reply is
    // titled harness agent · <model>, never tacitus.
    public partial class PromptWindow : Window
    {
        private readonly ManifestService _manifests;
        private readonly PromptDispatchService _dispatch;
        private readonly Action<string> _dispatchAction;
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
        public Action<string>? LogSink { get; set; }

        public PromptWindow(ManifestService manifests,
            PromptDispatchService dispatch,
            Action<string> dispatchAction)
        {
            InitializeComponent();
            _manifests = manifests;
            _dispatch = dispatch;
            _dispatchAction = dispatchAction;
            _timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250),
            };
            _timer.Tick += (_, _) => ShowSending();
            WindowDrag.Attach(this);
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    // esc during sending cancels the
                    // dispatch; otherwise it closes
                    if (_sending) _cancel?.Cancel();
                    else TryClose();
                }
            };
            _manifests.Changed += OnManifestChanged;
            Closing += (_, _) => _lifecycle.MarkClosing();
            Closed += (_, _) =>
            {
                _lifecycle.MarkClosed();
                _manifests.Changed -= OnManifestChanged;
                _timer.Stop();
                if (_sending) _cancel?.Cancel();
                _view?.CaptureState();
            };
            Loaded += (_, _) => _lifecycle.MarkShown(
                DateTimeOffset.Now);
            Render();
            CarryToggle.IsChecked =
                _dispatch.CurrentConfig.CarryContextDefault;
            ShowIdle();
            // autofocus after activation settles -- focus set
            // on Loaded alone looked focused (green border)
            // with no caret (oz dec 16 2026)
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
            return true;
        }

        public void FocusPrompt()
        {
            if (!_lifecycle.CanShow) return;
            // log focus state once per open (oz dec 16
            // 16:40: first open autofocused, reopen did
            // not -- the log must show which)
            var log = _focusLogged ? null : LogSink;
            _focusLogged = true;
            TransientFocus.Ensure(this, _view?.FirstFieldBox,
                log, "prompt", preserveCaret: true);
        }

        private void OnManifestChanged(ManifestLoadResult result)
        {
            // watcher thread -> ui thread; invalid edit keeps
            // last good rendered and shows the banner, valid
            // edit swaps whole with state carried by object id
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (result.Ok) Render();
                ShowError(_manifests.Slot.LastError);
            }));
        }

        private void Render()
        {
            _view?.CaptureState();
            var manifest = _manifests.Slot.Current;
            Title = manifest.Title;
            if (!_sized)
            {
                Width = manifest.Width;
                // manifest height caps the surface; the
                // dispatch panel rides below it
                MaxHeight = Math.Max(560, manifest.Height + 400);
                _sized = true;
            }
            _view = new ManifestView(manifest, _manifests.Slot.State,
                StateText, StateBool, InvokeFunction);
            SurfaceHost.Content = _view.Root;
            ShowError(_manifests.Slot.LastError);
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
            "hub.manifest.source" => _manifests.SourceLabel,
            "hub.manifest.error" => _manifests.Slot.LastError,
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

        // ui state restore (oz dec 16 2026 21:32 cst):
        // capture the live draft + selection into the
        // manifest state store (hub/prompt-text) and hand
        // it back for the snapshot file. seeding that same
        // store before a fresh PromptWindow opens is how
        // restore puts the draft back.
        public (string Draft, int SelStart, int SelLength)
            CaptureDraft()
        {
            _view?.CaptureState();
            var s = _manifests.Slot.State.Get(
                "hub", "prompt-text");
            return (s?.Text ?? PromptText(),
                s?.SelectionStart ?? 0,
                s?.SelectionLength ?? 0);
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
                    // any other registered action goes through
                    // the shell dispatcher, same as palette/keybind
                    _dispatchAction(fn.Action);
                    break;
            }
        }

        // idle status names the route + the boundary:
        // prompt text leaves this machine (spec safety --
        // stated in the affordance, not buried). config
        // error / disabled dispatch are named here too.
        private void ShowIdle()
        {
            var cfg = _dispatch.CurrentConfig;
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
                    "via " + HostOf(cfg.Endpoint) +
                    " · pack " + cfg.Pack + " · tier " +
                    cfg.Tier + " · routing " +
                    cfg.RoutingClass +
                    (cfg.LocalFirst ? " local-first" : "") +
                    " · stateless, prompt text leaves " +
                    "this machine";
        }

        private static string HostOf(string url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri)
                ? uri.Host : url;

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
            try
            {
                var outcome = await _dispatch.DispatchAsync(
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
                ShowOutcome(outcome);
            }
            catch (Exception ex)
            {
                // service maps its own failures; this is
                // the last-resort honest surface
                LogSink?.Invoke("prompt dispatch ui error: " +
                    ex.Message);
                StatusText.Text =
                    "failed: dispatch_error — " + ex.Message;
            }
            finally
            {
                _sending = false;
                _timer.Stop();
                _elapsed.Stop();
                CancelButton.Visibility = Visibility.Collapsed;
                _cancel?.Dispose();
                _cancel = null;
                FocusPrompt();
            }
        }

        private void ShowOutcome(PromptOutcome outcome)
        {
            var cfg = _dispatch.CurrentConfig;
            var secs = (outcome.LatencyMs / 1000.0)
                .ToString("0.0") + "s";
            switch (outcome.Status)
            {
                case "answered":
                    ClearDraft();
                    _lastPrompt = outcome.Prompt;
                    _lastReply = outcome.Reply;
                    ReplyTitle.Text = outcome.Title;
                    ProvenanceText.Text =
                        outcome.Provenance(cfg);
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
                    ReplyTitle.Text = "dispatch failed";
                    ProvenanceText.Text = outcome
                        .Provenance(cfg);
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
