using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Threading;
using System.Threading.Tasks;
using CasuDeck.Contracts;

namespace Laplaya.Core.Hub.Modules
{
    // hot-swap tier 2 module host (docs/hot-swap.md, oz
    // go dec 19 2026): one collectible AssemblyLoadContext
    // per module generation. load beside old, health-check
    // (construct + shadow command registry), snapshot
    // handoff, atomic command cutover, drain + dispose
    // old, unload, weak-reference verify. unload failure
    // is a first-class outcome: zombie generation named
    // in log + state, new generation keeps running, next
    // full restart collects it. never block on gc.
    //
    // thread affinity: the host itself is thread-safe,
    // but module lifecycle calls run on the caller's
    // thread -- the shell calls from the ui thread
    // because modules create windows in Activate. unload
    // verification runs in the background.
    //
    // artifact resolution for an id, in order:
    //   1. <modules_dir>/<id>/module.json (feed/override
    //      drops; [hub] modules_dir, default modules/
    //      beside the exe -- same tree the feed installs
    //      into, so the default layout dedupes to one
    //      candidate)
    //   2. <install>/modules/<id>/module.json (bundled
    //      fallback shipped in the deck zip -- the
    //      compiled-in path, minus duplicating the code
    //      into the shell where it would pin types)
    //   3. pending feed-staged tree named by
    //      <modules_dir>/<id>.pending.json (a swap a
    //      previous shell staged but could not take:
    //      initial load must fall through to it when
    //      modules_dir/bundled refuse -- dec 28 2026
    //      la.prompt contract 7 tree + last-good both
    //      below the v21 floor, fresh staged build
    //      beside them, load declared failed and
    //      toasted before the pending swap recovered
    //      it minutes later in the same boot)
    //   4. <modules_dir>/.stash/last-good/<id>/
    //      (previous generation artifact). the stash
    //      rotates at successful activate, copying the
    //      artifact as loaded: stashing at cutover from
    //      the source dir would copy the NEW files a
    //      feed drop already overwrote there.
    //      .stash/current/<id>/ holds the running
    //      generation's artifact for activate-failure
    //      rollback.
    // initial load walks the list until one loads;
    // reload takes the first candidate and keeps the
    // running generation on any failure; rollback loads
    // last-good explicitly.
    public sealed class ModuleHost
    {
        public sealed class Options
        {
            public string ModulesDir { get; set; } = "";
            public string BundledDir { get; set; } = "";
            // unload verify budget; zombie after this.
            public TimeSpan UnloadTimeout { get; set; } =
                TimeSpan.FromSeconds(10);
            public Action<string> Log { get; set; } =
                _ => { };
            // la.logia slice 4 structured producer seam:
            // (kind, message, fields, module, level,
            // correlation_id). null = text Log only
            // (tests, headless hosts).
            public Action<string, string,
                Dictionary<string, object?>, string, string,
                string>? LogStructured { get; set; }
            // shell lends each generation its context.
            // the context must not root the module; if it
            // is IDisposable the host disposes it at drain
            // (window registrations drop there).
            public Func<GenerationInfo, IModuleHostContext>
                ContextFactory { get; set; } =
                _ => throw new InvalidOperationException(
                    "module host context factory not set");
            // command ids/actions a module may never
            // claim (shell code + manifest surface),
            // evaluated per load so manifest reloads are
            // honoured. module-owned ids are NOT reserved:
            // the loaded generation owns them.
            public Func<IReadOnlyCollection<string>>
                ReservedCommandIds { get; set; } =
                () => Array.Empty<string>();
            public Func<IReadOnlyCollection<string>>
                ReservedActions { get; set; } =
                () => Array.Empty<string>();
            // command ids exempt from the
            // id-starts-with-module rule: first-party
            // ids that predate extraction (la.irc keeps
            // hub.irc* -- bar-button ini + keybind slug
            // overrides point at them -- while its
            // palette owner is irc). shell supplies the
            // declared module command ids; anything not
            // declared still must carry its module
            // prefix.
            public Func<IReadOnlyCollection<string>>
                LegacyCommandIds { get; set; } =
                () => Array.Empty<string>();
            // declared-dependency supervision
            // (contract v16): process seam + restart
            // delay seam, injectable so core tests
            // pin the lifecycle with a fake process.
            public ISidecarLauncher DependencyLauncher
                { get; set; } =
                new ProcessSidecarLauncher();
            public Func<TimeSpan, Task>
                DependencyDelay { get; set; } =
                t => Task.Delay(t);
            // {ini:section.key} arg placeholder
            // resolver (shell lends ini reads;
            // secrets never resolve through here --
            // the shell resolver refuses them)
            public Func<string, string, string?>?
                DependencyIniValue { get; set; }
            // la.broker grant check (contract v19):
            // asked before dispatching an
            // acts-on-behalf capability method. null
            // = every such call refused by name;
            // providers never re-implement the check.
            public Func<BrokerGrantRequest, bool>?
                BrokerGrantCheck { get; set; }
            // declared-commands persistence
            // (core-extraction step 3): when set, the
            // host seeds DeclaredCommands from this
            // file at construction and re-persists
            // the table at every cutover, so module
            // command ids/actions stay reserved +
            // bindable while a generation is down.
            // null = no persistence and no declared
            // registration (tests, headless hosts).
            public string? DeclaredCommandsPath
                { get; set; }
            // declared-settings persistence
            // (core-extraction step 8, contract
            // v24): when set, the host seeds
            // DeclaredSettings from this file at
            // construction and re-persists the
            // table at every cutover, so a claimed
            // config section's rows keep resolving
            // in options + config-set while its
            // generation is down. null = no
            // persistence and no declared
            // registration (tests, headless hosts).
            public string? DeclaredSettingsPath
                { get; set; }
        }

        public sealed class GenerationInfo
        {
            public string ModuleId { get; set; } = "";
            public int Generation { get; set; }
            public string Source { get; set; } = "";
            public string ModuleDir { get; set; } = "";
        }

        // options/diagnostics view of one module. text
        // state, never colour alone (protanomaly).
        public sealed class ModuleState
        {
            public string Id { get; set; } = "";
            public string Version { get; set; } = "";
            // module's own build counter + history pointer
            // (per-artifact versioning; never the snapshot)
            public int Build { get; set; }
            public string HistoryUrl { get; set; } = "";
            public int Generation { get; set; }
            // active | failed | zombie-present is listed
            // separately; failed = known, none loaded
            public string State { get; set; } = "failed";
            public string Source { get; set; } = "";
            public string Sha256 { get; set; } = "";
            public int CommandCount { get; set; }
            public string LastError { get; set; } = "";
            public string LastGoodVersion { get; set; } = "";
            public List<int> ZombieGenerations { get; set; } =
                new List<int>();
            // declared sidecar dependencies (contract
            // v16) with live supervised state when the
            // generation is active.
            public List<ModuleDependencyState>
                Dependencies { get; set; } =
                new List<ModuleDependencyState>();
            // overlay elements this generation
            // registered for la.lay (contract v17),
            // element ids only -- diagnostics names
            // the tenants la.lay can summon.
            public List<string> OverlayElements
                { get; set; } = new List<string>();
            // la.broker declarations + match state
            // (contract v19), one line each --
            // diagnostics names unmet needs beside
            // the module that declared them.
            public List<string> Capabilities
                { get; set; } = new List<string>();
            // declared surfaces (contract v20),
            // surface ids only -- diagnostics names
            // where the module presents itself.
            public List<string> Surfaces
                { get; set; } = new List<string>();

            public string Describe() =>
                Id + " v" +
                ComponentVersion.DisplayOf(Version) +
                " gen " + Generation + " " + State +
                (Source == "" ? "" : " (" + Source + ")") +
                (ZombieGenerations.Count > 0
                    ? " zombie gen " + string.Join(",",
                        ZombieGenerations)
                    : "") +
                (Dependencies.Count > 0
                    ? " deps[" + string.Join("; ",
                        Dependencies.ConvertAll(
                            d => d.Describe())) + "]"
                    : "") +
                (OverlayElements.Count > 0
                    ? " overlay[" + string.Join(",",
                        OverlayElements) + "]"
                    : "") +
                (Capabilities.Count > 0
                    ? " broker[" + string.Join("; ",
                        Capabilities) + "]"
                    : "") +
                (Surfaces.Count > 0
                    ? " surfaces[" + string.Join(",",
                        Surfaces) + "]"
                    : "") +
                (LastError == "" ? "" : " -- " + LastError);
        }

        public sealed class LoadResult
        {
            public bool Ok { get; set; }
            public string ModuleId { get; set; } = "";
            public string Version { get; set; } = "";
            public int Generation { get; set; }
            public string Source { get; set; } = "";
            public string Error { get; set; } = "";
            public bool RolledBack { get; set; }

            public string Describe() => Ok
                ? ModuleId + " v" +
                  ComponentVersion.DisplayOf(Version) +
                  " gen " +
                  Generation + " active (" + Source + ")" +
                  (RolledBack ? " [rolled back]" : "")
                : ModuleId + " load failed: " + Error;
        }

        private sealed class Generation
        {
            public string Id = "";
            public int Number;
            public ModuleManifest Manifest =
                new ModuleManifest();
            public string Source = "";
            public ICasuModule? Module;
            public IModuleHostContext? Context;
            public ModuleLoadContext? Alc;
            public List<CommandDef> Commands =
                new List<CommandDef>();
            public List<ModuleSettingsRowDescriptor>
                SettingsRows =
                    new List<ModuleSettingsRowDescriptor>();
            // declared config sections (contract
            // v24): validated at stage, registered
            // in the declared-settings table at
            // cutover. empty = legacy rows merging
            // over the static registry.
            public List<ModuleConfigSectionDescriptor>
                ConfigSections =
                    new List<
                        ModuleConfigSectionDescriptor>();
            // declared surfaces (contract v20),
            // validated + mirror-checked at stage,
            // registered in the surface registry
            // beside the running generation.
            public List<SurfaceDescriptor> Surfaces =
                new List<SurfaceDescriptor>();
            // supervised sidecars for this generation
            // (contract v16); created at cutover,
            // started before Activate, stopped at
            // drain/dispose. host-owned: a module
            // never spawns or kills its own sidecar.
            public List<ModuleDependencySupervisor>
                Dependencies =
                    new List<
                        ModuleDependencySupervisor>();
            // private copy of the artifact this
            // generation loaded from
            // (.stash/generations/<id>-gen<n>-<sha8>/).
            // loading from a copy means the source tree
            // (modules_dir/<id>, feed staged dir, bundled
            // tree) is never file-locked by the running
            // generation: the feed can stage/promote/
            // delete beside it, the whole-zip updater can
            // replace it, rollback stash rotation copies
            // from it. deleted when unload verifies;
            // a zombie keeps its dir until restart sweep.
            public string LoadDir = "";
        }

