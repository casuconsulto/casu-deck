using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CasuDeck.Contracts;

namespace Laplaya.Core.Hub.Modules
{
    // la.broker engine (contract v19, oz dec 27 2026
    // core-extraction spec): host-side capability
    // matching between modules. a module declares
    // provides / needs / wants with provider and
    // receiver methods; the broker matches by
    // capability name + version, routes calls
    // through registered methods, and neither side
    // holds a reference to the other. the engine
    // owns mediation, never domain: no capability
    // name is known here, and a service with domain
    // logic belongs to its provider module.
    //
    // why host-side and not inside modules/la.broker:
    // a module generation lives in a collectible
    // load context and may only touch shared types,
    // so the registry every module registers with
    // must live in a shared assembly, and matches
    // must not dissolve because the view module
    // swapped. same shape as the overlay registry:
    // the host aggregates, la.broker renders the
    // graph and carries the override surface.
    //
    // only active generations match. a staged
    // candidate registers beside the running
    // generation during Initialize without
    // displacing it; the host pushes the active set
    // at cutover and matches flip whole; drain
    // withdraws a generation's registrations before
    // the module drains, so no call routes into a
    // dying generation and no zombie service
    // outlives it. the shell itself participates as
    // a permanent generation-0 session ("shell") so
    // shell consumers use the same seam modules do.
    //
    // thread-safe; receiver, graph, and event
    // callbacks fire outside the engine lock and
    // must not block (they may run on the thread
    // driving a swap). provider methods are invoked
    // outside the lock too.
    public sealed class BrokerEngine
    {
        private sealed class ProvideReg
        {
            public string ModuleId = "";
            public int Generation;
            public BrokerProvideDescriptor Descriptor =
                new BrokerProvideDescriptor();
            public long Order;
            public bool Removed;
        }

        private sealed class ConsumeReg
        {
            public string ModuleId = "";
            public int Generation;
            public BrokerConsumeDescriptor Descriptor =
                new BrokerConsumeDescriptor();
            public long Order;
            public bool Removed;
            // last delivered match signature, so
            // receivers fire only on real change
            public string DeliveredSignature = "";
            public BrokerMatchState State =
                BrokerMatchState.Absent;
            public string Reason = "no provider";
            public int AbsentResolutions;
        }

        private sealed class EventDecl
        {
            public string ModuleId = "";
            public int Generation;
            public string Topic = "";
            public Type PayloadType = typeof(object);
            public bool Removed;
        }

        private sealed class EventSub
        {
            public string ModuleId = "";
            public int Generation;
            public string Topic = "";
            public Type PayloadType = typeof(object);
            public Action<object?> Handler = _ => { };
            public bool Removed;
        }

        private sealed class Handle : IDisposable
        {
            private Action? _withdraw;
            public Handle(Action withdraw) =>
                _withdraw = withdraw;
            public void Dispose()
            {
                var withdraw = _withdraw;
                _withdraw = null;
                withdraw?.Invoke();
            }
        }

        // one consumer's computed match
        private sealed class Match
        {
            public BrokerMatchState State =
                BrokerMatchState.Absent;
            public List<ProvideReg> Composition =
                new List<ProvideReg>();
            public List<string> Satisfied =
                new List<string>();
            public List<string> Missing =
                new List<string>();
            public List<string> Candidates =
                new List<string>();
            public bool Ambiguous;
            public bool VersionRefused;
            public string Reason = "no provider";
            public ProvideReg? Primary =>
                Composition.Count > 0
                    ? Composition[0] : null;
        }

        private readonly object _gate = new object();
        private readonly List<ProvideReg> _provides =
            new List<ProvideReg>();
        private readonly List<ConsumeReg> _consumes =
            new List<ConsumeReg>();
        private readonly List<EventDecl> _eventDecls =
            new List<EventDecl>();
        private readonly List<EventSub> _eventSubs =
            new List<EventSub>();
        private readonly List<Action<
            BrokerGraphSnapshot>> _graphSubscribers =
            new List<Action<BrokerGraphSnapshot>>();
        // consumer module|capability -> provider
        // module override (registry view / consumer)
        private readonly Dictionary<string, string>
            _overrides = new Dictionary<string, string>(
                StringComparer.OrdinalIgnoreCase);
        // sessions handed out, so withdrawal can
        // refuse a drained generation's later calls
        private readonly Dictionary<string, Session>
            _sessions = new Dictionary<string, Session>(
                StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, int> _active =
            new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase);
        private long _nextOrder = 1;
        private readonly Action<string> _log;
        private readonly Func<BrokerGrantRequest, bool>?
            _grantCheck;

        public BrokerEngine(Action<string>? log = null,
            Func<BrokerGrantRequest, bool>?
                grantCheck = null)
        {
            _log = log ?? (_ => { });
            _grantCheck = grantCheck;
            // the shell is a permanent participant:
            // generation 0, always active, withdrawn
            // only with the engine itself.
            _active["shell"] = 0;
        }

        // ---- sessions ----

        // the session for one generation, created on
        // first ask and reused, so the host context
        // and the module share one identity. a
        // withdrawn generation's session stays dead:
        // asking again for the same generation
        // returns the dead session, never a fresh
        // one a zombie could register through.
        public IBrokerSession SessionFor(
            string moduleId, int generation)
        {
            lock (_gate)
            {
                var key = moduleId + "@" + generation;
                if (!_sessions.TryGetValue(key,
                        out var session))
                {
                    session = new Session(this,
                        moduleId, generation);
                    _sessions[key] = session;
                }
                return session;
            }
        }

        public IBrokerSession ShellSession() =>
            SessionFor("shell", 0);

        // host pushes the active-generation set at
        // cutover / rollback / shutdown. "shell" is
        // always active and need not be included.
        public void SetActiveGenerations(
            IReadOnlyDictionary<string, int> active)
        {
            List<Action> fire;
            lock (_gate)
            {
                _active = new Dictionary<string, int>(
                    active,
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["shell"] = 0,
                };
                fire = RecomputeLocked();
            }
            Fire(fire);
        }

        // withdraw everything one generation
        // registered (drain / dispose / staged
        // failure). idempotent. receivers of
        // consumers matched to its provides are told
        // withdrawn; its own receivers are not
        // called -- the generation is going away.
        public int WithdrawGeneration(
            string moduleId, int generation)
        {
            List<Action> fire;
            int dropped;
            lock (_gate)
            {
                dropped = WithdrawGenerationLocked(
                    moduleId, generation);
                fire = RecomputeLocked();
            }
            Fire(fire);
            return dropped;
        }

