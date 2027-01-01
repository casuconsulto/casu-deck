using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Threading.Tasks;
using CasuDeck.Contracts;
using CasuDeck.LaIrc;
using Laplaya.Core.Hub;
using LaplayaWpf.Windows;
using Xunit;

namespace Laplaya.Wpf.Tests
{
    // la.irc slide-out (oz dec 16 2026; module since
    // dec 20 extraction): loose xaml must load and
    // construct without touching the network (client
    // starts on first show, not in the constructor) --
    // the class of bug core tests cannot see. fake
    // host lends the contracts v4 seam; editor mode
    // rides LAPLAYA_EDITOR_MODE like the shell config
    // resolver did.
    public sealed class IrcWindowTests
    {
        private sealed class FakeHost : IModuleHostContext
        {
            public string ModuleId => "la.irc";
            public int Generation => 1;
            public string Source => "bundled";
            public string ModuleDir => "";
            public string InstallDir => "";
            public string CacheDir => "";
            public Dictionary<string, string> BouncerIni
                { get; } = new Dictionary<string, string>();
            public List<string> Logs { get; } =
                new List<string>();
            public List<string> Registered { get; } =
                new List<string>();
            public void Log(string message) =>
                Logs.Add(message);
            public void LogError(string message,
                Exception? error) =>
                Logs.Add(message + ": " + error);
            public string? GetIniValue(string section,
                string key) =>
                section == "bouncer" &&
                BouncerIni.TryGetValue(key, out var v)
                    ? v : null;
            public IReadOnlyDictionary<string, string>
                GetIniSection(string section) =>
                section == "bouncer"
                    ? BouncerIni
                    : new Dictionary<string, string>();
            public Task SetIniValuesAsync(
                IReadOnlyList<ModuleIniWrite> writes)
            {
                foreach (var w in writes)
                    if (w.Section == "bouncer")
                    {
                        if (w.Value == null)
                            BouncerIni.Remove(w.Key);
                        else BouncerIni[w.Key] = w.Value;
                    }
                return Task.CompletedTask;
            }
            public IModuleWindowHandle RegisterWindow(
                object window,
                ModuleWindowDescriptor descriptor,
                Action<bool>? onFullscreenChanged = null)
            {
                Registered.Add(descriptor.Key);
                return new DeadHandle(descriptor.Key);
            }
            public void RequestOptions(string focusGroup)
                { }
            public void RequestPalette(string mode) { }
            public IDisposable SubscribeAudio(
                Action<AudioBandsFrame> cb) =>
                new NoopDisposable();
            public bool CeremonyActive => false;
            public IDisposable SubscribeKeycaps(
                Action<KeycapEvent> cb,
                Action<bool> ceremony) =>
                new NoopDisposable();
            public IrcConfigSnapshot GetIrcConfig() =>
                new IrcConfigSnapshot
                {
                    EditorMode = Environment
                        .GetEnvironmentVariable(
                            "LAPLAYA_EDITOR_MODE")
                        ?? "readline",
                };
            public void ShowInfo(string message) { }
            public void ShowError(string message) { }
            private sealed class NoopDisposable :
                IDisposable
            {
                public void Dispose() { }
            }
            private sealed class DeadHandle :
                IModuleWindowHandle
            {
                public DeadHandle(string key) => Key = key;
                public string Key { get; }
                public bool IsFullscreenHidden => false;
                public void SetPinned(bool pinned) { }
                public void Dispose() { }
            }
        }