        private readonly Options _options;
        private readonly object _gate = new object();
        private readonly Dictionary<string, Generation>
            _active = new Dictionary<string, Generation>(
                StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, ModuleState>
            _states = new Dictionary<string, ModuleState>(
                StringComparer.OrdinalIgnoreCase);
        private int _nextGeneration = 1;
        // overlay element aggregation (contract
        // v17): tenants register during Initialize,
        // snapshot carries active generations only,
        // la.lay subscribes. see
        // OverlayElementRegistry for the swap shape.
        private readonly OverlayElementRegistry
            _overlayElements;
        // la.broker capability matching (contract
        // v19): host-side engine, modules register
        // through their context session, active
        // generations only match, drain withdraws.
        // see BrokerEngine for the swap shape.
        private readonly BrokerEngine _broker;
        // declared surfaces aggregation (contract
        // v20): generations declare at stage,
        // snapshot carries shell + active
        // generations, drain withdraws. see
        // ModuleSurfaces for the swap shape.
        private readonly SurfaceRegistry _surfaces;

        // immutable snapshot of every active module's
        // commands, swapped whole at cutover. readers
        // (palette registry composition) take the
        // reference once and see one consistent set --
        // never a half-replaced module, never duplicates.
        private IReadOnlyDictionary<string,
            IReadOnlyList<CommandDef>> _commandSets =
            new Dictionary<string, IReadOnlyList<CommandDef>>();

        // raised after any cutover / failure that changes
        // the command sets or states. shell recomposes
        // its registry + refreshes options from this.
        public event Action? Changed;

        public ModuleHost(Options options)
        {
            _options = options;
            _overlayElements =
                new OverlayElementRegistry(
                    options.Log);
            _broker = new BrokerEngine(options.Log,
                options.BrokerGrantCheck);
            _surfaces = new SurfaceRegistry(
                options.Log);
            if (!string.IsNullOrEmpty(
                    options.DeclaredCommandsPath))
            {
                try
                {
                    var seeded = DeclaredCommands
                        .SeedFromFile(options
                            .DeclaredCommandsPath);
                    if (seeded > 0)
                        options.Log(
                            "declared commands: " +
                            seeded + " persisted " +
                            "descriptor(s) seeded " +
                            "from " + options
                                .DeclaredCommandsPath);
                }
                catch (Exception ex)
                {
                    // corrupt table: name it, start
                    // empty, modules re-declare at
                    // cutover and overwrite it.
                    DeclaredCommands.Clear();
                    options.Log(
                        "declared commands seed " +
                        "failed: " + ex.Message);
                }
            }
            if (!string.IsNullOrEmpty(
                    options.DeclaredSettingsPath))
            {
                try
                {
                    var seeded = DeclaredSettings
                        .SeedFromFile(options
                            .DeclaredSettingsPath);
                    if (seeded > 0)
                        options.Log(
                            "declared settings: " +
                            seeded + " persisted " +
                            "row(s) seeded from " +
                            options.DeclaredSettingsPath);
                }
                catch (Exception ex)
                {
                    // corrupt table: name it, start
                    // empty, modules re-declare at
                    // cutover and overwrite it.
                    DeclaredSettings.Clear();
                    options.Log(
                        "declared settings seed " +
                        "failed: " + ex.Message);
                }
            }
        }

        // ---- overlay elements (contract v17) ----

        private Dictionary<string, int>
            ActiveGenerationsLocked() =>
            _active.ToDictionary(
                kv => kv.Key, kv => kv.Value.Number,
                StringComparer.OrdinalIgnoreCase);

        // tenant registration, routed from the shell
        // context with shell-stamped identity. throws
        // ArgumentException naming an invalid or
        // duplicate descriptor (Initialize fails by
        // name, running generation kept).
        public IOverlayElementHandle
            RegisterOverlayElement(string moduleId,
                int generation,
                OverlayElementDescriptor descriptor) =>
            _overlayElements.Register(moduleId,
                generation, descriptor);

        // the active-generation snapshot lent to
        // la.lay. staged candidates and drained
        // generations are excluded by construction.
        public List<OverlayElementSnapshot>
            OverlayElements()
        {
            lock (_gate)
                return _overlayElements.Snapshot(
                    ActiveGenerationsLocked());
        }

        public IDisposable SubscribeOverlayElements(
            Action<IReadOnlyList<
                OverlayElementSnapshot>> onChanged) =>
            _overlayElements.Subscribe(onChanged);

        // publish snapshot membership to la.lay when
        // it changed. called at cutover (before old
        // drain / new Activate, so surfaces from the
        // outgoing generation are removed first),
        // activate-failure rollback, and shutdown.
        private void PublishOverlayElementsLocked() =>
            _overlayElements.PublishIfChanged(
                ActiveGenerationsLocked());

        // ---- la.broker (contract v19) ----

        // one generation's broker session, identity
        // shell-stamped by the caller (the shell
        // context passes its own module/generation).
        public IBrokerSession BrokerSession(
            string moduleId, int generation) =>
            _broker.SessionFor(moduleId, generation);

        // the shell's own session: shell consumers
        // declare needs/wants through the same seam
        // modules do, never by referencing a module.
        public IBrokerSession ShellBrokerSession() =>
            _broker.ShellSession();

        // the visible capability graph + findings
        // (unmet needs are doctor findings).
        public BrokerGraphSnapshot BrokerGraph() =>
            _broker.Graph();

        // push the active set into the broker at the
        // same moments the overlay snapshot flips:
        // cutover, activate-failure rollback,
        // shutdown. receiver callbacks fire from
        // here, under the host gate, exactly like
        // overlay subscribers: receivers must not
        // block and marshal to their ui thread.
        private void PublishBrokerActiveLocked() =>
            _broker.SetActiveGenerations(
                ActiveGenerationsLocked());

        // ---- declared surfaces (contract v20) ----

        // shell provider declarations (shell.
        // prefix): shell tray items declare
        // through the same registry as module
        // surfaces, so ordering and rendering have
        // one mechanism, not two.
        public void DeclareShellSurfaces(
            IReadOnlyList<SurfaceDescriptor> surfaces)
            => _surfaces.DeclareShell(surfaces);

        // the snapshot the shell renders: visible
        // chips, tray items, resolved badge claim.
        public SurfaceSnapshot SurfacesSnapshot() =>
            _surfaces.Snapshot();

        public IDisposable SubscribeSurfaces(
            Action onChanged) =>
            _surfaces.Subscribe(onChanged);

        // runtime chip state from a generation's
        // context, identity shell-stamped by the
        // caller. an undeclared chip id is refused
        // by name in the log, never silently
        // dropped (the pet-keyboard special case
        // this replaces dropped everything else).
        public void SetStatusChip(string moduleId,
            int generation, string surfaceId,
            string? label, string tooltip)
        {
            if (!_surfaces.SetChip(moduleId,
                    generation, surfaceId, label,
                    tooltip, out var error))
                _options.Log(error);
        }

        public void SetSurfaceBadge(string moduleId,
            int generation, string surfaceId,
            int count)
        {
            if (!_surfaces.SetBadge(moduleId,
                    generation, surfaceId, count,
                    out var error))
                _options.Log(error);
        }

        // runtime segment activity from a
        // generation's context (when-active /
        // on-demand appbar segments); undeclared
        // ids refused by name in the log.
        public void SetSurfaceActive(string moduleId,
            int generation, string surfaceId,
            bool active)
        {
            if (!_surfaces.SetActive(moduleId,
                    generation, surfaceId, active,
                    out var error))
                _options.Log(error);
        }

        // shell-counted badge value (approvals
        // daemon poll) applied to the current
        // claim; see SurfaceRegistry.
        public void SetShellBadgeCount(int count) =>
            _surfaces.SetShellBadgeCount(count);

        private void PublishSurfacesLocked() =>
            _surfaces.SetActiveGenerations(
                ActiveGenerationsLocked());

        public IReadOnlyDictionary<string,
            IReadOnlyList<CommandDef>> CommandSets =>
            Volatile.Read(ref _commandSets);

        public List<ModuleState> States()
        {
            lock (_gate)
                return _states.Values
                    .OrderBy(s => s.Id,
                        StringComparer.OrdinalIgnoreCase)
                    .Select(state =>
                    {
                        var clone = CloneState(state);
                        // live supervised state wins
                        // over the declared snapshot
                        if (_active.TryGetValue(state.Id,
                                out var gen) &&
                            gen.Dependencies.Count > 0)
                            clone.Dependencies =
                                gen.Dependencies
                                    .ConvertAll(d =>
                                        d.Snapshot());
                        clone.OverlayElements =
                            _overlayElements.Snapshot(
                                ActiveGenerationsLocked())
                                .Where(e => string
                                    .Equals(
                                        e.TenantModuleId,
                                        state.Id,
                                        StringComparison
                                            .OrdinalIgnoreCase))
                                .Select(e =>
                                    e.Element.Id)
                                .ToList();
                        clone.Capabilities =
                            _broker.SummaryFor(state.Id);
                        return clone;
                    }).ToList();
        }

        // declared-dependency state for one active
        // generation (contract v16 context seam).
        // a stale generation (drained, replaced)
        // gets a stopped state naming the miss --
        // its sidecars were killed at drain.
        public ModuleDependencyState DependencyState(
            string moduleId, int generation,
            string dependencyId)
        {
            lock (_gate)
            {
                if (_active.TryGetValue(moduleId,
                        out var gen) &&
                    gen.Number == generation)
                {
                    foreach (var dep in
                             gen.Dependencies)
                        if (string.Equals(dep.Id,
                                dependencyId,
                                StringComparison
                                    .OrdinalIgnoreCase))
                            return dep.Snapshot();
                    return new ModuleDependencyState
                    {
                        Id = dependencyId,
                        State = "stopped",
                        LastError = "module " +
                            moduleId +
                            " declares no dependency " +
                            dependencyId,
                    };
                }
            }
            return new ModuleDependencyState
            {
                Id = dependencyId,
                State = "stopped",
                LastError = "generation " + generation +
                    " of " + moduleId +
                    " is not active",
            };
        }

        public List<ModuleDependencyState>
            DependencyStates(string moduleId,
                int generation)
        {
            lock (_gate)
            {
                if (_active.TryGetValue(moduleId,
                        out var gen) &&
                    gen.Number == generation)
                    return gen.Dependencies
                        .ConvertAll(d => d.Snapshot());
            }
            return new List<ModuleDependencyState>();
        }

        public bool IsLoaded(string id)
        {
            lock (_gate) return _active.ContainsKey(id);
        }

        // settings rows declared by the active
        // generations, sorted by module id so merge
        // collisions resolve deterministically
        // (ModuleSettings: first declaration wins).
        // external modules have no compiled-in
        // registry rows; this is their only route
        // into options + hub_config_set. claimed
        // config sections (contract v24) also
        // contribute their persisted declared rows
        // while their generation is down, so the
        // section never vanishes from options.
        public List<ModuleSettingsRowDescriptor>
            SettingsRows()
        {
            List<ModuleSettingsRowDescriptor> rows;
            HashSet<string> active;
            lock (_gate)
            {
                rows = _active.Values
                    .OrderBy(g => g.Id,
                        StringComparer
                            .OrdinalIgnoreCase)
                    .SelectMany(g => g.SettingsRows)
                    .ToList();
                active = new HashSet<string>(
                    _active.Keys,
                    StringComparer.OrdinalIgnoreCase);
            }
            foreach (var kv in DeclaredSettings.Sets
                         .OrderBy(kv => kv.Key,
                             StringComparer
                                 .OrdinalIgnoreCase))
                if (!active.Contains(kv.Key))
                    rows.AddRange(kv.Value.Rows);
            return rows;
        }

        // ---- discovery ----

        public string LastGoodDir => Path.Combine(
            _options.ModulesDir, ".stash", "last-good");
        private string CurrentStashDir => Path.Combine(
            _options.ModulesDir, ".stash", "current");

        // load quarantine marker (see LoadInitial):
        // written before a candidate cutover, cleared
        // when it returns either way. only a process
        // death/wedge inside load leaves it behind.
        private string QuarantineMarkerPath(string id) =>
            Path.Combine(_options.ModulesDir, ".stash",
                "quarantine", id + ".loading");

        // marker holds every sha that died/wedged
        // loading, one per line: candidates ping-pong
        // modules_dir -> last-good -> modules_dir
        // otherwise, each boot re-wedging on the
        // other artifact (oz dec 26 2026, la.midi).
        private string[] QuarantinedShas(string id)
        {
            try
            {
                var path = QuarantineMarkerPath(id);
                return File.Exists(path)
                    ? File.ReadAllLines(path)
                    : Array.Empty<string>();
            }
            catch { return Array.Empty<string>(); }
        }

        private void WriteQuarantineMarker(
            string id, string sha)
        {
            try
            {
                var path = QuarantineMarkerPath(id);
                Directory.CreateDirectory(
                    Path.GetDirectoryName(path)!);
                var shas = QuarantinedShas(id)
                    .Append(sha).Distinct();
                File.WriteAllLines(path, shas);
            }
            catch { /* quarantine is best-effort */ }
        }

        private void ClearQuarantineMarker(
            string id, string sha)
        {
            try
            {
                var path = QuarantineMarkerPath(id);
                var shas = QuarantinedShas(id)
                    .Where(s => s != sha).ToArray();
                if (shas.Length == 0)
                    File.Delete(path);
                else
                    File.WriteAllLines(path, shas);
            }
            catch { /* best-effort */ }
        }

        // candidates for one id in resolution order.
        // manifest parse errors are returned as a failed
        // candidate slot so initial load can log the real
        // reason and still try the next source.
        public List<(ModuleCandidate? Candidate, string Error)>
            CandidatesFor(string id)
        {
            var found = new List<(
                ModuleCandidate?, string)>();
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            void Probe(string root, string source,
                string? dirName = null)
            {
                if (root == "") return;
                var dir = Path.Combine(root,
                    dirName ?? id);
                var path = Path.Combine(dir,
                    ModuleManifest.FileName);
                if (!File.Exists(path)) return;
                // modules_dir == bundled dir (ini beside
                // exe, default layout): one candidate,
                // not two loads of the same artifact --
                // and not two refusal slots for one
                // stale tree either (the duplicate hid
                // which sources actually refused).
                var full = Path.GetFullPath(path);
                if (!seen.Add(full)) return;
                try
                {
                    var json = File.ReadAllText(path);
                    if (ModuleManifest.TryParse(json, dir,
                            path, out var m, out var error)
                        && m != null)
                    {
                        if (!string.Equals(m.Id, id,
                                StringComparison
                                    .OrdinalIgnoreCase))
                        {
                            found.Add((null,
                                source + " manifest id '" +
                                m.Id + "' does not match " +
                                "directory '" + id + "'"));
                            return;
                        }
                        found.Add((new ModuleCandidate
                        {
                            Manifest = m,
                            Source = source,
                        }, ""));
                    }
                    else found.Add((null,
                        source + ": " + error));
                }
                catch (Exception ex)
                {
                    found.Add((null, source +
                        ": manifest unreadable: " +
                        ex.Message));
                }
            }
            Probe(_options.ModulesDir, "modules_dir");
            Probe(_options.BundledDir, "bundled");
            // pending feed swap: only the tree the
            // marker names, only for this id, plain
            // dir name under modules_dir (never a
            // path out of it). DiscoverIds still
            // never scans staged trees as modules;
            // this is the fallthrough candidate for
            // a known id whose installed trees refuse.
            try
            {
                var markerPath = Path.Combine(
                    _options.ModulesDir,
                    PendingModuleSwap.MarkerName(id));
                if (File.Exists(markerPath))
                {
                    var marker = PendingModuleSwap.Parse(
                        File.ReadAllText(markerPath));
                    if (marker != null &&
                        string.Equals(marker.ModuleId, id,
                            StringComparison
                                .OrdinalIgnoreCase) &&
                        marker.StagedDir ==
                            Path.GetFileName(
                                marker.StagedDir))
                        Probe(_options.ModulesDir,
                            "feed-staged",
                            marker.StagedDir);
                }
            }
            catch { /* marker unreadable: other
                       candidates still walk */ }
            // the artifact that was actually running last
            // (rotate-stash current): initial load must
            // recover it when modules_dir/bundled hold a
            // broken drop -- dec 19 2026 the pet stayed
            // down with a good stash on disk because only
            // last-good (previous-previous) was a
            // candidate and it did not exist yet.
            Probe(CurrentStashDir, "stash-current");
            Probe(LastGoodDir, "last-good");
            return found;
        }

        // orphan generation copies (zombie dirs from a
        // previous process, crashed swaps): no generation
        // of this process loads from them yet at LoadAll
        // time, so the whole generations tree is sweepable.
        private void SweepGenerationDirs()
        {
            // per-dir, skip-locked: during an overlap
            // handoff the old shell still maps its
            // generation dlls, and one locked dir must
            // not abort the sweep (or, worse, the load
            // that follows). locked orphans retry at the
            // next start; generation dirs are unique per
            // process+attempt now, so a survivor never
            // collides with a live load.
            var root = Path.Combine(
                _options.ModulesDir, ".stash",
                "generations");
            if (!Directory.Exists(root)) return;
            foreach (var dir in
                     Directory.EnumerateDirectories(root))
            {
                try
                {
                    Directory.Delete(dir,
                        recursive: true);
                }
                catch (Exception ex)
                {
                    _options.Log("module generation " +
                        "dir sweep skipped " +
                        Path.GetFileName(dir) + ": " +
                        ex.Message);
                }
            }
        }

        // ids discoverable in modules_dir or bundled.
        public List<string> DiscoverIds()
        {
            var ids = new SortedSet<string>(
                StringComparer.OrdinalIgnoreCase);
            void Scan(string root)
            {
                if (root == "" || !Directory.Exists(root))
                    return;
                foreach (var dir in
                         Directory.EnumerateDirectories(root))
                {
                    var name = Path.GetFileName(dir);
                    if (name.StartsWith(".",
                            StringComparison.Ordinal))
                        continue;
                    // feed staging trees
                    // (<id>.staged-<build>, docs/
                    // module-feed.md) carry a module.json
                    // whose id is the module, not the
                    // staged dir name: they are pending
                    // swaps, never candidates. scanning
                    // one refused it by name and toasted
                    // "failed to load" for a pet that
                    // then loaded fine via the pending
                    // marker (oz bug dec 19 2026).
                    if (name.Contains(".staged-"))
                        continue;
                    var manifestPath = Path.Combine(dir,
                        ModuleManifest.FileName);
                    if (!File.Exists(manifestPath) ||
                        !ModuleManifest.IsValidId(name))
                        continue;
                    // a dir whose manifest names a
                    // different module is not that
                    // module's home (transient/foreign
                    // tree): skip with a log line, never
                    // a failed-module toast. unparsable
                    // manifests still discover, so the
                    // load path names the real refusal.
                    try
                    {
                        if (ModuleManifest.TryParse(
                                File.ReadAllText(
                                    manifestPath),
                                dir, manifestPath,
                                out var m, out _) &&
                            m != null &&
                            !string.Equals(m.Id, name,
                                StringComparison
                                    .OrdinalIgnoreCase))
                        {
                            _options.Log("module scan: " +
                                "skipping " + name +
                                " (manifest id '" + m.Id +
                                "' != directory)");
                            continue;
                        }
                    }
                    catch { /* load path names it */ }
                    ids.Add(name);
                }
            }
            Scan(_options.ModulesDir);
            Scan(_options.BundledDir);
            // retired ids (renames): a stale artifact in
            // modules_dir must not load beside its
            // successor -- la.keybinds -> la.keys (oz
            // dec 25 2026) would double-register every
            // chord. skipped by name, logged.
            foreach (var retired in RetiredModuleIds)
                if (ids.Remove(retired.Key))
                    _options.Log("module scan: skipping " +
                        retired.Key + " (retired, renamed " +
                        retired.Value + ")");
            return ids.ToList();
        }

        // ---- lifecycle ----

        // initial load of every discovered module. a
        // module that fails from modules_dir falls back
        // to bundled, then last-good, each refusal logged
        // by name; a module that fails everywhere is a
        // failed state, not a shell crash.
        public List<LoadResult> LoadAll()
        {
            SweepGenerationDirs();
            var results = new List<LoadResult>();
            foreach (var id in DiscoverIds())
            {
                // load-start marker (oz dec 26 2026
                // crash loop): a native fault inside
                // a module's Initialize/Activate
                // leaves this as the last line,
                // naming the culprit instead of
                // guessing from the previous module.
                _options.Log("module " + id +
                    " loading");
                results.Add(LoadInitial(id));
            }
            return results;
        }

        public LoadResult LoadInitial(string id)
        {
            var candidates = CandidatesFor(id);
            if (candidates.Count == 0)
            {
                var missing = new LoadResult
                {
                    ModuleId = id,
                    Error = "no module artifact found " +
                        "(modules_dir, bundled, last-good " +
                        "all empty)",
                };
                RecordFailure(id, missing.Error);
                _options.Log("module " + id + ": " +
                    missing.Error);
                return missing;
            }
            LoadResult? last = null;
            foreach (var (candidate, error) in candidates)
            {
                if (candidate == null)
                {
                    _options.Log("module " + id +
                        " candidate refused: " + error);
                    last = new LoadResult
                    {
                        ModuleId = id, Error = error,
                    };
                    continue;
                }
                // load quarantine (oz dec 26 2026 crash
                // loop): a marker naming this exact
                // artifact sha means a previous boot
                // died or wedged inside its load and
                // never came back to clear it. skip
                // that artifact by name and try the
                // next source; a fixed artifact (new
                // sha) loads normally. without this,
                // one wedged module takes hotkeys and
                // every later module down on every
                // watchdog relaunch, forever.
                if (QuarantinedShas(id).Contains(
                    candidate.Manifest.Sha256))
                {
                    var quarantined =
                        "quarantined: previous boot " +
                        "died/wedged loading this " +
                        "artifact (sha256 " +
                        candidate.Manifest.Sha256
                            .Substring(0, 12) +
                        "…); skipped, update the " +
                        "module to retry";
                    _options.Log("module " + id +
                        " from " + candidate.Source +
                        " " + quarantined);
                    last = new LoadResult
                    {
                        ModuleId = id,
                        Error = quarantined,
                    };
                    RecordFailure(id, quarantined);
                    continue;
                }
                WriteQuarantineMarker(id,
                    candidate.Manifest.Sha256);
                try
                {
                    last = Cutover(candidate);
                }
                finally
                {
                    ClearQuarantineMarker(id,
                        candidate.Manifest.Sha256);
                }
                if (last.Ok) return last;
                _options.Log("module " + id + " from " +
                    candidate.Source + " failed (" +
                    last.Error + "); trying next source");
            }
            return last!;
        }

        // hot reload: re-scan and swap in a fresh
        // generation of the first candidate (same
        // artifact reloads too -- that is the swap
        // proof). failure keeps the running generation.
        public LoadResult Reload(string id)
        {
            // recovery path: nothing running (failed
            // state) means reload walks every candidate
            // like initial load -- modules_dir, bundled,
            // stash-current, last-good -- instead of
            // dying on the first broken drop again.
            // module.reload is how oz/the palette brings
            // a down pet back without a restart.
            if (!IsLoaded(id)) return LoadInitial(id);
            var candidates = CandidatesFor(id);
            foreach (var (candidate, error) in candidates)
            {
                if (candidate == null)
                {
                    var refused = new LoadResult
                    {
                        ModuleId = id, Error = error,
                    };
                    RecordFailure(id, error,
                        keepActive: true);
                    _options.Log("module " + id +
                        " reload refused: " + error +
                        " (running generation kept)");
                    return refused;
                }
                return Cutover(candidate);
            }
            var missing = new LoadResult
            {
                ModuleId = id,
                Error = "no module artifact found",
            };
            RecordFailure(id, missing.Error,
                keepActive: true);
            return missing;
        }

        // manual rollback: load the stashed previous
        // generation. the outgoing generation is stashed
        // in turn, so rollback toggles -- documented,
        // not a trap: options shows last-good version.
        public LoadResult Rollback(string id)
        {
            var candidates = CandidatesFor(id)
                .Where(c => c.Candidate != null &&
                    c.Candidate.Source == "last-good")
                .ToList();
            if (candidates.Count == 0)
            {
                // bundled artifact different from the
                // running one is also a rollback target
                // (first generation, nothing stashed yet)
                string? activeSha;
                lock (_gate)
                    activeSha = _active.TryGetValue(id,
                        out var g) ? g.Manifest.Sha256
                        : null;
                candidates = CandidatesFor(id)
                    .Where(c => c.Candidate != null &&
                        c.Candidate.Source == "bundled" &&
                        c.Candidate.Manifest.Sha256 !=
                            activeSha)
                    .ToList();
            }
            if (candidates.Count == 0)
            {
                var none = new LoadResult
                {
                    ModuleId = id,
                    Error = "no last-good artifact to " +
                        "roll back to",
                };
                _options.Log("module " + id +
                    " rollback: " + none.Error);
                return none;
            }
            var result = Cutover(candidates[0].Candidate!);
            result.RolledBack = result.Ok;
            return result;
        }

        // swap in an artifact from an explicit directory
        // (the component feed's staged tree,
        // docs/module-feed.md ModuleSwapTrigger seam):
        // same hash/contract/health/cutover discipline as
        // Reload, candidate is the given dir instead of
        // the resolution list. failure keeps the running
        // generation. caller promotes the staged tree
        // into <modules_dir>/<id> after success so the
        // next start + hash-diff see it installed.
        public LoadResult ReloadFrom(string id, string dir,
            string source = "feed-staged")
        {
            var result = ReloadFromCore(id, dir, source);
            if (result.Ok || IsLoaded(id)) return result;
            // nothing running and the staged artifact
            // refused: recover from the candidate list
            // (bundled/stash-current/last-good) so the
            // module comes back now, not at next start.
            // RolledBack + Error carry the staged refusal
            // so the caller does not promote the staged
            // tree or clear its marker.
            _options.Log("module " + id + " " + source +
                " swap failed with nothing running (" +
                result.Error + "); recovering from " +
                "fallback candidates");
            var back = LoadInitial(id);
            if (back.Ok)
            {
                back.RolledBack = true;
                back.Error = result.Error;
                return back;
            }
            // recovery also failed: its error (often
            // "no module artifact found" for a
            // first-install module with no
            // modules_dir/bundled/last-good tree yet)
            // must not overwrite the staged refusal
            // in state -- dec 21 2026 la.themes
            // first install failed on device and
            // diagnostics named the empty fallback
            // list instead of the real refusal,
            // hiding the root. staged error wins.
            RecordFailure(id, result.Error);
            return result;
        }

        private LoadResult ReloadFromCore(string id,
            string dir, string source)
        {
            var path = Path.Combine(dir,
                ModuleManifest.FileName);
            if (!File.Exists(path))
            {
                var missing = new LoadResult
                {
                    ModuleId = id,
                    Error = source + " artifact has no " +
                        ModuleManifest.FileName + " in " +
                        dir,
                };
                RecordFailure(id, missing.Error,
                    keepActive: true);
                _options.Log("module " + id + " " +
                    missing.Error +
                    " (running generation kept)");
                return missing;
            }
            ModuleManifest? manifest;
            string error;
            try
            {
                if (!ModuleManifest.TryParse(
                        File.ReadAllText(path), dir, path,
                        out manifest, out error) ||
                    manifest == null)
                {
                    RecordFailure(id, source + ": " + error,
                        keepActive: true);
                    _options.Log("module " + id + " " +
                        source + " refused: " + error +
                        " (running generation kept)");
                    return Fail(id, error);
                }
            }
            catch (Exception ex)
            {
                RecordFailure(id, source +
                    " manifest unreadable: " + ex.Message,
                    keepActive: true);
                return Fail(id, ex.Message);
            }
            if (!string.Equals(manifest.Id, id,
                    StringComparison.OrdinalIgnoreCase))
            {
                var mismatch = source + " manifest id '" +
                    manifest.Id + "' does not match '" +
                    id + "'";
                RecordFailure(id, mismatch,
                    keepActive: true);
                _options.Log("module " + id + " refused: " +
                    mismatch +
                    " (running generation kept)");
                return Fail(id, mismatch);
            }
            return Cutover(new ModuleCandidate
            {
                Manifest = manifest,
                Source = source,
            });
        }

        // the swap itself. see class comment for the
        // sequence; every failure before Activate leaves
        // the old generation running untouched.
        private LoadResult Cutover(ModuleCandidate candidate,
            string? snapshotOverride = null,
            bool hasSnapshotOverride = false)
        {
            var manifest = candidate.Manifest;
            var id = manifest.Id;
            lock (_gate)
            {
                // 1. hash + contract, before any load
                if (!manifest.VerifyHash(out var hashError))
                {
                    RecordFailureLocked(id, hashError,
                        keepActive: true);
                    _options.Log("module " + id +
                        " refused: " + hashError);
                    return Fail(id, hashError);
                }

                // 2. construct in a fresh collectible
                //    context + health-check shadow
                //    registry. nothing visible yet.
                Generation staged;
                try
                {
                    staged = Stage(candidate);
                }
                catch (Exception ex)
                {
                    var error = Unwrap(ex);
                    RecordFailureLocked(id, error,
                        keepActive: true);
                    _options.Log("module " + id +
                        " health check failed: " + error +
                        " (running generation kept)");
                    return Fail(id, error);
                }

                _active.TryGetValue(id, out var old);
                string? snapshot = hasSnapshotOverride
                    ? snapshotOverride : null;
                if (!hasSnapshotOverride &&
                    old?.Module != null)
                {
                    try
                    {
                        snapshot =
                            old.Module.CaptureSnapshot();
                    }
                    catch (Exception ex)
                    {
                        _options.Log("module " + id +
                            " snapshot capture failed (" +
                            Unwrap(ex) + "); new " +
                            "generation starts fresh");
                    }
                }

                // 3. initialize + restore. restore
                //    failure = fresh start, logged, swap
                //    continues (contract).
                try
                {
                    staged.Context =
                        _options.ContextFactory(
                            new GenerationInfo
                            {
                                ModuleId = id,
                                Generation = staged.Number,
                                Source = staged.Source,
                                ModuleDir = manifest.Dir,
                            });
                    staged.Module!.Initialize(
                        staged.Context);
                    try
                    {
                        staged.Module.RestoreSnapshot(
                            snapshot);
                    }
                    catch (Exception ex)
                    {
                        _options.Log("module " + id +
                            " snapshot restore refused (" +
                            Unwrap(ex) + "); fresh start");
                    }
                }
                catch (Exception ex)
                {
                    var error = "initialize failed: " +
                        Unwrap(ex);
                    DisposeGeneration(staged);
                    RecordFailureLocked(id, error,
                        keepActive: true);
                    _options.Log("module " + id + " " +
                        error +
                        " (running generation kept)");
                    return Fail(id, error);
                }

                // 3b. la.broker refuse-load gate
                //     (contract v19): a need declared
                //     refuse-load that no active
                //     provider meets refuses the
                //     generation by name, running
                //     generation kept -- same honesty
                //     shape as a required dependency
                //     that fails to start.
                var blockers = _broker
                    .RefuseLoadBlockers(id,
                        staged.Number);
                if (blockers.Count > 0)
                {
                    var error = "unmet need: " +
                        string.Join("; ", blockers);
                    DisposeGeneration(staged);
                    RecordFailureLocked(id, error,
                        keepActive: true);
                    _options.Log("module " + id +
                        " refused: " + error +
                        " (running generation kept)");
                    return Fail(id, error);
                }

                // 4. atomic cutover: active pointer +
                //    command sets swap whole, then the
                //    shell recomposes its registry.
                _active[id] = staged;
                PublishCommandSetsLocked();
                RecordActiveLocked(staged);
                PublishOverlayElementsLocked();
                PublishBrokerActiveLocked();
                PublishSurfacesLocked();
                Changed?.Invoke();

                // 5. drain old, activate new. old drains
                //    first so two generations never paint
                //    at once (pet); if activate then
                //    fails, the stashed artifact reloads
                //    as the rollback generation.
                if (old != null) DrainGeneration(old);
                try
                {
                    // declared dependencies start
                    // before Activate (contract v16),
                    // after the old generation drained
                    // + its sidecars were killed, so
                    // two generations never fight over
                    // a sidecar port. a required
                    // dependency that fails to start
                    // fails the swap: rollback below,
                    // same as an Activate failure.
                    StartDependencies(staged);
                    staged.Module!.Activate();
                }
                catch (Exception ex)
                {
                    var error = "activate failed: " +
                        Unwrap(ex);
                    _options.Log("module " + id + " " +
                        error + "; rolling back");
                    string? failedSnapshot = null;
                    try
                    {
                        failedSnapshot = staged.Module!
                            .CaptureSnapshot();
                    }
                    catch { /* fresh start on rollback */ }
                    _active.Remove(id);
                    PublishCommandSetsLocked();
                    PublishOverlayElementsLocked();
                    PublishBrokerActiveLocked();
                    DisposeGeneration(staged);
                    RecordFailureLocked(id, error,
                        keepActive: false);
                    Changed?.Invoke();
                    if (old != null)
                    {
                        // outgoing generation's artifact
                        // as loaded, from the current
                        // stash -- the source dir may
                        // already hold the failed drop
                        var back = RollbackToStashCurrent(
                            id, failedSnapshot);
                        if (back.Ok)
                        {
                            back.RolledBack = true;
                            back.Error = error;
                            return back;
                        }
                    }
                    return Fail(id, error);
                }

                RotateStash(staged);
                _options.Log("module " + id + " v" +
                    ComponentVersion.DisplayOf(
                        manifest.Version) + " gen " +
                    staged.Number + " active (" +
                    staged.Source + ", sha256 " +
                    manifest.Sha256.Substring(0, 12) +
                    "…)" + (old != null
                        ? "; gen " + old.Number + " drained"
                        : ""));
                return new LoadResult
                {
                    Ok = true,
                    ModuleId = id,
                    Version = manifest.Version,
                    Generation = staged.Number,
                    Source = staged.Source,
                };
            }
        }

        private void StartDependencies(
            Generation staged)
        {
            foreach (var declared in
                     staged.Manifest.Dependencies)
            {
                var supervisor =
                    new ModuleDependencySupervisor(
                        staged.Id, staged.Number,
                        declared, staged.LoadDir,
                        _options.DependencyLauncher,
                        _options.Log,
                        () => Changed?.Invoke(),
                        _options.LogStructured,
                        _options.DependencyDelay,
                        iniValue:
                            _options.DependencyIniValue);
                staged.Dependencies.Add(supervisor);
                if (!supervisor.Start(out var error) &&
                    declared.Required)
                    throw new InvalidOperationException(
                        error + " (required dependency; " +
                        "swap rolled back)");
                if (error != "")
                    _options.Log("module " + staged.Id +
                        " optional dependency " +
                        declared.Id + " down: " + error +
                        " (module loads degraded)");
            }
        }

        private void StopDependencies(Generation gen)
        {
            foreach (var supervisor in
                     gen.Dependencies)
            {
                try { supervisor.Stop(); }
                catch (Exception ex)
                {
                    _options.Log("module " + gen.Id +
                        " dependency " + supervisor.Id +
                        " stop failed: " + Unwrap(ex));
                }
            }
            gen.Dependencies =
                new List<ModuleDependencySupervisor>();
        }

        private LoadResult RollbackToStashCurrent(
            string id, string? snapshot)
        {
            var dir = Path.Combine(CurrentStashDir, id);
            var path = Path.Combine(dir,
                ModuleManifest.FileName);
            if (File.Exists(path))
            {
                try
                {
                    if (ModuleManifest.TryParse(
                            File.ReadAllText(path), dir,
                            path, out var m, out _)
                        && m != null)
                        return Cutover(new ModuleCandidate
                        {
                            Manifest = m,
                            Source = "last-good",
                        }, snapshot,
                        hasSnapshotOverride: true);
                }
                catch (Exception ex)
                {
                    _options.Log("module " + id +
                        " stash-current unreadable: " +
                        ex.Message);
                }
            }
            return Rollback(id);
        }

        // construct + validate, no Initialize. throws
        // with a named reason on any refusal; the staged
        // context is unloaded before the throw escapes.
        private Generation Stage(ModuleCandidate candidate)
        {
            var manifest = candidate.Manifest;
            var number = _nextGeneration++;
            // load from a generation-private copy (see
            // Generation.LoadDir): hash was verified
            // against the source; copy then re-verify so
            // the bytes loaded are the bytes checked.
            // unique per process + attempt: generation
            // numbers reset per shell, and during an
            // overlap handoff the old shell still maps
            // its gen<n> dll -- a deterministic name made
            // the new shell copy over a locked file and
            // the pet died on "access denied" (dec 19
            // 2026 snapshot 275). never delete/reuse an
            // existing generation dir.
            var loadDir = Path.Combine(
                _options.ModulesDir, ".stash",
                "generations",
                manifest.Id + "-gen" + number + "-" +
                manifest.Sha256.Substring(0,
                    Math.Min(8, manifest.Sha256.Length)) +
                "-p" + System.Diagnostics.Process
                    .GetCurrentProcess().Id +
                "-" + Guid.NewGuid().ToString("N")
                    .Substring(0, 8));
            try
            {
                CopyArtifactDir(manifest.Dir, loadDir);
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException(
                    "artifact copy to generation dir " +
                    "failed: " + ex.Message);
            }
            var loadManifest = new ModuleManifest
            {
                Id = manifest.Id,
                Version = manifest.Version,
                Build = manifest.Build,
                HistoryUrl = manifest.HistoryUrl,
                ContractVersion = manifest.ContractVersion,
                Assembly = manifest.Assembly,
                EntryType = manifest.EntryType,
                Sha256 = manifest.Sha256,
                Dependencies = manifest.Dependencies,
                Surfaces = manifest.Surfaces,
                Dir = loadDir,
                ManifestPath = Path.Combine(loadDir,
                    ModuleManifest.FileName),
            };
            if (!loadManifest.VerifyHash(out var copyError))
            {
                try
                {
                    Directory.Delete(loadDir,
                        recursive: true);
                }
                catch { }
                throw new InvalidOperationException(
                    "generation copy refused: " + copyError);
            }
            var alc = new ModuleLoadContext(
                manifest.Id, loadDir);
            ICasuModule? module = null;
            try
            {
                var assembly = alc.LoadFromAssemblyPath(
                    Path.GetFullPath(
                        loadManifest.AssemblyPath));
                var type = ResolveEntryType(assembly,
                    manifest);
                module = Activator.CreateInstance(type)
                    as ICasuModule
                    ?? throw new InvalidOperationException(
                        "entry type " + type.FullName +
                        " does not implement ICasuModule");
                if (!string.Equals(module.Id, manifest.Id,
                        StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "module id '" + module.Id +
                        "' does not match manifest id '" +
                        manifest.Id + "'");
                if (!ComponentVersion.StampsMatch(
                        module.Version, manifest.Version))
                    throw new InvalidOperationException(
                        "module version '" + module.Version +
                        "' does not match manifest " +
                        "version '" + manifest.Version +
                        "'");
                if (!ContractVersion.IsCompatibleFor(
                        module.Id,
                        module.ContractVersion,
                        out var contractError))
                    throw new InvalidOperationException(
                        "module " + contractError);
                var commands = ValidateCommands(module);
                var rows = ValidateSettingsRows(module);
                var configSections =
                    ValidateConfigSections(module, rows);
                // declared dependencies (contract
                // v16): code and manifest carriers
                // must agree before cutover, and a
                // module declaring any must be a v16
                // module (manifest gate already
                // refuses manifest-side declarations
                // below 16; this catches code-only).
                var declared = module.Dependencies ??
                    Array.Empty<
                        ModuleDependencyDescriptor>();
                var depError =
                    ModuleDependencyValidation
                        .Validate(declared);
                if (depError == "")
                    depError =
                        ModuleDependencyValidation
                            .Compare(declared,
                                manifest.Dependencies);
                if (depError == "" &&
                    declared.Count > 0 &&
                    module.ContractVersion < 16)
                    depError = "module declares " +
                        "dependencies but contract " +
                        "version " +
                        module.ContractVersion +
                        " < 16 (dependency " +
                        "supervision is contract v16)";
                if (depError != "")
                    throw new InvalidOperationException(
                        depError);
                // declared surfaces (contract v20):
                // code and manifest mirror must
                // agree before cutover, a module
                // declaring any must be a v20 module
                // (manifest gate already refuses
                // manifest-side declarations below
                // 20; this catches code-only), and
                // module surfaces dispatch Action --
                // OnInvoke is the shell provider's.
                var declaredSurfaces =
                    (module.Surfaces ??
                     Array.Empty<SurfaceDescriptor>())
                    .ToList();
                var surfError =
                    SurfaceValidation.Validate(
                        manifest.Id, declaredSurfaces);
                // contract gate before mirror
                // compare: a pre-v20 code-only
                // declaration refuses naming the
                // contract, not the missing mirror
                if (surfError == "" &&
                    declaredSurfaces.Count > 0 &&
                    Math.Min(module.ContractVersion,
                        manifest.ContractVersion) < 20)
                    surfError = "module declares " +
                        "surfaces but contract " +
                        "version " +
                        Math.Min(
                            module.ContractVersion,
                            manifest.ContractVersion) +
                        " < 20 (declared surfaces " +
                        "are contract v20)";
                if (surfError == "")
                    surfError =
                        SurfaceValidation.Compare(
                            declaredSurfaces,
                            manifest.Surfaces);
                if (surfError == "")
                    foreach (var s in declaredSurfaces)
                        if (s.OnInvoke != null)
                        {
                            surfError = "surface " +
                                s.Id + " declares " +
                                "OnInvoke; module " +
                                "surfaces dispatch " +
                                "Action through the " +
                                "command registry";
                            break;
                        }
                if (surfError != "")
                    throw new InvalidOperationException(
                        surfError);
                // register beside the running
                // generation; the snapshot flips at
                // cutover, drain/dispose withdraws
                _surfaces.DeclareGeneration(
                    manifest.Id, number,
                    declaredSurfaces);
                return new Generation
                {
                    Id = manifest.Id,
                    Number = number,
                    Manifest = loadManifest,
                    Source = candidate.Source,
                    Module = module,
                    Alc = alc,
                    Commands = commands,
                    SettingsRows = rows,
                    ConfigSections = configSections,
                    Surfaces = declaredSurfaces,
                    LoadDir = loadDir,
                };
            }
            catch
            {
                try { module?.Dispose(); } catch { }
                UnloadAndVerify(alc, manifest.Id, 0,
                    loadDir);
                throw;
            }
        }

        private static Type ResolveEntryType(
            Assembly assembly, ModuleManifest manifest)
        {
            if (manifest.EntryType != "")
            {
                // throwOnError: true on purpose. with
                // false, a type that EXISTS but whose
                // shared-dependency resolution refuses
                // (assembly-version skew, dec 19 2026:
                // module refs stamped 0.3.9 vs shell-
                // loaded 0.1.208) also returns null and
                // the refusal masqueraded as "entry type
                // not found". name the real reason.
                Type? named;
                try
                {
                    named = assembly.GetType(
                        manifest.EntryType,
                        throwOnError: true);
                }
                catch (Exception ex)
                {
                    throw new InvalidOperationException(
                        "entry type '" +
                        manifest.EntryType + "' in " +
                        manifest.Assembly +
                        " failed to load: " +
                        Unwrap(ex) +
                        (ex.InnerException != null
                            ? " (" + Unwrap(
                                ex.InnerException) + ")"
                            : ""));
                }
                if (named == null)
                    throw new InvalidOperationException(
                        "entry type '" + manifest.EntryType +
                        "' not found in " +
                        manifest.Assembly);
                return named;
            }
            var impls = assembly.GetTypes()
                .Where(t => !t.IsAbstract &&
                    typeof(ICasuModule)
                        .IsAssignableFrom(t))
                .ToList();
            if (impls.Count != 1)
                throw new InvalidOperationException(
                    "manifest entry_type omitted and " +
                    manifest.Assembly + " has " +
                    impls.Count + " ICasuModule " +
                    "implementations (want exactly 1)");
            return impls[0];
        }

        // shadow registry: the candidate's commands must
        // fold into the one registry without duplicates
        // or collisions, proven before cutover.
        private List<CommandDef> ValidateCommands(
            ICasuModule module)
        {
            var reservedIds = new HashSet<string>(
                _options.ReservedCommandIds(),
                StringComparer.OrdinalIgnoreCase);
            var reservedActions = new HashSet<string>(
                _options.ReservedActions(),
                StringComparer.OrdinalIgnoreCase);
            lock (_gate)
            {
                foreach (var other in _active.Values)
                {
                    if (string.Equals(other.Id, module.Id,
                            StringComparison
                                .OrdinalIgnoreCase))
                        continue; // replacing itself
                    foreach (var c in other.Commands)
                    {
                        reservedIds.Add(c.Id);
                        reservedActions.Add(c.Action);
                    }
                }
            }
            var seenIds = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var seenActions = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            var defs = new List<CommandDef>();
            foreach (var d in module.Commands ??
                     Array.Empty<ModuleCommandDescriptor>())
            {
                if (string.IsNullOrWhiteSpace(d.Id) ||
                    string.IsNullOrWhiteSpace(d.Action) ||
                    string.IsNullOrWhiteSpace(d.Title) ||
                    string.IsNullOrWhiteSpace(d.Module))
                    throw new InvalidOperationException(
                        "command descriptor needs id, " +
                        "module, title, action: '" + d.Id +
                        "'");
                // id namespace rule (step 3): own
                // module prefix, or a legacy hub./
                // player. id the descriptor itself
                // declares under its owner module
                // (bar-button ini rows + keybind
                // slugs point at those spellings).
                // core no longer holds the legacy id
                // list; collision with shell/manifest/
                // other-module ids is refused below
                // regardless, and any other prefix
                // fails loud by name.
                if (!d.Id.StartsWith(d.Module + ".",
                        StringComparison.OrdinalIgnoreCase) &&
                    !(d.LegacyId &&
                      (d.Id.StartsWith("hub.",
                          StringComparison
                              .OrdinalIgnoreCase) ||
                       d.Id.StartsWith("player.",
                          StringComparison
                              .OrdinalIgnoreCase))) &&
                    !_options.LegacyCommandIds().Contains(
                        d.Id,
                        StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "command id '" + d.Id +
                        "' must start with its module '" +
                        d.Module + ".' (or legacy " +
                        "hub./player.)");
                if (!seenIds.Add(d.Id))
                    throw new InvalidOperationException(
                        "duplicate command id in module: " +
                        d.Id);
                if (!seenActions.Add(d.Action))
                    throw new InvalidOperationException(
                        "duplicate command action in " +
                        "module: " + d.Action);
                if (reservedIds.Contains(d.Id))
                    throw new InvalidOperationException(
                        "command id '" + d.Id +
                        "' collides with a shell/manifest " +
                        "command");
                if (reservedActions.Contains(d.Action))
                    throw new InvalidOperationException(
                        "command action '" + d.Action +
                        "' collides with a shell/manifest " +
                        "action");
                defs.Add(new CommandDef
                {
                    Id = d.Id,
                    Module = d.Module,
                    Title = d.Title,
                    Description = d.Description ?? "",
                    Action = d.Action,
                    Keywords = d.Keywords ?? "",
                    LegacyId = d.LegacyId,
                });
            }
            return defs;
        }

        private static List<ModuleSettingsRowDescriptor>
            ValidateSettingsRows(ICasuModule module)
        {
            var kinds = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {
                "bool", "int", "double", "enum", "text",
                "secret",
            };
            var rows = new List<
                ModuleSettingsRowDescriptor>();
            foreach (var r in module.SettingsRows ??
                     Array.Empty<
                         ModuleSettingsRowDescriptor>())
            {
                if (string.IsNullOrWhiteSpace(r.Section) ||
                    string.IsNullOrWhiteSpace(r.Key) ||
                    string.IsNullOrWhiteSpace(r.Label))
                    throw new InvalidOperationException(
                        "settings row needs section, key, " +
                        "label: [" + r.Section + "] " +
                        r.Key);
                if (!kinds.Contains(r.Kind ?? ""))
                    throw new InvalidOperationException(
                        "settings row [" + r.Section + "] " +
                        r.Key + " kind '" + r.Kind +
                        "' unknown");
                // unknown apply refuses by name
                ModuleSettings.ParseApply(r);
                rows.Add(r);
            }
            return rows;
        }

        // declared config sections (contract
        // v24): a module claiming sections must be
        // a v24 module (an older host would load
        // it and the section would silently never
        // register), and the claim validates whole
        // against the static registry + the
        // declared table before cutover.
        private static List<ModuleConfigSectionDescriptor>
            ValidateConfigSections(ICasuModule module,
                List<ModuleSettingsRowDescriptor> rows)
        {
            var sections = (module.ConfigSections ??
                Array.Empty<
                    ModuleConfigSectionDescriptor>())
                .ToList();
            if (sections.Count == 0) return sections;
            if (module.ContractVersion < 24)
                throw new InvalidOperationException(
                    "module declares config sections " +
                    "but contract version " +
                    module.ContractVersion +
                    " < 24 (declared config sections " +
                    "are contract v24)");
            // partial claims + pattern rows are
            // contract v25: a v24-declared module
            // using them would load on a v24 shell
            // and die setting Keys, or silently
            // lose its pattern rows there.
            var usesV25 = sections.Any(s =>
                    (s.Keys?.Length ?? 0) > 0) ||
                rows.Any(r => r.Key.Contains("*"));
            if (usesV25 && module.ContractVersion < 25)
                throw new InvalidOperationException(
                    "module declares partial config " +
                    "sections or pattern rows but " +
                    "contract version " +
                    module.ContractVersion +
                    " < 25 (partial claims + pattern " +
                    "rows are contract v25)");
            DeclaredSettings.Validate(module.Id,
                sections, rows);
            return sections;
        }

        // ---- dispatch / config / shutdown ----

        // route a command action to its owning module.
        // false = no loaded module owns it (shell decides
        // what that means); error set = module threw or
        // refused, message is the honest reason.
        // renamed modules: old id -> successor.
        private static readonly Dictionary<string, string>
            RetiredModuleIds = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase)
            {
                ["la.keybinds"] = "la.keys",
            };

        // la.logia dispatch resolution entry (oz dec 26
        // 2026): every host action dispatch is one
        // kind=dispatch structured entry (slice 4; the
        // text line is the human copy). handled = info;
        // unresolved = error surface, never silent.
        private void LogDispatch(string action,
            string owner, string handler,
            string outcome, Stopwatch sw)
        {
            static string Tok(string v) =>
                string.IsNullOrWhiteSpace(v) ? "none" :
                v.Replace(" ", "_").Replace("=", "_")
                 .Replace("\"", "_");
            var corr = "act-" + Guid.NewGuid()
                .ToString("N").Substring(0, 12);
            var level = outcome == "handled" ? "info"
                : outcome == "refused" ? "warn" : "error";
            var text = "dispatch action=" + Tok(action) +
                " owner=" + Tok(owner) +
                " handler=" + Tok(handler) +
                " outcome=" + outcome +
                " duration_ms=" +
                sw.ElapsedMilliseconds +
                " correlation_id=" + corr;
            if (_options.LogStructured != null)
                _options.LogStructured("dispatch", text,
                    new Dictionary<string, object?>
                    {
                        ["action"] = action,
                        ["owner"] = Tok(owner),
                        ["handler"] = Tok(handler),
                        ["outcome"] = outcome,
                        ["duration_ms"] =
                            sw.ElapsedMilliseconds,
                    },
                    owner ?? "", level, corr);
            else
                _options.Log(text);
        }

        public bool TryExecute(string action,
            out string? message, out string error)
        {
            var sw = Stopwatch.StartNew();
            message = null;
            error = "";
            Generation? owner = null;
            lock (_gate)
            {
                foreach (var g in _active.Values)
                    if (g.Commands.Any(c => string.Equals(
                            c.Action, action,
                            StringComparison
                                .OrdinalIgnoreCase)))
                        owner = g;
                // hold-bind edge variants (contract v16,
                // "-enter" v18): action+"-release" /
                // action+"-esc" / action+"-enter" route
                // to the module owning the press command;
                // the full variant action is delivered.
                if (owner == null)
                    foreach (var suffix in new[]
                        { "-release", "-esc", "-enter" })
                    {
                        if (!action.EndsWith(suffix,
                                StringComparison
                                    .OrdinalIgnoreCase))
                            continue;
                        var baseAction = action.Substring(
                            0, action.Length - suffix.Length);
                        foreach (var g in _active.Values)
                            if (g.Commands.Any(c =>
                                    string.Equals(c.Action,
                                        baseAction,
                                        StringComparison
                                            .OrdinalIgnoreCase)))
                                owner = g;
                    }
            }
            if (owner?.Module == null)
            {
                LogDispatch(action, "", "",
                    "unresolved", sw);
                return false;
            }
            return ExecuteOwned(owner, action, sw,
                out message, out error);
        }

        // one module command boundary (la.logia
        // error trapping): a throw degrades that
        // module by name -- LastError set, generation
        // stays active, neighbours and shell
        // untouched -- and lands a structured
        // module.command-error entry with the stack
        // beside the dispatch error entry. a later
        // handled command clears the degradation.
        private bool ExecuteOwned(Generation owner,
            string action, Stopwatch sw,
            out string? message, out string error)
        {
            message = null;
            error = "";
            try
            {
                message = owner.Module!.ExecuteCommand(
                    action);
                lock (_gate)
                {
                    if (_states.TryGetValue(owner.Id,
                            out var state) &&
                        state.LastError.StartsWith(
                            "command ",
                            StringComparison.Ordinal))
                        state.LastError = "";
                }
                LogDispatch(action, owner.Id,
                    owner.Id + "/gen" + owner.Number,
                    "handled", sw);
                return true;
            }
            catch (Exception ex)
            {
                var inner = ex;
                while (inner is
                           TargetInvocationException &&
                       inner.InnerException != null)
                    inner = inner.InnerException;
                error = owner.Id + ": " + Unwrap(ex);
                var detail = "command " + action +
                    " failed: " + Unwrap(ex);
                RecordFailure(owner.Id, detail,
                    keepActive: true);
                if (_options.LogStructured != null)
                    _options.LogStructured(
                        "module.command-error",
                        "module " + owner.Id + " " +
                        detail,
                        new Dictionary<string, object?>
                        {
                            ["action"] = action,
                            ["generation"] =
                                owner.Number,
                            ["exception_type"] =
                                inner.GetType().FullName,
                            ["exception_message"] =
                                inner.Message,
                            ["stack"] =
                                inner.StackTrace ?? "",
                        },
                        owner.Id, "error", "");
                else
                    _options.Log("module " + owner.Id +
                        " " + detail);
                LogDispatch(action, owner.Id,
                    owner.Id + "/gen" + owner.Number,
                    "error", sw);
                return true;
            }
        }

        // route an action to a named module whether
        // or not it is a palette command (shell-only
        // lifecycle actions: la.irc legacy snapshot
        // seed). false = that module is not loaded;
        // error set = module threw/refused.
        public bool TryExecuteModule(string moduleId,
            string action, out string? message,
            out string error)
        {
            var sw = Stopwatch.StartNew();
            message = null;
            error = "";
            Generation? owner = null;
            lock (_gate)
                _active.TryGetValue(moduleId, out owner);
            if (owner?.Module == null)
            {
                LogDispatch(action, moduleId, "",
                    "unresolved", sw);
                return false;
            }
            return ExecuteOwned(owner, action, sw,
                out message, out error);
        }

        public bool OwnsAction(string action)
        {
            lock (_gate)
                return _active.Values.Any(g =>
                    g.Commands.Any(c => string.Equals(
                        c.Action, action,
                        StringComparison
                            .OrdinalIgnoreCase)));
        }

        private bool _keybindCaptureSuspended;
        public bool KeybindCaptureSuspended
        {
            get
            {
                lock (_gate)
                    return _keybindCaptureSuspended;
            }
        }

        // palette keybind capture suspend/resume
        // broadcast (contract v16): la.keys
        // chords are suspended by the shell;
        // modules owning keyboard hooks (la.logos
        // caps) stand down on this signal.
        public void NotifyKeybindCaptureSuspendChanged(
            bool suspended)
        {
            List<Generation> gens;
            lock (_gate)
            {
                _keybindCaptureSuspended = suspended;
                gens = _active.Values.ToList();
            }
            foreach (var g in gens)
            {
                try
                {
                    g.Module?
                        .OnKeybindCaptureSuspendChanged(
                            suspended);
                }
                catch (Exception ex)
                {
                    _options.Log("module " + g.Id +
                        " capture suspend change " +
                        "failed: " + Unwrap(ex));
                }
            }
        }

        public void NotifyConfigChanged()
        {
            List<Generation> gens;
            lock (_gate) gens = _active.Values.ToList();
            foreach (var g in gens)
            {
                try { g.Module?.OnConfigChanged(); }
                catch (Exception ex)
                {
                    _options.Log("module " + g.Id +
                        " config change failed: " +
                        Unwrap(ex));
                }
            }
        }

        // shell shutdown: drain everything, no unload
        // verify (process is leaving anyway).
        public void DrainAll()
        {
            List<Generation> gens;
            lock (_gate)
            {
                gens = _active.Values.ToList();
                _active.Clear();
                PublishCommandSetsLocked();
                PublishOverlayElementsLocked();
                PublishBrokerActiveLocked();
                PublishSurfacesLocked();
                PublishSurfacesLocked();
            }
            foreach (var g in gens)
            {
                _overlayElements
                    .UnregisterGeneration(g.Id,
                        g.Number);
                _broker.WithdrawGeneration(g.Id,
                    g.Number);
                _surfaces.WithdrawGeneration(g.Id,
                    g.Number);
                try { g.Module?.Drain(); }
                catch (Exception ex)
                {
                    _options.Log("module " + g.Id +
                        " drain on shutdown failed: " +
                        Unwrap(ex));
                }
                StopDependencies(g);
                try { g.Module?.Dispose(); } catch { }
                try
                {
                    (g.Context as IDisposable)?.Dispose();
                }
                catch { }
            }
        }

        // ---- drain / unload ----

        private void DrainGeneration(Generation gen)
        {
            // overlay elements first (contract v17):
            // OnDrain fires, registrations drop, and
            // the snapshot already excludes this
            // generation -- la.lay never holds a
            // surface from a drained generation. a
            // draining la.lay removes only its own
            // (refused) registrations here; tenants
            // are untouched.
            _overlayElements.UnregisterGeneration(
                gen.Id, gen.Number);
            // broker registrations withdraw before
            // Drain (contract v19): no call routes
            // into a draining generation, consumers
            // matched to it are told withdrawn and
            // run their fallback, and the session
            // refuses later registration by name.
            _broker.WithdrawGeneration(gen.Id,
                gen.Number);
            // declared surfaces withdraw before
            // Drain (contract v20): chips clear,
            // tray items and the badge claim
            // release, OnDrain fires -- a draining
            // generation leaves no dead chrome.
            _surfaces.WithdrawGeneration(gen.Id,
                gen.Number);
            try { gen.Module?.Drain(); }
            catch (Exception ex)
            {
                _options.Log("module " + gen.Id + " gen " +
                    gen.Number + " drain failed: " +
                    Unwrap(ex) + " (disposing anyway)");
            }
            StopDependencies(gen);
            DisposeGeneration(gen);
        }

        // drop every host-side root, then unload +
        // verify in the background. the generation
        // object itself is the last root: null its
        // fields before verification starts.
        private void DisposeGeneration(Generation gen)
        {
            // staged generations that never activated
            // (initialize/activate failure) drop their
            // overlay registrations here; drained
            // generations already dropped theirs in
            // DrainGeneration (idempotent).
            _overlayElements.UnregisterGeneration(
                gen.Id, gen.Number);
            // staged generations that never activated
            // drop their broker registrations here
            // too (idempotent with DrainGeneration).
            _broker.WithdrawGeneration(gen.Id,
                gen.Number);
            // same for declared surfaces: a staged
            // candidate that failed initialize/
            // activate never surfaces.
            _surfaces.WithdrawGeneration(gen.Id,
                gen.Number);
            // activate-failure / initialize-failure
            // paths land here without DrainGeneration:
            // sidecars never outlive their generation
            StopDependencies(gen);
            var alc = gen.Alc;
            try { gen.Module?.Dispose(); }
            catch (Exception ex)
            {
                _options.Log("module " + gen.Id + " gen " +
                    gen.Number + " dispose failed: " +
                    Unwrap(ex));
            }
            try { (gen.Context as IDisposable)?.Dispose(); }
            catch { }
            gen.Module = null;
            gen.Context = null;
            gen.Alc = null;
            gen.Commands = new List<CommandDef>();
            gen.SettingsRows =
                new List<ModuleSettingsRowDescriptor>();
            gen.ConfigSections =
                new List<ModuleConfigSectionDescriptor>();
            // surface descriptors hold module
            // callbacks (probes/lifecycle): drop
            // them or they pin the generation
            gen.Surfaces =
                new List<SurfaceDescriptor>();
            if (alc != null)
                UnloadAndVerify(alc, gen.Id, gen.Number,
                    gen.LoadDir);
        }

        private void UnloadAndVerify(
            ModuleLoadContext alc, string id, int generation,
            string loadDir = "")
        {
            // non-generic WeakReference on purpose:
            // TryGetTarget(out _) materializes a strong
            // temp whose lifetime can span the GC below,
            // rooting the context forever (verified in
            // repro: load-only generation zombie).
            // IsAlive never materializes the target.
            var weak = new WeakReference(alc);
            alc.Unload();
            // background: gc pressure must never block
            // the ui thread or oz.
            _ = Task.Run(() =>
            {
                bool dead = VerifyUnload(weak,
                    _options.UnloadTimeout);
                if (dead)
                {
                    _options.Log("module " + id + " gen " +
                        (generation > 0
                            ? generation.ToString()
                            : "health-check") +
                        " unloaded (weakref dead)");
                    // generation-private copy is free now
                    if (loadDir != "")
                    {
                        try
                        {
                            if (Directory.Exists(loadDir))
                                Directory.Delete(loadDir,
                                    recursive: true);
                        }
                        catch { /* restart sweep retries */ }
                    }
                }
                else
                {
                    lock (_gate)
                    {
                        if (_states.TryGetValue(id,
                                out var state) &&
                            generation > 0 &&
                            !state.ZombieGenerations
                                .Contains(generation))
                            state.ZombieGenerations.Add(
                                generation);
                    }
                    _options.Log("module " + id + " gen " +
                        generation + " ZOMBIE: load " +
                        "context still alive after " +
                        _options.UnloadTimeout
                            .TotalSeconds +
                        "s; a root leaked (handler, timer, " +
                        "window, static). new generation " +
                        "keeps running; next full restart " +
                        "collects it");
                    Changed?.Invoke();
                }
            });
        }

        // poll gc until the context dies or the budget
        // runs out. public + static so tests pin the
        // mechanism directly.
        public static bool VerifyUnload(
            WeakReference weak, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (true)
            {
                if (!weak.IsAlive) return true;
                if (DateTime.UtcNow >= deadline)
                    return !weak.IsAlive;
                GC.Collect(GC.MaxGeneration,
                    GCCollectionMode.Forced,
                    blocking: true);
                GC.WaitForPendingFinalizers();
                if (!weak.IsAlive) return true;
                Thread.Sleep(25);
            }
        }

        // ---- last-good store ----

        // rotate the artifact stash after a generation
        // proves itself in Activate: previous current
        // becomes last-good, this artifact (as loaded,
        // hash-verified) becomes current. a same-sha
        // reload does not rotate (last-good stays the
        // genuinely previous artifact).
        private void RotateStash(Generation gen)
        {
            try
            {
                var currentDir = Path.Combine(
                    CurrentStashDir, gen.Id);
                var lastGoodDir = Path.Combine(
                    LastGoodDir, gen.Id);
                string? currentSha = null;
                string? currentVersion = null;
                var currentManifest = Path.Combine(
                    currentDir, ModuleManifest.FileName);
                if (File.Exists(currentManifest) &&
                    ModuleManifest.TryParse(
                        File.ReadAllText(currentManifest),
                        currentDir, currentManifest,
                        out var cm, out _) && cm != null)
                {
                    currentSha = cm.Sha256;
                    currentVersion = cm.Version;
                }
                // snapshot the artifact first (from the
                // generation-private load dir): rotating
                // current into last-good must not clobber
                // anything the copy still needs.
                var tmpDir = Path.Combine(
                    _options.ModulesDir, ".stash",
                    ".tmp-" + Guid.NewGuid().ToString("N"));
                try
                {
                    CopyArtifactDir(gen.Manifest.Dir,
                        tmpDir);
                    if (currentSha != null &&
                        (currentSha != gen.Manifest.Sha256 ||
                         currentVersion !=
                             gen.Manifest.Version))
                    {
                        CopyArtifactDir(currentDir,
                            lastGoodDir);
                        lock (_gate)
                        {
                            if (_states.TryGetValue(gen.Id,
                                    out var state))
                                state.LastGoodVersion =
                                    currentVersion ?? "";
                        }
                    }
                    CopyArtifactDir(tmpDir, currentDir);
                }
                finally
                {
                    try
                    {
                        if (Directory.Exists(tmpDir))
                            Directory.Delete(tmpDir,
                                recursive: true);
                    }
                    catch { /* orphan tmp is harmless */ }
                }
            }
            catch (Exception ex)
            {
                // rollback degrades to bundled; the swap
                // itself must not fail over the stash
                _options.Log("module " + gen.Id +
                    " artifact stash failed: " +
                    ex.Message);
            }
        }

        // artifact copy discipline: payload first,
        // module.json LAST (a manifest must never land
        // pointing at a half-copied dll), each file
        // retried briefly on lock contention (overlap
        // shells, unload-verify deletes racing us).
        // callers hash-verify the copy before loading.
        private static void CopyArtifactDir(string srcDir,
            string dstDir)
        {
            Directory.CreateDirectory(dstDir);
            var files = Directory.EnumerateFiles(srcDir)
                .Where(f => !Path.GetFileName(f).EndsWith(
                    ".bak",
                    StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => string.Equals(
                    Path.GetFileName(f),
                    ModuleManifest.FileName,
                    StringComparison.OrdinalIgnoreCase)
                    ? 1 : 0)
                .ToList();
            foreach (var file in files)
            {
                var dst = Path.Combine(dstDir,
                    Path.GetFileName(file));
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        File.Copy(file, dst,
                            overwrite: true);
                        break;
                    }
                    catch (Exception ex) when (
                        (ex is IOException ||
                         ex is UnauthorizedAccessException)
                        && attempt < 5)
                    {
                        Thread.Sleep(200 * attempt);
                    }
                }
            }
        }

        // ---- state bookkeeping ----

        private void PublishCommandSetsLocked()
        {
            var sets = new Dictionary<string,
                IReadOnlyList<CommandDef>>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var g in _active.Values)
                sets[g.Id] = g.Commands.ToList();
            Volatile.Write(ref _commandSets, sets);
            // declared-descriptor persistence (step
            // 3): active sets register into the
            // declared table and the table persists,
            // so a later module-down still reserves
            // + binds these ids. drained modules
            // keep their last declared set (that is
            // the point); only a new cutover of the
            // same module replaces it. registration
            // collisions were already refused at
            // ValidateCommands, so a throw here is
            // a host bug -- log it by name, never
            // take the cutover down with it.
            if (!string.IsNullOrEmpty(
                    _options.DeclaredCommandsPath))
            {
                try
                {
                    foreach (var kv in sets)
                        DeclaredCommands.Register(
                            kv.Key, kv.Value);
                    DeclaredCommands.SaveToFile(
                        _options
                            .DeclaredCommandsPath);
                }
                catch (Exception ex)
                {
                    _options.Log(
                        "declared commands persist " +
                        "failed: " + ex.Message);
                }
            }
            // declared-settings persistence (step
            // 8): active generations claiming
            // config sections register their set
            // and the table persists, so a later
            // module-down still resolves the
            // section. drained modules keep their
            // last declared set; only a new
            // cutover of the same module replaces
            // it. shape/collision were refused at
            // stage, so a throw here is a host
            // bug -- log it by name, never take
            // the cutover down with it.
            if (!string.IsNullOrEmpty(
                    _options.DeclaredSettingsPath))
            {
                try
                {
                    foreach (var g in _active.Values)
                        if (g.ConfigSections.Count > 0)
                            DeclaredSettings.Register(
                                g.Id, g.ConfigSections,
                                g.SettingsRows);
                    DeclaredSettings.SaveToFile(
                        _options.DeclaredSettingsPath);
                }
                catch (Exception ex)
                {
                    _options.Log(
                        "declared settings persist " +
                        "failed: " + ex.Message);
                }
            }
        }

