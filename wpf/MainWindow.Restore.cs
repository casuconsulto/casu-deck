using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using Laplaya.Core.Hub;

namespace LaplayaWpf
{
    // ui state restore (oz dec 16 2026 21:32 cst: remember
    // last state before update, restore after, everything
    // ideally). capture is continuous + debounced: the
    // status poll (ApplyStatus) re-captures at most every
    // ~2s and writes only when the snapshot signature
    // actually changed, so a crash/kill loses at most a
    // couple of seconds and an idle deck writes nothing.
    // Quit + both update paths force-flush before anything
    // closes. restore runs once at launch (App calls
    // RestoreUiState after Show + HandleIntent): reopen
    // what was open, where it was, drafts intact.
    // palette/dialogue cards/toasts are transient and NOT
    // restored -- the daemon re-presents pending approvals.
    // pin/topmost ([windows] topmost.<key>), eq_json,
    // spectrum_mode and viz343 options already persist in
    // the ini; this layer does not duplicate them.
    // [hub] restore_state=false: no write, no restore.
    public partial class MainWindow
    {
        private DateTime _lastUiSnapshotCheck = DateTime.MinValue;
        private string _lastUiSnapshotSignature = "";
        private bool _uiSnapshotWriteFailed;
        private bool _uiRestoreDone;

        // ---- capture ----

        private UiSnapshot CaptureUiSnapshot()
        {
            var snap = new UiSnapshot
            {
                SavedAt = DateTimeOffset.Now,
                BarVisible = IsVisible,
                QueueOpen = _queueOpen,
                QueueFilter = QueueFilterBox.Text ?? "",
                // library tab/open/state: la.library
                // module persists ini [library]
                // restore.json since extraction;
                // LibraryPlaylists stays schema-
                // compat for the one legacy seed
                // below, captured false now
                LibraryPlaylists = false,
                // search open/query/geometry:
                // la.search module persists ini
                // [search] restore.json since
                // extraction; SearchQuery stays
                // schema-compat for the one legacy
                // seed below, captured "" now
                SearchQuery = "",
            };
            void Add(string key, Window? window)
            {
                if (window == null || !window.IsVisible) return;
                // minimized geometry is the taskbar slot,
                // not where oz left it; restore bounds are
                if (window.WindowState ==
                        WindowState.Minimized)
                {
                    var b = window.RestoreBounds;
                    if (double.IsNaN(b.Left) ||
                        double.IsNaN(b.Top) ||
                        b.Width <= 0 || b.Height <= 0) return;
                    snap.Windows.Add(new UiSnapshot.WindowGeom
                    {
                        Key = key, Left = b.Left, Top = b.Top,
                        Width = b.Width, Height = b.Height,
                    });
                    return;
                }
                if (double.IsNaN(window.Left) ||
                    double.IsNaN(window.Top) ||
                    double.IsNaN(window.Width) ||
                    double.IsNaN(window.Height) ||
                    window.Width <= 0 || window.Height <= 0)
                    return;
                snap.Windows.Add(new UiSnapshot.WindowGeom
                {
                    Key = key,
                    Left = window.Left, Top = window.Top,
                    Width = window.Width,
                    Height = window.Height,
                });
            }
            // search open/geometry: la.search
            // module restore.json; legacy geometry
            // seeds once below
            // library open/geometry: la.library
            // module restore.json; legacy geometry
            // seeds once below
            Add("pond", _pondWindow);
            Add("eq", _eqWindow);
            foreach (var pair in _vizWindows)
                Add("viz:" + pair.Value.Mode, pair.Value);
            Add("cheatsheet", _cheat);
            // options open/state: la.options module
            // persists ini [options] restore.json
            // since extraction; legacy geometry seeds
            // once below.
            Add("logs", _logsWindow);
            // approvals queue open/geometry: la.approvals
            // module persists ini [approval] restore.json
            // since extraction; legacy geometry seeds once
            // below.
            Add("audit", _auditWindow);
            // prompt open/draft/geometry: la.prompt
            // module persists ini [prompt]
            // restore.json since extraction; legacy
            // seed below.

            // irc open/selection/draft: la.irc module
            // persists ini [bouncer] restore.json since
            // extraction; snap.Irc stays schema-compat
            // for the one legacy seed below.
            return snap;
        }

        // ---- save ----