        private int WithdrawGenerationLocked(
            string moduleId, int generation)
        {
            var dropped = 0;
            foreach (var reg in _provides)
                if (!reg.Removed &&
                    SameGen(reg.ModuleId,
                        reg.Generation, moduleId,
                        generation))
                { reg.Removed = true; dropped++; }
            foreach (var reg in _consumes)
                if (!reg.Removed &&
                    SameGen(reg.ModuleId,
                        reg.Generation, moduleId,
                        generation))
                { reg.Removed = true; dropped++; }
            foreach (var decl in _eventDecls)
                if (!decl.Removed &&
                    SameGen(decl.ModuleId,
                        decl.Generation, moduleId,
                        generation))
                { decl.Removed = true; dropped++; }
            foreach (var sub in _eventSubs)
                if (!sub.Removed &&
                    SameGen(sub.ModuleId,
                        sub.Generation, moduleId,
                        generation))
                { sub.Removed = true; dropped++; }
            _provides.RemoveAll(r => r.Removed);
            _consumes.RemoveAll(r => r.Removed);
            _eventDecls.RemoveAll(r => r.Removed);
            _eventSubs.RemoveAll(r => r.Removed);
            if (_sessions.TryGetValue(
                    moduleId + "@" + generation,
                    out var session))
                session.MarkDead();
            return dropped;
        }

        private static bool SameGen(string aModule,
            int aGen, string bModule, int bGen) =>
            aGen == bGen && string.Equals(aModule,
                bModule,
                StringComparison.OrdinalIgnoreCase);

        private bool IsActiveLocked(string moduleId,
            int generation) =>
            _active.TryGetValue(moduleId, out var gen) &&
            gen == generation;

        // needs declared refuse-load by one generation
        // that are unmet right now, named for the
        // host's cutover refusal. evaluated against
        // the currently active providers, excluding
        // the swapping module itself: the staged
        // generation is not active yet and its
        // outgoing generation is leaving, so neither
        // satisfies the gate.
        public List<string> RefuseLoadBlockers(
            string moduleId, int generation)
        {
            lock (_gate)
            {
                var blockers = new List<string>();
                foreach (var reg in _consumes)
                {
                    if (reg.Removed ||
                        !SameGen(reg.ModuleId,
                            reg.Generation, moduleId,
                            generation))
                        continue;
                    var d = reg.Descriptor;
                    if (d.Kind != BrokerNeedKind.Need ||
                        d.Absence !=
                            BrokerAbsenceBehavior
                                .RefuseLoad)
                        continue;
                    var match = ComputeMatchLocked(reg,
                        excludeModuleId: moduleId);
                    if (match.State !=
                            BrokerMatchState.Met)
                        blockers.Add(
                            "capability " +
                            d.Capability + " v" +
                            d.MinVersion + ".." +
                            d.MaxVersion + " " +
                            match.State.ToString()
                                .ToLowerInvariant() +
                            " (" + match.Reason +
                            "); declared refuse-load");
                }
                return blockers;
            }
        }

        // ---- registration ----

        private IDisposable RegisterProvide(
            string moduleId, int generation,
            BrokerProvideDescriptor descriptor)
        {
            ValidateProvide(descriptor);
            List<Action> fire;
            ProvideReg reg;
            lock (_gate)
            {
                foreach (var existing in _provides)
                    if (!existing.Removed &&
                        SameGen(existing.ModuleId,
                            existing.Generation,
                            moduleId, generation) &&
                        NameEq(existing.Descriptor
                                .Capability,
                            descriptor.Capability) &&
                        existing.Descriptor.Version ==
                            descriptor.Version)
                        throw new ArgumentException(
                            "capability " +
                            descriptor.Capability +
                            " v" + descriptor.Version +
                            " already provided by " +
                            moduleId + " gen " +
                            generation +
                            "; register a method " +
                            "collection or another " +
                            "version instead");
                reg = new ProvideReg
                {
                    ModuleId = moduleId,
                    Generation = generation,
                    Descriptor = descriptor,
                    Order = _nextOrder++,
                };
                _provides.Add(reg);
                fire = RecomputeLocked();
            }
            Fire(fire);
            return new Handle(() =>
                WithdrawProvide(reg));
        }

        private IDisposable RegisterConsume(
            string moduleId, int generation,
            BrokerConsumeDescriptor descriptor)
        {
            ValidateConsume(descriptor);
            List<Action> fire;
            ConsumeReg reg;
            lock (_gate)
            {
                foreach (var existing in _consumes)
                    if (!existing.Removed &&
                        SameGen(existing.ModuleId,
                            existing.Generation,
                            moduleId, generation) &&
                        NameEq(existing.Descriptor
                                .Capability,
                            descriptor.Capability))
                        throw new ArgumentException(
                            "capability " +
                            descriptor.Capability +
                            " already declared by " +
                            moduleId + " gen " +
                            generation +
                            "; one needs/wants " +
                            "declaration per " +
                            "capability");
                reg = new ConsumeReg
                {
                    ModuleId = moduleId,
                    Generation = generation,
                    Descriptor = descriptor,
                    Order = _nextOrder++,
                };
                _consumes.Add(reg);
                fire = RecomputeLocked();
            }
            Fire(fire);
            return new Handle(() =>
                WithdrawConsume(reg));
        }

        private void WithdrawProvide(ProvideReg reg)
        {
            List<Action> fire;
            lock (_gate)
            {
                if (reg.Removed) return;
                reg.Removed = true;
                _provides.Remove(reg);
                fire = RecomputeLocked();
            }
            Fire(fire);
        }

        private void WithdrawConsume(ConsumeReg reg)
        {
            List<Action> fire;
            lock (_gate)
            {
                if (reg.Removed) return;
                reg.Removed = true;
                _consumes.Remove(reg);
                fire = RecomputeLocked();
            }
            Fire(fire);
        }

        private IDisposable RegisterEventDecl(
            string moduleId, int generation,
            string topic, Type payloadType)
        {
            ValidateName(topic, "event topic");
            if (payloadType == null)
                throw new ArgumentException(
                    "event topic " + topic +
                    " needs a payload type");
            List<Action> fire;
            EventDecl decl;
            lock (_gate)
            {
                foreach (var existing in _eventDecls)
                    if (!existing.Removed &&
                        SameGen(existing.ModuleId,
                            existing.Generation,
                            moduleId, generation) &&
                        NameEq(existing.Topic, topic))
                        throw new ArgumentException(
                            "event topic " + topic +
                            " already declared by " +
                            moduleId + " gen " +
                            generation);
                decl = new EventDecl
                {
                    ModuleId = moduleId,
                    Generation = generation,
                    Topic = topic.Trim()
                        .ToLowerInvariant(),
                    PayloadType = payloadType,
                };
                _eventDecls.Add(decl);
                fire = GraphFireLocked();
            }
            Fire(fire);
            return new Handle(() =>
            {
                List<Action> f;
                lock (_gate)
                {
                    if (decl.Removed) return;
                    decl.Removed = true;
                    _eventDecls.Remove(decl);
                    f = GraphFireLocked();
                }
                Fire(f);
            });
        }

