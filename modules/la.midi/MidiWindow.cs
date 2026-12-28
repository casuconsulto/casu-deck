using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using CasuDeck.Contracts;

namespace CasuDeck.LaMidi
{
    // la.midi surface (oz dec 21 2026
    // 02:16-02:17 cst): on-screen display
    // for the trackist typing keyboard --
    // mode/octave/root/held notes/key map --
    // plus explicit arm. capture ONLY while
    // armed AND this window focused; esc
    // disarms (esc again closes); focus loss
    // disarms. no armed badge anywhere else
    // (trackist no-badge rule): the window
    // itself is the indicator. code-built,
    // no xaml/baml; theme styles by name.
    //
    // stuck-note invariant: engine releases
    // on octave/transpose/mode/root change;
    // disarm/focus-loss/drain release +
    // panic cc123; port/channel change
    // releases on the old port first.
    public sealed class MidiWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly Action _onChanged;
        private readonly WinMmMidiOut _out =
            new WinMmMidiOut();
        private readonly MidiKeyboardEngine
            _engine;
        private readonly ComboBox _modeCombo;
        private readonly ComboBox _rootCombo;
        private readonly ComboBox _portCombo;
        private readonly TextBlock _octaveText;
        private readonly TextBlock _heldText;
        private readonly TextBlock _status;
        private readonly TextBlock _keyMap;
        private readonly Button _armButton;
        private List<MidiPortInfo> _ports =
            new List<MidiPortInfo>();
        private bool _armed;
        private bool _closed;
        private bool _syncing;

        internal bool IsOpen => IsVisible &&
            !_closed;
        internal bool Armed => _armed;
        internal string StatusText => _status.Text;
        internal MidiKeyboardEngine Engine =>
            _engine;

        public MidiWindow(IModuleHostContext host,
            Action onChanged)
        {
            _host = host;
            _onChanged = onChanged;
            var cfg = host.GetMidiConfig();
            _engine = new MidiKeyboardEngine(_out,
                MidiConfigResolve.Mode(cfg,
                    host.Log),
                MidiConfigResolve.Root(cfg,
                    host.Log),
                cfg.Octave, cfg.Velocity);
            Title = "midi keyboard";
            Width = 680;
            Height = 520;
            MinWidth = 520;
            MinHeight = 420;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode =
                ResizeMode.CanResizeWithGrip;
            ShowInTaskbar = false;
            Topmost = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;

            var heading = new TextBlock
            {
                Text = "midi keyboard",
                Style = (Style)FindResource(
                    "HeadingText"),
                VerticalAlignment =
                    VerticalAlignment.Center,
            };
            _armButton = MakeButton("arm",
                "arm key capture (window must " +
                "stay focused; esc disarms)",
                ToggleArm);
            var panic = MakeButton("panic",
                "all notes off + cc123", Panic);
            var closeX = MakeButton("×",
                "close (disarms first)", () =>
                {
                    Disarm("close");
                    Close();
                });
            closeX.MinWidth = 34;
            var headerButtons = new StackPanel
            {
                Orientation =
                    Orientation.Horizontal,
                HorizontalAlignment =
                    HorizontalAlignment.Right,
            };
            headerButtons.Children.Add(_armButton);
            headerButtons.Children.Add(panic);
            headerButtons.Children.Add(closeX);
            var header = new Grid
            {
                Background = Brushes.Transparent,
            };
            header.Children.Add(heading);
            header.Children.Add(headerButtons);
            header.MouseLeftButtonDown +=
                (_, e) =>
                {
                    if (e.ButtonState ==
                            MouseButtonState
                                .Pressed &&
                        e.OriginalSource is not
                            Button)
                        DragMove();
                };

            _modeCombo = MakeCombo(
                MidiScales.All.Select(s =>
                    s.Id).ToArray(),
                _engine.Scale.Id);
            _modeCombo.SelectionChanged +=
                (_, _) =>
                {
                    if (_syncing) return;
                    var id = _modeCombo
                        .SelectedItem as string;
                    _engine.SetMode(MidiScales
                        .ByIdOrDefault(id));
                    Refresh();
                    _onChanged();
                };
            _rootCombo = MakeCombo(MidiRoot.Names,
                MidiRoot.Name(_engine.Root));
            _rootCombo.SelectionChanged +=
                (_, _) =>
                {
                    if (_syncing) return;
                    if (MidiRoot.TryParse(
                            _rootCombo.SelectedItem
                                as string,
                            out var root))
                        _engine.SetRootOctave(root,
                            _engine.Octave);
                    Refresh();
                    _onChanged();
                };
            var octaveDown = MakeButton("oct -",
                "octave down (kp2)", () =>
                {
                    _engine.ShiftOctave(-1);
                    Refresh();
                    _onChanged();
                });
            var octaveUp = MakeButton("oct +",
                "octave up (kp8)", () =>
                {
                    _engine.ShiftOctave(1);
                    Refresh();
                    _onChanged();
                });
            _octaveText = new TextBlock
            {
                Style = (Style)FindResource(
                    "MutedText"),
                VerticalAlignment =
                    VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 8, 0),
            };
            var controls = new WrapPanel
            {
                Margin = new Thickness(0, 10, 0, 0),
            };
            controls.Children.Add(Label("mode"));
            controls.Children.Add(_modeCombo);
            controls.Children.Add(Label("root"));
            controls.Children.Add(_rootCombo);
            controls.Children.Add(octaveDown);
            controls.Children.Add(_octaveText);
            controls.Children.Add(octaveUp);