        // debounced continuous save, hooked from the
        // ApplyStatus poll: capture at most every ~2s,
        // write only on signature change, off the ui
        // thread. failure logs once per run (shell-state
        // pattern), never takes the bar down.
        private void MaybeSaveUiSnapshot()
        {
            if (!_services.Config.RestoreState) return;
            var now = DateTime.Now;
            if (now - _lastUiSnapshotCheck <
                    TimeSpan.FromSeconds(2))
                return;
            _lastUiSnapshotCheck = now;
            try
            {
                var snap = CaptureUiSnapshot();
                var signature = snap.Signature();
                if (signature == _lastUiSnapshotSignature)
                    return;
                _lastUiSnapshotSignature = signature;
                WriteUiSnapshotAsync(snap);
            }
            catch (Exception ex)
            {
                _services.Log.Error("ui snapshot capture", ex);
            }
        }

        // force flush before quit/update: synchronous on
        // purpose -- the process is about to go away and
        // an async write would race the staged updater.
        // call BEFORE closing any window. capture reads
        // live wpf objects, so it MUST run on the ui
        // thread: hub_update's beforeRestart arrives on a
        // pool thread (build 112 flush died there), so
        // marshal instead of assuming the caller.
        public void FlushUiSnapshot()
        {
            if (!Dispatcher.CheckAccess())
            {
                try
                {
                    if (!Services.UiThread.Run(Dispatcher,
                            FlushUiSnapshot,
                            TimeSpan.FromSeconds(5)))
                        _services.Log.Write(
                            "ui snapshot flush timed out " +
                            "waiting for the ui thread");
                }
                catch (Exception ex)
                {
                    _services.Log.Write(
                        "ui snapshot flush failed: " +
                        ex.Message);
                }
                return;
            }
            if (!_services.Config.RestoreState) return;
            try
            {
                var snap = CaptureUiSnapshot();
                _lastUiSnapshotSignature = snap.Signature();
                _lastUiSnapshotCheck = DateTime.Now;
                var cacheDir = _services.Config.CacheDir;
                if (string.IsNullOrEmpty(cacheDir)) return;
                UiSnapshot.WriteAtomic(cacheDir, snap);
                _uiSnapshotWriteFailed = false;
            }
            catch (Exception ex)
            {
                _services.Log.Write(
                    "ui snapshot flush failed: " + ex.Message);
            }
        }

        // awaitable flush for off-thread callers that can
        // wait properly (hub_update beforeRestart): the
        // capture+write completes on the ui thread before
        // the caller reports applying / stops the daemon.
        public Task FlushUiSnapshotAsync() =>
            Services.UiThread.RunAsync(
                Dispatcher, FlushUiSnapshot);

        private void WriteUiSnapshotAsync(UiSnapshot snap)
        {
            var cacheDir = _services.Config.CacheDir;
            if (string.IsNullOrEmpty(cacheDir)) return;
            _ = Task.Run(() =>
            {
                try
                {
                    UiSnapshot.WriteAtomic(cacheDir, snap);
                    _uiSnapshotWriteFailed = false;
                }
                catch (Exception ex)
                {
                    if (!_uiSnapshotWriteFailed)
                    {
                        _uiSnapshotWriteFailed = true;
                        _services.Log.Write(
                            "ui snapshot write failed " +
                            "(will retry): " + ex.Message);
                    }
                }
            });
        }

        // ---- restore ----

