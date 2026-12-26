# la.prompt

the freeform prompt for [casu-deck](../../README.md):
double-tap alt, type, an agent answers. keyboard-first
dispatch without opening a chat window first.

## what it does

- double-alt summon (the chord is la.keys'; it dispatches
  through the shell registry to this module, so a down
  generation is a named failure, never a silent dead
  double-alt), autofocus with caret, click-outside dismiss,
  pin to keep it topmost.
- composer with plain, readline, and vim editing.
- dispatch presentation: idle / sending / answered / failed,
  cancel, and a carry-context toggle. history shows the last
  prompt and reply with its provenance line — which harness
  agent and model answered, computed shell-side from the
  dispatch outcome.
- manifest renderer: interface manifests (the ui-manifest dsl)
  render as wizards and multi-step input in this window.
  manifests hot-reload validate-then-swap with last-good kept
  and a banner on error; editing a manifest re-renders its
  surface only.

secrets stay shell-side: no prompt token, onboarding token, or
bouncer session ever crosses into this module; bootstrap,
auth selection, http, and history append happen behind the
host seam.

## structure

```
PromptModule.cs     entry: commands, dispatch seam, snapshot
PromptWindow.*      prompt window, composer, history
ManifestView.cs     manifest dsl renderer
```

dispatch shaping and manifest parsing are core logic
(`PromptDispatch`, `Manifest`) with unit tests there.

## config

ini `[prompt]` plus `[hub] manifest_dir` for pointing at a
checkout's manifests during iteration. see
`laplaya-remote.ini.example` and
[docs/prompt-harness.md](../../docs/prompt-harness.md).

## lifecycle

hot-swappable generation: open state, draft and selection,
and history ride the snapshot; a dispatch in flight at drain
is cancelled and the draft kept for re-dispatch. bundled
artifact plus host last-good fallback; own artifact, version,
and `module-la.prompt` update channel. see
[docs/hot-swap.md](../../docs/hot-swap.md).
