using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Laplaya.Core.Hub;

namespace CasuDeck.LaLay
{
    // click-through layer windows (oz dec 26 2026
    // device feedback, spec slice 2): the dim
    // layer under the pane while overlay mode is
    // on, and pinned elements that stay visible
    // after dismiss. both are pure display:
    // WS_EX_TRANSPARENT + WS_EX_NOACTIVATE +
    // toolwindow, IsHitTestVisible=false,
    // ShowActivated=false, never focusable, so
    // they never eat a click and never take
    // focus -- outside clicks reach the game and
    // focus-loss dismiss still fires exactly as
    // slice 1. registered with the shell by the
    // module (topmost + passkey ceremony drop);
    // exclusive-fullscreen hide is the module's
    // notification-state probe, same as the pane.
    // code-built, no xaml/baml (module rule).
    internal static class LayLayerStyle
    {
        public static void Apply(Window window)
        {
            var hwnd = new WindowInteropHelper(
                window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int style = GetWindowLong(hwnd,
                GwlExStyle);
            int want = WindowChromeStyle.ToolWindow(
                style |
                WindowChromeStyle.WsExTransparent |
                WindowChromeStyle.WsExNoActivate);
            if (want != style)
                SetWindowLong(hwnd, GwlExStyle,
                    want);
        }

        public static bool Applied(Window window)
        {
            var hwnd = new WindowInteropHelper(
                window).Handle;
            if (hwnd == IntPtr.Zero) return false;
            int style = GetWindowLong(hwnd,
                GwlExStyle);
            return WindowChromeStyle
                       .IsToolWindow(style) &&
                   (style & WindowChromeStyle
                        .WsExTransparent) != 0 &&
                   (style & WindowChromeStyle
                        .WsExNoActivate) != 0;
        }

        private const int GwlExStyle = -20;

        [DllImport("user32.dll",
            EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(
            IntPtr hWnd, int nIndex);

        [DllImport("user32.dll",
            EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(
            IntPtr hWnd, int nIndex,
            int dwNewLong);
    }

    // darkens the display the pane is on while
    // overlay mode is on, so "overlay is on"
    // reads at a glance over a game (oz dec 26
    // 2026). static layer: shown/hidden with
    // summon/dismiss, no per-frame work. sized
    // to the pane display's monitor bounds (the
    // game area), not the virtual screen.
    // [lay] dim_opacity 0 disables it.
    internal sealed class LayDimWindow : Window
    {
        public LayDimWindow()
        {
            Title = "casu-deck la.lay dim";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Black;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true; // shell pin intent
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            IsHitTestVisible = false;
            WindowStartupLocation =
                WindowStartupLocation.Manual;
            SourceInitialized += (_, _) =>
                LayLayerStyle.Apply(this);
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible)
                    LayLayerStyle.Apply(this);
            };
        }

        public bool ClickThroughStyleApplied =>
            LayLayerStyle.Applied(this);
    }

    // one pinned element: a separate surface
    // instance from the pane's (never reparented,
    // tenant shared state underneath), hosted at
    // the element's persisted geometry. full
    // surface at pinned geometry for slice 2 --
    // with irc.full in hand that reads fine and
    // a compact mode would be a second rendering
    // contract per tenant; revisit if a tenant
    // declares one. no header, no chrome beyond
    // the pane's border shape: unpin lives in
    // the summoned pane and lay.unpin-all.
    internal sealed class LayPinWindow : Window
    {
        private readonly ContentControl _host;

        public LayPinWindow(string elementId)
        {
            Title = "casu-deck la.lay pinned " +
                    elementId;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true; // shell pin intent
            ShowInTaskbar = false;
            ShowActivated = false;
            Focusable = false;
            IsHitTestVisible = false;
            WindowStartupLocation =
                WindowStartupLocation.Manual;
            MinWidth = LayGeometry.MinWidth;
            MinHeight = LayGeometry.MinHeight;

            _host = new ContentControl
            {
                Margin = new Thickness(8),
            };
            var root = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = _host,
            };
            root.SetResourceReference(
                Border.BackgroundProperty, "Panel");
            root.SetResourceReference(
                Border.BorderBrushProperty, "Line");
            Content = root;

            SourceInitialized += (_, _) =>
                LayLayerStyle.Apply(this);
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible)
                    LayLayerStyle.Apply(this);
            };
        }

        public void SetSurface(UIElement? surface)
            => _host.Content = surface;

        public UIElement? HostedSurface =>
            _host.Content as UIElement;

        public void SetPinOpacity(double opacity)
        {
            Opacity = LayGeometry
                .ClampOpacity(opacity);
        }

        public bool ClickThroughStyleApplied =>
            LayLayerStyle.Applied(this);
    }
}
