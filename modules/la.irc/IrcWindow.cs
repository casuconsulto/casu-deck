using System;
using System.Linq;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using CasuDeck.Contracts;

namespace CasuDeck.LaIrc
{
    // slide-out host window (la.lay slice 1 surface
    // extraction, oz dec 25 2026): thin window around
    // one IrcSurface. owns window chrome only --
    // slide/pop geometry, hide-never-close, header
    // drag-move, snapshot open/pop_out/geometry merge.
    // session, state, rendering, composer all live in
    // IrcSession + IrcSurface; behavior here is the
    // pre-extraction slide-out, unchanged. the la.lay
    // overlay hosts a second surface from the same
    // session; this window is not involved.
    public sealed class IrcWindow : Window
    {
        private readonly IrcSession _session;
        private readonly IrcSurface _surface;
        private bool _popOut;
        private bool _forceClose;
        private bool _everShown;

        public IrcWindow(IModuleHostContext host)
            : this(new IrcSession(host))
        {
        }

        internal IrcWindow(IrcSession session)
        {
            _session = session;
            Title = "la.irc";
            Width = 980;
            Height = 720;
            MinWidth = 760;
            MinHeight = 480;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanResizeWithGrip;
            Topmost = true;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.Manual;

            _surface = new IrcSurface(session,
                new IrcSurfaceHost
                {
                    WindowHandle = () =>
                        new WindowInteropHelper(this)
                            .Handle,
                    CloseRequested = HidePanel,
                    SummonRequested = ShowPanel,
                    PopToggleRequested = TogglePopOut,
                });
            Content = _surface;
            // FindName on the window (tests, pin
            // chrome) resolves through the surface's
            // namescope, same scope object as before
            // extraction
            var scope = NameScope.GetNameScope(_surface);
            if (scope != null)
                NameScope.SetNameScope(this, scope);
            Loaded += (_, _) => _everShown = true;

            // header drag-move (pop-out only; drag on
            // header text selects it instead)
            _surface.HeaderElement.MouseLeftButtonDown +=
                (_, e) =>
            {
                if (!_popOut) return;
                if (e.OriginalSource is TextBlock)
                    return;
                if (e.ButtonState ==
                        MouseButtonState.Pressed)
                {
                    try { DragMove(); }
                    catch (InvalidOperationException) { }
                }
            };
            Closing += (_, e) =>
            {
                // hide, never close: connection +
                // unread live. generation drain forces
                // the real close so the context can
                // collect.
                if (_forceClose) return;
                e.Cancel = true;
                HidePanel();
            };
        }

        internal IrcSurface Surface => _surface;
        internal IrcSession Session => _session;
        internal bool IsDrained => _session.Drained;
        internal IModuleHostContext Host =>
            _session.Host;

        public string SelectedConversationId =>
            _surface.SelectedConversationId;
        public string ComposerDraft =>
            _surface.ComposerDraft;
        public bool PopOut => _popOut;

        public System.Threading.Tasks.Task
            RefreshSessionAsync() =>
            _surface.RefreshSessionAsync();

        public void TogglePanel()
        {
            if (IsVisible) HidePanel();
            else ShowPanel();
        }

        public void ShowPanel()
        {
            if (_popOut)
            {
                Show();
                Activate();
            }
            else
            {
                SlideIn();
            }
            _surface.OnSummoned();
        }

        private void HidePanel()
        {
            _surface.OnDismissed();
            Hide();
        }

        private void SlideIn()
        {
            var work = SystemParameters.WorkArea;
            Width = Math.Max(MinWidth,
                Math.Min(980, work.Width * 0.72));
            Height = work.Height;
            Top = work.Top;
            Left = work.Right; // start off-edge
            Show();
            Activate();
            var anim = new DoubleAnimation(
                work.Right, work.Right - Width,
                TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = new CubicEase
                    { EasingMode = EasingMode.EaseOut },
            };
            BeginAnimation(LeftProperty, anim);
        }

        private void TogglePopOut()
        {
            _popOut = !_popOut;
            _surface.SetPopOutChrome(_popOut);
            BeginAnimation(LeftProperty, null);
            if (_popOut)
            {
                var work = SystemParameters.WorkArea;
                Width = Math.Min(980, work.Width - 40);
                Height = Math.Min(720,
                    work.Height - 40);
                Left = work.Left +
                    (work.Width - Width) / 2;
                Top = work.Top +
                    (work.Height - Height) / 2;
                Show();
                Activate();
            }
            else
            {
                SlideIn();
            }
            _surface.FocusComposer();
        }