        [Fact]
        public void ConstructionLoadsWithoutNetwork()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var window = new IrcWindow(new FakeHost());
                Assert.NotNull(
                    (TextBox)window.FindName("Composer"));
                // identity gate, not a credential
                // prompt: pair panel + pair/retry
                Assert.NotNull(
                    (Border)window.FindName("PairPanel"));
                Assert.NotNull(
                    (Button)window.FindName(
                        "PairDeviceBtn"));
                Assert.NotNull(
                    (Button)window.FindName(
                        "PairRetryBtn"));
                Assert.Null(
                    window.FindName("PasscodeBox"));
                Assert.NotNull(
                    (ListBox)window.FindName("ConvList"));
                Assert.True(window.MinWidth >= 760);
                // enter sends; send button opt-in only
                // (oz dec 16 23:06 cst)
                var sendBtn = (Button)window
                    .FindName("SendBtn");
                Assert.NotNull(sendBtn);
                Assert.Equal(Visibility.Collapsed,
                    sendBtn.Visibility);
                // closing hides (connection survives); force
                // teardown for the test host via Hide + GC is
                // enough -- process exits with the suite
                window.Hide();
            });
        }

        // oz dec 16 21:49 cst: plain wheel over an inline
        // ansi block ate the scroll -- the message list
        // stopped moving under it. the embedded horizontal
        // viewer must bubble plain wheel to MsgScroll.
        [Fact]
        public void InlineAnsiWheelScrollsMessages()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var window = new IrcWindow(new FakeHost());
                var flags = BindingFlags.NonPublic |
                    BindingFlags.Instance;
                window.Session.AnsiInline = true;
                var messageRow = typeof(IrcSurface).GetMethod(
                    "MessageRow", flags)!;
                var msgPanel = (StackPanel)window
                    .FindName("MsgPanel");
                var msgScroll = (ScrollViewer)window
                    .FindName("MsgScroll");
                ScrollViewer? artScroll = null;
                for (int i = 0; i < 60; i++)
                {
                    var m = new IrcMessage
                    {
                        Id = "m" + i,
                        Type = "privmsg",
                        Nick = "alice",
                        Text = "line " + i,
                        Channel = "#tcpdirect",
                    };
                    msgPanel.Children.Add(
                        (UIElement)messageRow.Invoke(
                            window.Surface, new object[] { m })!);
                }
                var art = new IrcMessage
                {
                    Id = "art",
                    Type = "privmsg",
                    Nick = "alice",
                    Text = "art",
                    Channel = "#tcpdirect",
                    IsArt = true,
                    ArtLines = new List<string>
                    {
                        "#####", "#   #", "#####",
                    },
                };
                var artRow = (UIElement)messageRow.Invoke(
                    window.Surface, new object[] { art })!;
                msgPanel.Children.Add(artRow);
                artScroll = FindScrollViewer(artRow);
                Assert.NotNull(artScroll);

                window.Show();
                try
                {
                    window.UpdateLayout();
                    msgScroll.ScrollToBottom();
                    window.UpdateLayout();
                    double before = msgScroll.VerticalOffset;
                    Assert.True(before > 0,
                        "message list should overflow");
                    var args = new MouseWheelEventArgs(
                        Mouse.PrimaryDevice, 0, 120)
                    {
                        RoutedEvent =
                            UIElement.PreviewMouseWheelEvent,
                    };
                    artScroll!.RaiseEvent(args);
                    window.UpdateLayout();
                    Assert.True(args.Handled);
                    Assert.True(
                        msgScroll.VerticalOffset < before,
                        "wheel up over inline ansi should " +
                        "scroll the message list up");
                }
                finally { window.Hide(); }
            });
        }

        // oz dec 16 23:31 cst screenshot (build 124,
        // pre-reserve): pin label hovering over "pop out"
        // in the irc header row. the reserve fix must
        // cover the whole header -- ansi inline, notify,
        // search, pop out, close -- not just a lone close
        // button: pin sits in its reserved strip right of
        // close, intersecting nothing, at default and
        // minimum widths, pinned and unpinned.
        [Fact]
        public void PinReserveClearsWholeIrcHeaderRow()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var window = new IrcWindow(new FakeHost());
                // same attach module Initialize uses via
                // host.AttachWindowPin: reserveSpace
                // default true, ini null (no persistence)
                WindowPin.Attach(window, null, "irc");
                var notify = (Button)window
                    .FindName("NotifyBtn");
                notify.Content = "notify: all";
                window.Show();
                try
                {
                    var root = (Border)window
                        .FindName("RootBorder");
                    var buttons = new List<Button>();
                    CollectButtons(window, buttons);
                    var pin = buttons.Single(b =>
                        b.Content as string == "pin" ||
                        b.Content as string == "pinned");
                    // other x buttons live in collapsed
                    // panels; the header close is the one
                    // inside the Header grid
                    var headerButtons = new List<Button>();
                    CollectButtons((Grid)window
                        .FindName("Header"), headerButtons);
                    var close = headerButtons.Single(b =>
                        b.Content as string == "×");
                    var header = new (string Name,
                        FrameworkElement El)[]
                    {
                        ("ansi inline", (CheckBox)window
                            .FindName("AnsiInlineCheck")),
                        ("notify", notify),
                        ("search", (Button)window
                            .FindName("SearchBtn")),
                        ("pop out", (Button)window
                            .FindName("PopBtn")),
                        ("close", close),
                    };
                    foreach (var width in new[]
                        { 980.0, window.MinWidth })
                    foreach (var pinned in new[]
                        { true, false })
                    {
                        window.Width = width;
                        WindowPin.SetPinned(window, pinned,
                            persist: false);
                        window.UpdateLayout();
                        var pinBounds = BoundsIn(pin, root);
                        Assert.True(
                            pinBounds.Right <=
                                root.ActualWidth,
                            $"w={width} pinned={pinned}: " +
                            $"pin {pinBounds} escapes root " +
                            $"width {root.ActualWidth}");
                        foreach (var (name, el) in header)
                        {
                            var b = BoundsIn(el, root);
                            Assert.False(
                                pinBounds.IntersectsWith(b),
                                $"w={width} " +
                                $"pinned={pinned}: pin " +
                                $"{pinBounds} overlaps " +
                                $"{name} {b}");
                        }
                        // pin lives right of close, in the
                        // reserved strip -- not merely
                        // non-overlapping somewhere else
                        var closeBounds =
                            BoundsIn(close, root);
                        Assert.True(
                            pinBounds.Left >=
                                closeBounds.Right,
                            $"w={width} pinned={pinned}: " +
                            $"pin {pinBounds} not right " +
                            $"of close {closeBounds}");
                        // header controls don't overlap
                        // each other either (button
                        // overflow is no bueno)
                        for (int i = 0;
                            i < header.Length; i++)
                        for (int j = i + 1;
                            j < header.Length; j++)
                        {
                            var a = BoundsIn(
                                header[i].El, root);
                            var b = BoundsIn(
                                header[j].El, root);
                            Assert.False(
                                a.IntersectsWith(b),
                                $"w={width}: " +
                                $"{header[i].Name} {a} " +
                                $"overlaps " +
                                $"{header[j].Name} {b}");
                        }
                    }
                }
                finally { window.Hide(); }
            });
        }


        // oz dec 17 14:33 cst build 182: esc in vim
        // insert closed the window instead of dropping
        // to normal -- the panel tunnel handler hid the
        // panel before the composer saw the key. esc
        // routing: insert -> normal (window stays),
        // clean normal -> hide (double-esc close).
        [Fact]
        public void VimInsertEscGoesNormalNotClose()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_EDITOR_MODE", "vim");
                try
                {
                    var window = new IrcWindow(
                        new FakeHost());
                    var composer = (TextBox)window
                        .FindName("Composer");
                    var modeText = (TextBlock)window
                        .FindName("VimModeText");
                    window.Show();
                    try
                    {
                        composer.Focus();
                        window.UpdateLayout();
                        Assert.True(
                            composer.IsKeyboardFocusWithin);
                        KeyEventArgs Esc() =>
                            new KeyEventArgs(
                                Keyboard.PrimaryDevice,
                                PresentationSource
                                    .FromVisual(window),
                                0, Key.Escape)
                            {
                                RoutedEvent = UIElement
                                    .PreviewKeyDownEvent,
                            };
                        var first = Esc();
                        composer.RaiseEvent(first);
                        Assert.True(first.Handled);
                        Assert.True(window.IsVisible,
                            "insert esc must not close");
                        Assert.Equal("-- NORMAL --",
                            modeText.Text);
                        var second = Esc();
                        composer.RaiseEvent(second);
                        Assert.True(second.Handled);
                        Assert.False(window.IsVisible,
                            "normal esc closes (double-esc)");
                    }
                    finally { window.Hide(); }
                }
                finally
                {
                    Environment.SetEnvironmentVariable(
                        "LAPLAYA_EDITOR_MODE", null);
                }
            });
        }

        // oz dec 17 15:43 cst: normal mode was a trap --
        // printable PreviewKeyDown was marked handled,
        // which suppresses PreviewTextInput, so i and :
        // never reached vim. real event sequence: keydown
        // must stay unhandled, text input feeds vim.
        [Fact]
        public void VimNormalIAndColonReachVim()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_EDITOR_MODE", "vim");
                try
                {
                    var window = new IrcWindow(
                        new FakeHost());
                    var composer = (TextBox)window
                        .FindName("Composer");
                    var modeText = (TextBlock)window
                        .FindName("VimModeText");
                    window.Show();
                    try
                    {
                        composer.Focus();
                        composer.Text = "hello world";
                        composer.CaretIndex = 1;
                        window.UpdateLayout();
                        void Press(Key k)
                        {
                            var e = new KeyEventArgs(
                                Keyboard.PrimaryDevice,
                                PresentationSource
                                    .FromVisual(window),
                                0, k)
                            {
                                RoutedEvent = UIElement
                                    .PreviewKeyDownEvent,
                            };
                            composer.RaiseEvent(e);
                            if (k != Key.Escape)
                                Assert.False(e.Handled,
                                    "printable keydown must " +
                                    "not suppress text input");
                        }
                        void Type(string text)
                        {
                            var comp = new TextComposition(
                                InputManager.Current,
                                composer, text);
                            var e = new
                                TextCompositionEventArgs(
                                    Keyboard.PrimaryDevice,
                                    comp)
                            {
                                RoutedEvent = UIElement
                                    .PreviewTextInputEvent,
                            };
                            composer.RaiseEvent(e);
                            Assert.True(e.Handled);
                        }
                        Press(Key.Escape); // insert -> normal
                        Assert.Equal("-- NORMAL --",
                            modeText.Text);
                        Press(Key.I); Type("i");
                        Assert.Equal("-- INSERT --",
                            modeText.Text);
                        Assert.Equal("hello world",
                            composer.Text);
                        Press(Key.Escape);
                        Assert.Equal("-- NORMAL --",
                            modeText.Text);
                        // ciw: change inner word -> insert,
                        // word gone
                        Press(Key.C); Type("c");
                        Press(Key.I); Type("i");
                        Press(Key.W); Type("w");
                        Assert.Equal("-- INSERT --",
                            modeText.Text);
                        Assert.Equal(" world",
                            composer.Text);
                        Press(Key.Escape);
                        // colon opens command line
                        Press(Key.OemSemicolon); Type(":");
                        Assert.Contains(":", modeText.Text);
                        Press(Key.Escape);
                        Assert.Equal("-- NORMAL --",
                            modeText.Text);
                    }
                    finally { window.Hide(); }
                }
                finally
                {
                    Environment.SetEnvironmentVariable(
                        "LAPLAYA_EDITOR_MODE", null);
                }
            });
        }


        // oz dec 19 2026 02:18 cst: "the vim input mode
        // stripped the / auto completions, etc" -- the
        // selection-changed dismiss could not tell a
        // caret-only move from the edit's own caret
        // advance landing after TextChanged (the text
        // it compared against was set by the popup
        // update itself), and vim-applied edits set
        // Text then move the caret, so the popup closed
        // the instant it opened. pin insert parity:
        // popup survives its own selection change,
        // caret-only move still dismisses, esc layers
        // popup-then-normal, tab completes in insert
        // and does not complete in normal, enter
        // accepts instead of sending.
        [Fact]
        public void VimInsertSlashCompletionParity()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_EDITOR_MODE", "vim");
                try
                {
                    var window = new IrcWindow(
                        new FakeHost());
                    var composer = (TextBox)window
                        .FindName("Composer");
                    var modeText = (TextBlock)window
                        .FindName("VimModeText");
                    var flags = BindingFlags.NonPublic |
                        BindingFlags.Instance;
                    bool SlashOpen() => (bool)typeof(IrcSurface)
                        .GetField("_slashOpen", flags)!
                        .GetValue(window.Surface)!;
                    void RefreshPopup() =>
                        typeof(IrcSurface).GetMethod(
                            "UpdateSlashPopup", flags)!
                            .Invoke(window.Surface,
                                new object[] { false });
                    KeyEventArgs KeyDown(Key k)
                    {
                        var e = new KeyEventArgs(
                            Keyboard.PrimaryDevice,
                            PresentationSource
                                .FromVisual(window),
                            0, k)
                        {
                            RoutedEvent = UIElement
                                .PreviewKeyDownEvent,
                        };
                        composer.RaiseEvent(e);
                        return e;
                    }
                    window.Show();
                    try
                    {
                        composer.Focus();
                        Assert.Equal("-- INSERT --",
                            modeText.Text);
                        // typed /jo with caret settled at
                        // the end, popup rendered for it
                        composer.Text = "/jo";
                        composer.CaretIndex = 3;
                        RefreshPopup();
                        Assert.True(SlashOpen(),
                            "slash popup opens in vim insert");
                        // the edit's own selection change
                        // at the same caret must not
                        // dismiss the popup it just opened
                        composer.RaiseEvent(
                            new RoutedEventArgs(
                                TextBoxBase
                                    .SelectionChangedEvent,
                                composer));
                        Assert.True(SlashOpen(),
                            "own selection change keeps popup");
                        // caret-only move still dismisses
                        composer.CaretIndex = 2;
                        Assert.False(SlashOpen(),
                            "caret-only move dismisses");
                        // back to the end + refresh (next
                        // edit), esc dismisses popup first
                        // and stays in insert; next esc
                        // drops to normal
                        composer.CaretIndex = 3;
                        RefreshPopup();
                        Assert.True(SlashOpen());
                        Assert.True(
                            KeyDown(Key.Escape).Handled);
                        Assert.False(SlashOpen());
                        Assert.Equal("-- INSERT --",
                            modeText.Text);
                        Assert.True(window.IsVisible);
                        Assert.True(
                            KeyDown(Key.Escape).Handled);
                        Assert.Equal("-- NORMAL --",
                            modeText.Text);
                        // tab in normal must not complete
                        // (motions/search keep their keys)
                        var before = composer.Text;
                        KeyDown(Key.Tab);
                        Assert.Equal(before, composer.Text);
                        // re-enter insert over the /partial:
                        // completion offered again, tab
                        // completes, enter accepts the
                        // highlighted row instead of sending
                        var comp = new TextComposition(
                            InputManager.Current,
                            composer, "a");
                        composer.RaiseEvent(
                            new TextCompositionEventArgs(
                                Keyboard.PrimaryDevice, comp)
                            {
                                RoutedEvent = UIElement
                                    .PreviewTextInputEvent,
                            });
                        Assert.Equal("-- INSERT --",
                            modeText.Text);
                        Assert.True(SlashOpen(),
                            "entering insert re-offers completion");
                        Assert.True(
                            KeyDown(Key.Tab).Handled);
                        Assert.Equal("/join <channel>",
                            composer.Text);
                        composer.Text = "/joi";
                        composer.CaretIndex = 4;
                        RefreshPopup();
                        Assert.True(SlashOpen());
                        Assert.True(
                            KeyDown(Key.Enter).Handled);
                        Assert.Equal("/join <channel>",
                            composer.Text);
                    }
                    finally { window.Hide(); }
                }
                finally
                {
                    Environment.SetEnvironmentVariable(
                        "LAPLAYA_EDITOR_MODE", null);
                }
            });
        }

        // oz dec 17 15:48 cst: word wrap split words
        // mid-word. narrow message row: every rendered
        // line ends at a word boundary (or a long-token
        // punctuation break), long urls still wrap, and
        // inline ansi art stays NoWrap monospace.
        [Fact]
        public void MessageWrapBreaksAtWordBoundaries()
        {
            WpfTestHost.Run(() =>
            {
                var dir = Directory.CreateDirectory(Path.Combine(
                    Path.GetTempPath(),
                    "laplaya-wpf-tests-" +
                    Guid.NewGuid().ToString("N")));
                Environment.SetEnvironmentVariable(
                    "LAPLAYA_DIR", dir.FullName);
                var window = new IrcWindow(new FakeHost());
                var flags = BindingFlags.NonPublic |
                    BindingFlags.Instance;
                window.Session.AnsiInline = true;
                var messageRow = typeof(IrcSurface).GetMethod(
                    "MessageRow", flags)!;
                var words = "notifications dwelling " +
                    "approvals aggregating tonight " +
                    "https://example.com/some/very/" +
                    "long/path-name_here?query=value" +
                    "&other=thing";
                var row = (TextBlock)messageRow.Invoke(
                    window.Surface, new object[]
                    {
                        new IrcMessage
                        {
                            Id = "wrap", Type = "privmsg",
                            Nick = "alice", Text = words,
                            Channel = "#tcpdirect",
                        },
                    })!;
                row.Width = 220;
                row.Measure(new Size(220, 10000));
                row.Arrange(new Rect(0, 0, 220,
                    row.DesiredSize.Height));
                var lines = new List<string>();
                var start = row.ContentStart;
                while (start != null)
                {
                    var next = start.GetLineStartPosition(1);
                    var end = next ?? row.ContentEnd;
                    lines.Add(IrcWrap.Strip(
                        new System.Windows.Documents
                            .TextRange(start, end).Text));
                    if (next == null) break;
                    start = next;
                }
                Assert.True(lines.Count > 3,
                    string.Join(" | ", lines));
                var plain = string.Join(" ", lines)
                    .Split(new[] { ' ' },
                        StringSplitOptions
                            .RemoveEmptyEntries);
                // whole words survive intact, in order
                foreach (var word in new[]
                         {
                             "notifications", "dwelling",
                             "approvals", "aggregating",
                             "tonight",
                         })
                    Assert.Contains(word, plain);
                // no line ends mid-word: each line's
                // last token is a whole word or a
                // long-token chunk ending at punctuation
                foreach (var line in lines)
                {
                    var t = line.TrimEnd();
                    if (t == "") continue;
                    var last = t.Split(' ').Last();
                    Assert.True(
                        words.Split(' ').Contains(last) ||
                        "/-_.?&#=".Contains(
                            last[last.Length - 1]) ||
                        last.StartsWith("http") ||
                        last.Contains("/") ||
                        last.Contains("="),
                        "line ends mid-word: " + line);
                }
                // ansi art: NoWrap, exact lines
                var artRow = (UIElement)messageRow.Invoke(
                    window.Surface, new object[]
                    {
                        new IrcMessage
                        {
                            Id = "art2", Type = "privmsg",
                            Nick = "alice", Text = "art",
                            Channel = "#tcpdirect",
                            IsArt = true,
                            ArtLines = new List<string>
                            {
                                "##### ##### #####",
                                "#   # #   # #   #",
                            },
                        },
                    })!;
                var artBlock = FindTextBlocks(artRow)
                    .Single(t => t.TextWrapping ==
                        TextWrapping.NoWrap);
                Assert.True(new System.Windows.Documents
                    .TextRange(artBlock.ContentStart,
                        artBlock.ContentEnd).Text.IndexOf(
                            IrcWrap.WordJoiner) < 0);
                window.Hide();
            });
        }

        // generation snapshot handoff (dec 20
        // extraction): draft/caret/selection/scroll
        // ride the json; session/token never do.
        [Fact]
        public void SnapshotRoundTripNoSecrets()
        {
            WpfTestHost.Run(() =>
            {
                var host = new FakeHost();
                host.BouncerIni["session"] =
                    "secret-session-value";
                host.BouncerIni["token"] =
                    "secret-token-value";
                var window = new IrcWindow(host);
                var composer = (TextBox)window
                    .FindName("Composer");
                composer.Text = "draft in progress";
                composer.CaretIndex = 5;
                var json = window.CaptureSnapshotJson();
                Assert.DoesNotContain(
                    "secret-session-value", json);
                Assert.DoesNotContain(
                    "secret-token-value", json);
                Assert.DoesNotContain("\"session\"", json);
                Assert.DoesNotContain("\"token\"", json);

                var next = new IrcWindow(new FakeHost());
                bool open = next.RestoreSnapshotJson(json);
                Assert.False(open);
                var nextComposer = (TextBox)next
                    .FindName("Composer");
                Assert.Equal("draft in progress",
                    nextComposer.Text);
                Assert.Equal(5, nextComposer.CaretIndex);
                // incompatible schema: named refusal,
                // host starts fresh
                Assert.Throws<InvalidOperationException>(
                    () => next.RestoreSnapshotJson(
                        "{\"schema\":99}"));
                window.Hide();
                next.Hide();
            });
        }

        private static List<TextBlock> FindTextBlocks(
            DependencyObject root)
        {
            var list = new List<TextBlock>();
            void Walk(DependencyObject node)
            {
                if (node is TextBlock tb) list.Add(tb);
                foreach (var child in
                         LogicalTreeHelper.GetChildren(node))
                    if (child is DependencyObject dep)
                        Walk(dep);
            }
            Walk(root);
            return list;
        }

        private static Rect BoundsIn(FrameworkElement el,
            System.Windows.Media.Visual ancestor) =>
            el.TransformToAncestor(ancestor)
                .TransformBounds(new Rect(el.RenderSize));


        // la.lay slice 1 extraction: two surface
        // instances, one session -- one client, one
        // conversation state, shared draft/caret,
        // distinct namescopes, draining one surface
        // leaves the session + sibling alive
        [Fact]
        public void TwoSurfacesShareOneSession()
        {
            WpfTestHost.Run(() =>
            {
                var session = new IrcSession(
                    new FakeHost());
                var a = new IrcSurface(session,
                    new IrcSurfaceHost
                    {
                        PopToggleRequested = () => { },
                    });
                var b = new IrcSurface(session);
                Assert.Same(session, a.Session);
                Assert.Same(session, b.Session);
                Assert.Same(session.Client,
                    a.Session.Client);
                Assert.Equal(2, session.Surfaces.Count);
                Assert.Same(a, session.Applier);

                var host = new Window
                {
                    Width = 1200,
                    Height = 800,
                    Content = new Grid
                    {
                        ColumnDefinitions =
                        {
                            new ColumnDefinition(),
                            new ColumnDefinition(),
                        },
                        Children = { a, b },
                    },
                };
                Grid.SetColumn(b, 1);
                host.Show();
                host.UpdateLayout();

                var composerA = (TextBox)a
                    .FindName("Composer");
                var composerB = (TextBox)b
                    .FindName("Composer");
                Assert.NotSame(composerA, composerB);

                composerA.Text = "hello overlay";
                composerA.CaretIndex = 5;
                Assert.Equal("hello overlay",
                    session.Draft);
                Assert.Equal("hello overlay",
                    composerB.Text);

                composerB.Text = "from overlay";
                composerB.CaretIndex = 4;
                Assert.Equal("from overlay",
                    composerA.Text);

                // pop chrome only where host offers it
                Assert.Equal(Visibility.Visible,
                    ((Button)a.FindName("PopBtn"))
                        .Visibility);
                Assert.Equal(Visibility.Collapsed,
                    ((Button)b.FindName("PopBtn"))
                        .Visibility);

                b.DrainSurface();
                Assert.False(session.Drained);
                Assert.Single(session.Surfaces);
                Assert.Same(a, session.Applier);
                host.Close();
                session.Drain();
                Assert.True(session.Drained);
            });
        }

        private static void CollectButtons(
            DependencyObject root, List<Button> into)
        {
            if (root is Button b) into.Add(b);
            int n = System.Windows.Media.VisualTreeHelper
                .GetChildrenCount(root);
            for (int i = 0; i < n; i++)
                CollectButtons(
                    System.Windows.Media.VisualTreeHelper
                        .GetChild(root, i), into);
        }

        private static ScrollViewer? FindScrollViewer(
            DependencyObject root)
        {
            if (root is ScrollViewer sv) return sv;
            int n = System.Windows.Media.VisualTreeHelper
                .GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var hit = FindScrollViewer(
                    System.Windows.Media.VisualTreeHelper
                        .GetChild(root, i));
                if (hit != null) return hit;
            }
            return null;
        }
    }
}