        // once at launch, after the bar shows and the
        // launch intent ran. the intent wins: the window
        // it just toggled is not re-toggled by restore
        // (a --search launch that closed a restored-open
        // search, or opened one the snapshot had closed,
        // stays as the intent left it).
        public void RestoreUiState(string intent)
        {
            if (_uiRestoreDone) return;
            _uiRestoreDone = true;
            if (!_services.Config.RestoreState)
            {
                _services.Log.Write("ui restore: off " +
                    "([hub] restore_state=false)");
                return;
            }
            var cacheDir = _services.Config.CacheDir;
            if (string.IsNullOrEmpty(cacheDir)) return;
            UiSnapshot? snap;
            try
            {
                snap = UiSnapshot.TryLoad(cacheDir,
                    DateTimeOffset.Now, out var reason);
                if (snap == null)
                {
                    _services.Log.Write(
                        "ui restore: nothing restored (" +
                        reason + ")");
                    return;
                }
            }
            catch (Exception ex)
            {
                _services.Log.Error("ui restore load", ex);
                return;
            }

            var restored = new List<string>();
            try
            {
                RestoreUiSnapshot(snap, intent, restored);
            }
            catch (Exception ex)
            {
                _services.Log.Error("ui restore", ex);
            }
            _services.Log.Write("ui restore: " +
                (restored.Count == 0
                    ? "snapshot had nothing to reopen"
                    : "restored " +
                      string.Join(", ", restored)) +
                " (saved " +
                Laplaya.Core.ShellState.Stamp(snap.SavedAt) +
                ")");
            // seed the debounced writer with what is now
            // on screen so the first poll does not rewrite
            // an identical snapshot
            try
            {
                _lastUiSnapshotSignature =
                    CaptureUiSnapshot().Signature();
                _lastUiSnapshotCheck = DateTime.Now;
            }
            catch { /* next poll captures fresh anyway */ }
        }