            _portCombo = MakeCombo(
                Array.Empty<string>(), null);
            _portCombo.MinWidth = 240;
            _portCombo.SelectionChanged +=
                (_, _) =>
                {
                    if (_syncing) return;
                    OpenSelectedPort();
                    Refresh();
                };
            var refreshPorts = MakeButton(
                "refresh ports",
                "re-enumerate midi outputs",
                () =>
                {
                    RefreshPorts(
                        keepSelection: true);
                    Refresh();
                });
            var portRow = new WrapPanel
            {
                Margin = new Thickness(0, 8, 0, 0),
            };
            portRow.Children.Add(Label("port"));
            portRow.Children.Add(_portCombo);
            portRow.Children.Add(refreshPorts);

            _heldText = new TextBlock
            {
                Margin = new Thickness(0, 10, 0, 0),
                Style = (Style)FindResource(
                    "MutedText"),
                Text = "held: -",
            };
            _keyMap = new TextBlock
            {
                Margin = new Thickness(0, 8, 0, 0),
                Style = (Style)FindResource(
                    "MutedText"),
                FontFamily = new FontFamily(
                    "Consolas"),
                FontSize = 12,
            };
            _status = new TextBlock
            {
                Margin = new Thickness(0, 8, 0, 0),
                Style = (Style)FindResource(
                    "MutedText"),
                TextWrapping = TextWrapping.Wrap,
            };

