using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Laplaya.Core.Hub;

namespace CasuDeck.LaLay
{
    // the overlay pane (oz dec 25 2026 spec,
    // docs/la-lay.md slice 1). pane-sized window,
    // deliberately not a transparent fullscreen
    // canvas: clicks outside the pane never touch
    // this window at all, so they reach the game
    // by construction -- no hit-test transparency
    // to get wrong, nothing swallowed. the module
    // dismisses overlay mode on the resulting
    // focus loss (oz dec 25 2026). canvas
    // (slice 3) revisits this; single-pane does
    // not need it.
    //
    // code-built, no xaml/baml (module rule).
    // theme follows the deck via resource
    // references, so a theme switch restyles the
    // live pane. hidden from alt-tab/taskbar via
    // explicit toolwindow bits (oz dec 25:
    // ShowInTaskbar=false alone left surfaces in
    // alt-tab), re-applied on source init and
    // every show.
    internal sealed class LayWindow : Window
    {
        private readonly StackPanel _tabs;
        private readonly ContentControl _host;
        private readonly TextBlock _empty;
        private readonly Border _root;

        // tenant tab chosen in the switcher
        public event Action<string>? TenantChosen;
        // unhandled esc while focused (tenant-local
        // esc layers run in the surface's tunnel
        // handlers and mark handled first)
        public event Action? EscapePressed;
        public event Action? CloseChosen;

        public LayWindow()
        {
            Title = "casu-deck la.lay";
            Width = 980;
            Height = 720;
            MinWidth = LayGeometry.MinWidth;
            MinHeight = LayGeometry.MinHeight;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode =
                ResizeMode.CanResizeWithGrip;
            Topmost = true; // shell pin intent
            ShowInTaskbar = false;
            // summon activates explicitly; a
            // restore from exclusive-fullscreen
            // hide must not steal focus from the
            // game
            ShowActivated = false;
            WindowStartupLocation =
                WindowStartupLocation.Manual;

            _tabs = new StackPanel
            {
                Orientation =
                    Orientation.Horizontal,
                Margin = new Thickness(8, 6, 8, 0),
            };
            var close = new Button
            {
                Content = "close (esc)",
                Margin = new Thickness(8, 6, 8, 0),
                HorizontalAlignment =
                    HorizontalAlignment.Right,
                VerticalAlignment =
                    VerticalAlignment.Center,
            };
            close.SetResourceReference(
                StyleProperty, "ChipButton");
            close.Click += (_, _) =>
                CloseChosen?.Invoke();

            var header = new Grid
            {
                // transparent, not null: empty
                // header area must hit-test for drag
                Background = Brushes.Transparent,
            };
            header.ColumnDefinitions.Add(
                new ColumnDefinition
                {
                    Width = new GridLength(1,
                        GridUnitType.Star),
                });
            header.ColumnDefinitions.Add(
                new ColumnDefinition
                {
                    Width = GridLength.Auto,
                });
            Grid.SetColumn(_tabs, 0);
            Grid.SetColumn(close, 1);
            header.Children.Add(_tabs);
            header.Children.Add(close);
            // drag by the header background; tab and
            // close buttons keep their own clicks
            header.MouseLeftButtonDown +=
                (_, e) =>
                {
                    if (e.ButtonState ==
                            MouseButtonState
                                .Pressed &&
                        e.OriginalSource is not Button)
                    {
                        try { DragMove(); }
                        catch { /* drag raced a hide */ }
                    }
                };

            _empty = new TextBlock
            {
                Text = "no overlay tenants are " +
                       "registered yet.",
                Margin = new Thickness(16),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed,
            };
            _empty.SetResourceReference(
                ForegroundProperty, "Muted");

            _host = new ContentControl
            {
                Margin = new Thickness(8),
            };

            var body = new Grid();
            body.Children.Add(_host);
            body.Children.Add(_empty);

            var stack = new DockPanel();
            DockPanel.SetDock(header, Dock.Top);
            stack.Children.Add(header);
            stack.Children.Add(body);

            _root = new Border
            {
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(1),
                Child = stack,
            };
            _root.SetResourceReference(
                Border.BackgroundProperty, "Panel");
            _root.SetResourceReference(
                Border.BorderBrushProperty, "Line");
            Content = _root;

            // bubble, not tunnel: tenant surfaces
            // layer esc in PreviewKeyDown and mark
            // handled (la.irc popup/search/vim);
            // only an esc nobody claimed dismisses.
            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape &&
                    !e.Handled)
                {
                    e.Handled = true;
                    EscapePressed?.Invoke();
                }
            };

