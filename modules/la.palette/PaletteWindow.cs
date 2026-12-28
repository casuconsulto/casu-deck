using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core;
using Laplaya.Core.Hub;

namespace CasuDeck.LaPalette
{
    // command palette (oz dec 15 2026): type the
    // thing instead of remembering its keybind. a
    // view of the one command registry -- modules
    // register commands, the palette never
    // hardcodes a list. running a command hands
    // its action back to the shell dispatcher,
    // same path a keybind takes.
    // la.palette module (dec 20 2026 extraction,
    // sequence after la.approvals): loose xaml +
    // host seam (contracts v6). the shell lends
    // the composed registry snapshot (theme +
    // pet.preview commands included; core search
    // tiers title/id/keywords/owner/description
    // + keybind chord tiers shared, no module
    // registry copy), dispatch, bind table +
    // rebind persistence, la.keys capture
    // suspend/resume, pet preview entries,
    // transient focus, pin chrome. the module
    // owns this window, the search surface, the
    // rebind capture ui, and the pet preview
    // sub-mode.
    public partial class PaletteWindow : Window
    {
        private readonly IModuleHostContext _host;
        private CommandRegistry _registry =
            new CommandRegistry();
        private IReadOnlyList<KeybindDef> _binds =
            new List<KeybindDef>();
        // keybind editing lives here now (oz dec 18
        // 2026 13:06 cst): expand a command (right
        // arrow / keybind button), capture actual
        // keys, persist [keys] ini + rebind
        // live via the shell seam. duplicates
        // block, overlaps warn (core KeybindEdit).
        private string? _expandedAction;
        private string? _captureSlug;
        private KeyCaptureSession? _capture;
        private DispatcherTimer? _captureTimer;
        // last capture state actually rendered; the
        // 30ms tick only refreshes when this changes
        // (oz dec 28 2026: rebind capture flashed --
        // every tick rebuilt every row)
        private string? _captureRendered;
        private string _status = "";
        private List<PaletteEntry> _entries = new List<PaletteEntry>();
        // row -> entry index; -1 = owner group header
        // (oz dec 20 2026 14:53 cst)
        private List<int> _rowEntry = new List<int>();
        // group-by-owner (oz dec 20 2026 14:53
        // cst): ini [ui] palette_group_by_owner,
        // default on, read live through the seam;
        // a snapshot handoff may pin the value
        // until the next config change.
        private bool? _groupOverride;
        // pet.preview sub-mode (oz dec 19 16:19
        // cst): palette-native registry dispatch,
        // fuzzy like commands. entries read live
        // registry + editor weights through the
        // seam each refresh.
        private bool _petPreview;
        private List<PetPreviewEntryDto> _petEntries =
            new List<PetPreviewEntryDto>();
        private string _savedQuery = "";
        private readonly TransientLifecycle _lifecycle =
            new TransientLifecycle();
        private bool _focusLogged;
        private bool _everShown;
        private bool _drained;
        private string _pendingSelectedId = "";

        public PaletteWindow(IModuleHostContext host)
        {
            _host = host;
            LoadLooseXaml();
            RefreshRegistrySnapshot();
            _host.AttachWindowDrag(this);
            Header.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            PreviewKeyDown += (_, e) =>
            {
                if (_capture != null)
                { FeedCapture(e, true); e.Handled = true; }
            };
            PreviewKeyUp += (_, e) =>
            {
                if (_capture != null)
                { FeedCapture(e, false); e.Handled = true; }
            };
            Closed += (_, _) => { if (_capture != null) EndCapture(); };
            QueryBox.TextChanged += (_, _) => Refresh();
            QueryBox.PreviewKeyDown += QueryBox_PreviewKeyDown;
            Results.MouseDoubleClick += (_, _) => RunSelected(
                (Keyboard.Modifiers &
                 ModifierKeys.Shift) != 0);
            Loaded += (_, _) =>
            {
                _everShown = true;
                _lifecycle.MarkShown(
                    DateTimeOffset.Now);
            };
            Loaded += (_, _) => { FocusQuery(); Refresh(); };
            ContentRendered += (_, _) => FocusQuery();
            Activated += (_, _) =>
            {
                _lifecycle.MarkActivated();
                FocusQuery();
            };
            Closing += (_, _) => _lifecycle.MarkClosing();
            Closed += (_, _) => _lifecycle.MarkClosed();
            // transient surface (oz dec 16): click outside
            // dismisses via deactivation, click not eaten;
            // owned child windows keep it alive
            Deactivated += (_, _) =>
            {
                if (_drained) return;
                // settled + activated only; never during
                // closing/opening transient (oz dec 16
                // 2026 prompt lifecycle race, same shape)
                if (_lifecycle.ShouldDismissOnDeactivate(
                        DateTimeOffset.Now,
                        OwnedWindows.Count))
                    TryClose();
            };
        }