        private void RecordActiveLocked(Generation gen)
        {
            if (!_states.TryGetValue(gen.Id, out var state))
            {
                state = new ModuleState { Id = gen.Id };
                _states[gen.Id] = state;
            }
            state.Version = gen.Manifest.Version;
            state.Build = gen.Manifest.Build;
            state.HistoryUrl = gen.Manifest.HistoryUrl;
            state.Generation = gen.Number;
            state.State = "active";
            state.Source = gen.Source;
            state.Sha256 = gen.Manifest.Sha256;
            state.CommandCount = gen.Commands.Count;
            state.LastError = "";
            state.Dependencies = gen.Manifest
                .Dependencies.ConvertAll(d =>
                    new ModuleDependencyState
                    {
                        Id = d.Id,
                        State = "stopped",
                    });
            state.Surfaces = gen.Surfaces
                .Select(s => s.Id).ToList();
            // last-good version from the stash on disk
            var stash = CandidatesFor(gen.Id)
                .FirstOrDefault(c => c.Candidate != null &&
                    c.Candidate.Source == "last-good");
            if (stash.Candidate != null)
                state.LastGoodVersion =
                    stash.Candidate.Manifest.Version;
        }

        private void RecordFailure(string id, string error,
            bool keepActive = false)
        {
            lock (_gate)
                RecordFailureLocked(id, error, keepActive);
            Changed?.Invoke();
        }