        private IDisposable RegisterEventSub(
            string moduleId, int generation,
            string topic, Type payloadType,
            Action<object?> handler)
        {
            ValidateName(topic, "event topic");
            if (payloadType == null)
                throw new ArgumentException(
                    "event subscription " + topic +
                    " needs a payload type");
            if (handler == null)
                throw new ArgumentException(
                    "event subscription " + topic +
                    " needs a receiver method; a " +
                    "subscription with no method is " +
                    "an incomplete declaration");
            List<Action> fire;
            EventSub sub;
            lock (_gate)
            {
                foreach (var existing in _eventSubs)
                    if (!existing.Removed &&
                        SameGen(existing.ModuleId,
                            existing.Generation,
                            moduleId, generation) &&
                        NameEq(existing.Topic, topic))
                        throw new ArgumentException(
                            "event topic " + topic +
                            " already subscribed by " +
                            moduleId + " gen " +
                            generation +
                            "; split delivery in " +
                            "the one receiver");
                sub = new EventSub
                {
                    ModuleId = moduleId,
                    Generation = generation,
                    Topic = topic.Trim()
                        .ToLowerInvariant(),
                    PayloadType = payloadType,
                    Handler = handler,
                };
                _eventSubs.Add(sub);
                fire = GraphFireLocked();
            }
            Fire(fire);
            return new Handle(() =>
            {
                List<Action> f;
                lock (_gate)
                {
                    if (sub.Removed) return;
                    sub.Removed = true;
                    _eventSubs.Remove(sub);
                    f = GraphFireLocked();
                }
                Fire(f);
            });
        }

        // ---- matching ----

        private static bool NameEq(string a, string b) =>
            string.Equals(a, b,
                StringComparison.OrdinalIgnoreCase);

        private string? OverrideForLocked(
            ConsumeReg reg) =>
            _overrides.TryGetValue(
                reg.ModuleId + "|" +
                reg.Descriptor.Capability,
                out var provider)
                ? provider : null;

        // rank: override, then declared preference,
        // then priority (higher first), then first
        // registered. ambiguity is a tie at the top
        // on everything except registration order.
        private Match ComputeMatchLocked(ConsumeReg reg,
            string? excludeModuleId = null)
        {
            var d = reg.Descriptor;
            var match = new Match();
            var named = _provides
                .Where(p => !p.Removed &&
                    IsActiveLocked(p.ModuleId,
                        p.Generation) &&
                    (excludeModuleId == null ||
                        !NameEq(p.ModuleId,
                            excludeModuleId)) &&
                    NameEq(p.Descriptor.Capability,
                        d.Capability))
                .ToList();
            var candidates = named
                .Where(p =>
                    p.Descriptor.Version >=
                        d.MinVersion &&
                    p.Descriptor.Version <=
                        d.MaxVersion)
                .ToList();
            if (candidates.Count == 0)
            {
                match.State = BrokerMatchState.Absent;
                match.Missing = d.ExpectedMethods
                    .Select(m => m.Name).ToList();
                if (named.Count > 0)
                {
                    match.VersionRefused = true;
                    match.Reason =
                        "provider version refused: " +
                        string.Join(", ", named
                            .Select(p => p.ModuleId +
                                " v" +
                                p.Descriptor
                                    .Version)) +
                        " outside declared v" +
                        d.MinVersion + ".." +
                        d.MaxVersion;
                }
                else
                {
                    match.Reason =
                        "no active provider";
                }
                return match;
            }

            var overrideProvider =
                OverrideForLocked(reg);
            int RankTier(ProvideReg p)
            {
                if (overrideProvider != null &&
                    NameEq(p.ModuleId,
                        overrideProvider))
                    return 0;
                if (d.PreferredProviderModuleId !=
                        "" &&
                    NameEq(p.ModuleId,
                        d.PreferredProviderModuleId))
                    return 1;
                return 2;
            }
            var ranked = candidates
                .OrderBy(RankTier)
                .ThenByDescending(p =>
                    p.Descriptor.Priority)
                .ThenBy(p => p.Order)
                .ToList();
            match.Candidates = ranked
                .Select(p => p.ModuleId + " v" +
                    p.Descriptor.Version)
                .ToList();
            if (ranked.Count > 1 &&
                RankTier(ranked[0]) ==
                    RankTier(ranked[1]) &&
                ranked[0].Descriptor.Priority ==
                    ranked[1].Descriptor.Priority &&
                !NameEq(ranked[0].ModuleId,
                    ranked[1].ModuleId))
                match.Ambiguous = true;

            // compose: primary first, then further
            // providers only for expected methods the
            // composition does not yet satisfy.
            var expected = d.ExpectedMethods;
            var satisfied = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var provider in ranked)
            {
                var adds = expected.Where(m =>
                    !satisfied.Contains(m.Name) &&
                    ProviderSatisfies(provider, m))
                    .ToList();
                if (match.Composition.Count == 0 ||
                    adds.Count > 0)
                {
                    match.Composition.Add(provider);
                    foreach (var m in adds)
                        satisfied.Add(m.Name);
                }
                if (expected.Count > 0 &&
                    satisfied.Count == expected.Count)
                    break;
            }
            match.Satisfied = expected
                .Where(m => satisfied.Contains(m.Name))
                .Select(m => m.Name).ToList();
            match.Missing = expected
                .Where(m => !satisfied.Contains(m.Name))
                .Select(m => m.Name).ToList();
            match.State = match.Missing.Count == 0
                ? BrokerMatchState.Met
                : BrokerMatchState.Partial;
            match.Reason = match.State ==
                    BrokerMatchState.Met
                ? "matched " +
                  match.Primary!.ModuleId + " v" +
                  match.Primary.Descriptor.Version +
                  (match.Composition.Count > 1
                      ? " composed with " +
                        string.Join(", ",
                            match.Composition.Skip(1)
                                .Select(p =>
                                    p.ModuleId))
                      : "") +
                  (match.Ambiguous
                      ? "; ambiguous: registration " +
                        "order decided between " +
                        string.Join(", ",
                            match.Candidates)
                      : "")
                : "partially met by " +
                  string.Join(", ", match.Composition
                      .Select(p => p.ModuleId)) +
                  "; missing " +
                  string.Join(", ", match.Missing);
            return match;
        }

        private static bool ProviderSatisfies(
            ProvideReg provider,
            BrokerMethodDescriptor expected) =>
            provider.Descriptor.Methods.Any(m =>
                NameEq(m.Descriptor.Name,
                    expected.Name) &&
                m.Descriptor.Kind == expected.Kind &&
                InputFits(m.Descriptor.InputType,
                    expected.InputType) &&
                OutputFits(m.Descriptor.OutputType,
                    expected.OutputType));

        // provider accepts what the consumer sends:
        // provider input is the consumer input or a
        // base of it; both null = no input.
        private static bool InputFits(Type? provider,
            Type? consumer)
        {
            if (provider == null || consumer == null)
                return provider == null &&
                    consumer == null;
            return provider.IsAssignableFrom(consumer);
        }

