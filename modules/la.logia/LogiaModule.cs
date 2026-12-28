using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaLogia
{
    // la.logia viewer entry (oz dec 26 2026 spec):
    // shell-side wrapper only. the sink/store is
    // daemon-scoped and survives this module;
    // unloading the viewer must not blind the log.
    // commands: logia.open (action logia-open,
    // toggle) and toast-click landing
    // logia-open:<module> (filtered open, routed
    // by MainWindow.Toasts route logia:<module>).
    // swap: snapshot carries open/filter/geometry.
    // fallback: bundled artifact + host last-good;
    // module absent = named dispatch failure,
    // declared command survives (LogiaCommands).
    // own channel module-la.logia / 0.1 epoch.
    public sealed class LogiaModule : ICasuModule
    {
        public string Id => "la.logia";
        public string Version =>
            typeof(LogiaModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current: logia speaks v20
        // (declared surfaces: tray item)
        // v21: commands declared in-module
        // (core-extraction step 3); floor 21
        // refuses pre-move generations by name
        public int ContractVersion => 21;

        // declared surfaces (contract v20): the
        // tray logs item; absence withdraws it
        // (the old shell logs window fallback is
        // retired with the hardcoded tray table)
        public IReadOnlyList<SurfaceDescriptor>
            Surfaces { get; } = new[]
        {
            new SurfaceDescriptor
            {
                Id = "logia.logs",
                Kind = SurfaceKinds.TrayItem,
                Title = "logs (la.logia)",
                Priority = 110,
                Action = "logia-open",
            },
        };

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = LogiaCommands.All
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

        // slice 3 settings rows ([logia] ini):
        // retention/progress bind in the viewer,
        // error-toast floor/suppress bind in the
        // shell LogError routing seam.
        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } = new[]
        {
            new ModuleSettingsRowDescriptor
            {
                Section = "logia",
                Key = "retention_days",
                Label = "viewer retention (days)",
                Group = "logia",
                Kind = "int",
                Default = "0",
                Min = 0,
                Max = 365,
                Help = "viewer hides entries older " +
                    "than this; 0 = all. sink store " +
                    "retention is separate.",
            },
            new ModuleSettingsRowDescriptor
            {
                Section = "logia",
                Key = "progress_collapse",
                Label = "collapse progress entries",
                Group = "logia",
                Kind = "bool",
                Default = "1",
                Help = "hide kind=progress rows in " +
                    "the viewer",
            },
            new ModuleSettingsRowDescriptor
            {
                Section = "logia",
                Key = "error_toast_floor",
                Label = "error toast floor",
                Group = "logia",
                Kind = "enum",
                Default = "error",
                Choices = new[] { "error", "fatal", "off" },
                Help = "lowest level that raises a " +
                    "toast; entries always land in " +
                    "the log",
            },
            new ModuleSettingsRowDescriptor
            {
                Section = "logia",
                Key = "error_toast_suppress_modules",
                Label = "error toast suppress modules",
                Group = "logia",
                Kind = "text",
                Default = "",
                Help = "comma-separated module ids " +
                    "whose errors log without a toast",
            },
        };

        private IModuleHostContext? _host;
        private LogiaWindow? _window;
        private IDisposable? _windowHandle;
        private bool _drained;
        private bool _restoreOpen;
        private string _restoreFilter = "";

        public void Initialize(IModuleHostContext host)
            => _host = host;

        public void Activate()
        {
            if (_host == null || _drained) return;
            _host.Log("la.logia viewer active");
            if (_restoreOpen)
            {
                _restoreOpen = false;
                Open(_restoreFilter);
            }
        }

        public void OnConfigChanged() { }

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.logia generation not active");
            if (action == "logia-open")
            {
                if (_window != null && _window.IsVisible)
                    _window.Hide();
                else
                    Open("");
                return null;
            }
            if (action.StartsWith("logia-open:",
                    StringComparison.Ordinal))
            {
                Open(action.Substring(
                    "logia-open:".Length));
                return null;
            }
            throw new InvalidOperationException(
                "unknown la.logia action " + action);
        }

        private void Open(string filter)
        {
            if (_host == null || _drained) return;
            if (_window == null)
            {
                _window = new LogiaWindow(_host);
                _windowHandle = _host.RegisterWindow(
                    _window,
                    new ModuleWindowDescriptor
                    {
                        Key = "logia",
                        Title = "la.logia",
                        DefaultPinned = false,
                        HideOnFullscreen = false,
                        ClickThrough = false,
                    });
                _window.Closed += (_, _) =>
                {
                    _window = null;
                    _windowHandle?.Dispose();
                    _windowHandle = null;
                };
            }
            _window.ShowFiltered(filter);
            _host.BringWindowToFront(_window, "logia");
        }

        public string? CaptureSnapshot()
        {
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["open"] = _window != null &&
                    _window.IsVisible,
                ["filter"] = _window?.Filter ?? "",
            };
            return obj.ToJsonString();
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
                    return;
                _restoreOpen =
                    obj["open"]?.GetValue<bool>() ?? false;
                _restoreFilter =
                    obj["filter"]?.GetValue<string>() ?? "";
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.logia snapshot restore", ex);
            }
        }

        public void Drain()
        {
            if (_drained) return;
            _drained = true;
            _window?.Close();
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