        public bool TryClose()
        {
            if (!_lifecycle.TryBeginClose()) return false;
            Close();
            return true;
        }

        public void FocusQuery()
        {
            if (_drained || !_lifecycle.CanShow)
                return;
            bool log = !_focusLogged;
            _focusLogged = true;
            _host.FocusTransientWindow(this, QueryBox,
                "palette", log);
        }

        // ---- snapshot handoff state (module) ----
        // query/selection/pinned/group ride the
        // generation snapshot; capture state never
        // does (see DrainWindow).
        internal bool IsOpen => IsVisible;
        internal string QueryText => QueryBox.Text;
        internal string SavedQuery => _savedQuery;
        internal bool PetPreviewMode => _petPreview;
        internal string? ExpandedAction =>
            _expandedAction;
        internal bool GroupByOwnerEffective =>
            _groupOverride ??
            _host.GetPaletteConfig().GroupByOwner;
        internal string? CapturingSlug =>
            _captureSlug;
        internal string StatusText => _status;
        internal string SelectedId
        {
            get
            {
                int i = Results.SelectedIndex;
                if (_petPreview)
                    return i >= 0 &&
                        i < _petEntries.Count
                        ? _petEntries[i].Id
                        : "";
                i = SelectedEntryIndex();
                return i >= 0 && i < _entries.Count
                    ? _entries[i].Command.Id : "";
            }
        }

        internal void RestoreState(string query,
            string savedQuery, bool petPreview,
            string selectedId,
            string? expandedAction, bool groupByOwner)
        {
            _savedQuery = savedQuery;
            _petPreview = petPreview;
            _expandedAction = expandedAction;
            _groupOverride = groupByOwner;
            _pendingSelectedId = selectedId;
            HeadingText.Text = petPreview
                ? "pet preview · behaviour registry"
                : "command palette";
            _status = "";
            // TextChanged refreshes; set even when
            // equal so selection restore applies
            if (QueryBox.Text == query) Refresh();
            else QueryBox.Text = query;
        }

        internal void ApplyConfigChanged()
        {
            // config wins over a handoff group pin
            _groupOverride = null;
            if (!_drained && IsVisible) Refresh();
        }

        private void RefreshRegistrySnapshot()
        {
            var snapshot =
                _host.GetPaletteRegistry();
            _registry = snapshot.Registry
                as CommandRegistry ??
                new CommandRegistry();
            _binds = snapshot.Binds
                .OfType<KeybindDef>().ToList();
        }

        // generation drain: end any capture first
        // (hotkeys resume, half-captured chord
        // discarded, never persisted), stop the
        // timer, real close path even when never
        // shown (la.irc zombie lesson), drop
        // namescope/content roots.
        internal void DrainWindow()
        {
            if (_drained) return;
            if (_capture != null) EndCapture();
            _drained = true;
            _captureTimer?.Stop();
            _captureTimer = null;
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
            Results.Items.Clear();
            NameScope.SetNameScope(this, null);
            Content = null;
        }

        public void EnterPetPreview()
        {
            if (!_petPreview)
                _savedQuery = QueryBox.Text;
            _petPreview = true;
            _expandedAction = null;
            HeadingText.Text =
                "pet preview · behaviour registry";
            QueryBox.Text = "";
            _status = "";
            Refresh();
            FocusQuery();
        }

