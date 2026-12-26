# la.pet

the desktop pet for [casu-deck](../../README.md): a glitchy
glyph-cloud cat that lives on the desktop, mostly a cat, with
a dog's enthusiasm for a thrown toy.

## what it does

- forms and acts from a shared behavior registry (60 acts,
  vendored byte-identical with the web pet so desktop and web
  stay in parity): sitting cat by default, quadruped
  locomotion with directional gaits, zoomies with wall flips,
  loafing, kneading, tail flicks, batting at the cursor,
  perching on window edges, examining content blocks, a toy
  it chases, catches mid-flight, carries, and drops. acts
  stack and compose; probabilities, durations, and parameters
  are editable per act.
- audio-reactive: bass bob, mids churn, highs sparkle, onset
  hop, driven by the daemon's post-eq analysis tap while
  music plays. visualizer forms (spectrum, scope,
  spectrogram, waveform) and a keyboard form that mirrors
  typing as keycaps — local render only, no key identity is
  logged, stored, or transmitted.
- interaction: poke it, drag it home, throw the toy,
  right-click for settings/preview/hide. optional click-
  through mode where clicks land on the window below and the
  pet still counts the poke. it hides for fullscreen apps and
  passkey ceremonies, and never appears in alt-tab.
- settings live in the theme window's pet tab: every `[pet]`
  row searchable, plus the behavior registry editor (fuzzy
  search over acts and their settings, enable/disable,
  weights). `pet.preview` fuzzy-picks any act to preview.

state — enabled, clicks, scars, home position — persists in
ini `[pet]`; the snapshot carries live toy/floating/visibility
across a generation swap.

## structure

```
PetModule.cs            entry: commands, settings, snapshot
PetWindow.cs            the pet: render, acts, interaction
PetCanvas.cs            glyph-field rendering
PetLocomotion.cs        movement, gaits, facing
PetDirectional.cs       8-direction gait fields
PetZoomies.cs           zoomies legs + wall flips
PetPerch*.cs            surface perching
PetExamine.cs           examine-content behavior
PetViz.cs               visualizer forms
PetToyWindow.cs         the toy
PetParticleWindow.cs    explode/trail particles
PetPreviewWindow.cs     behavior preview dispatch window
PetBehaviorRegistry.cs  act registry + editor model
PetRegistryAdapter.cs   shared pet-registry.json adapter
pet-registry.json       vendored shared registry (hash-pinned)
```

commands (`pet.toggle`, `pet.settings`, `pet.click-through`,
`pet.poke`, `pet.preview`, `pet.toy`) derive from core
registries, one source of truth with the shell.

## config

ini `[pet]`: enabled, form preference, follow mode, float
size, click-through, audio reactivity, keyboard transform,
ambient ears, action weights, and the rest — see
`laplaya-remote.ini.example` and
[docs/la-pet.md](../../docs/la-pet.md).

## lifecycle

the first extracted module and the hot-swap proof: own
artifact, version, and `module-la.pet` channel; a pet-only
change ships without touching shell or daemon. bundled
artifact plus host last-good fallback. see
[docs/hot-swap.md](../../docs/hot-swap.md) and
[docs/module-feed.md](../../docs/module-feed.md).