        private void RecordFailureLocked(string id,
            string error, bool keepActive)
        {
            if (!_states.TryGetValue(id, out var state))
            {
                state = new ModuleState { Id = id };
                _states[id] = state;
            }
            state.LastError = error;
            if (!keepActive || !_active.ContainsKey(id))
                state.State = "failed";
        }

        private static ModuleState CloneState(
            ModuleState s) => new ModuleState
        {
            Id = s.Id,
            Version = s.Version,
            Build = s.Build,
            HistoryUrl = s.HistoryUrl,
            Generation = s.Generation,
            State = s.State,
            Source = s.Source,
            Sha256 = s.Sha256,
            CommandCount = s.CommandCount,
            LastError = s.LastError,
            LastGoodVersion = s.LastGoodVersion,
            ZombieGenerations =
                new List<int>(s.ZombieGenerations),
            OverlayElements =
                new List<string>(s.OverlayElements),
            Capabilities =
                new List<string>(s.Capabilities),
            Surfaces =
                new List<string>(s.Surfaces),
            Dependencies = s.Dependencies.ConvertAll(
                d => new ModuleDependencyState
                {
                    Id = d.Id,
                    State = d.State,
                    Pid = d.Pid,
                    Restarts = d.Restarts,
                    LastExitCode = d.LastExitCode,
                    LastError = d.LastError,
                }),
        };

