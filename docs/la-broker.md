# la.broker

la.broker is the mediation layer between casu-deck
modules. a module owns its domain: logic required by one
module lives in that module. logic or services shared
between modules go through the broker instead of through
a reference, a link-compile, or a home in shell core.
modules never reference each other directly, and the
shell core holds only shell: the module host, update,
window geometry, tray, passkey, proposal signing, and
daemon dialogue rendering.

the broker owns mediation, never domain. it knows no
capability names. a service with domain logic belongs to
its provider module; the broker only matches, routes,
and reports.

## shape

the engine is host-side, in `BrokerEngine`
(`wpf/Laplaya.Core/Hub/Modules/`), beside the module
host. this is forced by the hot-swap shape: a module
generation lives in a collectible load context and may
only touch shared types, so the registry every module
registers with must live in a shared assembly, and
matches must not dissolve because one module swapped.
`modules/la.broker` is the registry view over the engine:
the visible capability graph, the findings list, and the
match-override controls. contracts stay the shell seam;
the declaration types in
`wpf/CasuDeck.Contracts/BrokerContracts.cs` (contract
v19) are the whole surface a module compiles against.

a module reaches the broker through
`IModuleHostContext.Broker`, a session stamped with its
own module id and generation by the shell. a module
cannot register, call, or override as another module.
the shell itself participates as a permanent
generation-0 session, so shell consumers declare
needs and wants through the same seam modules do.

## declaring

declarations happen during `Initialize`. they are staged
beside the running generation and only match once the
generation becomes active at cutover, so a candidate
never displaces the generation currently serving, and an
initialize or activate failure drops the candidate's
declarations with the running module untouched. provider
methods must be callable from `Initialize` onward:
cutover matches before `Activate`, the same shape as
overlay element registration.

a provides declaration names the capability, the
interface version it speaks, an optional priority, and
the method or collection of methods that provide it.
each method declares a typed signature: input type,
output type, and synchronous, asynchronous, or streaming
(streaming pushes items to a sink; the output type is
the item type). signature types must live in contracts,
core, or a broker primitive pack, never in a module
assembly, or the other side could not name them without
referencing that module. a provider may register several
versions of one capability during a transition, as
several declarations, and may register a partial method
collection that satisfies exactly the methods it
declares. overloads must differ by signature; the broker
dispatches each call to the method whose signature fits
the argument.

a needs or wants declaration names the capability, an
explicit inclusive version range, the methods the
consumer expects to call, and receiver methods the
broker invokes when the capability is matched, changes,
or is withdrawn. the receiver set splits delivery by
kind and must cover all three kinds, so withdrawal
always has a handler and the declared fallback always
runs. a capability with no method on either side is an
incomplete declaration and refuses registration, as do
duplicate declarations, inverted version ranges, and
acts-on-behalf methods with no grant scope. refusals
throw by name, so a bad declaration fails `Initialize`
and the running generation keeps serving.

needs are required; wants are optional. a need declares
what absence does: degrade, where the module loads and
its fallback runs until a provider matches, or
refuse-load, where the host refuses the generation at
cutover while the need is unmet and the running
generation keeps serving. refuse-load is evaluated
against currently active providers, excluding the
swapping module itself, so it suits providers whose
absence makes the module pointless. it is not a
load-order mechanism: a need whose provider may load
later should degrade and light up on match. wants always
degrade.

## matching

matching is continuous across load and unload. a
provider loads, matches form; a provider unloads,
matches dissolve to absence and receivers are told; a
better provider registering later can re-match. only
active generations match.

when several modules provide one capability, the broker
picks by registry-view override, then the consumer's
declared preference, then provider priority, then first
registered. preference and override are tie-break
metadata, not dependencies: matching is by capability
either way, and a consumer never names the module it
depends on. a match decided by registration order alone
is marked ambiguous in the graph and reported as a
finding, never silently bound. a session may override
its own matches; the la.broker view may override any.