        // ---- delegation to the surface ----
        public void CycleNotifyMode() =>
            _surface.CycleNotifyMode();
        public void OpenConversation(string conv) =>
            _surface.OpenConversation(conv);
        public void OpenNotifyEditor() =>
            _surface.OpenNotifyEditor();
        public void FocusJoin() => _surface.FocusJoin();
        public void FocusSearch() =>
            _surface.FocusSearch();
        public void FocusComposer() =>
            _surface.FocusComposer();
        public void PartCurrent() =>
            _surface.PartCurrent();
        public void NavStep(int dir) =>
            _surface.NavStep(dir);
        public void NavBack() => _surface.NavBack();
        public void NavForward() =>
            _surface.NavForward();
        public void NavUnread() => _surface.NavUnread();
        public void NavJump(int digit) =>
            _surface.NavJump(digit);
        internal void ApplyConfigChanged() =>
            _surface.ApplyConfigChanged();
        internal void ApplyPendingScroll() =>
            _surface.ApplyPendingScroll();
        internal void ScheduleRestorePersist() =>
            _surface.ScheduleRestorePersist();

        // ---- snapshot: surface/session fields from
        // the surface, open/pop_out/geometry merged
        // here; schema 1 unchanged ----
        internal string CaptureSnapshotJson()
        {
            var obj = JsonNode.Parse(
                    _surface.CaptureSnapshotJson())
                as JsonObject ?? new JsonObject();
            obj["open"] = IsVisible;
            obj["pop_out"] = _popOut;
            if (_popOut && IsVisible)
            {
                obj["left"] = Left;
                obj["top"] = Top;
                obj["width"] = Width;
                obj["height"] = Height;
            }
            return obj.ToJsonString();
        }

        internal bool RestoreSnapshotJson(string? json)
        {
            bool open = _surface.RestoreSnapshotJson(
                json);
            if (string.IsNullOrWhiteSpace(json))
                return open;
            var obj = JsonNode.Parse(json) as JsonObject;
            if (obj == null) return open;
            bool popOut = obj["pop_out"]
                ?.GetValue<bool>() ?? false;
            _popOut = popOut;
            _surface.SetPopOutChrome(popOut);
            BeginAnimation(LeftProperty, null);
            double D(string k, double fb) =>
                obj[k]?.GetValue<double>() ?? fb;
            if (popOut && obj["width"] != null)
            {
                Width = Math.Max(MinWidth,
                    D("width", Width));
                Height = Math.Max(MinHeight,
                    D("height", Height));
                Left = D("left", Left);
                Top = D("top", Top);
            }
            return open;
        }

        public void RestoreSnapshotState(bool popOut,
            string selected, string draft)
        {
            _popOut = popOut;
            _surface.SetPopOutChrome(popOut);
            BeginAnimation(LeftProperty, null);
            _surface.RestoreSnapshotState(selected,
                draft);
        }

        internal void RestoreLegacy(bool open,
            bool popOut, string selected, string draft,
            double? left, double? top, double? width,
            double? height)
        {
            RestoreSnapshotState(popOut, selected,
                draft);
            if (popOut && width != null &&
                height != null)
            {
                Width = Math.Max(MinWidth, width.Value);
                Height = Math.Max(MinHeight,
                    height.Value);
                if (left != null) Left = left.Value;
                if (top != null) Top = top.Value;
            }
            if (open && !IsVisible) ShowPanel();
            ScheduleRestorePersist();
        }

        // generation drain: persist final restore
        // state, drain every surface + the session,
        // close (not hide) so pin/selection/registry
        // entries release and the context collects.
        internal void DrainWindow()
        {
            if (_session.Drained) return;
            if (_session.Host.GetIrcConfig()
                    .RestoreState)
                _surface.SaveIni("restore.json",
                    CaptureSnapshotJson());
            _surface.OnDismissed();
            foreach (var s in
                     _session.Surfaces.ToArray())
                s.DrainSurface();
            _session.Drain();
            _forceClose = true;
            // never-shown window: Close() before
            // first Show may not raise Closed,
            // leaving wpf internals holding the
            // generation -- show offscreen first so
            // the real close path runs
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
            NameScope.SetNameScope(this, null);
            Content = null;
        }
    }
}