        // provider returns what the consumer expects:
        // provider output assignable to the expected
        // output; both null = no output.
        private static bool OutputFits(Type? provider,
            Type? consumer)
        {
            if (provider == null || consumer == null)
                return provider == null &&
                    consumer == null;
            return consumer.IsAssignableFrom(provider);
        }

        // recompute every active consumer's match and
        // collect receiver deliveries for real
        // changes, plus one graph notification.
        // inactive consumers (staged candidates) are
        // not delivered to: their match starts at
        // cutover.
        private List<Action> RecomputeLocked()
        {
            var fire = new List<Action>();
            foreach (var reg in _consumes.ToList())
            {
                if (reg.Removed ||
                    !IsActiveLocked(reg.ModuleId,
                        reg.Generation))
                    continue;
                var match = ComputeMatchLocked(reg);
                var signature = SignatureOf(match);
                reg.State = match.State;
                reg.Reason = match.Reason;
                if (signature ==
                        reg.DeliveredSignature)
                    continue;
                var wasAbsent =
                    reg.DeliveredSignature == "" ||
                    reg.DeliveredSignature.StartsWith(
                        "absent|",
                        StringComparison.Ordinal);
                reg.DeliveredSignature = signature;
                var kind = match.State ==
                        BrokerMatchState.Absent
                    ? BrokerDeliveryKind.Withdrawn
                    : wasAbsent
                        ? BrokerDeliveryKind.Matched
                        : BrokerDeliveryKind.Changed;
                var delivery = DeliveryOf(reg, match,
                    kind);
                if (match.State ==
                        BrokerMatchState.Absent &&
                    reg.Descriptor.Kind ==
                        BrokerNeedKind.Need)
                    _log("la.broker: unmet need " +
                        reg.ModuleId + " needs " +
                        reg.Descriptor.Capability +
                        " v" +
                        reg.Descriptor.MinVersion +
                        ".." +
                        reg.Descriptor.MaxVersion +
                        " (" + match.Reason + ")");
                foreach (var receiver in
                    reg.Descriptor.Receivers)
                {
                    if (!KindCovers(receiver.Kinds,
                            kind))
                        continue;
                    var handler = receiver.Handler!;
                    var name = receiver.Name;
                    var moduleId = reg.ModuleId;
                    fire.Add(() =>
                    {
                        try { handler(delivery); }
                        catch (Exception ex)
                        {
                            _log("la.broker: " +
                                "receiver " + name +
                                " of " + moduleId +
                                " for " +
                                delivery.Capability +
                                " failed: " +
                                ex.Message +
                                " (matching " +
                                "continues)");
                        }
                    });
                }
            }
            fire.AddRange(GraphFireLocked());
            return fire;
        }

        private static bool KindCovers(
            BrokerDeliveryKinds kinds,
            BrokerDeliveryKind kind) => kind switch
        {
            BrokerDeliveryKind.Matched =>
                (kinds & BrokerDeliveryKinds.Matched) !=
                    0,
            BrokerDeliveryKind.Changed =>
                (kinds & BrokerDeliveryKinds.Changed) !=
                    0,
            _ => (kinds &
                    BrokerDeliveryKinds.Withdrawn) !=
                0,
        };

        private static string SignatureOf(Match match) =>
            match.State.ToString().ToLowerInvariant() +
            "|" + string.Join(",", match.Composition
                .Select(p => p.ModuleId + "@" +
                    p.Generation + "v" +
                    p.Descriptor.Version)) +
            "|" + string.Join(",", match.Missing) +
            "|" + (match.Ambiguous ? "amb" : "");

        private static BrokerDelivery DeliveryOf(
            ConsumeReg reg, Match match,
            BrokerDeliveryKind kind) =>
            new BrokerDelivery
            {
                Capability = reg.Descriptor.Capability,
                Kind = kind,
                State = match.State,
                ProviderModuleId =
                    match.Primary?.ModuleId ?? "",
                ProviderVersion =
                    match.Primary?.Descriptor
                        .Version ?? 0,
                Ambiguous = match.Ambiguous,
                SatisfiedMethods = match.Satisfied,
                MissingMethods = match.Missing,
                Reason = match.Reason,
            };

        private List<Action> GraphFireLocked()
        {
            if (_graphSubscribers.Count == 0)
                return new List<Action>();
            var snapshot = GraphLocked();
            return _graphSubscribers.Select(sub =>
                (Action)(() =>
                {
                    try { sub(snapshot); }
                    catch (Exception ex)
                    {
                        _log("la.broker: graph " +
                            "subscriber failed: " +
                            ex.Message);
                    }
                })).ToList();
        }

        private static void Fire(List<Action> actions)
        {
            foreach (var action in actions) action();
        }

        // ---- graph / findings ----

        public BrokerGraphSnapshot Graph()
        {
            lock (_gate) return GraphLocked();
        }

