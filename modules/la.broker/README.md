# la.broker

la.broker is how modules in [casu-deck](../../README.md)
talk to each other without referencing each other. a
module declares capabilities it provides, capabilities it
needs, and capabilities it wants. the broker matches
needs and wants to providers by capability name and
version, and routes calls through methods both sides
registered with it. neither side holds a reference to
the other, and neither side names the other: a consumer
asks for `pet.preview`, not for la.pet.

this module is the window onto that matching. the
matching engine itself lives in the module host, the part
of the shell that loads and swaps modules, so matches do
not dissolve when this window's own code is swapped for a
newer generation. unloading the view closes the window
onto the graph. it does not stop the broker.

## what it does

the `broker.open` command in the palette (the deck's
searchable command list) toggles the registry view. the
graph pane lists every declared capability: who provides
it, at which version, with which methods; who needs or
wants it; and whether each need is met, partially met, or
absent. state always shows as a shape plus a label, such
as `● met` or `○ absent`, never as color alone. the
findings pane lists what wants attention: unmet needs,
partially met needs, version refusals, ambiguous matches,
and wants that are dark because no provider is loaded.

when more than one module provides a capability, the
broker picks by the consumer's declared preference, then
by provider priority, then by who registered first. a
match decided by registration order alone is marked
ambiguous in the graph, and the view offers a button per
candidate provider to override the match. overrides are
visible in the graph to everyone.

## how modules use it

a module gets its broker session from the host context
during initialization and declares there. declarations
are staged beside the running generation during a swap
and only match once the new generation becomes active,
so a candidate never displaces the module that is
currently serving. when a generation drains, the host
withdraws everything it registered, and consumers matched
to it are told the capability was withdrawn so their
fallback runs.

every declaration carries methods. a provider registers
the method or collection of methods that provide the
capability, each with a typed signature: input type,
output type, and whether it is synchronous, asynchronous,
or streaming. a consumer registers receiver methods that
the broker calls when the capability is matched, changes
provider, or is withdrawn, plus the methods it expects
to call. a declaration with no method on either side is
refused at registration, by name.

partial satisfaction is a normal state, not an error to
hide. a provider may register only some of a capability's
methods; the broker composes the remainder from another
provider when one exists, and otherwise reports the
capability as partially met, naming the missing methods.

absence is a value. calling a capability with no matched
provider returns an absent result naming why, and the
consumer's declared fallback runs: a feature hides, a
queue holds, a retry waits for the next match. a need can
also be declared refuse-load, in which case the host
refuses the generation at swap time while the need is
unmet and the running generation keeps serving. wants
always degrade instead: the feature lights up when a
provider appears and hides when it leaves.

events ride the same seam. a publisher declares a topic
and its payload type; subscribers declare the payload
type they accept. subscribers tolerate the publisher
being absent, which is normal while modules swap.

calls that act on the user's behalf, such as sending,
writing, or executing, declare a grant scope on the
method. the broker checks the grant before dispatching;
providers do not re-implement the check, and a call with
no grant checker configured is refused by name rather
than allowed silently.

the full declaration shapes live in
`wpf/CasuDeck.Contracts/BrokerContracts.cs`, and
[docs/la-broker.md](../../docs/la-broker.md) walks
through declaring and consuming a capability.

## structure

```
BrokerModule.cs        entry: command, provides
                       registrations, snapshot
BrokerWindow.cs        registry view window
                       (code-built, no xaml)
UploadRules.cs         shared upload classification,
                       caps, content types
UploadBrokerProvider.cs  the upload.rules provider
```

the matching engine is `BrokerEngine` in
`wpf/Laplaya.Core/Hub/Modules/`, beside the module host
it composes with, and the graph text shaping the window
renders is `BrokerGraphText` in `wpf/Laplaya.Core/Hub/`.
both are pinned by tests in the core test project. the
command is declared in this module (`BrokerCommands`), so
it stays bindable and palette-visible when this generation
is down; dispatching it then fails by name, and matching
keeps running host-side either way. this module also
provides `upload.rules`, the shared upload classification
and caps la.irc and la.screenshots want; while this
generation is down those wants are absent and staging
refuses by name instead of guessing.

## lifecycle

the module is hot-swappable, which means the host can
replace its loaded generation — one loaded copy of the
module's code — with a newer one while the deck keeps
running. the outgoing generation hands its state over as
a snapshot, a serialized bundle that the incoming
generation restores from. whether the window was open
rides the snapshot across a swap.

a bundled copy of the module ships with the deck, and the
host falls back to the last generation that worked if a
new one fails. the module has its own artifact, its own
version, and its own update channel, `module-la.broker`,
which is the per-module stream its releases publish on.
see [docs/hot-swap.md](../../docs/hot-swap.md) for the
swap contract.