            var stack = new StackPanel();
            stack.Children.Add(header);
            stack.Children.Add(controls);
            stack.Children.Add(portRow);
            stack.Children.Add(_heldText);
            stack.Children.Add(_keyMap);
            stack.Children.Add(_status);
            var border = new Border
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness =
                    new Thickness(1),
                Padding = new Thickness(16),
                Child = new ScrollViewer
                {
                    Content = stack,
                    VerticalScrollBarVisibility =
                        ScrollBarVisibility.Auto,
                },
            };
            border.SetResourceReference(
                Border.BackgroundProperty, "Bg");
            border.SetResourceReference(
                Border.BorderBrushProperty, "Line");
            Content = border;

            PreviewKeyDown += OnPreviewKeyDown;
            PreviewKeyUp += OnPreviewKeyUp;
            Deactivated += (_, _) =>
            {
                if (_armed) Disarm("focus loss");
            };
            Closed += (_, _) =>
            {
                _closed = true;
                Disarm("closed");
            };
            LocationChanged += (_, _) =>
                _onChanged();
            SizeChanged += (_, _) => _onChanged();

            RefreshPorts(keepSelection: false);
            Refresh();
        }

        private TextBlock Label(string text) =>
            new TextBlock
            {
                Text = text,
                Style = (Style)FindResource(
                    "MutedText"),
                VerticalAlignment =
                    VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0),
            };

        private Button MakeButton(string text,
            string tip, Action onClick)
        {
            var b = new Button
            {
                Content = text,
                ToolTip = tip,
                MinWidth = 64,
                Margin = new Thickness(6, 0, 0, 0),
                Style = (Style)FindResource(
                    "ChipButton"),
                Focusable = false,
            };
            b.Click += (_, _) => onClick();
            return b;
        }

        private ComboBox MakeCombo(
            string[] items, string? selected)
        {
            var combo = new ComboBox
            {
                MinWidth = 150,
                Margin = new Thickness(0, 0, 10, 0),
                Style = (Style)FindResource(
                    "DarkComboBox"),
                Focusable = false,
            };
            foreach (var item in items)
                combo.Items.Add(item);
            if (selected != null)
                combo.SelectedItem = selected;
            return combo;
        }

        // ---- ports ----

        internal void RefreshPorts(
            bool keepSelection)
        {
            var cfg = _host.GetMidiConfig();
            var previous = keepSelection
                ? _out.OpenPortName
                : null;
            _ports = WinMmMidiOut.Enumerate();
            var selection = MidiPorts.Select(
                _ports,
                previous ?? cfg.Port);
            _syncing = true;
            try
            {
                _portCombo.Items.Clear();
                foreach (var p in _ports)
                    _portCombo.Items.Add(p.Name);
                if (selection.Port != null)
                    _portCombo.SelectedItem =
                        selection.Port.Name;
            }
            finally
            {
                _syncing = false;
            }
            if (selection.Port == null)
            {
                _engine.ReleaseAll(panic: true);
                _out.Close();
                _status.Text = selection.Reason;
                _host.Log("la.midi no port: " +
                    selection.Reason);
                return;
            }
            OpenPort(selection.Port,
                cfg.Channel, selection.Reason);
        }

        private void OpenSelectedPort()
        {
            var name = _portCombo.SelectedItem
                as string;
            var port = _ports.FirstOrDefault(p =>
                p.Name == name);
            if (port == null) return;
            OpenPort(port,
                _host.GetMidiConfig().Channel,
                "selected in window");
        }

        private void OpenPort(MidiPortInfo port,
            int channel, string reason)
        {
            // release on the old port before
            // switching: no stuck notes there
            _engine.ReleaseAll(panic: true);
            var error = _out.Open(port, channel);
            if (error != null)
            {
                _status.Text = error;
                _host.Log("la.midi " + error);
                return;
            }
            _host.Log("la.midi port open: \"" +
                port.Name + "\" channel " +
                channel + " (" + reason + ")");
        }

        // config changed live: port/channel/
        // velocity/mode/root/octave re-apply,
        // releases first where geometry moves
        internal void ApplyConfig()
        {
            var cfg = _host.GetMidiConfig();
            _engine.SetVelocity(cfg.Velocity);
            _engine.SetMode(MidiConfigResolve
                .Mode(cfg, _host.Log));
            _engine.SetRootOctave(
                MidiConfigResolve.Root(cfg,
                    _host.Log),
                cfg.Octave);
            if (_out.IsOpen &&
                _out.Channel != cfg.Channel)
            {
                _engine.ReleaseAll(panic: true);
                _out.SetChannel(cfg.Channel);
            }
            var selection = MidiPorts.Select(
                _ports, cfg.Port);
            if (selection.Port != null &&
                selection.Port.Name !=
                    _out.OpenPortName)
                OpenPort(selection.Port,
                    cfg.Channel,
                    selection.Reason);
            Refresh();
        }

        // ---- arm / capture ----

        internal void ToggleArm()
        {
            if (_armed) Disarm("toggle");
            else Arm();
        }

        internal void Arm()
        {
            _armed = true;
            _armButton.Content = "disarm (esc)";
            Activate();
            Focus();
            Refresh();
            _host.Log("la.midi armed: mode=" +
                _engine.Scale.Id + " root=" +
                MidiRoot.Name(_engine.Root) +
                " octave=" + _engine.Octave +
                " port=" +
                (_out.OpenPortName ?? "none"));
        }

        internal void Disarm(string why)
        {
            if (!_armed && !_engine.AnyHeld)
                return;
            _armed = false;
            _engine.Disarm();
            _armButton.Content = "arm";
            Refresh();
            _host.Log("la.midi disarmed (" +
                why + "); all notes off");
        }

        internal void Panic()
        {
            _engine.ReleaseAll(panic: true);
            Refresh();
            _host.Log("la.midi panic: all " +
                "notes off + cc123");
        }

        private void OnPreviewKeyDown(
            object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (_armed)
                    Disarm("esc");
                else
                    Close();
                e.Handled = true;
                return;
            }
            if (!_armed || !IsActive) return;
            if ((Keyboard.Modifiers &
                    (ModifierKeys.Control |
                     ModifierKeys.Alt |
                     ModifierKeys.Windows)) != 0)
                return;
            var code = CodeFor(e);
            if (code == null) return;
            var result = _engine.KeyDown(code,
                e.IsRepeat);
            if (result != "unmapped")
            {
                e.Handled = true;
                Refresh();
                if (result is "octave" or
                    "transpose")
                    _onChanged();
            }
        }

        private void OnPreviewKeyUp(
            object sender, KeyEventArgs e)
        {
            if (!_armed) return;
            var code = CodeFor(e);
            if (code == null) return;
            if (_engine.KeyUp(code) == "note")
            {
                e.Handled = true;
                Refresh();
            }
        }

        private static string? CodeFor(
            KeyEventArgs e)
        {
            var vk = KeyInterop
                .VirtualKeyFromKey(e.Key);
            var code = MidiKeyCodes
                .FromVirtualKey(vk);
            if (code != null) return code;
            // fallback: wpf key names for the
            // mapped set (us layout assumption)
            return e.Key switch
            {
                Key.OemComma => "Comma",
                Key.OemPeriod => "Period",
                Key.OemQuestion => "Slash",
                Key.OemSemicolon => "Semicolon",
                Key.OemQuotes => "Quote",
                Key.OemOpenBrackets =>
                    "BracketLeft",
                Key.OemCloseBrackets =>
                    "BracketRight",
                Key.OemMinus => "Minus",
                Key.OemPlus => "Equal",
                Key.OemBackslash => "Backslash",
                Key.NumPad0 => "Numpad0",
                Key.NumPad2 => "Numpad2",
                Key.NumPad4 => "Numpad4",
                Key.NumPad6 => "Numpad6",
                Key.NumPad8 => "Numpad8",
                _ => null,
            };
        }

        // test seam: drive capture without
        // synthesizing wpf key events
        internal string SimulateKeyDown(
            string code, bool repeat = false)
        {
            if (!_armed) return "disarmed";
            var result = _engine.KeyDown(code,
                repeat);
            Refresh();
            return result;
        }

        internal string SimulateKeyUp(
            string code)
        {
            var result = _engine.KeyUp(code);
            Refresh();
            return result;
        }

        internal void Refresh()
        {
            _syncing = true;
            try
            {
                _modeCombo.SelectedItem =
                    _engine.Scale.Id;
                _rootCombo.SelectedItem =
                    MidiRoot.Name(_engine.Root);
            }
            finally
            {
                _syncing = false;
            }
            _octaveText.Text = "octave " +
                _engine.Octave + " · root " +
                MidiRoot.Name(_engine.Root) +
                " · " + _engine.Scale.Name;
            var held = _engine.HeldNotes;
            _heldText.Text = "held: " +
                (held.Count == 0
                    ? "-"
                    : string.Join(" ", held
                        .Select(MidiRoot
                            .NoteName)));
            var rows = MidiKeyboard.KeyMapRows(
                _engine.Scale, _engine.Root,
                _engine.Octave);
            _keyMap.Text = string.Join("\n",
                rows.Select(row => string.Join(
                    "  ", row.Select(cell =>
                        cell.Key + ":" +
                        cell.Note))));
            var cfg = _host.GetMidiConfig();
            _status.Text =
                (_armed
                    ? "armed -- typing keys play; "
                      + "esc disarms. "
                    : "disarmed -- arm to capture "
                      + "keys. ") +
                (_out.IsOpen
                    ? "port \"" +
                      _out.OpenPortName +
                      "\" ch " + cfg.Channel +
                      " vel " + cfg.Velocity +
                      ". kp2/kp8 octave, " +
                      "kp4/kp6 transpose, " +
                      "backslash/kp0 all-off."
                    : MidiPorts
                        .NoVirtualGuidance);
        }

        internal void DrainWindow()
        {
            Disarm("drain");
            _engine.ReleaseAll(panic: true);
            _out.Close();
            PreviewKeyDown -= OnPreviewKeyDown;
            PreviewKeyUp -= OnPreviewKeyUp;
            try { Close(); } catch { }
        }
    }
}
