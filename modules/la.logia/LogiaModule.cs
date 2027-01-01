using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;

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
    //
    // step 6 proof (jan 1 2027): domain +
    // [logia] section now live here; this
    // tweak must publish the la.logia channel
    // only, snapshot-free.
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
        // (core-extraction step 3)
        // v24: viewer/routing domain + [logia]
        // section out of core (core-extraction
        // step 6); floor 24 refuses pre-move
        // generations by name (they reference
        // core Logia* types)
        public int ContractVersion => 24;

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

        // [logia] claimed whole (contract v24):
        // rows declared in LogiaSettings,
        // persisted host-side so the section
        // resolves module-down
        public IReadOnlyList<
            ModuleConfigSectionDescriptor>
            ConfigSections =>
            LogiaSettings.Sections;

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows => LogiaSettings.Rows;

        private IModuleHostContext? _host;
        private LogiaWindow? _window;
        private IDisposable? _routingProvide;
        private IDisposable? _windowHandle;
        private bool _drained;
        private bool _restoreOpen;
        private string _restoreFilter = "";

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            // error-toast routing is this
            // module's domain (step 6): provide
            // logia.routing for the shell
            // producers, absence falls back to
            // the transcribed shell seam rule
            _routingProvide =
                new LogiaRoutingProvider()
                    .Register(host.Broker);
        }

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
            _routingProvide?.Dispose();
            _routingProvide = null;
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
