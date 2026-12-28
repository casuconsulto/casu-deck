using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;
using Laplaya.Core.Hub;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Laplaya.Wpf.Tests")]

namespace CasuDeck.LaBroker
{
    // la.broker registry view entry (oz dec 27 2026
    // core-extraction spec, contract v19). the
    // matching engine is host-side: modules declare
    // provides / needs / wants through their host
    // context broker session, and matches must not
    // dissolve because this view swapped. this
    // module renders the capability graph, surfaces
    // unmet needs as findings, and carries the
    // match-override controls.
    //
    // proof consumer/provider, deliberately minimal:
    // the view provides broker.registry-view v1
    // (method open) through the broker itself, so
    // the registration path is exercised by a real
    // module from the first snapshot. no existing
    // module migrates onto the broker in this
    // slice; la.pet is the first extraction after
    // it.
    //
    // commands: broker.open (action broker-open,
    // toggle). swap: snapshot carries open state.
    // fallback: bundled artifact + host last-good;
    // view absent = named dispatch failure, declared
    // command survives (BrokerCommands), matching
    // keeps running host-side either way.
    public sealed class BrokerModule : ICasuModule
    {
        public string Id => "la.broker";
        public string Version =>
            typeof(BrokerModule).Assembly
                .GetCustomAttribute<
                    AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion ?? "0.1.0";
        // pinned, not Current
        // v22: upload.rules provider (step 4);
        // floor 22 refuses pre-move generations
        // by name (they provide nothing and the
        // consumers' wants would sit absent)
        public int ContractVersion => 22;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands { get; } = BrokerCommands.All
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

        // no settings knobs in the skeleton: matching
        // policy is declared per capability by the
        // modules themselves, not tuned here.
        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } =
            Array.Empty<ModuleSettingsRowDescriptor>();

        private IModuleHostContext? _host;
        private BrokerWindow? _window;
        private IDisposable? _windowHandle;
        private IDisposable? _provideHandle;
        private IDisposable? _uploadProvideHandle;
        private IDisposable? _graphSubscription;
        private bool _drained;
        private bool _restoreOpen;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            // provide + graph subscription during
            // Initialize: registration is staged
            // beside the running generation and
            // matches flip at cutover.
            _provideHandle = host.Broker.Provide(
                new BrokerProvideDescriptor
                {
                    Capability = "broker.registry-view",
                    Version = 1,
                    Methods = new[]
                    {
                        new BrokerProviderMethod
                        {
                            Descriptor =
                                new BrokerMethodDescriptor
                                {
                                    Name = "open",
                                    Kind =
                                        BrokerMethodKind
                                            .Sync,
                                    InputType = null,
                                    OutputType =
                                        typeof(string),
                                },
                            Sync = _ =>
                            {
                                OpenFromBroker();
                                return "opened";
                            },
                        },
                    },
                });
            // shared upload rules provider
            // (step 4): la.irc + la.screenshots
            // want upload.rules; pure rules, no
            // window state, callable immediately
            _uploadProvideHandle =
                UploadBrokerProvider.Register(
                    host.Broker);
            _graphSubscription = host.Broker
                .SubscribeGraph(graph =>
                    _window?.Refresh(graph));
        }

        public void Activate()
        {
            if (_host == null || _drained) return;
            _host.Log("la.broker registry view active");
            if (_restoreOpen)
            {
                _restoreOpen = false;
                Open();
            }
        }

        public void OnConfigChanged() { }

        public string? ExecuteCommand(string action)
        {
            if (_host == null || _drained)
                throw new InvalidOperationException(
                    "la.broker generation not active");
            if (action == "broker-open")
            {
                if (_window != null &&
                    _window.IsVisible)
                    _window.Hide();
                else
                    Open();
                return null;
            }
            throw new InvalidOperationException(
                "unknown la.broker action " + action);
        }

        // provider method entry: may run on the
        // caller's thread, marshal to the window's.
        private void OpenFromBroker()
        {
            if (_host == null || _drained) return;
            var window = _window;
            if (window != null)
                window.Dispatcher.BeginInvoke(
                    new Action(Open));
            else
                System.Windows.Application.Current
                    ?.Dispatcher.BeginInvoke(
                        new Action(Open));
        }

        private void Open()
        {
            if (_host == null || _drained) return;
            if (_window == null)
            {
                _window = new BrokerWindow(_host);
                _windowHandle = _host.RegisterWindow(
                    _window,
                    new ModuleWindowDescriptor
                    {
                        Key = "broker",
                        Title = "la.broker",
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
            _window.Refresh(_host.Broker.Graph());
            _window.Show();
            _host.BringWindowToFront(_window,
                "broker");
        }

        public string? CaptureSnapshot()
        {
            var obj = new JsonObject
            {
                ["v"] = 1,
                ["open"] = _window != null &&
                    _window.IsVisible,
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
                    obj["open"]?.GetValue<bool>() ??
                    false;
            }
            catch (Exception ex)
            {
                _host?.LogError(
                    "la.broker snapshot restore", ex);
            }
        }

        public void Drain()
        {
            if (_drained) return;
            _drained = true;
            _graphSubscription?.Dispose();
            _graphSubscription = null;
            _provideHandle?.Dispose();
            _provideHandle = null;
            _uploadProvideHandle?.Dispose();
            _uploadProvideHandle = null;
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