        private static LoadResult Fail(string id,
            string error) => new LoadResult
        {
            ModuleId = id, Error = error,
        };

        private static string Unwrap(Exception ex)
        {
            while (ex is TargetInvocationException &&
                   ex.InnerException != null)
                ex = ex.InnerException;
            return ex.GetType().Name + ": " + ex.Message;
        }
    }

    // collectible context for one generation. contracts
    // + core resolve to the default context (shared type
    // identity across generations -- loading a second
    // copy here would make ICasuModule a different type
    // and every cast fail); framework/wpf likewise fall
    // through to default. only the module's own private
    // dependencies load from its directory.
    public sealed class ModuleLoadContext :
        AssemblyLoadContext
    {
        private static readonly HashSet<string> Shared =
            new HashSet<string>(
                StringComparer.OrdinalIgnoreCase)
            {
                "CasuDeck.Contracts",
                "Laplaya.Core",
            };

        private readonly string _dir;

        public ModuleLoadContext(string moduleId, string dir)
            : base("casu-module-" + moduleId +
                   "-" + Guid.NewGuid().ToString("N"),
                isCollectible: true)
        {
            _dir = dir;
        }

        protected override Assembly? Load(
            AssemblyName assemblyName)
        {
            if (assemblyName.Name == null ||
                Shared.Contains(assemblyName.Name))
                return null; // default context owns it
            var path = Path.Combine(_dir,
                assemblyName.Name + ".dll");
            if (File.Exists(path))
                return LoadFromAssemblyPath(
                    Path.GetFullPath(path));
            return null; // framework / wpf / default
        }

        protected override IntPtr LoadUnmanagedDll(
            string unmanagedDllName)
        {
            var path = Path.Combine(_dir,
                unmanagedDllName);
            if (!path.EndsWith(".dll",
                    StringComparison.OrdinalIgnoreCase))
                path += ".dll";
            return File.Exists(path)
                ? LoadUnmanagedDllFromPath(
                    Path.GetFullPath(path))
                : IntPtr.Zero;
        }
    }
}
