using System;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Laplaya.Core;
using LaplayaWpf.Services;

namespace LaplayaWpf.Cast
{
    // la.cast surface (docs/la-cast.md slice 1): one
    // small transient window -- youtube url box, channel
    // name box, remote key grid, input row, type-to-tv
    // box. no tv logic here: every button is a daemon
    // verb; the outcome lands as a toast + bar chip via
    // status.cast/message. oz-initiated, so no approval
    // card (agent lane cards daemon-side).
    public sealed class CastWindow : Window
    {
        private readonly Func<string, JsonObject?,
            Task<string>> _send;
        private readonly TextBox _youtube;
        private readonly TextBox _channel;
        private readonly TextBox _text;
        private readonly TextBlock _status;

        public CastWindow(
            Func<string, JsonObject?, Task<string>> send)
        {
            _send = send;
            Title = "casu-deck la.cast";
            Width = 420;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            Topmost = false;
            ShowInTaskbar = false;
            WindowStartupLocation =
                WindowStartupLocation.CenterScreen;

            var heading = new TextBlock
            {
                Text = "la.cast -- tv",
                Style = (Style)FindResource(
                    "HeadingText"),
            };
            var close = new Button
            {
                Content = "close (esc)",
                Style = (Style)FindResource(
                    "ChipButton"),
                HorizontalAlignment =
                    HorizontalAlignment.Right,
            };
            close.Click += (_, _) => Close();
            var header = new Grid();
            header.Children.Add(heading);
            header.Children.Add(close);

            _youtube = Box(
                "youtube url or video id; enter plays");
            _youtube.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    _ = SendAsync("cast-youtube",
                        Protocol.CastYouTubeArgs(
                            _youtube.Text.Trim()));
                    e.Handled = true;
                }
            };
            var youtubeRow = Row(_youtube,
                Btn("play on tv", () => SendAsync(
                    "cast-youtube",
                    Protocol.CastYouTubeArgs(
                        _youtube.Text.Trim()))));

