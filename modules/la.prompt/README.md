# la.prompt

la.prompt is the freeform prompt for
[casu-deck](../../README.md). double-tap alt, type, and an agent
answers.

## what it does

a double-alt press summons the prompt window. the chord itself
belongs to la.keys, and it dispatches through the shell registry
to this module. that routing matters when the module is down: a
down generation — one loaded copy of the module's code, in this
case a failed or absent one — produces a named failure rather
than a silent dead double-alt. the window opens with autofocus
and a caret, it dismisses on a click outside, and it can be
pinned to stay topmost.

the composer supports three editing styles: plain, readline,
and vim.

a dispatch moves through idle, sending, answered, and failed
states, and it can be cancelled while it runs. a carry-context
toggle decides whether context carries into the next dispatch.
the history shows the last prompt and its reply, with a
provenance line naming which harness agent and which model
answered. that line is computed on the shell side, from the
dispatch outcome.

the window also renders interface manifests. a manifest is a
declarative description of an interface, written in the
ui-manifest dsl, and this module renders one as a wizard or as
multi-step input inside the prompt window. manifests hot-reload
on a validate-then-swap basis: the new version is validated
first, the last-good version is kept if validation fails, and a
banner reports the error. editing a manifest re-renders only
that manifest's surface.

secrets stay on the shell side, where they belong. no prompt
token, onboarding token, or bouncer session ever crosses into
this module.
bootstrap, auth selection, http, and the history append all
happen behind the host seam, which is the boundary the host
exposes to the module.

## structure

```
PromptModule.cs     entry: commands, dispatch seam, snapshot
PromptWindow.*      prompt window, composer, history
ManifestView.cs     manifest dsl renderer
```

dispatch shaping and manifest parsing are core logic, in
`PromptDispatch` and `Manifest`, with unit tests there. this
module is the window over them.

## config

settings live in the ini under `[prompt]`. the
`[hub] manifest_dir` setting can point the module at a
checkout's manifests while you iterate on them. see
`laplaya-remote.ini.example` and
[docs/prompt-harness.md](../../docs/prompt-harness.md).

## lifecycle

the module is hot-swappable, which means the host can replace
its loaded generation with a newer one while the deck keeps
running. the outgoing generation hands its state over as a
snapshot, a serialized bundle that the incoming generation
restores from. for la.prompt that snapshot carries the open
state, the draft and its selection, and the history. a dispatch
that is in flight when the outgoing generation drains is
cancelled, and the draft is kept so it can be re-dispatched.

a bundled copy of the module ships with the deck, and the host
falls back to the last generation that worked if a new one
fails. the module has its own artifact, its own version, and
its own update channel, `module-la.prompt`, which is the
per-module stream its releases publish on. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract.
