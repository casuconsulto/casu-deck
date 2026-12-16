using System;
using System.Windows;
using System.Windows.Input;
using Laplaya.Core.Hub;
using LaplayaWpf.Services;

namespace LaplayaWpf.Hub
{
    // freeform prompt element (oz dec 15 2026 ~17:01 cst):
    // double-alt opens it, field autofocused with caret,
    // type anything, ctrl+enter dispatches. window height
    // follows content (field auto-grows 2->8 lines, oz
    // dec 16 2026); manifest height is the cap, not a fixed
    // giant box. phase 1 manifest proof surface (~17:07
    // cst): the window is a shell; layout, functions, and
    // couplings come from hub-prompt.manifest.json through
    // the hub renderer, hot-reloaded on edit with state
    // preserved by object id. interim dispatch target is
    // the local prompt outbox jsonl beside the ini; routed
    // dispatch is planned in docs/hub.md.
    public partial class PromptWindow : Window
    {
        private readonly ManifestService _manifests;
        private readonly Action<string> _dispatch;
        private readonly Action<string> _dispatchAction;
        private ManifestView? _view;
        private bool _sized;
        private bool _dispatched;
        private bool _everActivated;
        public Action<string>? LogSink { get; set; }

        public PromptWindow(ManifestService manifests,
            Action<string> dispatch, Action<string> dispatchAction)
        {
            InitializeComponent();
            _manifests = manifests;
            _dispatch = dispatch;
            _dispatchAction = dispatchAction;
            WindowDrag.Attach(this);
            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    Close();
                }
            };
            _manifests.Changed += OnManifestChanged;
            Closed += (_, _) =>
            {
                _manifests.Changed -= OnManifestChanged;
                if (!_dispatched) _view?.CaptureState();
            };
            Render();
            // autofocus after activation settles -- focus set
            // on Loaded alone looked focused (green border)
            // with no caret (oz dec 16 2026)
            Loaded += (_, _) => FocusPrompt();
            ContentRendered += (_, _) => FocusPrompt();
            Activated += (_, _) =>
            {
                _everActivated = true;
                FocusPrompt();
            };
            // transient surface (oz dec 16): clicking
            // outside dismisses; deactivation is the signal,
            // the dismissing click itself is not eaten.
            // child owned windows keep it alive.
            Deactivated += (_, _) =>
            {
                // only a window that actually held foreground
                // can be click-outside dismissed; a failed
                // first activation must not race-close it
                // before TransientFocus retries land.
                if (_everActivated && OwnedWindows.Count == 0)
                    Close();
            };
        }

        public void FocusPrompt() =>
            TransientFocus.Ensure(this, _view?.FirstFieldBox,
                LogSink, "prompt");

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
                MaxHeight = Math.Max(360, manifest.Height);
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

        private void InvokeFunction(ManifestFunction fn)
        {
            switch (fn.Action)
            {
                case "close-surface":
                    Close();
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

        private void Dispatch()
        {
            var text = PromptText().Trim();
            if (text == "") return;
            _dispatched = true;
            _dispatch(text);
            // dispatched text is spent; clear preserved state
            // so reopening starts fresh
            _manifests.Slot.State.Put("hub", "prompt-text",
                new ManifestObjectState());
            Close();
        }
    }
}
