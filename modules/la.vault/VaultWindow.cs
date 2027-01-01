using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

namespace CasuDeck.LaVault
{
    // vault notification dialog: metadata +
    // consequence + age, actions open/focus agent
    // prompt and dismiss. no input fields exist here
    // by construction -- plaintext input and sealing
    // belong to the local-agent helper window
    // (class LocalAgentVaultPrompt), which the open
    // action focuses when it is up. dismiss hides the
    // notice daemon-side; the request stays open.
    public sealed class VaultWindow : Window
    {
        private readonly IModuleHostContext _host;
        private readonly TextBlock _heading;
        private readonly TextBlock _body;
        private readonly TextBlock _status;
        private readonly ListBox _list;
        private readonly Button _openButton;
        private readonly Button _dismissButton;
        private readonly DispatcherTimer _ageTimer;
        private List<VaultPromptNotice> _prompts =
            new List<VaultPromptNotice>();
        private string _degraded = "";
        private string _selectedId = "";

        public VaultWindow(IModuleHostContext host)
        {
            _host = host;
            Title = "la.vault";
            Width = 560;
            Height = 460;

            var root = new DockPanel();
            _heading = new TextBlock
            {
                Margin = new Thickness(12, 10, 12, 2),
                FontSize = 16,
                TextWrapping = TextWrapping.Wrap,
                Text = "vault fill prompt",
            };
            DockPanel.SetDock(_heading, Dock.Top);
            root.Children.Add(_heading);

            _status = new TextBlock
            {
                Margin = new Thickness(12, 2, 12, 8),
                TextWrapping = TextWrapping.Wrap,
            };
            DockPanel.SetDock(_status, Dock.Bottom);
            root.Children.Add(_status);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(12, 8, 12, 2),
            };
            _openButton = new Button
            {
                Content = "open agent prompt",
                Padding = new Thickness(14, 6, 14, 6),
                Margin = new Thickness(0, 0, 8, 0),
            };
            _openButton.Click += (_, _) => OpenAgentPrompt();
            actions.Children.Add(_openButton);
            _dismissButton = new Button
            {
                Content = "dismiss (request stays open)",
                Padding = new Thickness(14, 6, 14, 6),
            };
            _dismissButton.Click += (_, _) => Dismiss();
            actions.Children.Add(_dismissButton);
            DockPanel.SetDock(actions, Dock.Bottom);
            root.Children.Add(actions);

            _list = new ListBox
            {
                Margin = new Thickness(12, 4, 12, 4),
                MaxHeight = 110,
            };
            _list.SelectionChanged += (_, _) =>
            {
                if (_list.SelectedItem is string id)
                {
                    _selectedId = id;
                    Render();
                }
            };
            DockPanel.SetDock(_list, Dock.Top);
            root.Children.Add(_list);

            _body = new TextBlock
            {
                Margin = new Thickness(12, 4, 12, 4),
                TextWrapping = TextWrapping.Wrap,
            };
            root.Children.Add(new ScrollViewer
            {
                Content = _body,
                VerticalScrollBarVisibility =
                    ScrollBarVisibility.Auto,
            });
            Content = root;

            // age is shown plainly and keeps moving
            // while the dialog sits open.
            _ageTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(30),
            };
            _ageTimer.Tick += (_, _) => Render();
            _ageTimer.Start();
            Closed += (_, _) => _ageTimer.Stop();
        }

        public void Refresh(
            IReadOnlyList<VaultPromptNotice> prompts,
            string degraded, string selectId = "")
        {
            if (!Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(
                    () => Refresh(prompts, degraded,
                        selectId)));
                return;
            }
            _prompts = prompts.ToList();
            _degraded = degraded ?? "";
            if (selectId != "") _selectedId = selectId;
            if (_prompts.All(p => p.Id != _selectedId))
                _selectedId = _prompts
                    .FirstOrDefault(p => !p.Dismissed)?.Id
                    ?? _prompts.FirstOrDefault()?.Id ?? "";
            _list.Items.Clear();
            foreach (var p in _prompts)
                _list.Items.Add(p.Id);
            _list.SelectedItem = _selectedId;
            Render();
        }

        private VaultPromptNotice? Selected =>
            _prompts.FirstOrDefault(p => p.Id == _selectedId);

        private void Render()
        {
            var n = Selected;
            var now = DateTimeOffset.Now;
            if (n == null)
            {
                _heading.Text = "no vault fill prompts";
                _body.Text =
                    "nothing is waiting. a fill request " +
                    "shows here as a notification; the " +
                    "input itself happens in the agent " +
                    "prompt, never in the deck.";
                _openButton.IsEnabled = false;
                _dismissButton.IsEnabled = false;
            }
            else
            {
                _heading.Text = "vault fill prompt: " +
                    n.DisplayTitle;
                _body.Text = string.Join("\n\n",
                    VaultPrompt.DialogLines(n, now));
                _openButton.IsEnabled = true;
                _dismissButton.IsEnabled = !n.Dismissed;
            }
            var notes = new List<string>();
            if (_prompts.Count > 1)
                notes.Add(_prompts.Count +
                    " prompts waiting");
            if (n != null && n.Dismissed)
                notes.Add("dismissed -- request still open");
            if (_degraded != "")
                notes.Add("degraded: " + _degraded);
            _status.Text = string.Join(" · ", notes);
        }

        private async void OpenAgentPrompt()
        {
            var n = Selected;
            if (n == null) return;
            var err = await _host.SendDaemonVerbAsync(
                "vault-prompt-open",
                "{\"id\":\"" + Escape(n.Id) + "\"}");
            if (err != "")
            {
                _status.Text = "open refused: " + err;
                return;
            }
            // focus the agent-owned helper window when
            // it is up; named honestly when it is not
            // (queued behind another prompt, or helper
            // not running -- the notice stays).
            var hwnd = FindWindow(
                "LocalAgentVaultPrompt", null);
            if (hwnd != IntPtr.Zero)
            {
                ShowWindow(hwnd, 9); // SW_RESTORE
                SetForegroundWindow(hwnd);
                _status.Text =
                    "agent prompt focused -- input " +
                    "happens there";
            }
            else
            {
                _status.Text =
                    "agent prompt window not open yet: " +
                    "the local-agent helper owns input " +
                    "and queues prompts one at a time; " +
                    "this notification stays until " +
                    "filled or cancelled";
            }
            _host.Log("vault prompt open act: " + n.Id +
                " helper_window=" +
                (hwnd != IntPtr.Zero));
        }

        private async void Dismiss()
        {
            var n = Selected;
            if (n == null) return;
            var err = await _host.SendDaemonVerbAsync(
                "vault-prompt-dismiss",
                "{\"id\":\"" + Escape(n.Id) + "\"}");
            _status.Text = err == ""
                ? "dismissed -- request stays open, " +
                  "no expiry; it re-surfaces on " +
                  "redelivery"
                : "dismiss refused: " + err;
        }

        private static string Escape(string s) =>
            s.Replace("\\", "\\\\").Replace("\"", "\\\"");

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(
            string? className, string? windowName);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(
            IntPtr hwnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(
            IntPtr hwnd, int cmd);
    }
}