            _channel = Box(
                "channel name (youtube, netflix, ...); " +
                "enter launches");
            _channel.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    _ = SendAsync("cast-launch",
                        Protocol.CastLaunchArgs(
                            _channel.Text.Trim()));
                    e.Handled = true;
                }
            };
            var channelRow = Row(_channel,
                Btn("launch", () => SendAsync(
                    "cast-launch",
                    Protocol.CastLaunchArgs(
                        _channel.Text.Trim()))));

            var remote = new Grid
            {
                Margin = new Thickness(0, 10, 0, 0),
            };
            for (var i = 0; i < 3; i++)
                remote.ColumnDefinitions.Add(
                    new ColumnDefinition
                    {
                        Width = new GridLength(1,
                            GridUnitType.Star),
                    });
            var keys = new[]
            {
                ("home", "home"), ("back", "back"),
                ("info", "info"),
                ("", ""), ("up", "up"), ("", ""),
                ("left", "left"), ("ok", "ok"),
                ("right", "right"),
                ("", ""), ("down", "down"), ("", ""),
                ("rev", "rev"), ("play/pause", "play"),
                ("fwd", "fwd"),
                ("replay", "replay"), ("input", "input"),
                ("power", "power"),
            };
            for (var i = 0; i < keys.Length; i++)
            {
                var row = i / 3;
                if (i % 3 == 0)
                    remote.RowDefinitions.Add(
                        new RowDefinition
                        {
                            Height = GridLength.Auto,
                        });
                if (keys[i].Item2 == "") continue;
                var key = keys[i].Item2;
                var b = Btn(keys[i].Item1, () =>
                    key == "input"
                        ? SendAsync("cast-input",
                            Protocol.CastInputArgs(""))
                        : key == "power"
                            ? SendAsync("cast-power", null)
                            : SendAsync("cast-remote",
                                Protocol.CastRemoteArgs(
                                    key)));
                b.Margin = new Thickness(2);
                Grid.SetRow(b, row);
                Grid.SetColumn(b, i % 3);
                remote.Children.Add(b);
            }

            var volume = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 6, 0, 0),
            };
            volume.Children.Add(Btn("vol -", () =>
                SendAsync("cast-volume-down", null)));
            volume.Children.Add(Btn("mute", () =>
                SendAsync("cast-mute", null)));
            volume.Children.Add(Btn("vol +", () =>
                SendAsync("cast-volume-up", null)));
            volume.Children.Add(Btn("status", () =>
                SendAsync("cast-status", null)));

            var inputs = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 6, 0, 0),
            };
            foreach (var input in new[]
            {
                "hdmi1", "hdmi2", "hdmi3", "hdmi4",
                "tuner", "av",
            })
            {
                var name = input;
                inputs.Children.Add(Btn(name, () =>
                    SendAsync("cast-input",
                        Protocol.CastInputArgs(name))));
            }

            _text = Box(
                "type on tv (keyboard up on tv); " +
                "enter sends");
            _text.PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    _ = SendAsync("cast-text",
                        Protocol.CastTextArgs(_text.Text));
                    e.Handled = true;
                }
            };
            var textRow = Row(_text,
                Btn("type", () => SendAsync("cast-text",
                    Protocol.CastTextArgs(_text.Text))));

            _status = new TextBlock
            {
                Style = (Style)FindResource(
                    "MutedText"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 10, 0, 0),
                Text = "outcome lands as a toast + " +
                    "the tv chip on the bar. first " +
                    "command discovers the tv (ssdp); " +
                    "[cast] ip in the ini bypasses " +
                    "discovery.",
            };

            var stack = new StackPanel();
            stack.Children.Add(header);
            stack.Children.Add(youtubeRow);
            stack.Children.Add(channelRow);
            stack.Children.Add(remote);
            stack.Children.Add(volume);
            stack.Children.Add(inputs);
            stack.Children.Add(textRow);
            stack.Children.Add(_status);

            Content = new Border
            {
                Background = (Brush)FindResource("Bg"),
                BorderBrush = (Brush)FindResource(
                    "Line"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(16),
                Child = stack,
            };

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                    e.Handled = true;
                }
            };
            WindowDrag.Attach(this);
        }

        // focus: youtube | launch | remote | input
        public void FocusSection(string focus)
        {
            switch (focus)
            {
                case "launch":
                    _channel.Focus();
                    _channel.SelectAll();
                    break;
                case "remote":
                case "input":
                    Focus();
                    break;
                default:
                    _youtube.Focus();
                    _youtube.SelectAll();
                    break;
            }
        }

        private TextBox Box(string tooltip) => new TextBox
        {
            Style = (Style)FindResource("DarkTextBox"),
            ToolTip = tooltip,
        };

        private Grid Row(TextBox box, Button button)
        {
            var grid = new Grid
            {
                Margin = new Thickness(0, 10, 0, 0),
            };
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1,
                    GridUnitType.Star),
            });
            grid.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = GridLength.Auto,
            });
            Grid.SetColumn(box, 0);
            Grid.SetColumn(button, 1);
            button.Margin = new Thickness(6, 0, 0, 0);
            grid.Children.Add(box);
            grid.Children.Add(button);
            return grid;
        }

        private Button Btn(string label,
            Func<Task> action)
        {
            var b = new Button
            {
                Content = label,
                Style = (Style)FindResource(
                    "ChipButton"),
                Margin = new Thickness(0, 0, 6, 0),
            };
            b.Click += async (_, _) => await action();
            return b;
        }

        private async Task SendAsync(string cmd,
            JsonObject? args)
        {
            _status.Text = "sending " + cmd + "...";
            var error = await _send(cmd, args);
            _status.Text = error != ""
                ? error
                : cmd + " sent; outcome as toast + " +
                  "tv chip";
        }
    }
}
