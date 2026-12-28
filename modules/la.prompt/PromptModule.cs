using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Threading;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaPrompt
{
    // la.prompt entry (oz dec 19 15:43 boundary
    // rule: own window/interface = own
    // hotswappable module; dec 20 17:55 cst
    // continue extractions, sequence after
    // la.palette). naming: la.* module
    // namespace + the surface's own vocabulary --
    // hub.prompt, ini [prompt], router-prompt,
    // and the prompt window all say prompt.
    //
    // channel proof (dec 20 2026): this comment-only
    // change ships snapshot-free on the la.prompt
    // channel.
    //
    // owns the prompt window, manifest renderer,
    // composer (plain/readline/vim, double-alt
    // summon, autofocus with caret, click-outside
    // dismiss, pin/topmost exception), dispatch
    // presentation (idle/sending/answered/failed,
    // cancel, carry-context toggle), and history
    // presentation (harness agent · <model>
    // title, provenance line, copy reply). shell
    // lends contracts v7: resolved config
    // snapshot (no [prompt] token, onboarding
    // token, or [bouncer] session ever crosses),
    // manifest slot snapshot + change
    // subscription (file watching/last-good
    // shell-side), harness dispatch seam
    // (bootstrap assembly, auth selection, http,
    // history/outbox append shell-side with the
    // secrets; provenance + title computed there
    // from the core outcome, never tacitus),
    // window registration (topmost/ceremony/
    // fullscreen tracking; user-summoned
    // transient, so not fullscreen-hidden) + pin
    // chrome, transient focus with caret
    // preserved, window drag, vim shell, command
    // dispatch, settings/ini/log. double-alt
    // itself is la.keys: the chord dispatches
    // action "prompt" through the shell registry
    // to this module, so a down generation is a
    // named dispatch failure, never a silent
    // dead double-alt. no guide/voice surface
    // exists on this window today, so no seam is
    // invented for one.
    //
    // swap: snapshot carries open/draft+
    // selection/history (last prompt+reply,
    // reply title/provenance/body/visible, carry
    // toggle, status line)/pinned/geometry, and
    // the new generation reopens on it. a
    // dispatch in flight at drain is cancelled
    // (logs cancelled shell-side, draft kept for
    // re-dispatch) -- in-flight state does not
    // ride the snapshot. drafts ride the
    // snapshot + restart restore only, never the
    // log. restart restore: ini [prompt]
    // restore.json (open/draft/selection/
    // geometry, honouring [hub] restore_state);
    // the shell ui snapshot seeds it once on
    // first boot after extraction, then stops
    // carrying prompt state. history does not
    // restart-restore (it never did: reply/carry
    // were window-instance state). fallback:
    // bundled artifact + host last-good; module
    // absent = named dispatch failure on
    // double-alt/bar/palette, bar button survives
    // module-down. prompt owner prompt, hub.prompt
    // id + bar/keybind slugs preserved. own
    // channel/version 0.1 epoch.
    public sealed class PromptModule : ICasuModule
    {
        public string Id => "la.prompt";
        public string Version =>
            typeof(PromptModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: prompt speaks v7;
        // a shell contract bump must not silently
        // re-version it
        // v21: commands declared in-module
        // (core-extraction step 3); floor 21
        // refuses pre-move generations by name
        public int ContractVersion => 21;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = PromptCommands.All
            .Select(c => new ModuleCommandDescriptor
            {
                Id = c.Id,
                Module = c.Module,
                Title = c.Title,
                Description = c.Description,
                Action = c.Action,
                Keywords = c.Keywords,
                    // legacy hub./player. spelling,
                    // declared explicitly (v21)
                    LegacyId =
                        c.Id.StartsWith("hub.") ||
                        c.Id.StartsWith("player."),
            }).ToList();

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } = OptionsRegistry.All
            .Where(o => o.Group == "prompt")
            .Select(o => new ModuleSettingsRowDescriptor
            {
                Section = o.Section,
                Key = o.Key,
                Label = o.Label,
                Group = o.Group,
                Kind = o.Kind.ToString()
                    .ToLowerInvariant(),
                Default = o.Default,
                Help = o.Help,
                Min = o.Min,
                Max = o.Max,
                Step = o.Step,
                Choices = o.Choices,
            }).ToList();

        private IModuleHostContext? _host;
        private PromptWindow? _window;
        private IDisposable? _windowHandle;
        private bool _drained;
        private bool _snapshotRestored;
        private DispatcherTimer? _restoreTimer;
        private string _lastRestoreJson = "";

        // snapshot/restart restore state
        private bool _restoreOpen;
        private string _restoreDraft = "";
        private int _restoreSelStart;
        private int _restoreSelLength;
        private string? _restoreLastPrompt;
        private string? _restoreLastReply;
        private string _restoreReplyTitle = "";
        private string _restoreProvenance = "";
        private string _restoreReplyBody = "";
        private bool _restoreReplyVisible;
        private bool _restoreCarry;
        private string _restoreStatus = "";
        private bool? _restorePinned;
        private double? _restoreLeft;
        private double? _restoreTop;
        private double? _restoreWidth;
        private double? _restoreHeight;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            if (!_snapshotRestored)
                LoadRestartRestore();
            if (_restoreOpen)
            {
                _restoreOpen = false;
                OpenPrompt(restore: true);
            }
            else if (_restoreDraft != "" ||
                     _restoreSelStart != 0 ||
                     _restoreSelLength != 0)
            {
                // closed-window draft: seed the
                // manifest store so the next open
                // lands it, exactly as dismiss/
                // reopen always did
                SeedDraft();
            }
        }

        public void OnConfigChanged() =>
            _window?.ApplyConfigChanged();

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.prompt generation not active");
            switch (action)
            {
                case "prompt":
                    TogglePrompt();
                    return null;
                default:
                    if (action.StartsWith(
                            "prompt-restore-legacy:",
                            StringComparison.Ordinal))
                    {
                        RestoreLegacy(action.Substring(
                            "prompt-restore-legacy:"
                                .Length));
                        return null;
                    }
                    throw new InvalidOperationException(
                        "unknown la.prompt action " +
                        action);
            }
        }

        private void TogglePrompt()
        {
            if (_window != null && _window.IsVisible)
            {
                _window.TryClose();
                return;
            }
            OpenPrompt(restore: false);
        }

        private bool PinnedIntent()
        {
            if (_restorePinned.HasValue)
                return _restorePinned.Value;
            var ini = _host?.GetIniValue(
                "windows", "topmost.prompt");
            // only irc/prompt/palette/cast/pet
            // default pinned (core WindowTopmost)
            return ini == null || ini.Trim() != "0";
        }

        private void SeedDraft()
        {
            var snapshot = _host?.GetPromptManifest();
            if (snapshot?.State is ManifestStateStore
                    state)
                state.Put("hub", "prompt-text",
                    new ManifestObjectState
                    {
                        Text = _restoreDraft,
                        SelectionStart =
                            _restoreSelStart,
                        SelectionLength =
                            _restoreSelLength,
                        Focused = true,
                    });
        }

        private void OpenPrompt(bool restore)
        {
            if (_host == null || _drained) return;
            if (_window != null && _window.IsVisible)
            {
                _window.FocusPrompt();
                return;
            }
            if (restore) SeedDraft();
            bool pinned = PinnedIntent();
            var window = new PromptWindow(_host,
                ScheduleRestorePersist);
            _window = window;
            _windowHandle = _host.RegisterWindow(
                window,
                new ModuleWindowDescriptor
                {
                    Key = "prompt",
                    Title = "casu-deck prompt",
                    DefaultPinned = pinned,
                    // user-summoned transient: stays
                    // over fullscreen like la.irc/
                    // la.palette; ceremony drop
                    // still clears it
                    HideOnFullscreen = false,
                    ClickThrough = false,
                });
            _host.AttachWindowPin(window, "prompt",
                pinned);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_window, window))
                {
                    _window = null;
                    _windowHandle?.Dispose();
                    _windowHandle = null;
                }
                ScheduleRestorePersist();
            };
            if (restore)
            {
                window.RestoreHistory(
                    _restoreLastPrompt,
                    _restoreLastReply,
                    _restoreReplyTitle,
                    _restoreProvenance,
                    _restoreReplyBody,
                    _restoreReplyVisible,
                    _restoreCarry,
                    _restoreStatus);
            }
            _restorePinned = null;
            window.Show();
            if (restore) ApplyRestoreGeometry(window);
            window.FocusPrompt();
            ScheduleRestorePersist();
        }

        private void ApplyRestoreGeometry(
            PromptWindow window)
        {
            if (_restoreWidth == null ||
                _restoreHeight == null ||
                _restoreLeft == null ||
                _restoreTop == null)
                return;
            // clamped like the shell ui-snapshot
            // restore: another monitor layout must
            // not strand the window off-screen
            var work = SystemParameters.WorkArea;
            double width = Math.Min(
                _restoreWidth.Value, work.Width);
            double height = Math.Min(
                _restoreHeight.Value, work.Height);
            if (window.MinWidth > 0)
                width = Math.Max(width,
                    window.MinWidth);
            if (window.MinHeight > 0)
                height = Math.Max(height,
                    window.MinHeight);
            window.Width = width;
            window.Height = height;
            window.Left = Math.Min(
                Math.Max(_restoreLeft.Value,
                    work.Left),
                Math.Max(work.Left,
                    work.Right - width));
            window.Top = Math.Min(
                Math.Max(_restoreTop.Value, work.Top),
                Math.Max(work.Top,
                    work.Bottom - height));
            _restoreLeft = _restoreTop =
                _restoreWidth = _restoreHeight = null;
        }

        // ---- legacy seed ----

        private void RestoreLegacy(string json)
        {
            var obj = JsonNode.Parse(json) as JsonObject
                ?? throw new InvalidOperationException(
                    "legacy prompt snapshot is not " +
                    "an object");
            _restoreOpen =
                obj["open"]?.GetValue<bool>() ?? false;
            _restoreDraft =
                obj["draft"]?.GetValue<string>() ?? "";
            _restoreSelStart =
                obj["sel_start"]?.GetValue<int>() ?? 0;
            _restoreSelLength =
                obj["sel_length"]?.GetValue<int>() ?? 0;
            _restoreLeft =
                obj["left"]?.GetValue<double>();
            _restoreTop =
                obj["top"]?.GetValue<double>();
            _restoreWidth =
                obj["width"]?.GetValue<double>();
            _restoreHeight =
                obj["height"]?.GetValue<double>();
            // draft content never logs, only shape
            _host!.Log("la.prompt legacy ui snapshot " +
                "seeded (open=" + _restoreOpen +
                ", draft_chars=" +
                _restoreDraft.Length + ")");
            if (_window != null && _window.IsVisible)
            {
                _window.ApplyDraft(_restoreDraft,
                    _restoreSelStart,
                    _restoreSelLength);
                ApplyRestoreGeometry(_window);
            }
            else if (_restoreOpen && !_drained)
            {
                _restoreOpen = false;
                OpenPrompt(restore: true);
            }
            else
            {
                SeedDraft();
            }
            ScheduleRestorePersist();
        }

        // ---- snapshot handoff ----

        public string? CaptureSnapshot()
        {
            bool open = _window != null &&
                _window.IsOpen;
            var (draft, selStart, selLength) =
                CaptureDraftState(open);
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["open"] = open,
                ["draft"] = draft,
                ["sel_start"] = selStart,
                ["sel_length"] = selLength,
                ["last_prompt"] = open
                    ? _window!.LastPrompt : null,
                ["last_reply"] = open
                    ? _window!.LastReply : null,
                ["reply_title"] = open
                    ? _window!.ReplyTitleText : "",
                ["provenance"] = open
                    ? _window!.Provenance : "",
                ["reply_body"] = open
                    ? _window!.ReplyBody : "",
                ["reply_visible"] = open &&
                    _window!.ReplyVisible,
                ["carry"] = open &&
                    _window!.CarryChecked,
                ["status"] = open
                    ? _window!.StatusLine : "",
                ["pinned"] = open && _host != null
                    ? _host.IsWindowPinned(_window!)
                    : PinnedIntent(),
            };
            if (open)
            {
                obj["left"] = _window!.Left;
                obj["top"] = _window.Top;
                obj["width"] = _window.Width;
                obj["height"] = _window.Height;
            }
            return obj.ToJsonString();
        }

        private (string Draft, int SelStart,
            int SelLength) CaptureDraftState(bool open)
        {
            if (open) return _window!.CaptureDraft();
            var snapshot = _host?.GetPromptManifest();
            var s = (snapshot?.State as
                    ManifestStateStore)?.Get(
                "hub", "prompt-text");
            return (s?.Text ?? "",
                s?.SelectionStart ?? 0,
                s?.SelectionLength ?? 0);
        }

        public void RestoreSnapshot(string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(snapshotJson))
                return;
            try
            {
                var obj = JsonNode.Parse(snapshotJson)
                    as JsonObject;
                if (obj == null ||
                    (obj["v"]?.GetValue<int>() ?? 0) != 1)
                {
                    _host?.Log("la.prompt snapshot " +
                        "incompatible; fresh start");
                    return;
                }
                ReadRestoreState(obj);
                _snapshotRestored = true;
                // draft/history content never logs
                _host?.Log("la.prompt snapshot " +
                    "restored (open=" + _restoreOpen +
                    ", draft_chars=" +
                    _restoreDraft.Length +
                    ", history=" +
                    (_restoreLastReply != null) + ")");
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.prompt snapshot restore", ex);
            }
        }

        private void ReadRestoreState(JsonObject obj)
        {
            _restoreOpen =
                obj["open"]?.GetValue<bool>() ?? false;
            _restoreDraft =
                obj["draft"]?.GetValue<string>() ?? "";
            _restoreSelStart =
                obj["sel_start"]?.GetValue<int>() ?? 0;
            _restoreSelLength =
                obj["sel_length"]?.GetValue<int>() ?? 0;
            _restoreLastPrompt =
                obj["last_prompt"]?.GetValue<string>();
            _restoreLastReply =
                obj["last_reply"]?.GetValue<string>();
            _restoreReplyTitle =
                obj["reply_title"]?.GetValue<string>()
                ?? "";
            _restoreProvenance =
                obj["provenance"]?.GetValue<string>()
                ?? "";
            _restoreReplyBody =
                obj["reply_body"]?.GetValue<string>()
                ?? "";
            _restoreReplyVisible =
                obj["reply_visible"]
                    ?.GetValue<bool>() ?? false;
            _restoreCarry =
                obj["carry"]?.GetValue<bool>() ?? false;
            _restoreStatus =
                obj["status"]?.GetValue<string>() ?? "";
            _restorePinned =
                obj["pinned"]?.GetValue<bool>();
            _restoreLeft =
                obj["left"]?.GetValue<double>();
            _restoreTop =
                obj["top"]?.GetValue<double>();
            _restoreWidth =
                obj["width"]?.GetValue<double>();
            _restoreHeight =
                obj["height"]?.GetValue<double>();
        }

        // ---- restart restore ----

        private void LoadRestartRestore()
        {
            if (_host == null ||
                !_host.GetPromptConfig().RestoreState)
                return;
            var json = _host.GetIniValue("prompt",
                "restore.json");
            if (string.IsNullOrWhiteSpace(json))
                return;
            try
            {
                var obj = JsonNode.Parse(json)
                    as JsonObject;
                if (obj == null) return;
                _lastRestoreJson = json;
                // restart shape is open/draft/
                // selection/geometry only; history
                // fields are absent by construction
                ReadRestoreState(obj);
                if (_restoreOpen)
                    _host.Log("la.prompt restart " +
                        "restore: reopening prompt");
            }
            catch (Exception ex)
            {
                _host.LogError(
                    "la.prompt restart restore", ex);
            }
        }

        private void ScheduleRestorePersist()
        {
            if (_host == null || _drained ||
                !_host.GetPromptConfig().RestoreState)
                return;
            _restoreTimer ??= new DispatcherTimer
            {
                Interval =
                    TimeSpan.FromMilliseconds(750),
            };
            _restoreTimer.Stop();
            _restoreTimer.Tick -= OnRestoreTimerTick;
            _restoreTimer.Tick += OnRestoreTimerTick;
            _restoreTimer.Start();
        }

        private void OnRestoreTimerTick(object? sender,
            EventArgs e)
        {
            _restoreTimer?.Stop();
            PersistRestore();
        }

        private void PersistRestore()
        {
            if (_host == null || _drained ||
                !_host.GetPromptConfig().RestoreState)
                return;
            bool open = _window != null &&
                _window.IsVisible;
            var (draft, selStart, selLength) =
                CaptureDraftState(open);
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["open"] = open,
                ["draft"] = draft,
                ["sel_start"] = selStart,
                ["sel_length"] = selLength,
            };
            if (open)
            {
                obj["left"] = _window!.Left;
                obj["top"] = _window.Top;
                obj["width"] = _window.Width;
                obj["height"] = _window.Height;
            }
            var json = obj.ToJsonString();
            if (json == _lastRestoreJson) return;
            _lastRestoreJson = json;
            _ = _host.SetIniValuesAsync(new[]
            {
                new ModuleIniWrite
                {
                    Section = "prompt",
                    Key = "restore.json",
                    Value = json,
                },
            });
        }

        public void Drain()
        {
            if (_drained) return;
            // persist restart state before the flag:
            // swap snapshot was already captured by
            // the host, restart gets the final shape
            PersistRestore();
            _drained = true;
            _restoreTimer?.Stop();
            _restoreTimer = null;
            // DrainWindow cancels any dispatch and
            // runs the real close path even for a
            // never-shown window
            _window?.DrainWindow();
            _window = null;
            _windowHandle?.Dispose();
            _windowHandle = null;
        }

        public void Dispose()
        {
            Drain();
            _host = null;
        }
    }
}
