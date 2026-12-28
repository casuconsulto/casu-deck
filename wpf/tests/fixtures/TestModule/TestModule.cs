using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json.Nodes;
using CasuDeck.Contracts;

namespace TestModule
{
    // tier 2 fixture: ping counter carried in the
    // snapshot, version/contract/command-set/failure
    // knobs as files beside the dll.
    public sealed class FixtureModule : ICasuModule
    {
        private static string Dir =>
            Path.GetDirectoryName(
                Assembly.GetExecutingAssembly().Location)
            ?? "";

        private static string Knob(string name,
            string fallback)
        {
            var path = Path.Combine(Dir, name);
            return File.Exists(path)
                ? File.ReadAllText(path).Trim()
                : fallback;
        }

        // knobs cached at construction: a real module
        // reports code constants; staging the next
        // generation's files must not mutate the running
        // one's identity.
        private readonly string _version =
            Knob("version.txt", "1.0.0");
        private readonly int _contract =
            int.TryParse(Knob("contract.txt", ""),
                out var v)
                ? v
                : CasuDeck.Contracts.ContractVersion
                    .Current;
        private readonly bool _extra = File.Exists(
            Path.Combine(Dir, "extra.txt"));
        private readonly bool _legacy = File.Exists(
            Path.Combine(Dir, "legacy.txt"));
        // legacy-flag.txt: declare hub.legacy with
        // the explicit LegacyId flag (contract v21)
        private readonly bool _legacyFlag =
            File.Exists(Path.Combine(Dir,
                "legacy-flag.txt"));
        private readonly bool _failActivate = File.Exists(
            Path.Combine(Dir, "fail-activate.txt"));
        // overlay element knob (contract v17):
        // overlay.txt present = register mod.full
        // during Initialize
        private readonly bool _overlay = File.Exists(
            Path.Combine(Dir, "overlay.txt"));
        // kill-test knob: throw.txt present = a
        // test-throw command that throws, for the
        // module-command trap leg
        private readonly bool _throw = File.Exists(
            Path.Combine(Dir, "throw.txt"));
        // la.broker knobs (contract v19):
        // broker.txt = provide test.echo + want
        // test.absent; broker-refuse.txt = need
        // test.absent declared refuse-load
        private readonly bool _broker = File.Exists(
            Path.Combine(Dir, "broker.txt"));
        private readonly bool _brokerRefuse =
            File.Exists(Path.Combine(Dir,
                "broker-refuse.txt"));
        // declared-dependency knob (contract v16):
        // deps.txt lines id|executable|sha256|
        // required|restart|max_restarts|window_s|
        // backoff_ms|stop_ms|arg1,arg2
        private readonly List<
            ModuleDependencyDescriptor> _dependencies =
            ParseDependencies();

        private static List<ModuleDependencyDescriptor>
            ParseDependencies()
        {
            var deps = new List<
                ModuleDependencyDescriptor>();
            var path = Path.Combine(Dir, "deps.txt");
            if (!File.Exists(path)) return deps;
            foreach (var line in
                     File.ReadAllLines(path))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                var f = line.Split('|');
                deps.Add(new ModuleDependencyDescriptor
                {
                    Id = f[0],
                    Executable = f[1],
                    Sha256 = f[2],
                    Required = f[3] == "1",
                    Restart = f[4],
                    MaxRestarts = int.Parse(f[5]),
                    RestartWindowSeconds =
                        int.Parse(f[6]),
                    BackoffMs = int.Parse(f[7]),
                    StopTimeoutMs = int.Parse(f[8]),
                    Args = f.Length > 9 && f[9] != ""
                        ? f[9].Split(',')
                        : Array.Empty<string>(),
                });
            }
            return deps;
        }

        public IReadOnlyList<ModuleDependencyDescriptor>
            Dependencies => _dependencies;

