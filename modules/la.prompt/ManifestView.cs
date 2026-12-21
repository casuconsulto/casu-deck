using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPrompt
{
    // renderer for interface manifests (casu-deck phase 1,
    // oz dec 15 2026; la.prompt module dec 20 2026
    // extraction -- the prompt surface is its only
    // consumer, so it extracts with the window; the
    // shell keeps manifest file watching/last-good
    // validation behind the v7 seam): realizes the
    // declared object tree with
    // theme tokens, wires couplings to declared functions,
    // and preserves per-object state by id across hot
    // reloads. the manifest says what sits inside what; the
    // renderer owns geometry, focus, and window behavior.
    public sealed class ManifestView
    {
        private readonly InterfaceManifest _manifest;
        private readonly ManifestStateStore _state;
        private readonly Func<string, string?> _stateText;
        private readonly Func<string, bool> _stateBool;
        private readonly Action<ManifestFunction> _invoke;
        private readonly Dictionary<string, FrameworkElement> _controls =
            new Dictionary<string, FrameworkElement>(
                StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Slider> _sliders =
            new Dictionary<string, Slider>(
                StringComparer.OrdinalIgnoreCase);
        private readonly List<(ManifestObject Obj, FrameworkElement El)>
            _bound = new List<(ManifestObject, FrameworkElement)>();

        public FrameworkElement Root { get; }

        public ManifestView(InterfaceManifest manifest,
            ManifestStateStore state,
            Func<string, string?> stateText,
            Func<string, bool> stateBool,
            Action<ManifestFunction> invoke)
        {
            _manifest = manifest;
            _state = state;
            _stateText = stateText;
            _stateBool = stateBool;
            _invoke = invoke;
            Root = Build(manifest.Root);
            RestoreState();
            RefreshBindings();
        }

        public string FieldText(string objectId) =>
            _controls.TryGetValue(objectId, out var el) &&
            el is TextBox box ? box.Text : "";

        // real keyboard focus + caret in the first field
        // (oz dec 16 2026: prompt looked focused -- green
        // border -- but had no caret; logical focus set on
        // Loaded, before the window was activated, does not
        // survive activation). callers invoke this after
        // Show+Activate; we also defer to Background priority
        // so activation settles first. the focus ring is the
        // IsKeyboardFocused trigger, so it can only show when
        // focus is real.
        public TextBox? FirstFieldBox
        {
            get
            {
                foreach (var o in _manifest.Root.Walk())
                    if (o.Type == "field" &&
                        _controls.TryGetValue(o.Id, out var el) &&
                        el is TextBox box)
                        return box;
                return null;
            }
        }

        public void ClearField(string objectId)
        {
            if (_controls.TryGetValue(objectId, out var el) &&
                el is TextBox box)
            {
                box.Text = "";
                box.SelectionStart = 0;
                box.SelectionLength = 0;
            }
        }

        public void SetField(string objectId,
            string text, int selStart, int selLength)
        {
            if (_controls.TryGetValue(objectId,
                    out var el) && el is TextBox box)
            {
                box.Text = text;
                box.SelectionStart = Math.Min(
                    Math.Max(selStart, 0),
                    box.Text.Length);
                box.SelectionLength = Math.Min(
                    Math.Max(selLength, 0),
                    box.Text.Length -
                        box.SelectionStart);
            }
            CaptureState();
        }

        public void FocusFirstField()
        {
            var box = FirstFieldBox;
            if (box == null) return;
            box.Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority
                    .Background,
                new Action(() =>
                {
                    box.Focus();
                    Keyboard.Focus(box);
                    box.CaretIndex = box.Text.Length;
                }));
        }

        // capture focus/scroll/selection/text/toggle/slider
        // into the store before a reload swaps the tree
        public void CaptureState()
        {
            foreach (var o in _manifest.Root.Walk())
            {
                if (!_controls.TryGetValue(o.Id, out var el)) continue;
                var s = _state.Get(_manifest.Module, o.Id) ??
                    new ManifestObjectState();
                s.Focused = el.IsKeyboardFocused;
                switch (el)
                {
                    case TextBox box:
                        s.Text = box.Text;
                        s.SelectionStart = box.SelectionStart;
                        s.SelectionLength = box.SelectionLength;
                        s.Scroll = box.VerticalOffset;
                        break;
                    case CheckBox check:
                        s.Checked = check.IsChecked == true;
                        break;
                    default:
                        if (_sliders.TryGetValue(o.Id, out var slider))
                            s.Number = slider.Value;
                        break;
                }
                _state.Put(_manifest.Module, o.Id, s);
            }
        }

        private void RestoreState()
        {
            FrameworkElement? focus = null;
            foreach (var o in _manifest.Root.Walk())
            {
                var s = _state.Get(_manifest.Module, o.Id);
                if (s == null ||
                    !_controls.TryGetValue(o.Id, out var el)) continue;
                switch (el)
                {
                    case TextBox box:
                        box.Text = s.Text;
                        box.SelectionStart = Math.Min(
                            s.SelectionStart, box.Text.Length);
                        box.SelectionLength = Math.Min(
                            s.SelectionLength,
                            box.Text.Length - box.SelectionStart);
                        box.ScrollToVerticalOffset(s.Scroll);
                        break;
                    case CheckBox check:
                        check.IsChecked = s.Checked;
                        break;
                    default:
                        if (_sliders.TryGetValue(o.Id, out var slider))
                            slider.Value = Math.Min(slider.Maximum,
                                Math.Max(slider.Minimum, s.Number));
                        break;
                }
                if (s.Focused) focus = el;
            }
            // focus is owned by TransientFocus on open;
            // a deferred focus.Focus() here raced it and
            // could move the restored caret/selection
            _ = focus;
        }

        public void RefreshBindings()
        {
            foreach (var (o, el) in _bound)
            {
                if (o.Bind != "" && el is TextBlock text)
                    text.Text = _stateText(o.Bind) ?? "";
                if (o.VisibleWhen != "")
                    el.Visibility = _stateBool(o.VisibleWhen)
                        ? Visibility.Visible : Visibility.Collapsed;
                if (o.EnabledWhen != "")
                    el.IsEnabled = _stateBool(o.EnabledWhen);
            }
        }

        private FrameworkElement Build(ManifestObject o)
        {
            FrameworkElement el;
            switch (o.Type)
            {
                case "stack": el = BuildStack(o); break;
                case "text":
                    el = new TextBlock
                    {
                        Text = o.Text,
                        TextWrapping = TextWrapping.Wrap,
                        Style = Style(o.Role == "heading"
                            ? "HeadingText"
                            : o.Role == "muted"
                                ? "MutedText" : "BaseText"),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    break;
                case "button":
                    var button = new Button
                    {
                        Content = o.Label,
                        Style = Style(o.Primary
                            ? "PrimaryButton" : "ChipButton"),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    WireClick(button, o.OnClick);
                    el = button;
                    break;
                case "field":
                    var box = new TextBox
                    {
                        Style = Style("DarkTextBox"),
                        AcceptsReturn = o.Multiline,
                        TextWrapping = o.Multiline
                            ? TextWrapping.Wrap : TextWrapping.NoWrap,
                        VerticalScrollBarVisibility = o.Multiline
                            ? ScrollBarVisibility.Auto
                            : ScrollBarVisibility.Disabled,
                        // multiline text starts at the top and
                        // the box auto-grows min->max lines,
                        // then scrolls (oz dec 16 2026); the
                        // theme template honors this alignment
                        VerticalContentAlignment = o.Multiline
                            ? VerticalAlignment.Top
                            : VerticalAlignment.Center,
                    };
                    if (o.Multiline)
                    {
                        box.MinHeight = ManifestFieldSizing
                            .HeightForLines(ManifestFieldSizing
                                .EffectiveMinLines(o));
                        box.MaxHeight = ManifestFieldSizing
                            .HeightForLines(ManifestFieldSizing
                                .EffectiveMaxLines(o));
                        box.VerticalAlignment =
                            VerticalAlignment.Top;
                    }
                    box.TextChanged += (_, _) => RefreshBindings();
                    if (o.OnSubmit != "")
                        box.PreviewKeyDown += (_, e) =>
                        {
                            if (e.Key == Key.Enter &&
                                (Keyboard.Modifiers &
                                 ModifierKeys.Control) != 0)
                            {
                                e.Handled = true;
                                Invoke(o.OnSubmit);
                            }
                        };
                    if (o.Placeholder != "")
                    {
                        // watermark, top-aligned like the text;
                        // a hint, never a submittable value
                        var hint = new TextBlock
                        {
                            Text = o.Placeholder,
                            Style = Style("MutedText"),
                            // same size/origin as typed text:
                            // 12px at border 1 + padding 7,5
                            // = (8,6) top-aligned; single-line
                            // centers with no top margin (a 6px
                            // top margin shifted the centered
                            // hint down 3px)
                            FontSize = 12,
                            Margin = o.Multiline
                                ? new Thickness(10, 6, 0, 0)
                                : new Thickness(10, 0, 0, 0),
                            IsHitTestVisible = false,
                            VerticalAlignment = o.Multiline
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
                        hint.Visibility = box.Text == ""
                            ? Visibility.Visible
                            : Visibility.Collapsed;
                        el = grid;
                        // state/focus lookups key off the box
                        _controls[o.Id] = box;
                        if (o.Tooltip != "") el.ToolTip = o.Tooltip;
                        if (o.Bind != "" || o.VisibleWhen != "" ||
                            o.EnabledWhen != "")
                            _bound.Add((o, el));
                        return el;
                    }
                    el = box;
                    break;
                case "toggle":
                    var check = new CheckBox
                    {
                        Content = o.Label,
                        IsChecked = o.Checked,
                        Style = Style("DarkCheckBox"),
                        VerticalAlignment = VerticalAlignment.Center,
                    };
                    WireClick(check, o.OnClick);
                    el = check;
                    break;
                case "slider":
                    var panel = new StackPanel();
                    if (o.Label != "")
                        panel.Children.Add(new TextBlock
                        {
                            Text = o.Label,
                            Style = Style("MutedText"),
                        });
                    var slider = new Slider
                    {
                        Minimum = o.Min,
                        Maximum = o.Max,
                        Value = Math.Min(o.Max, Math.Max(o.Min, o.Value)),
                        TickFrequency = o.Step > 0 ? o.Step : 0,
                        IsSnapToTickEnabled = o.Step > 0,
                        Style = Style("DarkSlider"),
                    };
                    _sliders[o.Id] = slider;
                    panel.Children.Add(slider);
                    el = panel;
                    break;
                case "separator":
                    el = new Border
                    {
                        Height = 1,
                        Background = (System.Windows.Media.Brush)
                            Application.Current.FindResource("Line"),
                    };
                    break;
                default: // spacer
                    el = new Grid();
                    break;
            }
            if (o.Tooltip != "") el.ToolTip = o.Tooltip;
            else if (o.Placeholder != "") el.ToolTip = o.Placeholder;
            _controls[o.Id] = el;
            if (o.Bind != "" || o.VisibleWhen != "" ||
                o.EnabledWhen != "")
                _bound.Add((o, el));
            return el;
        }

        private FrameworkElement BuildStack(ManifestObject o)
        {
            var grid = new Grid();
            bool row = o.Orientation == "row";
            for (int i = 0; i < o.Children.Count; i++)
            {
                var child = o.Children[i];
                bool star = child.Grow || child.Type == "spacer";
                var length = star
                    ? new GridLength(1, GridUnitType.Star)
                    : GridLength.Auto;
                if (row) grid.ColumnDefinitions.Add(
                    new ColumnDefinition { Width = length });
                else grid.RowDefinitions.Add(
                    new RowDefinition { Height = length });
                var el = Build(child);
                double gap = i == 0 ? 0 : o.Spacing;
                el.Margin = row
                    ? new Thickness(gap, 0, 0, 0)
                    : new Thickness(0, gap, 0, 0);
                if (row) Grid.SetColumn(el, i);
                else Grid.SetRow(el, i);
                grid.Children.Add(el);
            }
            _controls[o.Id] = grid;
            if (o.VisibleWhen != "" || o.EnabledWhen != "")
                _bound.Add((o, grid));
            return grid;
        }

        private void WireClick(System.Windows.Controls.Primitives.ButtonBase control,
            string functionId)
        {
            if (functionId == "") return;
            control.Click += (_, _) => Invoke(functionId);
        }

        private void Invoke(string functionId)
        {
            var fn = _manifest.Function(functionId);
            if (fn != null) _invoke(fn);
        }

        private static Style Style(string key) =>
            (Style)Application.Current.FindResource(key);
    }
}