partial satisfaction composes. if the primary provider
satisfies only some expected methods, the broker looks
to further providers, in match order, for the remainder.
what nobody satisfies stays missing: the capability
reports partially met, naming the missing methods, in
the graph, in findings, and in the delivery the consumer
receives. calls to satisfied methods route normally;
calls to missing methods resolve absent.

version refusal is loud. a provider outside the declared
range does not match, and the graph carries a
version-refused finding naming the provider versions and
the declared range. the broker never silently binds a
wrong shape.

## calling

a consumer calls through its session:
`Invoke`, `InvokeAsync`, or `InvokeStreamAsync`, naming
the capability and method. the capability must be
declared needs or wants first; calling an undeclared
capability is refused, so the graph stays honest.
neither side holds a reference to the other at any
point: the broker resolves the matched provider's
registered method, checks the signature fit, and
dispatches outside its lock.

absence is a value. an unmatched call, a call into the
missing part of a partial match, a grant refusal, a
signature mismatch, and a provider failure all return a
result naming the outcome and the capability, method,
and provider involved. the broker does not throw across
a call for any of these; the consumer's fallback decides
what happens next. absent resolutions are counted per
consumer in the graph.

methods that act on the user's behalf — send, write,
exec — declare `ActsOnBehalf` with a grant scope. the
broker asks the host's grant checker before dispatch;
providers do not re-implement the check. no checker
configured means refusal by name, never silent
allowance. the shell does not configure a checker yet,
so acts-on-behalf calls refuse until the first such
capability wires the approval surface into the check.

## events

publish and subscribe topics ride the same session. the
publisher declares the topic and payload type;
subscribers declare the payload type they accept and a
receiver method. publishing an undeclared topic, or a
payload of the wrong type, is refused by name.
subscribers whose declared type does not fit the payload
are skipped and counted. subscribers tolerate publisher
absence: hot-swap unload is normal, not an error, and
publishing with no subscribers is delivered-to-none.

## lifecycle

broker registrations follow the module lifecycle the
host already supervises. declared sidecar dependencies
start before `Activate`, restart on crash, and stop at
drain; broker declarations stage at `Initialize`, match
at cutover, and withdraw at drain, before the module's
own `Drain` runs, so no call routes into a dying
generation. disposing a registration handle withdraws
that one declaration. a drained generation's session
refuses later registration by name, and asking for the
same generation's session again returns the dead session,
never a fresh one a zombie could register through. there
are no zombie services from dead generations.

receiver, graph, and event callbacks fire outside the
broker lock, may run on the thread driving a swap, and
must not block. a receiver that touches a window
marshals to its ui thread first.

## observability

the graph is visible in the la.broker window and through
`BrokerGraph()` on the host: capabilities, providers
with versions and methods, consumers with match state,
ambiguity, candidate providers, overrides, absent-call
counts, event topics with publishers and subscribers,
and findings. unmet needs are findings with error
severity, alongside partial needs, version refusals,
ambiguous matches, and dark wants. a need that becomes
unmet is also logged at the transition. per-module
capability lines ride the host's module state, so
diagnostics name a module's declarations beside the
module. unmet needs are findings to read, not runtime
surprises to discover.

## what is not here yet

no existing module has migrated onto the broker. the
view module provides `broker.registry-view` through the
broker itself as the proof registration, and the shell
session exists for shell consumers, but the first real
consumer arrives with the la.pet extraction, where the
shell preview, the options pet tab, and the palette
preview entries become brokered capabilities instead of
core references.

shared primitive packs — pure shared logic such as the
vim and readline editors, the keybinds cluster, and
upload rules, hosted by la.broker as versioned packs
that rebuild only their consumers — are part of the
design and not part of this slice. neither is the grant
checker's approval surface, nor any doctor check beyond
the graph findings. a primitive pack with one consumer
is a defect when packs land: it moves into that
consumer.