        private void RestoreUiSnapshot(UiSnapshot snap,
            string intent, List<string> restored)
        {
            var geometry = new Dictionary<string,
                UiSnapshot.WindowGeom>();
            foreach (var w in snap.Windows)
                geometry[w.Key] = w;

            // queue: filter first, then open (ShowQueue
            // toggles, so only when currently closed)
            if (snap.QueueFilter != "" &&
                QueueFilterBox.Text != snap.QueueFilter)
                QueueFilterBox.Text = snap.QueueFilter;
            bool barStaysUp = snap.BarVisible ||
                !(intent == "show" || intent == "" ||
                  intent == "toggle");
            if (snap.QueueOpen && intent != "queue" &&
                !_queueOpen && IsVisible && barStaysUp)
            {
                ShowQueue();
                restored.Add("queue");
            }

            // windows via the existing Show*/Toggle* verbs,
            // only when not already visible (they toggle)
            void Open(string key, string intentKey,
                Func<Window?> current, Action show)
            {
                if (!geometry.ContainsKey(key)) return;
                if (intent == intentKey) return;
                var existing = current();
                if (existing != null && existing.IsVisible)
                {
                    ApplyGeometry(existing, geometry[key]);
                    return;
                }
                show();
                var opened = current();
                if (opened != null && opened.IsVisible)
                {
                    ApplyGeometry(opened, geometry[key]);
                    restored.Add(key);
                }
            }

            // search legacy seed (first boot after
            // the dec 20 extraction): old shell ui
            // snapshot geometry + query for an
            // open search window hand to la.search
            // once; its ini [search] restore.json
            // owns restart state after. a search
            // launch intent wins the open (seed
            // query/geometry only, window already
            // toggled by the intent). absent
            // module is named in the log, not
            // silent.
            if (geometry.TryGetValue("search",
                    out var searchGeom) &&
                !IniHasSearchRestoreJson())
            {
                var seed = new System.Text.Json.Nodes
                    .JsonObject
                {
                    ["open"] = intent != "search",
                    ["query"] = snap.SearchQuery,
                    ["left"] = searchGeom.Left,
                    ["top"] = searchGeom.Top,
                    ["width"] = searchGeom.Width,
                    ["height"] = searchGeom.Height,
                };
                if (ExecuteModuleActionFor(
                        "la.search",
                        "search-restore-legacy:" +
                        seed.ToJsonString()))
                    restored.Add(
                        "search (legacy seed)");
            }
            Open("pond", "pond", () => _pondWindow, ShowPond);
            Open("eq", "eq", () => _eqWindow, ShowEq);
            foreach (var pair in geometry)
            {
                if (!pair.Key.StartsWith("viz:",
                        StringComparison.Ordinal))
                    continue;
                var mode = pair.Key.Substring(4);
                if (mode == "") continue;
                // a viz intent opens panel mode; only that
                // mode is the intent's to own
                Open(pair.Key,
                    mode == "panel" ? "viz" : "",
                    () => _vizWindows.TryGetValue(mode,
                        out var w) ? w : null,
                    () => ShowVisualizer(mode));
            }
            Open("cheatsheet", "cheatsheet", () => _cheat,
                ToggleCheatSheet);
            Open("logs", "logs", () => _logsWindow, ShowLogs);
            Open("audit", "audit", () => _auditWindow,
                ToggleAudit);
            // library legacy seed (first boot after
            // the dec 20 extraction): old shell ui
            // snapshot geometry + playlists tab for
            // an open library window hand to
            // la.library once; its ini [library]
            // restore.json owns restart state
            // after. a library launch intent wins
            // the tab (seed geometry only, window
            // already open on artists). absent
            // module is named in the log, not
            // silent.
            if (geometry.TryGetValue("library",
                    out var libraryGeom) &&
                !IniHasLibraryRestoreJson())
            {
                var seed = new System.Text.Json.Nodes
                    .JsonObject
                {
                    ["open"] = intent != "library",
                    ["playlists"] =
                        snap.LibraryPlaylists &&
                        intent != "library",
                    ["left"] = libraryGeom.Left,
                    ["top"] = libraryGeom.Top,
                    ["width"] = libraryGeom.Width,
                    ["height"] = libraryGeom.Height,
                };
                if (ExecuteModuleActionFor(
                        "la.library",
                        "library-restore-legacy:" +
                        seed.ToJsonString()))
                    restored.Add(
                        "library (legacy seed)");
            }

            // prompt legacy seed (first boot after
            // the dec 20 extraction): the old shell
            // ui snapshot may carry open/draft/
            // selection/geometry; hand it to the
            // la.prompt module once, after which its
            // ini [prompt] restore.json owns restart
            // state. absent module is named in the
            // log, not silent. draft content never
            // logs.
            if ((snap.Prompt.Open ||
                 snap.Prompt.Draft != "") &&
                !IniHasPromptRestoreJson())
            {
                var seed = new System.Text.Json.Nodes
                    .JsonObject
                {
                    ["open"] = snap.Prompt.Open &&
                        intent != "prompt",
                    ["draft"] = snap.Prompt.Draft,
                    ["sel_start"] = snap.Prompt.SelStart,
                    ["sel_length"] =
                        snap.Prompt.SelLength,
                };
                if (geometry.TryGetValue("prompt",
                        out var promptGeom))
                {
                    seed["left"] = promptGeom.Left;
                    seed["top"] = promptGeom.Top;
                    seed["width"] = promptGeom.Width;
                    seed["height"] = promptGeom.Height;
                }
                if (ExecuteModuleActionFor("la.prompt",
                        "prompt-restore-legacy:" +
                        seed.ToJsonString()))
                    restored.Add("prompt (legacy seed)");
            }

            // options legacy seed (first boot after
            // the dec 20 extraction): old shell ui
            // snapshot geometry for an open options
            // window hands to la.options once; its
            // ini [options] restore.json owns restart
            // state after. absent module is named in
            // the log, not silent.
            if (geometry.TryGetValue("options",
                    out var optionsGeom) &&
                intent != "options" &&
                !IniHasOptionsRestoreJson())
            {
                var seed = new System.Text.Json.Nodes
                    .JsonObject
                {
                    ["open"] = true,
                    ["left"] = optionsGeom.Left,
                    ["top"] = optionsGeom.Top,
                    ["width"] = optionsGeom.Width,
                    ["height"] = optionsGeom.Height,
                };
                if (ExecuteModuleActionFor(
                        "la.options",
                        "options-restore-legacy:" +
                        seed.ToJsonString()))
                    restored.Add(
                        "options (legacy seed)");
            }

            // irc legacy seed (first boot after the
            // dec 20 extraction): the old shell ui
            // snapshot may carry open/pop-out/
            // selection/draft/geometry; hand it to the
            // la.irc module once, after which its ini
            // restore.json owns restart state. absent
            // module is named in the log, not silent.
            if ((snap.Irc.Open ||
                 snap.Irc.Selected != "" ||
                 snap.Irc.Draft != "") &&
                !IniHasIrcRestoreJson())
            {
                var seed = new System.Text.Json.Nodes
                    .JsonObject
                {
                    ["open"] = snap.Irc.Open &&
                        intent != "irc",
                    ["pop_out"] = snap.Irc.PopOut,
                    ["selected"] = snap.Irc.Selected,
                    ["draft"] = snap.Irc.Draft,
                };
                if (snap.Irc.PopOut &&
                    geometry.TryGetValue("irc",
                        out var ircGeom))
                {
                    seed["left"] = ircGeom.Left;
                    seed["top"] = ircGeom.Top;
                    seed["width"] = ircGeom.Width;
                    seed["height"] = ircGeom.Height;
                }
                if (ExecuteModuleActionFor("la.irc",
                        "irc-restore-legacy:" +
                        seed.ToJsonString()))
                    restored.Add("irc (legacy seed" +
                        (snap.Irc.Selected != ""
                            ? " " + snap.Irc.Selected
                            : "") + ")");
            }

            // approvals legacy seed (first boot after
            // the dec 20 extraction): old shell ui
            // snapshot geometry for an open queue hands
            // to la.approvals once; its ini restore.json
            // owns restart state after. absent module
            // is named in the log, not silent.
            if (geometry.TryGetValue("approvals",
                    out var approvalsGeom) &&
                intent != "approvals" &&
                !IniHasApprovalsRestoreJson())
            {
                var seed = new System.Text.Json.Nodes
                    .JsonObject
                {
                    ["open"] = true,
                    ["left"] = approvalsGeom.Left,
                    ["top"] = approvalsGeom.Top,
                    ["width"] = approvalsGeom.Width,
                    ["height"] = approvalsGeom.Height,
                };
                if (ExecuteModuleActionFor(
                        "la.approvals",
                        "approvals-restore-legacy:" +
                        seed.ToJsonString()))
                    restored.Add(
                        "approvals (legacy seed)");
            }

            // bar last: hiding it closes the queue panel
            // (HideBar), so queue restore above only ran
            // when the bar is staying up. a launch intent
            // that asked for a window keeps the bar as the
            // intent left it; only default/show honor a
            // hidden bar.
            if (!snap.BarVisible &&
                (intent == "show" || intent == "" ||
                 intent == "toggle"))
            {
                if (_queueOpen) CloseQueuePanelInstant();
                HideBar();
                restored.Add("bar hidden");
            }
            else if (snap.QueueOpen && intent != "queue" &&
                     !_queueOpen && IsVisible &&
                     !restored.Contains("queue"))
            {
                // bar was hidden at capture but the queue
                // was open inside it; intent kept the bar
                // up, so the queue comes back too
                ShowQueue();
                restored.Add("queue");
            }
        }

