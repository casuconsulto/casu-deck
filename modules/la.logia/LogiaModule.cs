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
        // pinned, not Current
        public int ContractVersion => 18;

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
            }).ToList();

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } =
            Array.Empty<ModuleSettingsRowDescriptor>();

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