        private void ExitPetPreview()
        {
            _petPreview = false;
            HeadingText.Text = "command palette";
            QueryBox.Text = _savedQuery;
            _status = "";
            Refresh();
            FocusQuery();
        }

        private void Refresh()
        {
            if (_petPreview) { RefreshPetPreview(); return; }
            int keep = SelectedEntryIndex();
            bool group = GroupByOwnerEffective;
            _entries = _registry.Search(
                QueryBox.Text, _binds, group);
            Results.Items.Clear();
            _rowEntry.Clear();
            string? owner = null;
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (group && entry.Command.Module != owner)
                {
                    owner = entry.Command.Module;
                    Results.Items.Add(GroupHeader(owner));
                    _rowEntry.Add(-1);
                }
                Results.Items.Add(Row(entry));
                _rowEntry.Add(i);
            }
            if (_pendingSelectedId != "")
            {
                int at = _entries.FindIndex(e =>
                    e.Command.Id ==
                    _pendingSelectedId);
                _pendingSelectedId = "";
                SelectEntry(at >= 0 ? at : keep);
            }
            else SelectEntry(keep);
            _captureRendered = CaptureRenderKey();
            FooterText.Text = _status != "" ? _status :
                (group ? "grouped by owner · " : "") +
                "up/down picks, enter runs, right expands keybind " +
                "editing, esc closes. search by name or keybind " +
                "(ctrl+alt+win+p, win+p, p, unbound).";
        }