        private BrokerGraphSnapshot GraphLocked()
        {
            var snapshot = new BrokerGraphSnapshot();
            var names = _provides
                .Select(p => p.Descriptor.Capability)
                .Concat(_consumes.Select(c =>
                    c.Descriptor.Capability))
                .Distinct(
                    StringComparer.OrdinalIgnoreCase)
                .OrderBy(n => n,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var name in names)
            {
                var node = new BrokerCapabilityNode
                {
                    Name = name,
                };
                foreach (var p in _provides
                    .Where(p => NameEq(
                        p.Descriptor.Capability, name))
                    .OrderBy(p => p.Order))
                    node.Providers.Add(
                        new BrokerProviderNode
                        {
                            ModuleId = p.ModuleId,
                            Generation = p.Generation,
                            Version =
                                p.Descriptor.Version,
                            Priority =
                                p.Descriptor.Priority,
                            Active = IsActiveLocked(
                                p.ModuleId,
                                p.Generation),
                            Methods = p.Descriptor
                                .Methods.Select(m =>
                                    m.Descriptor
                                        .Describe())
                                .ToList(),
                        });
                foreach (var c in _consumes
                    .Where(c => NameEq(
                        c.Descriptor.Capability, name))
                    .OrderBy(c => c.Order))
                {
                    var active = IsActiveLocked(
                        c.ModuleId, c.Generation);
                    var match = active
                        ? ComputeMatchLocked(c)
                        : null;
                    node.Consumers.Add(
                        new BrokerConsumerNode
                        {
                            ModuleId = c.ModuleId,
                            Generation = c.Generation,
                            Kind = c.Descriptor.Kind ==
                                    BrokerNeedKind.Need
                                ? "need" : "want",
                            Absence = c.Descriptor
                                    .Absence ==
                                BrokerAbsenceBehavior
                                    .RefuseLoad
                                ? "refuse-load"
                                : "degrade",
                            MinVersion = c.Descriptor
                                .MinVersion,
                            MaxVersion = c.Descriptor
                                .MaxVersion,
                            Active = active,
                            State = match?.State
                                    .ToString()
                                    .ToLowerInvariant() ??
                                "staged",
                            MatchedProviderModuleId =
                                match?.Primary
                                    ?.ModuleId ?? "",
                            MatchedProviderVersion =
                                match?.Primary
                                    ?.Descriptor
                                    .Version ?? 0,
                            Ambiguous =
                                match?.Ambiguous ??
                                false,
                            PreferredProviderModuleId =
                                c.Descriptor
                                    .PreferredProviderModuleId,
                            OverrideProviderModuleId =
                                OverrideForLocked(c) ??
                                "",
                            SatisfiedMethods =
                                match?.Satisfied ??
                                new List<string>(),
                            MissingMethods =
                                match?.Missing ??
                                new List<string>(),
                            CandidateProviders =
                                match?.Candidates ??
                                new List<string>(),
                            AbsentResolutions =
                                c.AbsentResolutions,
                            Reason = match?.Reason ??
                                "generation not active",
                        });
                    if (active && match != null)
                        AddFindings(snapshot, c, match);
                }
                snapshot.Capabilities.Add(node);
            }
            var topics = _eventDecls
                .Select(d => d.Topic)
                .Concat(_eventSubs.Select(s => s.Topic))
                .Distinct(
                    StringComparer.OrdinalIgnoreCase)
                .OrderBy(t => t,
                    StringComparer.OrdinalIgnoreCase)
                .ToList();
            foreach (var topic in topics)
            {
                var decls = _eventDecls.Where(d =>
                    NameEq(d.Topic, topic)).ToList();
                snapshot.Events.Add(new BrokerEventNode
                {
                    Topic = topic,
                    PayloadType = decls.Count > 0
                        ? decls[0].PayloadType.Name
                        : "",
                    Publishers = decls.Select(d =>
                        d.ModuleId + " gen " +
                        d.Generation +
                        (IsActiveLocked(d.ModuleId,
                                d.Generation)
                            ? "" : " (staged)"))
                        .ToList(),
                    Subscribers = _eventSubs
                        .Where(s => NameEq(s.Topic,
                            topic))
                        .Select(s => s.ModuleId +
                            " gen " + s.Generation +
                            (IsActiveLocked(
                                    s.ModuleId,
                                    s.Generation)
                                ? "" : " (staged)"))
                        .ToList(),
                });
            }
            return snapshot;
        }

        private static void AddFindings(
            BrokerGraphSnapshot snapshot,
            ConsumeReg reg, Match match)
        {
            var d = reg.Descriptor;
            void Add(string severity, string kind,
                string message) =>
                snapshot.Findings.Add(
                    new BrokerFinding
                    {
                        Severity = severity,
                        Kind = kind,
                        ModuleId = reg.ModuleId,
                        Capability = d.Capability,
                        Message = message,
                    });
            if (match.VersionRefused)
                Add("error", "version-refused",
                    "version refused: " +
                    reg.ModuleId + " " +
                    (d.Kind == BrokerNeedKind.Need
                        ? "needs" : "wants") + " " +
                    d.Capability + ": " +
                    match.Reason);
            else if (match.State ==
                    BrokerMatchState.Absent &&
                d.Kind == BrokerNeedKind.Need)
                Add("error", "unmet-need",
                    "unmet need: " + reg.ModuleId +
                    " needs " +
                    d.Capability + " v" +
                    d.MinVersion + ".." +
                    d.MaxVersion + " (" +
                    match.Reason + ")");
            else if (match.State ==
                    BrokerMatchState.Absent)
                Add("info", "dark-want",
                    "dark want: " + reg.ModuleId +
                    " wants " +
                    d.Capability + " (" +
                    match.Reason +
                    "); feature dark until a " +
                    "provider appears");
            if (match.State ==
                    BrokerMatchState.Partial)
                Add(d.Kind == BrokerNeedKind.Need
                        ? "error" : "warning",
                    "partial-need",
                    "partially met: " +
                    reg.ModuleId + " " +
                    (d.Kind == BrokerNeedKind.Need
                        ? "needs" : "wants") + " " +
                    d.Capability + ": " +
                    match.Reason);
            if (match.Ambiguous)
                Add("warning", "ambiguous-match",
                    "ambiguous match: " +
                    reg.ModuleId + " " +
                    d.Capability + " matched " +
                    (match.Primary?.ModuleId ?? "") +
                    " by registration order among " +
                    string.Join(", ",
                        match.Candidates) +
                    "; declare a preference, a " +
                    "priority, or an override");
        }

        // one-line capability summary per module for
        // host diagnostics (options/diagnostics view).
        public List<string> SummaryFor(string moduleId)
        {
            lock (_gate)
            {
                var lines = new List<string>();
                foreach (var p in _provides.Where(p =>
                        NameEq(p.ModuleId, moduleId))
                    .OrderBy(p => p.Order))
                    lines.Add("provides " +
                        p.Descriptor.Capability + " v" +
                        p.Descriptor.Version +
                        (IsActiveLocked(p.ModuleId,
                                p.Generation)
                            ? "" : " (staged)"));
                foreach (var c in _consumes.Where(c =>
                        NameEq(c.ModuleId, moduleId))
                    .OrderBy(c => c.Order))
                {
                    var active = IsActiveLocked(
                        c.ModuleId, c.Generation);
                    var match = active
                        ? ComputeMatchLocked(c) : null;
                    lines.Add((c.Descriptor.Kind ==
                                BrokerNeedKind.Need
                            ? "needs " : "wants ") +
                        c.Descriptor.Capability + " v" +
                        c.Descriptor.MinVersion + ".." +
                        c.Descriptor.MaxVersion +
                        ": " + (match?.State.ToString()
                                .ToLowerInvariant() ??
                            "staged") +
                        (match?.Primary != null
                            ? " via " +
                              match.Primary.ModuleId
                            : ""));
                }
                return lines;
            }
        }

        // ---- validation ----

        private static void ValidateName(string? name,
            string what)
        {
            var value = (name ?? "").Trim();
            if (value == "")
                throw new ArgumentException(
                    what + " name is empty");
            foreach (var segment in value.Split('.'))
            {
                if (segment == "" ||
                    segment.Any(ch =>
                        !(ch >= 'a' && ch <= 'z' ||
                          ch >= '0' && ch <= '9' ||
                          ch == '-')) ||
                    segment.StartsWith("-",
                        StringComparison.Ordinal) ||
                    segment.EndsWith("-",
                        StringComparison.Ordinal))
                    throw new ArgumentException(
                        what + " name '" + value +
                        "' must be dotted lowercase " +
                        "(letters, digits, hyphens), " +
                        "like pet.preview");
            }
        }

        private static string SignatureKey(
            BrokerMethodDescriptor method) =>
            method.Name + "|" + method.Kind + "|" +
            (method.InputType?.FullName ?? "void") +
            "|" +
            (method.OutputType?.FullName ?? "void");

