# la.pet

la.pet is the desktop pet for [casu-deck](../../README.md). it is
a glitchy glyph-cloud cat that lives on the desktop. it is
mostly a cat, with a dog's enthusiasm for a thrown toy.

## what it does

the pet's forms and acts come from a shared behavior registry
of 69 acts. the registry is vendored byte-identical with the web
pet, so the desktop and web pets stay in parity. by default the
pet is a sitting cat.

it has a room: a terrarium window with platforms, shelves,
and things to knock off them, where the same pet lives under
gravity (ground, jump/climb ascent, landing squash) before
gravity graduates to the desktop behind its toggle. with
gravity off the toy soft-settles onto outlines -- window
edges, shelves -- and rides the surface it rests on.

its newer acts pounce (with a real miss chance),
hide-and-peek at screen edges, mirror the cursor with
lag or flipped axes, chase its own tail, and bonk
things head-first; chains ambush from a peek, knock the
toy off a perch and dive after it, and spell with glyph
morphs. movement in depth has its own gaits: approaching
and receding pitch the body differently from lateral
travel, blended by direction vector.

it also has emoji-form: he morphs into an emoji, builds
one beside himself out of shed elements, or fills an
emoji silhouette one layer deep with tiny emoji or his
own glyphs -- the silhouette is sampled at runtime from
the rendered emoji, and an emoji the host font cannot
render is excluded, never faked. its movement acts
include quadruped locomotion with directional
gaits, and zoomies with wall flips. screen edges are negotiable:
travel wraps through them pac-man style (split-body across both
edges) or resolves as parkour, a wall-run, or a cling, rolled
per contact with the act's preference biasing and whim always
in the roll. the toy wraps too. its idle acts include
loafing, kneading, and tail flicks. it also bats at the cursor,
perches on window edges, and examines content blocks. given a
toy, it chases the toy, catches it mid-flight, carries it, and
drops it. acts stack and compose rather than replacing each
other, and the probability, duration, and parameters of each
act are editable.

the pet is audio-reactive while music plays. the bass makes it
bob, the mids make it churn, the highs make it sparkle, and an
onset makes it hop. all of this is driven by the daemon's
post-eq analysis tap. it also has visualizer forms — spectrum,
scope, spectrogram, and waveform — and a keyboard form that
mirrors typing as keycaps. the keyboard form is a local render
only. no key identity is logged, stored, or transmitted.

you can poke the pet, hold it to drag it home (a quick
drag starting on it drag-selects in the window beneath
instead), and throw the toy.
right-clicking it offers settings, preview, and hide. an
optional click-through mode lets clicks land on the window
below instead, and the pet still counts the poke. the pet hides
for fullscreen apps and for passkey ceremonies, and it never
appears in alt-tab.

the pet's settings live in the theme window's pet tab. every
`[pet]` settings row is searchable there, next to the behavior
registry editor. the editor fuzzy-searches over acts and their
settings, and it can enable or disable an act and adjust its
weight. the `pet.preview` command fuzzy-picks any act to
preview it.

the durable state — whether the pet is enabled, its click
count, its scars, and its home position — persists in the ini
under `[pet]`. the live state, meaning the toy, the floating
state, and visibility, rides the snapshot across a generation
swap. a snapshot is the serialized bundle of state that an
outgoing generation, one loaded copy of the module's code, hands
to its replacement.

## structure

```
PetModule.cs            entry: commands, settings, snapshot
PetBrokerProvider.cs    broker capabilities for other modules
PetBehaviors.cs         act registry + sampling
PetForms.cs             forms, gaits, transitions
PetSettings.cs          [pet] settings resolve + palettes
PetPreview.cs           preview entries + dispatch actions
PetActParams.cs         parametric act schema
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
PetWrap.cs              wrap/wall modality, split-body mirror
PetEmoji.cs             emoji-form registry/sampling/alpha/phase
PetEmojiBitmap.cs       color emoji render + renderability probe
PetSlice6.cs            slice 6 part 2 act math + z-gaits + sightings
PetGravity.cs           gravity modality, platforms, anchoring
PetRoom.cs              room terrarium window + furniture
pet-registry.json       vendored shared registry (hash-pinned)
```

the commands are `pet.toggle`, `pet.settings`,
`pet.click-through`, `pet.wrap`, `pet.room`, `pet.gravity`,
`pet.poke`, `pet.preview`, and `pet.toy`,
declared by the module from its own registry. other modules
reach pet data through broker capabilities (`pet.preview`,
`pet.action-weights`), never by referencing this assembly.

## config

settings live in the ini under `[pet]`. they cover whether the
pet is enabled, its form preference, its follow mode, its float
size, click-through, audio reactivity, the keyboard transform,
ambient ears, and the action weights, among others. see
`laplaya-remote.ini.example` for the full list and
[docs/la-pet.md](../../docs/la-pet.md) for the detail.

## lifecycle

the module is hot-swappable, which means the host can replace
its loaded generation — one loaded copy of the module's code —
with a newer one while the deck keeps running. the module has
its own artifact, its own version, and its own
update channel, `module-la.pet`, which is the per-module stream
its releases publish on. a pet-only change therefore ships
without touching the shell or the daemon. a bundled copy ships
with the deck, and the host falls back to the last generation
that worked if a new one fails. see
[docs/hot-swap.md](../../docs/hot-swap.md) for the swap contract
and [docs/module-feed.md](../../docs/module-feed.md) for how
module channels publish.
