using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace CasuDeck.Contracts
{
    // la.broker capability contracts (contract v19,
    // oz dec 27 2026 core-extraction spec): modules
    // declare capabilities they provide, need, or
    // want, and the broker matches consumers to
    // providers by capability name + version. a
    // module never names the module it depends on
    // and never holds a reference to it; calls route
    // through methods registered with the broker.
    // the engine is host-side (Laplaya.Core
    // BrokerEngine, the overlay-registry shape);
    // modules/la.broker is the registry view over
    // it. contracts stay the shell seam: these types
    // are the whole surface a module compiles
    // against, and signature types named in a
    // declaration must live in contracts, core, or a
    // broker primitive pack -- never in a module
    // assembly, or the other side could not name
    // them without referencing that module.
    //
    // matching is continuous across load/unload and
    // only active generations match: a staged
    // candidate registers beside the running
    // generation without displacing it, matches flip
    // at cutover, and a drained generation's
    // registrations are withdrawn by the host, so
    // no zombie service outlives its generation.
    // provider methods must be callable from
    // Initialize onward: cutover matches before
    // Activate, exactly like overlay surfaces.
    // absence is a value: invoking an unmatched
    // capability returns an absent result naming
    // why, and the consumer's declared fallback
    // runs. receivers are told on match, change,
    // and withdrawal, so a feature can light up
    // when a provider appears and hide when it
    // leaves without polling.

    // how a provider method is called. streaming
    // pushes items to a sink and completes when the
    // stream ends; the declared output type is the
    // item type.
    public enum BrokerMethodKind
    {
        Sync,
        Async,
        Streaming,
    }

    // need = required; want = optional, the feature
    // lights up when a provider appears.
    public enum BrokerNeedKind
    {
        Need,
        Want,
    }

    // what an unmet need does. degrade: the module
    // loads and its fallback runs until a provider
    // matches. refuse-load: the host refuses the
    // generation at cutover while the need is
    // unmet, keeping the running generation -- the
    // provider must already be active, so this is
    // for providers whose absence makes the module
    // pointless, not for load-order luck. wants
    // always degrade.
    public enum BrokerAbsenceBehavior
    {
        Degrade,
        RefuseLoad,
    }

    // one consumer's match state for one capability.
    // partial = a provider is present but some
    // declared methods are satisfied by nobody; the
    // broker composes across providers first and
    // reports partial rather than pretending whole.
    public enum BrokerMatchState
    {
        Absent,
        Partial,
        Met,
    }

    // receiver delivery kinds. a consumer's receiver
    // set splits delivery by kind; the set must
    // cover all three, so withdrawal always has a
    // handler and absence is never a surprise.
    [Flags]
    public enum BrokerDeliveryKinds
    {
        None = 0,
        Matched = 1,
        Changed = 2,
        Withdrawn = 4,
        All = Matched | Changed | Withdrawn,
    }

    public enum BrokerDeliveryKind
    {
        Matched,
        Changed,
        Withdrawn,
    }

    // one declared method signature. input/output
    // null means no input / no output. acts-on-
    // behalf methods (send, write, exec) must name
    // a grant scope; the broker checks the grant
    // before dispatch, providers never re-implement
    // the check, and no grant checker configured
    // means refusal, never silent allowance.
    public sealed class BrokerMethodDescriptor
    {
        public string Name { get; set; } = "";
        public BrokerMethodKind Kind { get; set; } =
            BrokerMethodKind.Sync;
        public Type? InputType { get; set; }
        public Type? OutputType { get; set; }
        public bool ActsOnBehalf { get; set; }
        public string GrantScope { get; set; } = "";

        public string Describe() =>
            Name + "(" +
            (InputType?.Name ?? "void") + ") -> " +
            (OutputType?.Name ?? "void") + " [" +
            Kind.ToString().ToLowerInvariant() + "]" +
            (ActsOnBehalf
                ? " grant:" + GrantScope : "");
    }

    // one provider method: the descriptor plus
    // exactly one delegate matching its kind. a
    // provider may register a collection of these;
    // the broker dispatches each call to the method
    // whose signature fits, and a partial collection
    // satisfies exactly the methods it declares.
    public sealed class BrokerProviderMethod
    {
        public BrokerMethodDescriptor Descriptor
            { get; set; } = new BrokerMethodDescriptor();
        public Func<object?, object?>? Sync
            { get; set; }
        public Func<object?, Task<object?>>? Async
            { get; set; }
        public Func<object?, Action<object?>,
            Task>? Stream { get; set; }
    }

    // a provides declaration. version is the
    // capability interface version this registration
    // speaks; registering several versions during a
    // transition is several declarations. priority
    // breaks ties between providers after declared
    // preference and before first-registered.
    public sealed class BrokerProvideDescriptor
    {
        public string Capability { get; set; } = "";
        public int Version { get; set; } = 1;
        public int Priority { get; set; }
        public IReadOnlyList<BrokerProviderMethod>
            Methods { get; set; } =
            Array.Empty<BrokerProviderMethod>();
    }

    // one receiver method on the consumer side,
    // invoked by the broker when the capability is
    // delivered, matched, changed, or withdrawn.
    // receivers run outside the broker lock, may
    // fire on the thread driving a swap, and must
    // not block; marshal to a ui thread if needed.
    public sealed class BrokerReceiverMethod
    {
        public string Name { get; set; } = "";
        public BrokerDeliveryKinds Kinds { get; set; } =
            BrokerDeliveryKinds.All;
        public Action<BrokerDelivery>? Handler
            { get; set; }
    }

    // what a receiver is told. provider fields name
    // the primary matched provider ("" / 0 when
    // absent); satisfied/missing split the declared
    // expected methods; ambiguous means the match
    // was decided by registration order alone and
    // is surfaced, never silently bound.
    public sealed class BrokerDelivery
    {
        public string Capability { get; set; } = "";
        public BrokerDeliveryKind Kind { get; set; }
        public BrokerMatchState State { get; set; }
        public string ProviderModuleId { get; set; } =
            "";
        public int ProviderVersion { get; set; }
        public bool Ambiguous { get; set; }
        public IReadOnlyList<string> SatisfiedMethods
            { get; set; } = Array.Empty<string>();
        public IReadOnlyList<string> MissingMethods
            { get; set; } = Array.Empty<string>();
        public string Reason { get; set; } = "";
    }

    // a needs/wants declaration. the version range
    // is explicit and inclusive; a provider outside
    // it is refused loudly in the graph, never
    // silently bound to a wrong shape.
    // preferred-provider is tie-break metadata for
    // the multiple-provider case, not a dependency:
    // matching is by capability either way.
    // expected methods are the methods this consumer
    // will call; they define partial satisfaction.
    // a pure receiver may declare none.
    public sealed class BrokerConsumeDescriptor
    {
        public string Capability { get; set; } = "";
        public int MinVersion { get; set; } = 1;
        public int MaxVersion { get; set; } = 1;
        public BrokerNeedKind Kind { get; set; } =
            BrokerNeedKind.Want;
        public BrokerAbsenceBehavior Absence
            { get; set; } =
            BrokerAbsenceBehavior.Degrade;
        public string PreferredProviderModuleId
            { get; set; } = "";
        public IReadOnlyList<BrokerMethodDescriptor>
            ExpectedMethods { get; set; } =
            Array.Empty<BrokerMethodDescriptor>();
        public IReadOnlyList<BrokerReceiverMethod>
            Receivers { get; set; } =
            Array.Empty<BrokerReceiverMethod>();
    }

    public enum BrokerCallOutcome
    {
        Delivered,
        // no provider matched (or the method is in
        // the missing part of a partial match)
        Absent,
        // grant check refused an acts-on-behalf call
        Refused,
        // provider method threw / faulted
        ProviderError,
        // a provider exists but no registered method
        // fits the call's signature
        SignatureMismatch,
    }

    // absence-as-value call result: the broker never
    // throws across a call for absence, refusal, or
    // provider failure; the outcome names which and
    // the error names the capability, method, and
    // provider involved.
    public sealed class BrokerCallResult
    {
        public BrokerCallOutcome Outcome { get; set; }
        public object? Value { get; set; }
        public string ProviderModuleId { get; set; } =
            "";
        public string Error { get; set; } = "";
        public bool Delivered =>
            Outcome == BrokerCallOutcome.Delivered;

        public static BrokerCallResult AbsentResult(
            string error) => new BrokerCallResult
        {
            Outcome = BrokerCallOutcome.Absent,
            Error = error,
        };
    }

    // event publish outcome. subscribers tolerate
    // publisher absence: publishing with no
    // subscribers is delivered-to-none, not an
    // error; publishing a topic the caller never
    // declared, or a payload of the wrong type, is
    // refused by name.
    public sealed class BrokerPublishResult
    {
        public bool Accepted { get; set; }
        public int Delivered { get; set; }
        public int SkippedTypeMismatch { get; set; }
        public int SubscriberErrors { get; set; }
        public string Error { get; set; } = "";
    }

    // the grant question the broker asks the host
    // before dispatching an acts-on-behalf method.
    public sealed class BrokerGrantRequest
    {
        public string ConsumerModuleId { get; set; } =
            "";
        public string ProviderModuleId { get; set; } =
            "";
        public string Capability { get; set; } = "";
        public string Method { get; set; } = "";
        public string GrantScope { get; set; } = "";
    }

    // ---- registry graph snapshot (plain data) ----

    public sealed class BrokerProviderNode
    {
        public string ModuleId { get; set; } = "";
        public int Generation { get; set; }
        public int Version { get; set; }
        public int Priority { get; set; }
        public bool Active { get; set; }
        public List<string> Methods { get; set; } =
            new List<string>();
    }

    public sealed class BrokerConsumerNode
    {
        public string ModuleId { get; set; } = "";
        public int Generation { get; set; }
        public string Kind { get; set; } = ""; // need|want
        public string Absence { get; set; } = "";
        public int MinVersion { get; set; }
        public int MaxVersion { get; set; }
        public bool Active { get; set; }
        public string State { get; set; } = "";
        public string MatchedProviderModuleId
            { get; set; } = "";
        public int MatchedProviderVersion { get; set; }
        public bool Ambiguous { get; set; }
        public string PreferredProviderModuleId
            { get; set; } = "";
        public string OverrideProviderModuleId
            { get; set; } = "";
        public List<string> SatisfiedMethods
            { get; set; } = new List<string>();
        public List<string> MissingMethods
            { get; set; } = new List<string>();
        public List<string> CandidateProviders
            { get; set; } = new List<string>();
        public int AbsentResolutions { get; set; }
        public string Reason { get; set; } = "";
    }

    public sealed class BrokerCapabilityNode
    {
        public string Name { get; set; } = "";
        public List<BrokerProviderNode> Providers
            { get; set; } = new List<BrokerProviderNode>();
        public List<BrokerConsumerNode> Consumers
            { get; set; } = new List<BrokerConsumerNode>();
    }

    public sealed class BrokerEventNode
    {
        public string Topic { get; set; } = "";
        public string PayloadType { get; set; } = "";
        public List<string> Publishers { get; set; } =
            new List<string>();
        public List<string> Subscribers { get; set; } =
            new List<string>();
    }

    // a doctor finding over the graph: unmet needs
    // are findings, not runtime surprises.
    public sealed class BrokerFinding
    {
        // error | warning | info
        public string Severity { get; set; } = "";
        // unmet-need | partial-need |
        // ambiguous-match | version-refused |
        // dark-want
        public string Kind { get; set; } = "";
        public string ModuleId { get; set; } = "";
        public string Capability { get; set; } = "";
        public string Message { get; set; } = "";
    }

    public sealed class BrokerGraphSnapshot
    {
        public List<BrokerCapabilityNode> Capabilities
            { get; set; } =
            new List<BrokerCapabilityNode>();
        public List<BrokerEventNode> Events { get; set; } =
            new List<BrokerEventNode>();
        public List<BrokerFinding> Findings
            { get; set; } = new List<BrokerFinding>();
    }

    // one generation's broker session, lent by the
    // host with shell-stamped identity: a module
    // cannot register, call, or override as another
    // module. disposing a registration handle
    // withdraws it; the host withdraws everything a
    // generation registered when it drains, and
    // calls from a drained session are refused.
    // registration refusals throw ArgumentException
    // naming the defect, so a bad declaration fails
    // Initialize by name and the running generation
    // keeps serving.
    public interface IBrokerSession
    {
        string ModuleId { get; }
        int Generation { get; }

        IDisposable Provide(
            BrokerProvideDescriptor descriptor);
        IDisposable Consume(
            BrokerConsumeDescriptor descriptor);

        // this session's current match for a declared
        // consumption; absent naming the miss when
        // the capability was never declared.
        BrokerDelivery MatchOf(string capability);

        // calls route to the matched provider's
        // registered method. the capability must be
        // declared needs/wants first: calling an
        // undeclared capability is refused, so the
        // graph stays honest.
        BrokerCallResult Invoke(string capability,
            string method, object? argument);
        Task<BrokerCallResult> InvokeAsync(
            string capability, string method,
            object? argument);
        Task<BrokerCallResult> InvokeStreamAsync(
            string capability, string method,
            object? argument, Action<object?> sink);

        // events: the publisher declares the topic
        // and payload type; subscribers declare the
        // payload type they accept. neither side
        // names the other.
        IDisposable DeclareEvent(string topic,
            Type payloadType);
        IDisposable SubscribeEvent(string topic,
            Type payloadType,
            Action<object?> handler);
        BrokerPublishResult PublishEvent(string topic,
            object? payload);

        // the visible capability graph + findings,
        // and a change subscription for the registry
        // view. graph callbacks follow the receiver
        // rules: outside the broker lock, never block.
        BrokerGraphSnapshot Graph();
        IDisposable SubscribeGraph(
            Action<BrokerGraphSnapshot> onChanged);

        // override one consumer's match to a named
        // provider (null clears). a session may
        // override its own consumptions; la.broker's
        // registry view may override any. the
        // override is tie-break metadata in the
        // graph, visible to everyone.
        void SetMatchOverride(string consumerModuleId,
            string capability,
            string? providerModuleId);
    }

    // pre-v19 host session: the manifest gate keeps
    // a v19 module off an old shell, so this is
    // inert by construction -- registrations refuse
    // by name, calls resolve absent.
    internal sealed class ContractsDeadBrokerSession :
        IBrokerSession
    {
        public ContractsDeadBrokerSession(
            string moduleId, int generation)
        {
            ModuleId = moduleId;
            Generation = generation;
        }
        public string ModuleId { get; }
        public int Generation { get; }

        private InvalidOperationException Dead(
            string what) => new InvalidOperationException(
            "la.broker " + what + " refused: host " +
            "predates contract v19 (no broker)");

        public IDisposable Provide(
            BrokerProvideDescriptor descriptor) =>
            throw Dead("provide");
        public IDisposable Consume(
            BrokerConsumeDescriptor descriptor) =>
            throw Dead("consume");
        public BrokerDelivery MatchOf(
            string capability) => new BrokerDelivery
        {
            Capability = capability ?? "",
            Kind = BrokerDeliveryKind.Withdrawn,
            State = BrokerMatchState.Absent,
            Reason = "host predates contract v19 " +
                "(no broker)",
        };
        public BrokerCallResult Invoke(
            string capability, string method,
            object? argument) =>
            BrokerCallResult.AbsentResult(
                "capability " + capability +
                " absent: host predates contract " +
                "v19 (no broker)");
        public Task<BrokerCallResult> InvokeAsync(
            string capability, string method,
            object? argument) =>
            Task.FromResult(Invoke(capability,
                method, argument));
        public Task<BrokerCallResult>
            InvokeStreamAsync(string capability,
                string method, object? argument,
                Action<object?> sink) =>
            Task.FromResult(Invoke(capability,
                method, argument));
        public IDisposable DeclareEvent(string topic,
            Type payloadType) =>
            throw Dead("declare-event");
        public IDisposable SubscribeEvent(string topic,
            Type payloadType,
            Action<object?> handler) =>
            throw Dead("subscribe-event");
        public BrokerPublishResult PublishEvent(
            string topic, object? payload) =>
            new BrokerPublishResult
            {
                Accepted = false,
                Error = "host predates contract " +
                    "v19 (no broker)",
            };
        public BrokerGraphSnapshot Graph() =>
            new BrokerGraphSnapshot();
        public IDisposable SubscribeGraph(
            Action<BrokerGraphSnapshot> onChanged) =>
            new ContractsDeadDisposable();
        public void SetMatchOverride(
            string consumerModuleId,
            string capability,
            string? providerModuleId) =>
            throw Dead("match-override");
    }
}