        // declared-surfaces knob (contract v20):
        // surfaces.txt lines
        // id|kind|title|zone|priority|action
        private readonly List<SurfaceDescriptor>
            _surfaces = ParseSurfaces();

        private static List<SurfaceDescriptor>
            ParseSurfaces()
        {
            var surfaces = new List<SurfaceDescriptor>();
            var path = Path.Combine(Dir, "surfaces.txt");
            if (!File.Exists(path)) return surfaces;
            foreach (var line in
                     File.ReadAllLines(path))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                var f = line.Split('|');
                surfaces.Add(new SurfaceDescriptor
                {
                    Id = f[0],
                    Kind = f[1],
                    Title = f[2],
                    Zone = f[3],
                    Priority = int.Parse(f[4]),
                    Action = f[5],
                });
            }
            return surfaces;
        }

        public IReadOnlyList<SurfaceDescriptor>
            Surfaces => _surfaces;

        public string Id => "test.mod";
        public string Version => _version;
        public int ContractVersion => _contract;

        public IReadOnlyList<ModuleCommandDescriptor>
            Commands
        {
            get
            {
                var commands = new List<
                    ModuleCommandDescriptor>
                {
                    new ModuleCommandDescriptor
                    {
                        Id = "test.ping",
                        Module = "test",
                        Title = "test ping",
                        Description = "fixture ping",
                        Action = "test-ping",
                        Keywords = "test fixture",
                    },
                };
                if (_extra)
                    commands.Add(
                        new ModuleCommandDescriptor
                        {
                            Id = "test.extra",
                            Module = "test",
                            Title = "test extra",
                            Description =
                                "fixture extra command",
                            Action = "test-extra",
                            Keywords = "test fixture",
                        });
                if (_throw)
                    commands.Add(
                        new ModuleCommandDescriptor
                        {
                            Id = "test.throw",
                            Module = "test",
                            Title = "test throw",
                            Description =
                                "fixture command throw",
                            Action = "test-throw",
                            Keywords = "test fixture",
                        });
                if (_legacy)
                    // pre-extraction id shape (la.irc
                    // hub.irc*): id prefix is not the
                    // palette module
                    commands.Add(
                        new ModuleCommandDescriptor
                        {
                            Id = "hub.legacy",
                            Module = "test",
                            Title = "legacy id",
                            Description = "fixture legacy",
                            Action = "test-legacy",
                            Keywords = "test fixture",
                            LegacyId = _legacyFlag,
                        });
                return commands;
            }
        }

        public IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; } = new[]
        {
            new ModuleSettingsRowDescriptor
            {
                Section = "test", Key = "knob",
                Label = "test knob", Group = "test",
                Kind = "int", Default = "1",
                Help = "fixture row", Min = 0, Max = 10,
            },
        };

        private IModuleHostContext? _host;
        private int _count;

        public void Initialize(IModuleHostContext host)
        {
            _host = host;
            if (_overlay)
                host.RegisterOverlayElement(
                    new OverlayElementDescriptor
                    {
                        Id = "mod.full",
                        Title = "test mod pane",
                        CreateSurface =
                            () => new object(),
                        PreferredWidth = 640,
                        PreferredHeight = 400,
                        Anchor = "center",
                        Pinnable = true,
                        OnDrain = () => host.Log(
                            "fixture overlay drained v" +
                            Version),
                    });
            if (_broker)
            {
                host.Broker.Provide(
                    new BrokerProvideDescriptor
                    {
                        Capability = "test.echo",
                        Version = 1,
                        Methods = new[]
                        {
                            new BrokerProviderMethod
                            {
                                Descriptor =
                                    new BrokerMethodDescriptor
                                    {
                                        Name = "echo",
                                        Kind =
                                            BrokerMethodKind
                                                .Sync,
                                        InputType =
                                            typeof(string),
                                        OutputType =
                                            typeof(string),
                                    },
                                Sync = arg =>
                                    "echo v" + Version +
                                    ":" + arg,
                            },
                        },
                    });
                host.Broker.Consume(
                    new BrokerConsumeDescriptor
                    {
                        Capability = "test.absent",
                        Kind = BrokerNeedKind.Want,
                        Receivers = new[]
                        {
                            new BrokerReceiverMethod
                            {
                                Name = "on-delivery",
                                Kinds =
                                    BrokerDeliveryKinds
                                        .All,
                                Handler = delivery =>
                                    host.Log(
                                        "fixture broker " +
                                        "delivery " +
                                        delivery.Kind +
                                        " " +
                                        delivery.State),
                            },
                        },
                    });
            }
            if (_brokerRefuse)
                host.Broker.Consume(
                    new BrokerConsumeDescriptor
                    {
                        Capability = "test.absent",
                        Kind = BrokerNeedKind.Need,
                        Absence =
                            BrokerAbsenceBehavior
                                .RefuseLoad,
                        ExpectedMethods = new[]
                        {
                            new BrokerMethodDescriptor
                            {
                                Name = "ping",
                                Kind = BrokerMethodKind
                                    .Sync,
                                OutputType =
                                    typeof(string),
                            },
                        },
                        Receivers = new[]
                        {
                            new BrokerReceiverMethod
                            {
                                Name = "on-delivery",
                                Kinds =
                                    BrokerDeliveryKinds
                                        .All,
                                Handler = _ => { },
                            },
                        },
                    });
            host.Log("fixture initialized v" + Version +
                " gen " + host.Generation);
        }

        public string? CaptureSnapshot() =>
            new JsonObject { ["count"] = _count }
                .ToJsonString();

        public void RestoreSnapshot(string? snapshotJson)
        {
            if (string.IsNullOrWhiteSpace(snapshotJson))
                return;
            var obj = JsonNode.Parse(snapshotJson)
                as JsonObject;
            _count = obj?["count"]?.GetValue<int>() ?? 0;
            _host?.Log("fixture restored count " + _count);
        }

        public void Activate()
        {
            if (_failActivate)
                throw new InvalidOperationException(
                    "fixture activate failure (knob)");
            _host?.Log("fixture activated v" + Version);
            // surfaces knob: set the declared chip
            // (and one undeclared id, refused by
            // name) so host tests see routing
            if (_host != null)
                foreach (var s in _surfaces)
                    if (s.Kind ==
                        SurfaceKinds.StatusChip)
                        _host.SetStatusChip(s.Id,
                            "fixture chip",
                            "fixture tooltip", "");
            if (_host != null && _surfaces.Count > 0)
                _host.SetStatusChip("mod.undeclared",
                    "nope", "nope", "");
            // dependency state at Activate: the host
            // starts declared sidecars first (v16)
            if (_host != null)
                foreach (var dep in _dependencies)
                    _host.Log("fixture dep " + dep.Id +
                        " at activate: " +
                        _host.GetDependencyState(dep.Id)
                            .State);
        }

        public void OnConfigChanged() =>
            _host?.Log("fixture config changed");

        public void OnKeybindCaptureSuspendChanged(
            bool suspended) =>
            _host?.Log("fixture capture suspended=" +
                suspended);

        public string? ExecuteCommand(string action)
        {
            switch (action)
            {
                case "test-ping":
                    _count++;
                    return "pong v" + Version +
                        " count " + _count;
                case "test-throw":
                    throw new InvalidOperationException(
                        "fixture command boom");
                case "test-extra":
                    return "extra v" + Version;
                case "test-ping-release":
                    return "released v" + Version;
                case "test-ping-esc":
                    return "escaped v" + Version;
                case "test-ping-enter":
                    return "entered v" + Version;
                default:
                    throw new InvalidOperationException(
                        "unknown fixture action " + action);
            }
        }

        public void Drain() =>
            _host?.Log("fixture drained v" + Version);

        public void Dispose() { }
    }
}