        // broker receiver entry (provider matched /
        // changed / withdrawn): may fire off the ui
        // thread, marshal; only an open preview
        // refreshes, absence names itself there.
        internal void RefreshPetPreviewFromBroker()
        {
            if (!_petPreview || _drained) return;
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_petPreview && !_drained)
                    RefreshPetPreview();
            }));
        }

        private void RefreshPetPreview()
        {
            int keep = Results.SelectedIndex;
            // entries are la.pet's domain: broker
            // call per refresh (live editor weights
            // provider-side), absence is a value
            var call = _host.Broker.Invoke(
                PetCapabilities.Preview,
                PetCapabilities.EntriesMethod, null);
            var all = call.Delivered
                ? (List<PetPreviewEntryDto>)
                    call.Value!
                : new List<PetPreviewEntryDto>();
            _rowEntry = new List<int>();
            _petEntries = SearchPetEntries(
                all, QueryBox.Text);
            Results.Items.Clear();
            foreach (var entry in _petEntries)
            {
                Results.Items.Add(PetRow(entry));
                _rowEntry.Add(_rowEntry.Count);
            }
            if (_pendingSelectedId != "")
            {
                int at = _petEntries.FindIndex(e =>
                    e.Id ==
                    _pendingSelectedId);
                _pendingSelectedId = "";
                if (at >= 0) keep = at;
            }
            if (Results.Items.Count > 0)
                Results.SelectedIndex = Math.Max(0,
                    Math.Min(keep,
                        Results.Items.Count - 1));
            FooterText.Text = _status != "" ? _status :
                !call.Delivered
                ? "pet preview unavailable: " +
                  call.Error + " · esc back."
                : _petEntries.Count + " of " +
                all.Count +
                " acts · enter previews, shift+enter " +
                "stacks, esc back. preview bypasses " +
                "editor/cooldown/minClicks; disabled " +
                "acts are labelled, still previewable.";
        }

        private TextBlock GroupHeader(string owner) =>
            new TextBlock
            {
                Text = owner,
                Style = (Style)FindResource("MutedText"),
                FontSize = 11,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(2, 8, 2, 2),
                IsHitTestVisible = false,
                Focusable = false,
            };

        private int SelectedEntryIndex()
        {
            int i = Results.SelectedIndex;
            return i >= 0 && i < _rowEntry.Count
                ? _rowEntry[i] : -1;
        }

        private void SelectEntry(int entryIndex)
        {
            if (Results.Items.Count == 0) return;
            int row = _rowEntry.IndexOf(
                Math.Max(0, Math.Min(entryIndex,
                    _entries.Count - 1)));
            if (row < 0)
                row = _rowEntry.FindIndex(r => r >= 0);
            if (row < 0) return;
            Results.SelectedIndex = row;
            Results.ScrollIntoView(Results.Items[row]);
        }

        // fuzzy like palette commands: same
        // subsequence scorer, id weighted above
        // metadata (the shape PetPreview.Search had
        // when entries were core types).
        private static List<PetPreviewEntryDto>
            SearchPetEntries(
                IEnumerable<PetPreviewEntryDto> entries,
                string? query)
        {
            var q = (query ?? "").Trim()
                .ToLowerInvariant();
            if (q == "") return entries.ToList();
            return entries
                .Select(e => (Entry: e, Score:
                    Math.Max(
                        CommandRegistry.FuzzyScore(
                            e.Id, q) * 2,
                        CommandRegistry.FuzzyScore(
                            e.SearchText, q))))
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenBy(x => x.Entry.Id,
                    StringComparer.OrdinalIgnoreCase)
                .Select(x => x.Entry).ToList();
        }

        private StackPanel PetRow(
            PetPreviewEntryDto entry)
        {
            var grid = new Grid
                { Margin = new Thickness(2, 2, 2, 2) };
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                { Width = new GridLength(
                    1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                { Width = GridLength.Auto });
            var left = new StackPanel();
            left.Children.Add(new TextBlock
            {
                Text = entry.Id,
                Style = (Style)FindResource("BaseText"),
            });
            left.Children.Add(new TextBlock
            {
                Text = entry.Meta,
                Style = (Style)FindResource("MutedText"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
            });
            grid.Children.Add(left);
            var mult = new TextBlock
            {
                Text = entry.MultiplierLabel,
                Style = (Style)FindResource("BaseText"),
                Foreground = (Brush)FindResource(
                    entry.Disabled ? "Pink" : "Accent"),
                Margin = new Thickness(16, 0, 4, 0),
                VerticalAlignment =
                    VerticalAlignment.Center,
            };
            Grid.SetColumn(mult, 1);
            grid.Children.Add(mult);
            var outer = new StackPanel();
            outer.Children.Add(grid);
            return outer;
        }

        private StackPanel Row(PaletteEntry entry)
        {
            var grid = new Grid { Margin = new Thickness(2, 2, 2, 2) };
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = GridLength.Auto });

            var left = new StackPanel();
            left.Children.Add(new TextBlock
            {
                Text = entry.Command.Module + " · " +
                       entry.Command.Title,
                Style = (Style)FindResource("BaseText"),
            });
            left.Children.Add(new TextBlock
            {
                Text = entry.Command.Description,
                Style = (Style)FindResource("MutedText"),
                FontSize = 11,
                // wrap, never clipped mid-word by the
                // keybind column (oz dec 20 2026 14:54)
                TextWrapping = TextWrapping.Wrap,
            });
            grid.Children.Add(left);

            var keys = new TextBlock
            {
                Text = entry.KeybindDisplay == ""
                    ? "(unbound)" : entry.KeybindDisplay,
                Style = (Style)FindResource("BaseText"),
                Foreground = (Brush)FindResource("Accent"),
                Margin = new Thickness(16, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(keys, 1);
            grid.Children.Add(keys);

            bool expanded = _expandedAction == entry.Command.Action;
            var toggle = new Button
            {
                Content = expanded ? "keybind ▾" : "keybind ▸",
                Style = (Style)FindResource("ChipButton"),
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "bind this command to a key",
            };
            var action = entry.Command.Action;
            toggle.Click += (_, e) =>
            {
                _expandedAction = expanded ? null : action;
                _status = "";
                Refresh();
                e.Handled = true;
            };
            Grid.SetColumn(toggle, 2);
            grid.Children.Add(toggle);

            var outer = new StackPanel();
            outer.Children.Add(grid);
            if (expanded) outer.Children.Add(BindPanel(entry));
            return outer;
        }

        // expandable keybind editor for one command: one row
        // per bind slug (aliases included), click spec to
        // capture actual keys, clear removes the override.
        private StackPanel BindPanel(PaletteEntry entry)
        {
            var panel = new StackPanel
            {
                Margin = new Thickness(18, 4, 4, 8),
            };
            foreach (var (def, current) in KeybindEdit.RowsFor(
                         _registry, _binds, entry.Command.Action))
            {
                var row = new WrapPanel
                    { Margin = new Thickness(0, 2, 0, 2) };
                row.Children.Add(new TextBlock
                {
                    Text = def.Slug +
                        (def.Display == "" ? " (no default)"
                            : " (default " + def.Display + ")"),
                    Style = (Style)FindResource("MutedText"),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 10, 0),
                });
                bool capturing = _captureSlug == def.Slug;
                var spec = new Button
                {
                    Content = capturing
                        ? (_capture?.Preview ?? "press keys…")
                        : (current == "" ? "(unbound) — click to bind"
                            : current + " — click to rebind"),
                    Style = (Style)FindResource("ChipButton"),
                    ToolTip = "click, then press the actual keys: " +
                        "chord, modifier-only, or double-tap. " +
                        "esc cancels, backspace clears override",
                };
                var slug = def.Slug;
                spec.Click += (_, e) =>
                {
                    if (_captureSlug == slug) CancelCapture();
                    else StartCapture(slug);
                    e.Handled = true;
                };
                row.Children.Add(spec);
                var clear = new Button
                {
                    Content = "clear",
                    Style = (Style)FindResource("ChipButton"),
                    Margin = new Thickness(6, 0, 0, 0),
                    ToolTip = "remove override (default or " +
                        "unbound returns)",
                };
                clear.Click += async (_, e) =>
                {
                    e.Handled = true;
                    await ApplyBindAsync(slug, null);
                };
                row.Children.Add(clear);
                panel.Children.Add(row);
            }
            return panel;
        }

        internal void StartCapture(string slug)
        {
            if (_capture != null) EndCapture();
            _captureSlug = slug;
            _capture = new KeyCaptureSession(
                _host.GetPaletteConfig()
                    .DoubleTapMs);
            _host.SuspendHotkeysForCapture();
            _status = "capturing " + slug + ": press a chord, " +
                "modifier-only combo, or double-tap. esc " +
                "cancels, backspace clears. global hotkeys " +
                "suspended while listening.";
            _captureTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(30),
            };
            _captureTimer.Tick += (_, _) =>
            {
                if (_capture != null)
                    ApplyCaptureResult(
                        _capture.Tick(Environment.TickCount64));
            };
            _captureTimer.Start();
            Refresh();
            FocusQuery();
        }

        private void FeedCapture(KeyEventArgs e, bool isDown)
        {
            if (_capture == null) return;
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            int vk = KeyInterop.VirtualKeyFromKey(key);
            if (vk == 0) return;
            ApplyCaptureResult(_capture.Feed(
                vk, isDown, Environment.TickCount64));
        }

        private void ApplyCaptureResult(CaptureResult result)
        {
            if (_captureSlug == null) return;
            var slug = _captureSlug;
            switch (result.Outcome)
            {
                case CaptureOutcome.Pending:
                case CaptureOutcome.Rejected:
                    if (result.Note != "") _status = result.Note;
                    // tick fires every 30ms while
                    // listening; rebuilding all rows
                    // each time is the flashing oz saw
                    // (dec 28 2026). only a changed
                    // preview/status re-renders.
                    if (CaptureRenderKey() !=
                        _captureRendered)
                        Refresh();
                    break;
                case CaptureOutcome.Cancelled:
                    EndCapture();
                    _status = "capture cancelled; " + slug +
                        " unchanged";
                    Refresh();
                    break;
                case CaptureOutcome.Cleared:
                    EndCapture();
                    _ = ApplyBindAsync(slug, null);
                    break;
                case CaptureOutcome.Captured:
                    EndCapture();
                    _ = ApplyBindAsync(slug, result.Spec);
                    break;
            }
        }

        private void CancelCapture()
        {
            var slug = _captureSlug;
            EndCapture();
            _status = "capture cancelled; " + slug + " unchanged";
            Refresh();
        }

        private string? CaptureRenderKey() =>
            _capture == null ? null
                : _captureSlug + "\n" +
                  _capture.Preview + "\n" + _status;

        private void EndCapture()
        {
            _capture = null;
            _captureSlug = null;
            _captureRendered = null;
            _captureTimer?.Stop();
            _captureTimer = null;
            _ = _host.ResumeHotkeysAfterCaptureAsync();
        }

        internal void ExpandAction(string action)
        {
            _expandedAction = action;
            Refresh();
        }

        internal async Task ApplyBindAsync(string slug,
            string? spec)
        {
            var plan = KeybindEdit.Plan(_registry, _binds,
                slug, spec);
            if (!plan.Ok)
            {
                _status = slug + " not saved: " +
                    string.Join("; ", plan.Errors);
                Refresh();
                return;
            }
            var result = await _host
                .ApplyPaletteBindAsync(slug,
                    plan.IniValue);
            if (result.Binds.Count > 0)
                _binds = result.Binds
                    .OfType<KeybindDef>().ToList();
            var message = result.Message;
            _status = slug + " = " +
                (plan.EffectiveSpec == "" ? "(unbound)"
                    : plan.EffectiveSpec) + ". " + message +
                (plan.Warnings.Count > 0
                    ? "\n" + string.Join("\n", plan.Warnings)
                    : "");
            Refresh();
        }

        private void QueryBox_PreviewKeyDown(object sender,
            KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Escape:
                    if (_petPreview) ExitPetPreview();
                    else TryClose();
                    e.Handled = true;
                    break;
                case Key.Enter:
                    RunSelected((Keyboard.Modifiers &
                        ModifierKeys.Shift) != 0);
                    e.Handled = true;
                    break;
                case Key.Right:
                    if (_petPreview) { e.Handled = true; break; }
                    int sel = SelectedEntryIndex();
                    if (sel >= 0 && sel < _entries.Count)
                    {
                        _expandedAction = _entries[sel]
                            .Command.Action;
                        Refresh();
                    }
                    e.Handled = true;
                    break;
                case Key.Left:
                    if (_petPreview) { e.Handled = true; break; }
                    _expandedAction = null;
                    Refresh();
                    e.Handled = true;
                    break;
                case Key.Down:
                    Move(1);
                    e.Handled = true;
                    break;
                case Key.Up:
                    Move(-1);
                    e.Handled = true;
                    break;
            }
        }

        private void Move(int delta)
        {
            if (Results.Items.Count == 0) return;
            // step across owner headers, never land on one
            int next = Results.SelectedIndex;
            do
            {
                next += delta;
                if (next < 0 ||
                    next >= Results.Items.Count) return;
            } while (next < _rowEntry.Count &&
                     _rowEntry[next] < 0);
            Results.SelectedIndex = next;
            Results.ScrollIntoView(Results.Items[next]);
        }

        private void RunSelected(bool stack = false)
        {
            int i = Results.SelectedIndex;
            if (_petPreview)
            {
                if (i < 0 || i >= _petEntries.Count)
                    return;
                var entry = _petEntries[i];
                // stay open: previewing is browsing;
                // esc backs out to commands
                _status = "previewing " +
                    entry.Id +
                    (stack ? " (stacked)" : "") +
                    (entry.Disabled
                        ? " · disabled in editor, " +
                          "preview bypasses"
                        : "");
                _host.DispatchCommand(stack
                    ? entry.StackAction
                    : entry.ActAction);
                Refresh();
                return;
            }
            i = SelectedEntryIndex();
            if (i < 0 || i >= _entries.Count) return;
            string action = _entries[i].Command.Action;
            // pet.preview command action (declared by
            // la.pet): enter the sub-mode instead of
            // dispatching it back out
            if (action == "pet-preview")
            {
                EnterPetPreview();
                return;
            }
            TryClose();
            _host.DispatchCommand(action);
        }

        private void CloseBtn_Click(object sender, RoutedEventArgs e) =>
            TryClose();
    }
}