        private static void ValidateMethod(
            BrokerMethodDescriptor? method,
            string capability)
        {
            if (method == null)
                throw new ArgumentException(
                    "capability " + capability +
                    " declares a null method");
            ValidateName(method.Name,
                "capability " + capability +
                " method");
            if (method.ActsOnBehalf &&
                string.IsNullOrWhiteSpace(
                    method.GrantScope))
                throw new ArgumentException(
                    "capability " + capability +
                    " method " + method.Name +
                    " acts on the user's behalf " +
                    "but names no grant scope");
        }

        private static void ValidateProvide(
            BrokerProvideDescriptor descriptor)
        {
            if (descriptor == null)
                throw new ArgumentException(
                    "provides descriptor is null");
            ValidateName(descriptor.Capability,
                "capability");
            descriptor.Capability = descriptor
                .Capability.Trim().ToLowerInvariant();
            if (descriptor.Version < 1)
                throw new ArgumentException(
                    "capability " +
                    descriptor.Capability +
                    " version must be >= 1 (got " +
                    descriptor.Version + ")");
            if (descriptor.Methods == null ||
                descriptor.Methods.Count == 0)
                throw new ArgumentException(
                    "capability " +
                    descriptor.Capability +
                    " provides no method; a " +
                    "capability with no method on " +
                    "the provider side is an " +
                    "incomplete declaration");
            var seen = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var method in descriptor.Methods)
            {
                if (method == null)
                    throw new ArgumentException(
                        "capability " +
                        descriptor.Capability +
                        " declares a null provider " +
                        "method");
                ValidateMethod(method.Descriptor,
                    descriptor.Capability);
                method.Descriptor.Name = method
                    .Descriptor.Name.Trim()
                    .ToLowerInvariant();
                if (!seen.Add(SignatureKey(
                        method.Descriptor)))
                    throw new ArgumentException(
                        "capability " +
                        descriptor.Capability +
                        " method " +
                        method.Descriptor.Describe() +
                        " declared twice in one " +
                        "registration; overloads " +
                        "must differ by signature");
                var delegates =
                    (method.Sync != null ? 1 : 0) +
                    (method.Async != null ? 1 : 0) +
                    (method.Stream != null ? 1 : 0);
                var fits = method.Descriptor.Kind switch
                {
                    BrokerMethodKind.Sync =>
                        method.Sync != null,
                    BrokerMethodKind.Async =>
                        method.Async != null,
                    _ => method.Stream != null,
                };
                if (delegates != 1 || !fits)
                    throw new ArgumentException(
                        "capability " +
                        descriptor.Capability +
                        " method " +
                        method.Descriptor.Name +
                        " declares kind " +
                        method.Descriptor.Kind +
                        " but registers " + delegates +
                        " delegate(s) not matching " +
                        "it; exactly one delegate of " +
                        "the declared kind");
            }
        }

        private static void ValidateConsume(
            BrokerConsumeDescriptor descriptor)
        {
            if (descriptor == null)
                throw new ArgumentException(
                    "needs/wants descriptor is null");
            ValidateName(descriptor.Capability,
                "capability");
            descriptor.Capability = descriptor
                .Capability.Trim().ToLowerInvariant();
            if (descriptor.MinVersion < 1 ||
                descriptor.MaxVersion <
                    descriptor.MinVersion)
                throw new ArgumentException(
                    "capability " +
                    descriptor.Capability +
                    " version range v" +
                    descriptor.MinVersion + ".." +
                    descriptor.MaxVersion +
                    " is not a range; declare an " +
                    "explicit inclusive range");
            if (descriptor.Kind ==
                    BrokerNeedKind.Want &&
                descriptor.Absence ==
                    BrokerAbsenceBehavior.RefuseLoad)
                throw new ArgumentException(
                    "capability " +
                    descriptor.Capability +
                    " is a want with refuse-load; " +
                    "wants always degrade -- " +
                    "declare a need to refuse");
            if (descriptor.Receivers == null ||
                descriptor.Receivers.Count == 0)
                throw new ArgumentException(
                    "capability " +
                    descriptor.Capability +
                    " declares no receiver method; " +
                    "a capability with no method " +
                    "on the consumer side is an " +
                    "incomplete declaration");
            var covered = BrokerDeliveryKinds.None;
            var receiverNames = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var receiver in
                descriptor.Receivers)
            {
                if (receiver == null)
                    throw new ArgumentException(
                        "capability " +
                        descriptor.Capability +
                        " declares a null receiver");
                ValidateName(receiver.Name,
                    "capability " +
                    descriptor.Capability +
                    " receiver");
                receiver.Name = receiver.Name.Trim()
                    .ToLowerInvariant();
                if (!receiverNames.Add(receiver.Name))
                    throw new ArgumentException(
                        "capability " +
                        descriptor.Capability +
                        " receiver " + receiver.Name +
                        " declared twice");
                if (receiver.Handler == null)
                    throw new ArgumentException(
                        "capability " +
                        descriptor.Capability +
                        " receiver " + receiver.Name +
                        " has no handler method");
                if (receiver.Kinds ==
                        BrokerDeliveryKinds.None)
                    throw new ArgumentException(
                        "capability " +
                        descriptor.Capability +
                        " receiver " + receiver.Name +
                        " covers no delivery kind");
                covered |= receiver.Kinds;
            }
            if ((covered & BrokerDeliveryKinds.All) !=
                    BrokerDeliveryKinds.All)
                throw new ArgumentException(
                    "capability " +
                    descriptor.Capability +
                    " receivers do not cover " +
                    "matched/changed/withdrawn; " +
                    "withdrawal always needs a " +
                    "handler so absence runs the " +
                    "declared fallback");
            var expectedNames = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (var method in
                descriptor.ExpectedMethods ??
                Array.Empty<BrokerMethodDescriptor>())
            {
                ValidateMethod(method,
                    descriptor.Capability);
                method.Name = method.Name.Trim()
                    .ToLowerInvariant();
                if (!expectedNames.Add(
                        SignatureKey(method)))
                    throw new ArgumentException(
                        "capability " +
                        descriptor.Capability +
                        " expected method " +
                        method.Describe() +
                        " declared twice");
            }
        }

        // ---- session ----

        private sealed class Session : IBrokerSession
        {
            private readonly BrokerEngine _engine;
            private volatile bool _dead;

            public Session(BrokerEngine engine,
                string moduleId, int generation)
            {
                _engine = engine;
                ModuleId = moduleId;
                Generation = generation;
            }

            public string ModuleId { get; }
            public int Generation { get; }

            internal void MarkDead() => _dead = true;

            private void RequireLive(string what)
            {
                if (_dead)
                    throw new InvalidOperationException(
                        "la.broker " + what +
                        " refused: generation " +
                        Generation + " of " +
                        ModuleId + " is drained");
            }

            public IDisposable Provide(
                BrokerProvideDescriptor descriptor)
            {
                RequireLive("provide");
                return _engine.RegisterProvide(
                    ModuleId, Generation, descriptor);
            }

            public IDisposable Consume(
                BrokerConsumeDescriptor descriptor)
            {
                RequireLive("consume");
                return _engine.RegisterConsume(
                    ModuleId, Generation, descriptor);
            }

            public BrokerDelivery MatchOf(
                string capability) =>
                _engine.MatchOf(ModuleId, Generation,
                    capability);

            public BrokerCallResult Invoke(
                string capability, string method,
                object? argument) =>
                _engine.Invoke(ModuleId, Generation,
                    capability, method,
                    BrokerMethodKind.Sync, argument,
                    null).GetAwaiter().GetResult();

            public Task<BrokerCallResult> InvokeAsync(
                string capability, string method,
                object? argument) =>
                _engine.Invoke(ModuleId, Generation,
                    capability, method,
                    BrokerMethodKind.Async, argument,
                    null);

            public Task<BrokerCallResult>
                InvokeStreamAsync(string capability,
                    string method, object? argument,
                    Action<object?> sink) =>
                _engine.Invoke(ModuleId, Generation,
                    capability, method,
                    BrokerMethodKind.Streaming,
                    argument, sink);

            public IDisposable DeclareEvent(
                string topic, Type payloadType)
            {
                RequireLive("declare-event");
                return _engine.RegisterEventDecl(
                    ModuleId, Generation, topic,
                    payloadType);
            }

            public IDisposable SubscribeEvent(
                string topic, Type payloadType,
                Action<object?> handler)
            {
                RequireLive("subscribe-event");
                return _engine.RegisterEventSub(
                    ModuleId, Generation, topic,
                    payloadType, handler);
            }

            public BrokerPublishResult PublishEvent(
                string topic, object? payload)
            {
                if (_dead)
                    return new BrokerPublishResult
                    {
                        Accepted = false,
                        Error = "generation " +
                            Generation + " of " +
                            ModuleId + " is drained",
                    };
                return _engine.PublishEvent(ModuleId,
                    Generation, topic, payload);
            }

            public BrokerGraphSnapshot Graph() =>
                _engine.Graph();

            public IDisposable SubscribeGraph(
                Action<BrokerGraphSnapshot> onChanged)
            {
                RequireLive("subscribe-graph");
                if (onChanged == null)
                    throw new ArgumentException(
                        "graph subscription needs " +
                        "a handler");
                lock (_engine._gate)
                    _engine._graphSubscribers
                        .Add(onChanged);
                return new Handle(() =>
                {
                    lock (_engine._gate)
                        _engine._graphSubscribers
                            .Remove(onChanged);
                });
            }

            public void SetMatchOverride(
                string consumerModuleId,
                string capability,
                string? providerModuleId)
            {
                RequireLive("match-override");
                _engine.SetMatchOverride(ModuleId,
                    consumerModuleId, capability,
                    providerModuleId);
            }
        }

        private BrokerDelivery MatchOf(string moduleId,
            int generation, string capability)
        {
            lock (_gate)
            {
                var reg = FindConsumeLocked(moduleId,
                    generation, capability);
                if (reg == null)
                    return new BrokerDelivery
                    {
                        Capability = capability ?? "",
                        Kind = BrokerDeliveryKind
                            .Withdrawn,
                        State = BrokerMatchState.Absent,
                        Reason = moduleId +
                            " never declared " +
                            capability,
                    };
                if (!IsActiveLocked(moduleId,
                        generation))
                    return new BrokerDelivery
                    {
                        Capability =
                            reg.Descriptor.Capability,
                        Kind = BrokerDeliveryKind
                            .Withdrawn,
                        State = BrokerMatchState.Absent,
                        Reason = "generation " +
                            generation + " of " +
                            moduleId +
                            " is not active",
                    };
                var match = ComputeMatchLocked(reg);
                return DeliveryOf(reg, match,
                    match.State ==
                            BrokerMatchState.Absent
                        ? BrokerDeliveryKind.Withdrawn
                        : BrokerDeliveryKind.Matched);
            }
        }

        private ConsumeReg? FindConsumeLocked(
            string moduleId, int generation,
            string capability) =>
            _consumes.FirstOrDefault(c => !c.Removed &&
                SameGen(c.ModuleId, c.Generation,
                    moduleId, generation) &&
                NameEq(c.Descriptor.Capability,
                    capability ?? ""));

        private void SetMatchOverride(string caller,
            string consumerModuleId, string capability,
            string? providerModuleId)
        {
            if (!NameEq(caller, consumerModuleId) &&
                !NameEq(caller, "la.broker"))
                throw new InvalidOperationException(
                    "la.broker match override refused: " +
                    caller + " may override its own " +
                    "matches; only la.broker's " +
                    "registry view overrides another " +
                    "module's");
            ValidateName(capability, "capability");
            List<Action> fire;
            lock (_gate)
            {
                var key = consumerModuleId + "|" +
                    capability.Trim()
                        .ToLowerInvariant();
                if (string.IsNullOrWhiteSpace(
                        providerModuleId))
                    _overrides.Remove(key);
                else
                    _overrides[key] =
                        providerModuleId.Trim();
                fire = RecomputeLocked();
            }
            _log("la.broker: match override " +
                consumerModuleId + " " + capability +
                " -> " +
                (providerModuleId ?? "(cleared)") +
                " by " + caller);
            Fire(fire);
        }

        // ---- calls ----

        private async Task<BrokerCallResult> Invoke(
            string moduleId, int generation,
            string capability, string method,
            BrokerMethodKind kind, object? argument,
            Action<object?>? sink)
        {
            ProvideReg provider;
            BrokerProviderMethod providerMethod;
            lock (_gate)
            {
                var reg = FindConsumeLocked(moduleId,
                    generation, capability);
                if (reg == null)
                    return new BrokerCallResult
                    {
                        Outcome = BrokerCallOutcome
                            .Refused,
                        Error = moduleId +
                            " called capability " +
                            capability +
                            " without declaring it " +
                            "needs/wants; declare it " +
                            "so the graph stays " +
                            "honest",
                    };
                if (!IsActiveLocked(moduleId,
                        generation))
                    return BrokerCallResult
                        .AbsentResult(
                            "capability " +
                            capability +
                            " absent: generation " +
                            generation + " of " +
                            moduleId +
                            " is not active");
                var match = ComputeMatchLocked(reg);
                if (match.State ==
                        BrokerMatchState.Absent)
                {
                    reg.AbsentResolutions++;
                    return BrokerCallResult
                        .AbsentResult(
                            "capability " +
                            capability + " absent (" +
                            match.Reason + ")");
                }
                // dispatch by signature fit across
                // the composed providers, in match
                // order: name + kind + argument type.
                ProvideReg? foundProvider = null;
                BrokerProviderMethod? foundMethod =
                    null;
                var namedExists = false;
                foreach (var candidate in
                    match.Composition)
                {
                    foreach (var m in candidate
                        .Descriptor.Methods)
                    {
                        if (!NameEq(m.Descriptor.Name,
                                method ?? "") ||
                            m.Descriptor.Kind != kind)
                            continue;
                        namedExists = true;
                        if (ArgumentFits(
                                m.Descriptor
                                    .InputType,
                                argument))
                        {
                            foundProvider = candidate;
                            foundMethod = m;
                            break;
                        }
                    }
                    if (foundMethod != null) break;
                }
                if (foundProvider == null ||
                    foundMethod == null)
                {
                    if (!namedExists)
                    {
                        reg.AbsentResolutions++;
                        return BrokerCallResult
                            .AbsentResult(
                                "capability " +
                                capability +
                                " method " + method +
                                " [" + kind +
                                "] absent: " +
                                (match.State ==
                                        BrokerMatchState
                                            .Partial
                                    ? "partially met, " +
                                      "missing " +
                                      string.Join(", ",
                                          match
                                              .Missing)
                                    : "no matched " +
                                      "provider " +
                                      "registers it"));
                    }
                    return new BrokerCallResult
                    {
                        Outcome = BrokerCallOutcome
                            .SignatureMismatch,
                        Error = "capability " +
                            capability + " method " +
                            method + " [" + kind +
                            "] signature mismatch: " +
                            "argument " +
                            (argument?.GetType().Name ??
                                "null") +
                            " fits no registered " +
                            "method",
                    };
                }
                provider = foundProvider;
                providerMethod = foundMethod;
            }

            // grant check at the broker, before
            // dispatch; no checker = refusal.
            var descriptor = providerMethod.Descriptor;
            if (descriptor.ActsOnBehalf)
            {
                var request = new BrokerGrantRequest
                {
                    ConsumerModuleId = moduleId,
                    ProviderModuleId =
                        provider.ModuleId,
                    Capability = capability,
                    Method = descriptor.Name,
                    GrantScope = descriptor.GrantScope,
                };
                bool granted;
                try
                {
                    granted = _grantCheck != null &&
                        _grantCheck(request);
                }
                catch (Exception ex)
                {
                    _log("la.broker: grant check " +
                        "for " + capability + "." +
                        descriptor.Name + " failed: " +
                        ex.Message +
                        " (refusing)");
                    granted = false;
                }
                if (!granted)
                    return new BrokerCallResult
                    {
                        Outcome = BrokerCallOutcome
                            .Refused,
                        ProviderModuleId =
                            provider.ModuleId,
                        Error = "capability " +
                            capability + " method " +
                            descriptor.Name +
                            " acts on the user's " +
                            "behalf (grant " +
                            descriptor.GrantScope +
                            ") and the grant check " +
                            "refused " + moduleId +
                            " -> " + provider.ModuleId,
                    };
            }

            try
            {
                object? value = kind switch
                {
                    BrokerMethodKind.Sync =>
                        providerMethod.Sync!(argument),
                    BrokerMethodKind.Async =>
                        await providerMethod.Async!(
                            argument)
                            .ConfigureAwait(false),
                    _ => await StreamValue(
                            providerMethod, argument,
                            sink)
                        .ConfigureAwait(false),
                };
                return new BrokerCallResult
                {
                    Outcome = BrokerCallOutcome
                        .Delivered,
                    Value = value,
                    ProviderModuleId =
                        provider.ModuleId,
                };
            }
            catch (Exception ex)
            {
                _log("la.broker: provider " +
                    provider.ModuleId + " capability " +
                    capability + " method " +
                    descriptor.Name + " failed: " +
                    ex.Message);
                return new BrokerCallResult
                {
                    Outcome = BrokerCallOutcome
                        .ProviderError,
                    ProviderModuleId =
                        provider.ModuleId,
                    Error = "provider " +
                        provider.ModuleId +
                        " capability " + capability +
                        " method " + descriptor.Name +
                        " failed: " + ex.Message,
                };
            }
        }

        private static async Task<object?> StreamValue(
            BrokerProviderMethod method,
            object? argument, Action<object?>? sink)
        {
            var count = 0;
            await method.Stream!(argument, item =>
            {
                count++;
                sink?.Invoke(item);
            }).ConfigureAwait(false);
            return count;
        }

        private static bool ArgumentFits(
            Type? inputType, object? argument)
        {
            if (inputType == null)
                return argument == null;
            return argument != null &&
                inputType.IsInstanceOfType(argument);
        }

        // ---- events ----

        private BrokerPublishResult PublishEvent(
            string moduleId, int generation,
            string topic, object? payload)
        {
            List<EventSub> targets;
            lock (_gate)
            {
                var decl = _eventDecls.FirstOrDefault(
                    d => !d.Removed &&
                        SameGen(d.ModuleId,
                            d.Generation, moduleId,
                            generation) &&
                        NameEq(d.Topic, topic ?? ""));
                if (decl == null)
                    return new BrokerPublishResult
                    {
                        Accepted = false,
                        Error = moduleId +
                            " published event topic " +
                            topic +
                            " without declaring it",
                    };
                if (!IsActiveLocked(moduleId,
                        generation))
                    return new BrokerPublishResult
                    {
                        Accepted = false,
                        Error = "event topic " +
                            topic +
                            " publisher generation " +
                            generation + " of " +
                            moduleId +
                            " is not active",
                    };
                if (payload == null ||
                    !decl.PayloadType
                        .IsInstanceOfType(payload))
                    return new BrokerPublishResult
                    {
                        Accepted = false,
                        Error = "event topic " +
                            topic + " payload " +
                            (payload?.GetType().Name ??
                                "null") +
                            " is not the declared " +
                            decl.PayloadType.Name,
                    };
                targets = _eventSubs
                    .Where(s => !s.Removed &&
                        IsActiveLocked(s.ModuleId,
                            s.Generation) &&
                        NameEq(s.Topic, topic ?? ""))
                    .ToList();
            }
            var result = new BrokerPublishResult
            {
                Accepted = true,
            };
            foreach (var sub in targets)
            {
                if (!sub.PayloadType
                        .IsInstanceOfType(payload))
                {
                    result.SkippedTypeMismatch++;
                    _log("la.broker: event " + topic +
                        " skipped for " + sub.ModuleId +
                        ": payload " +
                        payload!.GetType().Name +
                        " is not its declared " +
                        sub.PayloadType.Name);
                    continue;
                }
                try
                {
                    sub.Handler(payload);
                    result.Delivered++;
                }
                catch (Exception ex)
                {
                    result.SubscriberErrors++;
                    _log("la.broker: event " + topic +
                        " subscriber " +
                        sub.ModuleId + " failed: " +
                        ex.Message);
                }
            }
            return result;
        }
    }
}
