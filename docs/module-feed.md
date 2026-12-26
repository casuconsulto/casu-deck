# casu-deck per-module shipping feed + hash-diff update apply

status: built dec 19 2026 (manifest v2 in ci, hash-diff
plan + selective apply in shell, module.update approval
class in daemon). module channels built dec 20 2026
(oz: "updating a module shouldn't regenerate a whole
snapshot"): module-only publishes move only the
module's own channel, snapshot untouched (below). per-artifact versioning added dec 19
2026 (oz 15:27 cst: "la.pet is totally not on build 272.
each artifact should have its own build history"): every
component owns its version + build counter + history
pointer; the global build is only the feed snapshot id. the module extraction lane landed the
same day (hot-swap tier 2 core, oz go dec 19): la.pet
lives at `modules/la.pet/*.csproj`, so ci discovery
ships `module:la.pet`; its publish generates
`module.json` (host manifest, sha256) beside the dll.
`UpdateService.ModuleSwapTrigger` is wired to the
module host (ui-thread ReloadFrom + promote staged tree
into `<modules_dir>/<id>` + clear marker); pending
markers from pre-host builds are consumed at startup.
box mirror sync for component assets is owed box-side
(below); github fallback covers the interim. device
proof owed.

provenance: per-module shipping/feed + hash-diff apply
brief dec 19 2026, alongside the contracts/module-host/
la.pet extraction lane. this doc is the manifest-format
coordination contract between the lanes. tier framing
from docs/hot-swap.md (tier 2 module swap, tier 3 brain
handoff, tier 4 shell handoff); the feed is what lets
each tier ship and land independently.

## principle

**ship per component, apply per hash.** a build that
only touched la.pet should download kilobytes, swap one
module generation, and leave the brain generation, the
shell process, the music, and every window exactly as
they were. the watcher invariant (hot-swap.md) extends
to updates: a component change swaps its own tier only.

## per-artifact versioning

each shippable artifact -- `daemon`, `shell`,
`module:<id>` -- owns its identity:

- **version** is semver `<base>.<build>`. `base` is the
  major.minor feature epoch, declared per component in
  `deploy/component-versions.json` and bumped by a human
  only when a new epoch ships -- never per build.
- **build** is the component's own counter: the count of
  commits touching that component's declared input paths
  (tests/docs excluded), computed in ci by
  `deploy/component_versions.py` over full history
  (checkout `fetch-depth: 0`). no stored counter, no
  manual bump: the number moves only when the artifact's
  own inputs change, and is reproducible from git alone.
  inputs may overlap -- shared core/contracts count for
  every artifact that ships them. legacy pre-extraction
  paths stay in a module's input set so its history
  survives the move (`wpf/Pet` counts for la.pet).
- **stamp** (assembly informational version / daemon
  ldflags / module.json `version`) is
  `<semver>+build.<build>.<input-sha7>`, where input-sha
  is the newest commit touching the inputs, not HEAD:
  an unchanged artifact keeps a stable identity across
  snapshots instead of inheriting the deck's number.
  the shell stamp alone appends `.snapshot.<n>` so the
  updater can gate feed freshness; it is provenance,
  never displayed as the shell's version.
- **history** per artifact: `history_url` (path-filtered
  commit log) + `history_paths` (the input set) ride
  every manifest component entry; module.json carries
  `build` + `history_url` too, so options/diagnostics
  can point at the running generation's own history.
  locally: `git log --oneline -- <inputs>`.
- **the global build is only the feed snapshot id.**
  top-level manifest `build` (v1 compat name) +
  `snapshot` (honest name) + `version`
  `0.0.0+snapshot.<n>.<sha>` name the snapshot, never a
  component. ui, diagnostics, and manifest display show
  per-artifact versions (`shell 0.1.207 (build 207)`,
  `la.pet v0.3.9 (build 9)`); snapshot appears only
  where feed freshness itself is the subject (update
  available / staged updater dirs / mirror filenames,
  which are addressing, not identity). pre-scheme stamps
  (`0.1.0+build.<snapshot>.<sha>`) still parse, with
  freshness = that build number, so old installs update
  exactly once into the scheme.
- patch never resets on an epoch bump: it is the
  lifetime input-commit count, so versions stay
  monotonic across minors (`0.3.9` -> `0.4.10`, never
  `0.4.0` with a smaller patch than a shipped build).

initial versions, derived from history at scheme
adoption (base commit 361664a; the adopting commits
touch all three input sets, so first shipped numbers
land a few counts higher -- daemon 0.1.72, shell
0.1.207, la.pet 0.3.9 at the adopting head):

- `daemon 0.1.70` -- base 0.1 is the deck's original
  0.1.0 lineage; 70 commits touch `go/` excluding tests.
- `shell 0.1.205` -- same 0.1 lineage, now the shell's
  own; 205 commits touch `wpf/` excluding `wpf/tests/`.
- `module:la.pet 0.3.7` -- minor 3 counts shipped
  feature epochs: slice 1 (desktop pet), slice 2
  (explode/jet/toy/stack + probability editor), and the
  post-slice-2 acts (toy carry/shrink, mid-flight catch,
  cat acts); extraction into `modules/la.pet` is
  packaging, not an epoch. 7 commits touch the pet
  inputs (`modules/la.pet`, legacy `wpf/Pet`,
  `wpf/Laplaya.Core/Pet`, `wpf/CasuDeck.Contracts`).
  new modules default to `0.1.<count>` until an epoch
  is declared in the config.
- `module:la.approvals 0.1.<count>` (dec 20 2026
  extraction) -- declared in the config at base
  0.1: first epoch as its own artifact, build
  count incl. pre-extraction queue/card window
  paths + contracts. bundled fallback rides the
  shell publish (`modules/la.approvals/` dll +
  hash-verified module.json, contract v5);
  module-only changes publish the la.approvals
  channel snapshot-free like la.pet/la.keys/
  la.irc. contracts/core changes (the v5 seam)
  publish a snapshot with shell + all modules,
  as always.
- `module:la.palette 0.1.<count>` (dec 20 2026
  extraction) -- declared in the config at base
  0.1: first epoch as its own artifact, build
  count incl. pre-extraction palette window
  paths + contracts. bundled fallback rides the
  shell publish (`modules/la.palette/` dll +
  hash-verified module.json, contract v6);
  module-only changes publish the la.palette
  channel snapshot-free like la.pet/la.keys/
  la.irc/la.approvals. contracts/core changes
  (the v6 seam) publish a snapshot with shell +
  all modules, as always.
- `module:la.prompt 0.1.<count>` (dec 20 2026
  extraction) -- declared in the config at base
  0.1: first epoch as its own artifact, build
  count incl. pre-extraction prompt window/
  renderer paths + contracts. bundled fallback
  rides the shell publish (`modules/la.prompt/`
  dll + hash-verified module.json, contract
  v7); module-only changes publish the
  la.prompt channel snapshot-free like
  la.pet/la.keys/la.irc/la.approvals/
  la.palette. contracts/core changes (the v7
  seam) publish a snapshot with shell + all
  modules, as always.
- `module:la.options 0.1.<count>` (dec 20 2026
  extraction) -- declared in the config at base
  0.1: first epoch as its own artifact, build
  count incl. pre-extraction options window/row
  paths + contracts. bundled fallback rides the
  shell publish (`modules/la.options/` dll +
  hash-verified module.json, contract v8);
  module-only changes publish the la.options
  channel snapshot-free like la.pet/la.keys/
  la.irc/la.approvals/la.palette/la.prompt.
  contracts/core changes (the v8 seam) publish a
  snapshot with shell + all modules, as always.
- `module:la.library 0.1.<count>` (dec 20 2026
  extraction) -- declared in the config at base
  0.1: first epoch as its own artifact, build
  count incl. pre-extraction library window
  paths + contracts. bundled fallback rides the
  shell publish (`modules/la.library/` dll +
  hash-verified module.json, contract v9);
  module-only changes publish the la.library
  channel snapshot-free like la.pet/la.keys/
  la.irc/la.approvals/la.palette/la.prompt/
  la.options. contracts/core changes (the v9
  seam) publish a snapshot with shell + all
  modules, as always.
- `module:la.cast 0.1.<count>` (dec 20 2026
  extraction) -- declared in the config at base
  0.1: first epoch as its own artifact, build
  count incl. pre-extraction window/client
  paths + contracts. bundled fallback rides the
  shell publish (`modules/la.cast/` dll +
  hash-verified module.json, contract v10);
  module-only changes publish the la.cast
  channel snapshot-free like la.pet/la.keys/
  la.irc/la.approvals/la.palette/la.prompt/
  la.options/la.library. contracts/core changes
  (the v10 seam) publish a snapshot with shell +
  all modules, as always.
- `module:la.screenshots 0.1.<count>` (dec 20
  2026 extraction) -- declared in the config at
  base 0.1: first epoch as its own artifact,
  build count incl. pre-extraction watcher/
  window paths + contracts. bundled fallback
  rides the shell publish
  (`modules/la.screenshots/` dll +
  hash-verified module.json, contract v11);
  module-only changes publish the
  la.screenshots channel snapshot-free like
  la.pet/la.keys/la.irc/la.approvals/
  la.palette/la.prompt/la.options/la.library/
  la.cast. contracts/core changes (the v11
  seam) publish a snapshot with shell + all
  modules, as always.
- `module:la.search 0.1.<count>` (dec 20 2026
  extraction) -- declared in the config at base
  0.1: first epoch as its own artifact, build
  count incl. pre-extraction window paths +
  contracts. bundled fallback rides the shell
  publish (`modules/la.search/` dll +
  hash-verified module.json, contract v12);
  module-only changes publish the la.search
  channel snapshot-free like la.pet/la.keys/
  la.irc/la.approvals/la.palette/la.prompt/
  la.options/la.library/la.cast/la.screenshots.
  contracts/core changes (the v12 seam) publish
  a snapshot with shell + all modules, as always.
- `module:la.themes 0.1.<count>` (dec 20 2026
  extraction) -- declared in the config at base
  0.1: first epoch as its own artifact, build
  count incl. pre-extraction picker/service/
  core catalogue paths + contracts. bundled
  fallback rides the shell publish
  (`modules/la.themes/` dll + hash-verified
  module.json, contract v13); module-only
  changes publish the la.themes channel
  snapshot-free like la.pet/la.keys/
  la.irc/la.approvals/la.palette/la.prompt/
  la.options/la.library/la.cast/
  la.screenshots/la.search. contracts/core
  changes (the v13 seam) publish a snapshot
  with shell + all modules, as always.
- `module:la.toasts 0.1.<count>` (dec 20 2026
  extraction, final in sequence) -- declared
  in the config at base 0.1: first epoch as
  its own artifact, build count incl.
  pre-extraction toast window/tray sink/core
  paths + contracts. bundled fallback rides
  the shell publish (`modules/la.toasts/` dll
  + hash-verified module.json, contract v14);
  module-only changes publish the la.toasts
  channel snapshot-free like the other twelve.
  contracts/core changes (the v14 seam)
  publish a snapshot with shell + all modules,
  as always.
- `module:la.irc 0.1.<count>` (dec 20 2026
  extraction) -- declared in the config at base 0.1:
  first epoch as its own artifact, build count incl.
  pre-extraction window/client paths + contracts.
  bundled fallback rides the shell publish
  (`modules/la.irc/` dll + hash-verified module.json,
  contract v4); module-only changes publish the
  la.irc channel snapshot-free like la.pet/la.keys.

surfaces: ci stamps shell/module assemblies
(`AssemblyInformationalVersion`; the shell csproj strips
its version globals from the la.pet project reference
and passes `LaPet*` properties, so the bundled module
cannot inherit the shell stamp -- that inheritance is
how la.pet got deck numbers), daemon via
`-ldflags -X .../daemon.Version`, `PetModule.Version`
reads its own assembly stamp. options module list shows
`id v<semver> (build <n>) gen ...` + history url;
diagnostics carries `daemon.version/build/history_url`,
`shell.version/component_build/snapshot`, and per-module
`version/build/history_url`. module-only staged dirs +
pending markers are named by the module's own build
(`la.pet.staged-9`), snapshot recorded as provenance.

## manifest v2 (version.json)

the rolling `edge` release still publishes one
`version.json`. v2 adds fields beside the v1 whole-zip
fields; nothing v1 changes shape, so pre-v2 updaters
keep working untouched (they read `build`/`zip_url`/
`zip_urls`/`zip_sha256`/`zip_size` and ignore the rest).

```json
{
  "build": 273,
  "snapshot": 273,
  "version": "0.0.0+snapshot.273.abc1234",
  "sha": "abc1234",
  "zip_url": "https://up.casuconsulto.click/deck/casu-deck-273.zip",
  "zip_urls": ["<mirror>", "<github casu-deck.zip>"],
  "zip_sha256": "<whole-zip sha256>",
  "zip_size": 12345678,
  "manifest_version": 2,
  "components": [
    {
      "id": "daemon",
      "kind": "daemon",
      "version": "0.1.72+build.72.abc1234",
      "build": 72,
      "history_url": "https://github.com/casuconsulto/casu-deck/commits/main/go",
      "history_paths": ["go"],
      "artifact_name": "casu-deck-daemon.zip",
      "artifact_urls": [
        "https://up.casuconsulto.click/deck/casu-deck-daemon-273.zip",
        "https://github.com/casuconsulto/casu-deck/releases/download/edge/casu-deck-daemon.zip"
      ],
      "artifact_sha256": "<artifact zip sha256>",
      "artifact_size": 123456,
      "files": [
        {"path": "casu-daemon.exe",
         "artifact_path": "casu-daemon.exe",
         "sha256": "<installed file sha256>", "size": 123}
      ]
    },
    {"id": "shell", "kind": "shell", "...": "casu-deck.exe + laplaya-wpf.exe"},
    {"id": "module:la.pet", "kind": "module", "...":
      "files path modules/la.pet/... artifact_path module-relative"}
  ],
  "published_at": "2026-12-19T20:00:00Z"
}
```

contract rules:

- component ids: `daemon`, `shell`, `module:<id>` where
  `<id>` is the module id (`la.pet`). kind is `daemon` |
  `shell` | `module`. future components add ids, never
  rename existing ones.
- `artifact_urls` is github-first, mirror fallback --
  the same contract as `zip_urls`. mirror filenames are
  build-specific (`casu-deck-<component>-<build>.zip`,
  `casu-deck-module-<id>-<build>.zip`) so a not-yet-
  synced build 404s honestly instead of serving the
  wrong artifact; github asset names are stable
  (`casu-deck-daemon.zip`, `casu-deck-shell.zip`,
  `casu-deck-module-<id>.zip`).
- `files[].path` is install-relative, forward slashes,
  canonical `modules/<id>/...` for modules.
  `files[].artifact_path` is the path inside the
  component artifact zip (module-relative for modules,
  equal to `path` for daemon/shell). per-file `sha256`
  is the hash-diff input; `artifact_sha256` gates the
  download.
- the manifest is remote input: the client refuses
  entries with traversal/absolute/drive paths, missing
  or malformed hashes, non-http(s) urls, duplicate ids,
  or updater-protected files (live ini, logs, `.bak`)
  -- per entry, with the reason logged. a refused
  daemon/shell entry (or a missing one) makes the
  manifest incomplete and the client falls back to the
  v1 whole-zip path rather than trusting a partial
  manifest; a refused module skips only that module.
- component `version`/`build` are the component's own
  (per-artifact versioning above), `history_url`/
  `history_paths` its own build history; a non-http(s)
  history url refuses the entry like any other remote
  input. top-level `build`/`snapshot` name the feed
  snapshot only. hash-current is the truth for "already
  updated" (a docs-only snapshot newer than the shell
  resolves to nothing-to-do by hash).

## ci (build-wpf.yml)

- version computation first (`deploy/component_versions.py`
  + its unit tests, full-history checkout): per-component
  version/build/history written to
  `component-versions.out.json`, logged, and stamped into
  shell/module assemblies + daemon ldflags + manifest
  entries. packaging verifies module.json version/build
  against the computed stamp.
- module discovery, not a hardcoded list: every
  `modules/<id>/*.csproj` publishes
  (`dotnet publish -r win-x64 --self-contained false`,
  informational version = the module's own stamp) to
  `dist-modules/<id>/`, joins the whole zip under
  `modules/<id>/` (v1 installs receive modules too),
  and ships as `casu-deck-module-<id>.zip`. no
  `modules/` tree = step logs that honestly and the
  manifest ships daemon+shell only. **this is the
  activation point for the extraction lane: land
  `modules/la.pet/*.csproj` and the next edge build
  carries `module:la.pet` with no ci change.**
- daemon artifact = `casu-daemon.exe`; shell artifact =
  `casu-deck.exe` bootstrapper + `casu-deck-shell.exe`
  + `laplaya-wpf.exe` forwarder stub.

### framework-dependent shell + bootstrapper (dec 26 2026)

oz: "use the runtime as a dependency and have casu-deck
attempt to find it, and, if it fails, simply install it
locally." the shell used to publish self-contained
single-file: ~60mb of .net runtime inside every ~68mb
shell download, many snapshots a day, over metered
mirror egress (dec 26 measurement: shell = 88% of
mirror bytes) and slow wifi. now:

- `casu-deck-shell.exe` publishes framework-dependent
  single-file (`--self-contained false`): app dlls only,
  needs Microsoft.WindowsDesktop.App 8.x. ci guards the
  size (<30mb; creeping back toward 68mb fails the job).
- `casu-deck.exe` is a tiny go bootstrapper
  (`go/cmd/bootstrapper`, gui subsystem) owning the
  name every launch path already uses (run key,
  watchdog, shortcuts, staged updater, shell handoff).
  it finds a runtime in order: `DOTNET_ROOT`, the local
  install beside the exe (`dotnet\`), then system /
  per-user roots; none found, it downloads the pinned
  official base runtime + windowsdesktop runtime zips
  from microsoft (~70mb total, sha512-verified against
  the release-metadata hashes pinned in source; the
  windowsdesktop zip alone is only
  `shared/Microsoft.WindowsDesktop.App`, not a root),
  extracts both into one tree locally beside
  the exe (no admin), and launches the shell with
  `DOTNET_ROOT` set. one time; every shell update after
  is app-only. it waits and exits with the shell's
  code -- the overlap handoff and staged updater watch
  that pid for "new shell died instantly".
- failure is named: `casu-deck-bootstrapper.log` beside
  the exe + a message box. no silent no-launch.
- identity seams that had to move: heartbeat `exe_path`
  is the shell (pid identity); the daemon watchdog
  accepts `casu-deck-shell.exe`, kills a hung shell by
  same-dir + shell-name, and relaunches through the
  bootstrapper. run key + restart relauncher name the
  bootstrapper (`AppIdentity.LauncherPath`), so the
  runtime check runs at login / restart, not just
  manual launch. crash-dump patterns cover the new
  name. selective ci + version inputs treat
  `go/cmd/bootstrapper/**` and `go/cmd/alias/**` as
  shell inputs, not daemon.
- transition: the first framework-dependent snapshot
  rides the normal update path -- the staged
  bootstrapper ensures the runtime before forwarding
  `--apply-update` to the staged shell, and the
  in-place handoff spawns the installed bootstrapper.
  rollback `.bak` set includes all three shell files;
  a rolled-back self-contained shell ignores the local
  `dotnet\` dir harmlessly.
- named gaps: runtime pin bumps are deliberate commits
  (no auto-servicing); net8.0 itself is the next
  decision (framework epoch move touches every module);
  bootstrapper download progress is log-only (no
  progress window yet).
- publish verification covers every asset (whole zip,
  alias zip, component zips, version.json): uploaded
  size + digest must match local or the job fails --
  the builds 114/115 truncated-download gate, extended
  to components.
- `modules/**` joins the workflow path triggers.

### selective per-component builds (dec 19 2026)

oz: build only the submodule that changed, download only
that -- the monorepo answer is path-filtered ci, not
subrepos (contracts changes stay atomic across shell +
modules, one feed manifest, cross-module refactors stay
one commit). `deploy/select_components.py` maps changed
paths to components over an explicit dependency graph:
daemon <- `go/**` (tests excluded, shell stubs
excepted), shell <- `wpf/**` (tests excluded) +
`go/cmd/bootstrapper/**` + `go/cmd/alias/**`,
module:<id> <- `modules/<id>/**` +
shared `wpf/CasuDeck.Contracts/**` + `wpf/Laplaya.Core/**`
(contracts/core rebuild shell and every module);
versioning/packaging/workflow changes and unknown paths
build everything (fail safe); docs/readme/ini repack the
whole zip only. unit tests:
`deploy/test_select_components.py`, run in ci.

unselected components carry from the previous edge
release: manifest + artifact zips downloaded and
sha256/size-verified against the previous manifest before
anything builds; any carry failure falls back to building
everything -- a merged manifest is never published from
unverified carry. carried artifacts reuse the previous
zip byte-for-byte and their manifest entries verbatim
(mirror url snapshot name aside), so file hashes and
artifact hashes stay stable and clients hash-diff them as
current. the whole zip is always repacked from built +
carried files (packaging, not building) so v1 updaters
stay coherent; snapshot still bumps per publish, and a
carried shell keeps its older `.snapshot.<n>` stamp --
freshness is the manifest snapshot, identity is the
component version, hash-current is the truth. a
module-only publish is downloadable/swappable through
the module.update path (and hub_update plan) with no
shell/daemon download. pr and plain workflow_dispatch
build everything; dispatch with `simulate_paths` is a
dry run (selection + carry verification, nothing builds
or publishes) for evidence without a fake commit.
remaining whole-build cases: contracts/core changes
(shell + all modules), versioning/workflow changes,
unknown paths, missing/unverifiable previous release,
pr/dispatch validation.

## module channels (dec 20 2026)

update scoping (oz dec 26 2026): a module update never
drags a shell download. surfaces (tray/palette check,
options) walk scoped steps -- module channel first
(`moduleOnly` plan), shell snapshot as its own explicit
prompt/step after; declining or failing one never runs
the other. mcp `module.update` was already scoped;
`hub_update` remains the explicit all-tiers action.

selective builds still regenerated a whole snapshot per
publish: edge release recreated, whole zip repacked,
snapshot number bumped -- even for a 39kb pet change.
oz dec 20 2026: "watching that snapshot number go up
makes me grrr... updating a module shouldn't regenerate
a whole snapshot." module channels remove that:

- **publish mode** is decided by selection
  (`deploy/select_components.py`): build set non-empty
  and all `module:*` -> `module-channel`; anything
  touching daemon/shell, repack-only docs, unknown
  paths, pr/dispatch -> `snapshot` as before. docs
  changed alongside a module ride the next snapshot
  (the whole zip's docs copy lags, named).
- **channel manifest** per module:
  `module-<id>.json` in its own rolling github release
  `module-<id>`, mirrored at
  `up.casuconsulto.click/deck/module-<id>.json`. shape:
  `{channel_version: 1, module_id, base_snapshot, sha,
  published_at, component: {...}}` where `component` is
  the exact manifest-v2 component entry (own
  version/build/history, artifact urls github-first, mirror fallback --
  mirror filename carries the module's own build,
  `casu-deck-module-<id>-<build>.zip` -- per-file
  hashes). `base_snapshot` is provenance, never a
  freshness gate.
- **snapshot manifest** gains `module_channels`
  pointers (`{id, urls: [mirror, github]}` per module
  dir) on the next snapshot publish; that publish is
  the bootstrap. a module-only ci run whose previous
  snapshot lacks pointers (or has no previous snapshot)
  falls back to a full snapshot publish instead of
  publishing an undiscoverable channel.
- **client merge** (`ModuleChannelFeed` core +
  `UpdateService.MergeModuleChannelsAsync`): check
  fetches each channel (github first, mirror fallback),
  validates the component through the same v2 rules
  (tier ownership, safe paths, hashes), and merges it
  over the snapshot entry only when the module's own
  build is strictly newer -- a stale channel never
  downgrades. fetch/parse failure leaves the snapshot
  entry standing, logged. availability for tray/options
  is hash-based (channel ahead of snapshot but already
  installed is not an update; no prompt loop, no
  restart wording). hub_update/module.update apply the
  merged plan exactly as before; module-only channel
  updates swap the module generation only.
- **compatibility**: pre-channel clients ignore
  `module_channels` and keep reading the snapshot entry
  (module lags until the next snapshot -- the old
  behavior, not a break). v1 whole-zip path unchanged.
  the next snapshot publish is channel-aware on carry:
  a carried module whose channel is ahead carries the
  channel entry + artifact (hash-verified), so the
  whole zip never regresses a channel-published module.
- **mirror sync** (`deploy/deck-edge-sync.sh`): channels
  sync every run, even when the snapshot is unchanged --
  artifact verified first, channel json flips last;
  failure leaves the mirror channel standing and the
  snapshot pointers' github url covers clients.
- **proof shape**: module-only commit -> ci log
  `publish_mode=module-channel`, channel release build
  increments, edge `version.json` build unchanged.

remaining snapshot bumps are honest ones: daemon, shell,
contracts/core (shell+modules), workflow/versioning,
docs-only repack. extraction inventory that feeds this
(docs/hot-swap.md boundary ruling): keybinds first
(headless), then irc, approvals, palette,
prompt, options, library (done dec 20 2026),
cast, screenshots, search, themes,
toasts -- each extracted module automatically gets its
own channel, version, and snapshot-free publishes.

## external modules (own repo, own channel; dec 25 2026)

la.logos is the first module that lives in its own repo
(`casuconsulto/la-logos`: go brain + wpf module) instead
of `modules/<id>` here. ruling, from the evidence:
**external repo + own channel publish, not monorepo.**
the client already merges a channel component absent
from the snapshot (`ModuleChannelFeed.Merge` adds it),
pointers are generic urls, and the artifact is just a
zip of files with hashes -- nothing in the feed requires
the module source to live here. monorepo would force
deck ci to build another repo's go brain at a pinned rev
and couple its release cadence to snapshot publishes,
for no client-side gain.

shape:

- registry: `deploy/external-modules.json` in this repo
  lists external modules + channel urls. snapshot
  publishes append their `module_channels` pointers
  beside the in-repo modules. that pointer is the whole
  deck-side enrollment.
- publish (external repo ci): rolling release
  `module-<id>` with `module-<id>.json` (channel
  manifest, same shape) + artifact zip
  `casu-deck-module-<id>-<build>.zip`. artifact contents
  for la.logos: `CasuDeck.LaLogos.dll`, private deps,
  `logos-brain.exe` (declared sidecar), `module.json`
  (contract 16, `dependencies` with the brain sha256).
  per-file hashes in the component entry cover dll and
  brain alike; the host re-verifies the sidecar hash
  before every start. model/python are settings
  (`{ini:logos.model_dir}` arg placeholders), never
  artifact contents.
- mirror sync reads the pointer's github fallback url
  instead of assuming the casu-deck repo, so external
  channels mirror to `up.casuconsulto.click/deck/` like
  in-repo ones. failure leaves the mirror standing.
- contracts distribution: external modules compile
  against a vendored compile-only reference subset
  (`Private=false`, never ships; host assembly is truth,
  identity pinned). the subset is a drift risk by
  construction -- la.logos vendored 210 lines against a
  ~2700-line contracts file and was already stale at
  contract 16 -- so the external repo's ci must carry a
  drift gate: contract version it declares must exist in
  the deck release it targets, and every member it uses
  must be in the subset it vendored from that release.
  a nuget package is the upgrade path if a second
  external module appears; one consumer does not justify
  package infrastructure yet.

## client apply (shell)

decision logic is pure core
(`wpf/Laplaya.Core/Hub/UpdateComponents.cs`:
`ComponentManifest.Parse/Validate`,
`UpdatePlanner.Plan/VerifyArtifact/VerifyStaged`,
`PendingModuleSwap`); io is
`wpf/Services/Hub/UpdateService.cs`
(`TryComponentApplyAsync`). config: `[hub]
update_component_feed` (default true, env
`LAPLAYA_UPDATE_COMPONENT_FEED`; false forces whole-
zip), `[hub] modules_dir` (default `modules` beside
the exe, env `LAPLAYA_MODULES_DIR`; remaps the
canonical `modules/<id>/...` tree), feed url stays
`[hub] update_url` -- no feed url is hardcoded in the
client beyond the existing config defaults, and
component urls come from the manifest.

flow on apply (hub_update, tray, options -- same path):

1. hash installed files for every manifest entry
   (daemon resolves against the configured daemon
   target; modules under `modules_dir`). plan = only
   components whose file hashes differ or are missing.
   plan line logs + rides the result detail
   (`plan[daemon=current, shell=current,
   module:la.pet=changed] module-only`).
2. nothing changed -> already-current-by-hash result,
   no download, no restart, shell stays. (hub/module
   actions reach apply on a v2 feed even when the build
   number is not newer; tray/options check stays
   build-gated.)
3. download every changed component artifact before
   applying any: github first, mirror fallback, Range
   resume, fresh-url re-resolve per attempt (the
   whole-zip download discipline). artifact size +
   sha256 verify, extract, per-file staged hash verify.
   any mismatch refuses the whole apply, nothing
   changed, refusal logged + returned.
4. apply only the changed tiers:
   - daemon changed -> swap daemon files (rename-aside
     when locked, `.bak` set kept), `__holder-reload`
     brain generation swap. daemon unchanged -> **no
     brain reload, no generation bump.**
   - shell changed -> swap shell files, overlap shell
     handoff (slice 5 shape). shell unchanged -> **no
     shell handoff, this shell keeps running.**
   - module changed -> stage the verified tree to
     `<modules_dir>/<id>.staged-<module-build>/`, then the
     module swap trigger only (below).
   - only a daemon (brain-reload) selective swap
     requires the holder split live
     (`UpdateHandoff.DecideComponentApply`); without
     it, a daemon change falls back to the v1
     whole-zip restart path. shell-only (daemon
     untouched, modules may ride along) and
     module-only never need the split and never fall
     back to the path that stops the daemon: apply
     restarts the shell only (overlap handoff;
     `hub.restart-shell` finishes a failed handoff,
     daemon untouched). oz dec 26 2026.
   - the applying-report contract is unchanged for
     daemon/shell tiers (`beforeRestart` reports
     hub-action-done phase=applying before the swap);
     module-only and hash-current report a final result
     with the plan detail, which is also the audit
     detail daemon-side.

### module swap trigger + pending marker

`UpdateService.ModuleSwapTrigger` is the host seam:
`(moduleId, stagedDir) -> swapped`, wired by shell
composition to the tier 2 module host (dec 19 2026):
swap runs on the ui thread via
`ModuleHost.ReloadFrom`, then the staged tree promotes
into `<modules_dir>/<id>` and the staged dir + any
marker are cleared. generations load from a private
copy, so neither tree is file-locked by the running
generation. if the swap refuses/fails (or modules are
disabled), the changed module stages beside the install
plus a marker
`<modules_dir>/<id>.pending.json`:

```json
{"module_id": "la.pet", "build": 9, "snapshot": 273,
 "version": "0.3.9+build.9.abc1234",
 "staged_dir": "la.pet.staged-9",
 "artifact_sha256": "<hex>",
 "staged_at": "2026-12-19T20:00:00Z"}
```

`staged_dir` is a dir name under the modules dir, never
an absolute path (the install can move). the result
detail names the refusal explicitly; nothing pretends
the module swapped. the host wires the trigger (live
swap, marker never written on success) and consumes
pending markers at startup -- both shapes are this
contract, both built.

## approval: module.update class

daemon-side (`go/internal/daemon/policy.go`,
`dialogue.go`): `__hub` action `module-update` ->
held command `hub-module-update`, daemon-assigned
classes `module.update`, `module` -- deliberately not
under `hub.lifecycle`, so it inherits neither the
lifecycle veto default nor the card-bus standing
auto-yes. default policy is **ask** (hot-swap
principle: module-install class stays ask, never
standing-answer by default); `[approval]
policy.module.update=veto:<secs>` (or `policy.module=`)
is oz's explicit move, resolved through the existing
policy machinery, invalid values fail closed to ask.
presentation floor is toast (module prefix). approval
queues the `module-update` hub action for the shell,
which applies with the plan restricted to module
components -- `module.update` never authorizes a
daemon/shell swap; if those tiers also changed, the
result detail says so and `hub_update` owns them.
audit: card + executed/failed events carry class,
policy, and the shell's plan detail. casu-mcp tool
surface for `module_update` is the mcp lane's to add;
the daemon contract here is `__hub
{"action":"module-update","reason":...}`.

local tray/options update remains user-initiated and
ungated, as today.

## mirror sync (box side, owed)

`up.casuconsulto.click/deck/` is served from the box;
a box cron pulls the github edge release
(`deploy/deck-edge-sync.sh` in this repo is the
canonical script). the deployed script predates
components: it syncs `casu-deck-<build>.zip` +
`version.json` only, so component mirror urls 404
until the updated script (component artifacts +
per-component verify + prune) is deployed box-side.
that deploy is outside this repo and owed; interim
behavior is honest by construction -- component
downloads fall back to github urls from the manifest,
same as a not-yet-synced whole zip. the sync script
rewrites only `zip_url`/`zip_urls` in the mirrored
`version.json`; component entries pass through
verbatim because ci already writes github-first urls.
dec 19 2026: module artifact mirror urls 404'd x4
before github fallback verified -- the box's deployed
sync copy predates components (repo script handles
them; box redeploy owed). repo script also fixed to
backfill: early exit now requires every component
mirror artifact present, so a zip-synced/
component-failed build retries components next run
instead of declaring itself done.

## fallbacks, honestly

- v1 feed, component feed disabled, incomplete
  manifest, or daemon/shell change without a live
  holder split -> whole-zip path exactly as before
  (in-place handoff when eligible, staged-updater
  restart otherwise). the whole zip never goes away.
- hash mismatch anywhere -> refuse all, apply nothing.
- partial swap failure mid-apply -> `.bak` rollback
  set kept, result names the tier and the restart-to-
  finish move; no silent half-state.
- module host absent -> staged + marker + named gap.

## tests

core `ComponentVersionTests`: stamp parse/display,
snapshot-is-not-shell-build, legacy freshness;
`UpdateComponentTests`: manifest v1/v2 parse, per-artifact
version/build/history fields, non-http history refusal,
malformed/traversal/protected refusal, hash-diff plan
all tier combinations (none/daemon/shell/module/
daemon+module/all), module-only restriction,
manifest-incomplete rules, artifact + staged hash
mismatch refusal, modules-dir remap, pending marker
round-trip, hub-action parse. daemon `policy_test`:
module.update default ask, hub.lifecycle cannot ungate
it, explicit veto config, bus standing-answer absence +
translation, presentation floor, hub action queueing.

device proof owed (lenovo): options/diagnostics show
shell/daemon/la.pet at their own versions (not the
snapshot); docs-only snapshot ->
hash-current nothing-to-do; daemon-only change ->
brain generation bumps, shell pid unchanged; shell-only
-> overlap handoff, generation unchanged; module-only
(once la.pet extraction lands) -> staged + marker, or
host swap once wired, music/windows untouched.

app-bar subtitle ux (oz dec 20 14:49 cst):
already-current plan detail rendered as yellow
wall under now-playing and read as update
failure; update itself worked. subtitle is a
concise human line only ("already up to date",
"applying update…", download current/total),
auto-clears in seconds; full plan/detail stays
in toast/log/hub report. shell+core change, so
this one bumps snapshot -- unavoidable, the
subtitle renderer is shell-owned.