        // geometry after show, clamped to the work area so
        // a snapshot from another monitor layout cannot
        // strand a window off-screen. size clamps first,
        // then position keeps the whole window reachable.
        private static void ApplyGeometry(Window window,
            UiSnapshot.WindowGeom geom)
        {
            if (geom.Width <= 0 || geom.Height <= 0) return;
            var work = SystemParameters.WorkArea;
            double width = Math.Min(geom.Width, work.Width);
            double height = Math.Min(geom.Height, work.Height);
            if (!double.IsNaN(window.MinWidth) &&
                window.MinWidth > 0)
                width = Math.Max(width, window.MinWidth);
            if (!double.IsNaN(window.MinHeight) &&
                window.MinHeight > 0)
                height = Math.Max(height, window.MinHeight);
            window.Width = width;
            window.Height = height;
            window.Left = Math.Min(
                Math.Max(geom.Left, work.Left),
                Math.Max(work.Left, work.Right - width));
            window.Top = Math.Min(
                Math.Max(geom.Top, work.Top),
                Math.Max(work.Top, work.Bottom - height));
        }
        private bool IniHasSearchRestoreJson() =>
            _services.Ini.SectionValuesCached("search")
                .TryGetValue("restore.json", out var v) &&
            v != "";

        private bool IniHasLibraryRestoreJson() =>
            _services.Ini.SectionValuesCached("library")
                .TryGetValue("restore.json", out var v) &&
            v != "";

        private bool IniHasOptionsRestoreJson() =>
            _services.Ini.SectionValuesCached("options")
                .TryGetValue("restore.json", out var v) &&
            v != "";

        private bool IniHasPromptRestoreJson() =>
            _services.Ini.SectionValuesCached("prompt")
                .TryGetValue("restore.json", out var v) &&
            v != "";

        private bool IniHasApprovalsRestoreJson() =>
            _services.Ini.SectionValuesCached("approval")
                .TryGetValue("restore.json", out var v) &&
            v != "";

        private bool IniHasIrcRestoreJson() =>
            _services.Ini.SectionValuesCached("bouncer")
                .TryGetValue("restore.json", out var v) &&
            v != "";
    }
}
