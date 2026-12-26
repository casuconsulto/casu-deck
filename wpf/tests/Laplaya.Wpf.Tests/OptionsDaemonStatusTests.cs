using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using CasuDeck.LaOptions;
using Laplaya.Core.Hub;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // oz dec 18 15:04 cst: daemon status entry point did
    // not scroll to the status, and the status belongs in
    // an expandable graphical json tree with a raw toggle.
    public sealed class OptionsDaemonStatusTests
    {
        [Fact]
        public void FocusDebugExpandsAndScrollsToDaemonStatus()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var window = new OptionsWindow(
                    new OptionsModuleTests.FakeHost(),
                    () => { });
                window.Show();
                window.UpdateLayout();

                var expander = (Expander)window.FindName(
                    "DaemonStatusExpander");
                Assert.False(expander.IsExpanded);

                window.FocusSection(false, false, true);
                // flush the Loaded-priority scroll callback
                window.Dispatcher.Invoke(
                    () => { }, DispatcherPriority.Background);
                window.UpdateLayout();

                Assert.True(expander.IsExpanded);
                var scroll = (ScrollViewer)window.FindName(
                    "OptionsScroll");
                Assert.True(scroll.VerticalOffset > 0,
                    "offset " + scroll.VerticalOffset);
                var top = expander
                    .TransformToAncestor(scroll)
                    .Transform(new Point(0, 0)).Y;
                // expander sits near the end of the options
                // content, so max scroll cannot always put
                // it at the very top; header + toolbar must
                // land well inside the viewport.
                Assert.True(top > -20 &&
                    top < scroll.ViewportHeight - 80,
                    "expander top in viewport: " + top +
                    " of " + scroll.ViewportHeight);

                // tree <-> raw toggle over a real status blob
                typeof(OptionsWindow).GetMethod(
                    "ShowDaemonStatus",
                    BindingFlags.Instance |
                    BindingFlags.NonPublic)!.Invoke(window,
                    new object[]
                    {
                        "daemon up\n{\"player\":{\"ok\":true}}",
                    });
                var tree = (TreeView)window.FindName(
                    "DaemonStatusTree");
                var raw = (TextBox)window.FindName(
                    "DaemonStatusRawBox");
                var toggle = (CheckBox)window.FindName(
                    "DaemonRawToggle");
                Assert.NotNull(tree.ItemsSource);
                Assert.Contains("\"player\"", raw.Text);
                toggle.IsChecked = true;
                Assert.Equal(Visibility.Collapsed,
                    tree.Visibility);
                Assert.Equal(Visibility.Visible, raw.Visibility);
                toggle.IsChecked = false;
                Assert.Equal(Visibility.Visible, tree.Visibility);
                Assert.Equal(Visibility.Collapsed,
                    raw.Visibility);
                window.Close();
            });
        }

        // oz dec 21 2026: pet settings moved to the
        // theme window; options carries a pet page
        // with a pointer, no duplicate surface.
        [Fact]
        public void OptionsPetPageIsPointer()
        {
            WpfTestHost.Run(() =>
            {
                var window = new OptionsWindow(
                    new OptionsModuleTests.FakeHost(),
                    () => { });
                window.Show();
                window.UpdateLayout();
                typeof(OptionsWindow).GetMethod(
                    "BuildSettingsPages",
                    BindingFlags.Instance |
                    BindingFlags.NonPublic)!.Invoke(window,
                    Array.Empty<object>());
                window.UpdateLayout();
                var rail = (StackPanel)window.FindName(
                    "PageRail");
                Assert.Contains(
                    rail.Children.OfType<Button>(),
                    b => (b.Content as string) == "pet");
                Assert.Contains(
                    rail.Children.OfType<Button>(),
                    b => (b.Content as string) ==
                        "\u25b8 options");
                window.FocusSettings("pet", null);
                window.UpdateLayout();
                var panel = (StackPanel)window.FindName(
                    "SettingsPagePanel");
                Assert.Contains(
                    panel.Children.OfType<StackPanel>()
                        .SelectMany(p => p.Children
                            .OfType<TextBlock>()),
                    b => b.Text.Contains(
                        "pet settings: theme window"));
                window.Close();
            });
        }
    }

    // oz dec 19 2026: options mousewheel stops dead over
    // inner capped panes. wheel scrolls the inner pane
    // while it can move, then falls through to the outer
    // scroller at its boundary / when it fits entirely.
    // (folded into this file dec 19; types now live in
    // la.options, dec 20 extraction.)
    public sealed class NestedWheelTests
    {

        [Fact]
        public void CanScrollDecision()
        {
            // fits entirely: never owns the wheel
            Assert.False(NestedWheel.CanScroll(0, 0, -120));
            Assert.False(NestedWheel.CanScroll(0, 0, 120));
            // mid-scroll: owns both directions
            Assert.True(NestedWheel.CanScroll(50, 300, -120));
            Assert.True(NestedWheel.CanScroll(50, 300, 120));
            // boundaries: only inward direction owns it
            Assert.False(NestedWheel.CanScroll(300, 300, -120));
            Assert.True(NestedWheel.CanScroll(300, 300, 120));
            Assert.False(NestedWheel.CanScroll(0, 300, 120));
            Assert.True(NestedWheel.CanScroll(0, 300, -120));
        }

        private static (Window Win, ScrollViewer Outer,
            ScrollViewer Inner, Border InnerBody) Build(
            double innerContentHeight)
        {
            var innerBody = new Border
            {
                Height = innerContentHeight,
                Width = 200,
            };
            var inner = new ScrollViewer
            {
                MaxHeight = 100,
                Content = innerBody,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
            };
            var stack = new StackPanel();
            stack.Children.Add(new Border { Height = 300 });
            stack.Children.Add(inner);
            stack.Children.Add(new Border { Height = 300 });
            var outer = new ScrollViewer
            {
                Content = stack,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
            };
            NestedWheel.Attach(outer);
            var win = new Window
            {
                Width = 300,
                Height = 220,
                Content = outer,
                ShowInTaskbar = false,
            };
            return (win, outer, inner, innerBody);
        }

        private static MouseWheelEventArgs Wheel(
            UIElement over, int delta)
        {
            var args = new MouseWheelEventArgs(
                Mouse.PrimaryDevice, 0, delta)
            {
                RoutedEvent =
                    UIElement.PreviewMouseWheelEvent,
            };
            over.RaiseEvent(args);
            return args;
        }

        [Fact]
        public void InnerFitsWheelScrollsOuter()
        {
            WpfTestHost.Run(() =>
            {
                var (win, outer, _, body) = Build(50);
                win.Show();
                try
                {
                    win.UpdateLayout();
                    Assert.Equal(0, outer.VerticalOffset);
                    var args = Wheel(body, -120);
                    win.UpdateLayout();
                    Assert.True(args.Handled);
                    Assert.True(outer.VerticalOffset > 0,
                        "wheel over a fits-entirely inner " +
                        "pane should scroll the outer pane");
                }
                finally { win.Hide(); }
            });
        }

        [Fact]
        public void InnerMidScrollKeepsWheel()
        {
            WpfTestHost.Run(() =>
            {
                var (win, outer, inner, body) = Build(400);
                win.Show();
                try
                {
                    win.UpdateLayout();
                    inner.ScrollToVerticalOffset(50);
                    win.UpdateLayout();
                    var args = Wheel(body, -120);
                    win.UpdateLayout();
                    Assert.False(args.Handled,
                        "inner pane can still move down; " +
                        "wheel stays with it");
                    Assert.Equal(0, outer.VerticalOffset);
                }
                finally { win.Hide(); }
            });
        }

        [Fact]
        public void InnerAtBoundaryWheelScrollsOuter()
        {
            WpfTestHost.Run(() =>
            {
                var (win, outer, inner, body) = Build(400);
                win.Show();
                try
                {
                    win.UpdateLayout();
                    inner.ScrollToBottom();
                    win.UpdateLayout();
                    var down = Wheel(body, -120);
                    win.UpdateLayout();
                    Assert.True(down.Handled);
                    Assert.True(outer.VerticalOffset > 0,
                        "wheel down at inner bottom should " +
                        "scroll the outer pane down");

                    inner.ScrollToTop();
                    win.UpdateLayout();
                    double before = outer.VerticalOffset;
                    var up = Wheel(body, 120);
                    win.UpdateLayout();
                    Assert.True(up.Handled);
                    Assert.True(outer.VerticalOffset < before,
                        "wheel up at inner top should " +
                        "scroll the outer pane up");
                }
                finally { win.Hide(); }
            });
        }
        }

    // oz dec 19 2026 screenshot: all-settings rows
    // wrapped "set" under the input and clipped the
    // live badge at the right border. rows are one
    // line now: label star+ellipsis | control 210 |
    // badge 68, 12px right padding, at the ~470px row
    // width the nested expanders leave in the 600px
    // window. (folded into this file dec 19.)
    public sealed class SettingRowTests
    {
        private static OptionDef Def(OptionKind kind,
            OptionApply apply = OptionApply.Live) =>
            new OptionDef
            {
                Section = "pet",
                Key = "some_key",
                Label = "a fairly long setting label " +
                    "that will not fit",
                Group = "pet",
                Kind = kind,
                Default = kind == OptionKind.Bool
                    ? "true" : "dflt",
                Apply = apply,
                Help = "help text",
                Choices = new[] { "alpha", "beta" },
            };

        private static (Window Win, StackPanel Host) Host(
            params SettingRow[] rows)
        {
            var host = new StackPanel { Width = 470 };
            foreach (var row in rows) host.Children.Add(row);
            var win = new Window
            {
                Width = 500,
                Height = 400,
                Content = host,
                ShowInTaskbar = false,
            };
            win.Show();
            win.UpdateLayout();
            return (win, host);
        }

        private static double Right(FrameworkElement el,
            FrameworkElement ancestor) =>
            el.TransformToAncestor(ancestor)
                .Transform(new Point(0, 0)).X +
            el.ActualWidth;

        private static double Top(FrameworkElement el,
            FrameworkElement ancestor) =>
            el.TransformToAncestor(ancestor)
                .Transform(new Point(0, 0)).Y;

        [Fact]
        public void EveryKindOneLineAt470()
        {
            WpfTestHost.Run(() =>
            {
                Task<string?> Save(string? v) =>
                    Task.FromResult<string?>(null);
                var rows = new[]
                {
                    SettingRow.ForOption(
                        Def(OptionKind.Bool), "true", Save),
                    SettingRow.ForOption(
                        Def(OptionKind.Int), "42", Save),
                    SettingRow.ForOption(
                        Def(OptionKind.Double), "1.5", Save),
                    SettingRow.ForOption(
                        Def(OptionKind.Enum), "beta", Save),
                    SettingRow.ForOption(
                        Def(OptionKind.Text), "hello", Save),
                    SettingRow.ForOption(
                        Def(OptionKind.Secret), "x", Save),
                    SettingRow.PatternAdd(
                        Def(OptionKind.Text), "policy.",
                        (n, v) => Task.FromResult<string?>(
                            null)),
                };
                var (win, _) = Host(rows);
                try
                {
                    foreach (var row in rows)
                    {
                        // one consistent line, no wrap
                        Assert.True(row.ActualHeight <= 56,
                            "row height " +
                            row.ActualHeight);
                        // badge inside the right padding,
                        // control left of badge, both
                        // inside the row
                        Assert.True(
                            Right(row.Badge, row) <=
                                470 - SettingRow
                                    .RightPadding + 0.5,
                            "badge right " +
                            Right(row.Badge, row));
                        Assert.True(
                            Right(row.Control, row) <=
                                470 - SettingRow.BadgeWidth -
                                SettingRow.RightPadding + 0.5,
                            "control right " +
                            Right(row.Control, row));
                        Assert.Equal(SettingRow.ControlWidth,
                            row.Control.ActualWidth, 1);
                        // label is the star column and
                        // truncates instead of pushing
                        var grid = (Grid)row.Children[0];
                        Assert.True(grid.ColumnDefinitions[0]
                            .Width.IsStar);
                        // labels wrap, never truncate
                        // (oz dec 19 screenshot)
                        Assert.Equal(TextTrimming.None,
                            row.Label.TextTrimming);
                        Assert.Equal(TextWrapping.Wrap,
                            row.Label.TextWrapping);
                        Assert.Contains("[pet] some_key",
                            row.Label.ToolTip.ToString());
                        // set button on the input's line
                        if (row.SetButton != null &&
                            row.InputBox != null)
                            Assert.True(Math.Abs(
                                Top(row.SetButton, row) -
                                Top(row.InputBox, row)) < 4,
                                "set button wrapped");
                        if (row.SecretBox != null)
                        {
                            Assert.True(Math.Abs(
                                Top(row.SetButton!, row) -
                                Top(row.SecretBox, row)) < 4);
                            Assert.True(Math.Abs(
                                Top(row.ClearButton!, row) -
                                Top(row.SecretBox, row)) < 4);
                            Assert.True(
                                Right(row.ClearButton!,
                                    row) <=
                                Right(row.Control, row) + 0.5);
                        }
                    }
                }
                finally { win.Close(); }
            });
        }


        // oz dec 26: toast lifetime slider spanned
        // 0..3600 in ~110px, a nudge jumped to 75.
        // slider travel caps at 120, box/spinner keep
        // the full range; value beyond the slider pegs
        // the thumb and disables drag-jump.
        [Fact]
        public void ToastSliderConstrainedSpinnerSteps()
        {
            WpfTestHost.Run(() =>
            {
                Task<string?> Save(string? v) =>
                    Task.FromResult<string?>(null);
                var def = OptionsRegistry.Find(
                    "hub", "toast_max_secs")!;
                Assert.Equal(3600, def.Max);
                Assert.Equal(120, def.SliderMax);
                var row = SettingRow.ForOption(
                    def, "0", Save);
                Assert.Equal(0, row.ValueSlider!.Minimum);
                Assert.Equal(120, row.ValueSlider.Maximum);
                Assert.True(row.ValueSlider.IsEnabled);
                // spinner steps the true value by 1
                row.StepUpButton!.RaiseEvent(
                    new RoutedEventArgs(
                        Button.ClickEvent));
                Assert.Equal("1", row.InputBox!.Text);
                row.StepDownButton!.RaiseEvent(
                    new RoutedEventArgs(
                        Button.ClickEvent));
                Assert.Equal("0", row.InputBox.Text);
                // typed value beyond slider: box keeps
                // it, thumb pegs, slider disabled
                var big = SettingRow.ForOption(
                    def, "900", Save);
                Assert.Equal("900", big.InputBox!.Text);
                Assert.Equal(120, big.ValueSlider!.Value);
                Assert.False(big.ValueSlider.IsEnabled);
                // spinner still steps from 900, not 120
                big.StepUpButton!.RaiseEvent(
                    new RoutedEventArgs(
                        Button.ClickEvent));
                Assert.Equal("901", big.InputBox.Text);
            });
        }

        [Fact]
        public void NumericSliderValueDefaultReset()
        {
            WpfTestHost.Run(() =>
            {
                string? saved = null;
                var def = new OptionDef
                {
                    Section = "pet",
                    Key = "scroll_intensity",
                    Label = "scroll intensity %",
                    Group = "pet",
                    Kind = OptionKind.Int,
                    Default = "100",
                    Apply = OptionApply.Live,
                    Min = 0, Max = 200,
                };
                // empty raw = effective default shown,
                // never an empty box (oz dec 19)
                var row = SettingRow.ForOption(def, "",
                    v => { saved = v; return Task
                        .FromResult<string?>(null); });
                var (win, _) = Host(row);
                try
                {
                    Assert.NotNull(row.ValueSlider);
                    Assert.Equal(100,
                        row.ValueSlider!.Value);
                    Assert.Equal("100", row.InputBox!.Text);
                    Assert.Equal("default 100",
                        row.DefaultText.Text);
                    Assert.NotNull(row.ResetButton);
                    // longest pet label not truncated
                    Assert.Equal(TextTrimming.None,
                        row.Label.TextTrimming);
                    row.ValueSlider.Value = 150;
                    Assert.Equal("150", row.InputBox.Text);
                    row.ResetButton!.RaiseEvent(
                        new RoutedEventArgs(
                            Button.ClickEvent));
                    win.Dispatcher.Invoke(() => { },
                        DispatcherPriority.Background);
                    Assert.Equal("100", saved);
                    Assert.Equal("100", row.InputBox.Text);
                }
                finally { win.Close(); }
            });
        }

        [Fact]
        public void BadgeShortTextFullTooltip()
        {
            WpfTestHost.Run(() =>
            {
                var row = SettingRow.ForOption(
                    Def(OptionKind.Text,
                        OptionApply.DaemonReload),
                    "", v => Task.FromResult<string?>(null));
                Assert.Equal("reload", row.Badge.Text);
                Assert.Contains("daemon reload",
                    row.Badge.ToolTip.ToString());
                Assert.Equal("live", SettingRow.BadgeFor(
                    OptionApply.Live).Text);
                Assert.Equal("restart", SettingRow.BadgeFor(
                    OptionApply.Restart).Text);
            });
        }

        [Fact]
        public void ValidationErrorInlineAndClears()
        {
            WpfTestHost.Run(() =>
            {
                var row = SettingRow.ForOption(
                    Def(OptionKind.Text), "1",
                    v => Task.FromResult<string?>(
                        v == "bad" ? "not a number" : null));
                var (win, _) = Host(row);
                try
                {
                    Assert.Equal(Visibility.Collapsed,
                        row.ErrorText.Visibility);
                    row.InputBox!.Text = "bad";
                    row.SetButton!.RaiseEvent(
                        new RoutedEventArgs(
                            Button.ClickEvent));
                    win.Dispatcher.Invoke(() => { },
                        DispatcherPriority.Background);
                    win.UpdateLayout();
                    Assert.Equal(Visibility.Visible,
                        row.ErrorText.Visibility);
                    Assert.Contains("not a number",
                        row.ErrorText.Text);
                    row.InputBox.Text = "7";
                    row.SetButton.RaiseEvent(
                        new RoutedEventArgs(
                            Button.ClickEvent));
                    win.Dispatcher.Invoke(() => { },
                        DispatcherPriority.Background);
                    win.UpdateLayout();
                    Assert.Equal(Visibility.Collapsed,
                        row.ErrorText.Visibility);
                }
                finally { win.Close(); }
            });
        }
    }
}