            SourceInitialized += (_, _) =>
                ApplyToolWindowStyle();
            IsVisibleChanged += (_, _) =>
            {
                if (IsVisible)
                    ApplyToolWindowStyle();
            };
        }

        // rebuild the tab switcher from the tenant
        // list; selected tab carries shape (bold +
        // accent underline), never color alone.
        public void SetTabs(
            IReadOnlyList<(string Tenant,
                string Label)> tenants,
            string currentTenant)
        {
            _tabs.Children.Clear();
            foreach (var (tenant, label) in tenants)
            {
                bool selected = string.Equals(
                    tenant, currentTenant,
                    StringComparison
                        .OrdinalIgnoreCase);
                var tab = new Button
                {
                    Content = label,
                    Margin = new Thickness(0, 0, 6, 0),
                    Padding = new Thickness(
                        10, 4, 10, 4),
                    FontWeight = selected
                        ? FontWeights.Bold
                        : FontWeights.Normal,
                    BorderThickness = new Thickness(
                        0, 0, 0, selected ? 3 : 0),
                    ToolTip = tenant,
                };
                tab.SetResourceReference(
                    StyleProperty, "ChipButton");
                if (selected)
                    tab.SetResourceReference(
                        BorderBrushProperty,
                        "Accent");
                string captured = tenant;
                tab.Click += (_, _) =>
                    TenantChosen?.Invoke(captured);
                _tabs.Children.Add(tab);
            }
        }

        public int TabCount => _tabs.Children.Count;

        // host one tenant surface (or null for the
        // empty state). the surface instance is
        // owned by the module's cache; detaching
        // here never disposes tenant state.
        public void SetSurface(UIElement? surface)
        {
            _host.Content = surface;
            _empty.Visibility = surface == null
                ? Visibility.Visible
                : Visibility.Collapsed;
        }

        public UIElement? HostedSurface =>
            _host.Content as UIElement;

        public void SetPaneOpacity(double opacity)
        {
            Opacity = LayGeometry
                .ClampOpacity(opacity);
        }

        // alt-tab hidden (oz dec 25 2026, la.pet
        // pattern): toolwindow set, appwindow
        // cleared, via the shared core verdict.
        public bool ToolWindowStyleApplied
        {
            get
            {
                var hwnd = new WindowInteropHelper(
                    this).Handle;
                return hwnd != IntPtr.Zero &&
                    WindowChromeStyle.IsToolWindow(
                        GetWindowLong(hwnd,
                            GwlExStyle));
            }
        }

        private void ApplyToolWindowStyle()
        {
            var hwnd = new WindowInteropHelper(
                this).Handle;
            if (hwnd == IntPtr.Zero) return;
            int style = GetWindowLong(hwnd,
                GwlExStyle);
            int want = WindowChromeStyle
                .ToolWindow(style);
            if (want != style)
                SetWindowLong(hwnd, GwlExStyle,
                    want);
        }

        private const int GwlExStyle = -20;

        [DllImport("user32.dll",
            EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(
            IntPtr hWnd, int nIndex);

        [DllImport("user32.dll",
            EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(
            IntPtr hWnd, int nIndex, int dwNewLong);
    }
}
