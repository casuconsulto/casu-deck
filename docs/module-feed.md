# the module feed: per-component shipping and updates

updating one module should download kilobytes, swap that one
module live, and leave the shell, the daemon, the music, and
every window exactly as they were. this document is the feed
contract that makes that true: how each component is versioned,
what ci publishes, what the client downloads, and how the apply
decides what actually changed. the swap tiers themselves are in
[hot-swap.md](hot-swap.md); the feed is what lets each tier ship
and land independently.

the short version: every artifact — daemon, shell, each module —
owns its version, its build counter, and its history. a module
update moves only that module's channel and never regenerates a
whole snapshot. the client applies by hash diff, so a component
whose files did not change is not downloaded, not swapped, and
not restarted. one gap is named plainly below: the mirror sync
script on the box still needs its component-aware redeploy, and
github fallback covers the interim.

## principle

**ship per component, apply per hash.** the watcher invariant
from [hot-swap.md](hot-swap.md) extends to updates: a component
change swaps its own tier only.

## per-artifact versioning

each shippable artifact -- `daemon`, `shell`, `module:<id>`,
`artifact:<id>` (declared artifacts, below) -- owns its identity:

- **version** is semver `<base>.<build>`. `base` is the major.minor
  feature epoch, declared per component in
  `deploy/component-versions.json` and bumped by a human only when a
  new epoch ships -- never per build.
- **build** is the component's own counter: the count of commits
  touching that component's declared input paths (tests/docs
  excluded), computed in ci by `deploy/component_versions.py` over
  full history (checkout `fetch-depth: 0`). no stored counter, no
  manual bump: the number moves only when the artifact's own inputs
  change, and is reproducible from git alone. inputs may overlap --
  shared core/contracts count for every artifact that ships them.
  legacy pre-extraction paths stay in a module's input set so its
  history survives the move (`wpf/Pet` counts for la.pet).
- **stamp** (assembly informational version / daemon ldflags /
  module.json `version`) is `<semver>+build.<build>.<input-sha7>`,
  where input-sha is the newest commit touching the inputs, not
  HEAD: an unchanged artifact keeps a stable identity across
  snapshots instead of inheriting the deck's number. the shell stamp
  alone appends `.snapshot.<n>` so the updater can gate feed
  freshness; it is background, never displayed as the shell's
  version.
- **history** per artifact: `history_url` (path-filtered commit log)
  + `history_paths` (the input set) ride every manifest component
  entry; module.json carries `build` + `history_url` too, so
  options/diagnostics can point at the running generation's own
  history. locally: `git log --oneline -- <inputs>`.
- **the global build is only the feed snapshot id.** top-level
  manifest `build` (v1 compat name) + `snapshot` (honest name) +
  `version`  `0.0.0+snapshot.<n>.<sha>` name the snapshot, never a
  component. ui, diagnostics, and manifest display show per-artifact
  versions (`shell 0.1.207 (build 207)`, `la.pet v0.3.9 (build 9)`);
  snapshot appears only where feed freshness itself is the subject
  (update available / staged updater dirs / mirror filenames, which
  are addressing, not identity). pre-scheme stamps
  (`0.1.0+build.<snapshot>.<sha>`) still parse, with freshness =
  that build number, so old installs update exactly once into the
  scheme.
- patch never resets on an epoch bump: it is the lifetime
  input-commit count, so versions stay monotonic across minors
  (`0.3.9` -> `0.4.10`, never `0.4.0` with a smaller patch than a
  shipped build).

where the numbers started: daemon and shell carry the deck's
original 0.1 lineage (`daemon 0.1.70`, `shell 0.1.205` at scheme
adoption, counting commits touching `go/` and `wpf/` excluding
tests). la.pet is `0.3.<count>`: minor 3 counts its shipped
feature epochs, and extraction into `modules/la.pet` was
packaging, not an epoch. every other module starts at base 0.1,
its first epoch as its own artifact, with the build count
including its pre-extraction paths and the contracts. new modules
default to `0.1.<count>` until an epoch is declared in the
config.

each module's bundled fallback rides the shell publish (the dll
under `modules/<id>/` plus a hash-verified module.json), and a
module-only change publishes that module's channel snapshot-free.
a contracts or core change publishes a snapshot with the shell
and all modules, as always. the contract version each module
first shipped against:

| module | contract | module | contract |
|---|---|---|---|
| la.irc | v4 | la.cast | v10 |
| la.approvals | v5 | la.screenshots | v11 |
| la.palette | v6 | la.search | v12 |
| la.prompt | v7 | la.themes | v13 |
| la.options | v8 | la.toasts | v14 |
| la.library | v9 | | |

surfaces: ci stamps shell/module assemblies
(`AssemblyInformationalVersion`; the shell csproj strips its version
globals from the la.pet project reference and passes `LaPet*`
properties, so the bundled module cannot inherit the shell stamp --
that inheritance is how la.pet got deck numbers), daemon via
`-ldflags -X .../daemon.Version`, `PetModule.Version` reads its own
assembly stamp. options module list shows
`id v<semver> (build <n>) gen ...` + history url; diagnostics
carries `daemon.version/build/history_url`,
`shell.version/component_build/snapshot`, and per-module
`version/build/history_url`. module-only staged dirs + pending
markers are named by the module's own build (`la.pet.staged-9`),
snapshot recorded as background.

## manifest v2 (version.json)

the rolling `edge` release still publishes one `version.json`. v2
adds fields beside the v1 whole-zip fields; nothing v1 changes
shape, so pre-v2 updaters keep working untouched (they read
`build`/`zip_url`/ `zip_urls`/`zip_sha256`/`zip_size` and ignore the
rest).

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

- component ids: `daemon`, `shell`, `module:<id>` where `<id>` is
  the module id (`la.pet`). kind is `daemon` | `shell` | `module`.
  future components add ids, never rename existing ones.
- `artifact_urls` is github-first, mirror fallback -- the same
  contract as `zip_urls`. mirror filenames are build-specific
  (`casu-deck-<component>-<build>.zip`,
  `casu-deck-module-<id>-<build>.zip`) so an unsynced build 404s
  plainly instead of serving the wrong artifact; github asset
  names are stable (`casu-deck-daemon.zip`, `casu-deck-shell.zip`,
  `casu-deck-module-<id>.zip`).
- `files[].path` is install-relative, forward slashes, canonical
  `modules/<id>/...` for modules. `files[].artifact_path` is the
  path inside the component artifact zip (module-relative for
  modules, equal to `path` for daemon/shell). per-file `sha256` is
  the hash-diff input; `artifact_sha256` gates the download.
- the manifest is remote input: the client refuses entries with
  traversal/absolute/drive paths, missing or malformed hashes,
  non-http(s) urls, duplicate ids, or updater-protected files (live
  ini, logs, `.bak`) -- per entry, with the reason logged. a refused
  daemon/shell entry (or a missing one) makes the manifest
  incomplete and the client falls back to the v1 whole-zip path
  rather than trusting a partial manifest; a refused module skips
  only that module.
- component `version`/`build` are the component's own (per-artifact
  versioning above), `history_url`/ `history_paths` its own build
  history; a non-http(s) history url refuses the entry like any
  other remote input. top-level `build`/`snapshot` name the feed
  snapshot only. hash-current is the truth for "already updated" (a
  docs-only snapshot newer than the shell resolves to nothing-to-do
  by hash).

## ci (build-wpf.yml)

- version computation first (`deploy/component_versions.py` + its
  unit tests, full-history checkout): per-component
  version/build/history written to `component-versions.out.json`,
  logged, and stamped into shell/module assemblies + daemon ldflags
  + manifest entries. packaging verifies module.json version/build
  against the computed stamp.
- module discovery, not a hardcoded list: every
  `modules/<id>/*.csproj` publishes
  (`dotnet publish -r win-x64 --self-contained false`, informational
  version = the module's own stamp) to `dist-modules/<id>/`, joins
  the whole zip under `modules/<id>/` (v1 installs receive modules
  too), and ships as `casu-deck-module-<id>.zip`. no `modules/` tree
  = the step logs that plainly and the manifest ships daemon and
  shell only. a new `modules/<id>/*.csproj` joins the feed with no
  ci change.
- daemon artifact = `casu-daemon.exe`; shell artifact =
  `casu-deck.exe` bootstrapper + `casu-deck-shell.exe` +
  `laplaya-wpf.exe` forwarder stub.

### framework-dependent shell + bootstrapper

the shell uses the .NET runtime as a dependency: find it on the
machine, and if it is not there, install it locally beside the
exe. publishing self-contained put ~60mb of runtime inside every
~68mb shell download, many snapshots a day, over metered mirror
egress and slow wifi. now:

- `casu-deck-shell.exe` publishes framework-dependent single-file
  (`--self-contained false`): app dlls only, needs
  Microsoft.WindowsDesktop.App 8.x. ci guards the size (<30mb;
  creeping back toward 68mb fails the job).
- `casu-deck.exe` is a tiny go bootstrapper (`go/cmd/bootstrapper`,
  gui subsystem) owning the name every launch path already uses (run
  key, watchdog, shortcuts, staged updater, shell handoff). it finds
  a runtime in order: `DOTNET_ROOT`, the local install beside the
  exe (`dotnet\`), then system /per-user roots; none found, it
  downloads the pinned official base runtime + windowsdesktop
  runtime zips from microsoft (~70mb total, sha512-verified against
  the release-metadata hashes pinned in source; the windowsdesktop
  zip alone is only `shared/Microsoft.WindowsDesktop.App`, not a
  root), extracts both into one tree locally beside the exe (no
  admin), and launches the shell with `DOTNET_ROOT` set. one time;
  every shell update after is app-only. it waits and exits with the
  shell's code -- the overlap handoff and staged updater watch that
  pid for "new shell died instantly".
- failure is named: `casu-deck-bootstrapper.log` beside the exe + a
  message box. no silent no-launch.
- identity seams that had to move: heartbeat `exe_path` is the shell
  (pid identity); the daemon watchdog accepts `casu-deck-shell.exe`,
  kills a hung shell by same-dir + shell-name, and relaunches
  through the bootstrapper. run key + restart relauncher name the
  bootstrapper (`AppIdentity.LauncherPath`), so the runtime check
  runs at login / restart, not just manual launch. crash-dump
  patterns cover the new name. selective ci + version inputs treat
  `go/cmd/bootstrapper/**` and `go/cmd/alias/**` as shell inputs,
  not daemon.
- transition: the first framework-dependent snapshot rides the
  normal update path -- the staged bootstrapper ensures the runtime
  before forwarding `--apply-update` to the staged shell, and the
  in-place handoff spawns the installed bootstrapper. rollback
  `.bak` set includes all three shell files; a rolled-back
  self-contained shell ignores the local `dotnet\` dir harmlessly.
- named gaps: runtime pin bumps are deliberate commits (no
  auto-servicing); net8.0 itself is the next decision (a framework
  epoch move touches every module); bootstrapper download progress
  is log-only, with no progress window yet.
- publish verification covers every asset (whole zip, alias zip,
  component zips, version.json): uploaded size + digest must match
  local or the job fails. a truncated download fails the publish,
  for every component, not just the whole zip.
- `modules/**` joins the workflow path triggers.

### selective per-component builds

build only the component that changed, download only that. the
monorepo answer is path-filtered ci, not subrepos: contracts
changes stay atomic across shell and modules, there is one feed
manifest, and cross-module refactors stay one commit.
`deploy/select_components.py` maps changed paths to components over
an explicit dependency graph: daemon <- `go/**` (tests excluded,
shell stubs excepted), shell <- `wpf/**` (tests excluded) +
`go/cmd/bootstrapper/**` + `go/cmd/alias/**`, module:<id> <-
`modules/<id>/**` + shared `wpf/CasuDeck.Contracts/**` +
`wpf/Laplaya.Core/**` (contracts/core rebuild shell and every
module); versioning/packaging/workflow changes and unknown paths
build everything (fail safe); docs/readme/ini repack the whole zip
only. unit tests: `deploy/test_select_components.py`, run in ci.

unselected components carry from the previous edge release: manifest
+ artifact zips downloaded and sha256/size-verified against the
previous manifest before anything builds; any carry failure falls
back to building everything -- a merged manifest is never published
from unverified carry. carried artifacts reuse the previous zip
byte-for-byte and their manifest entries verbatim (mirror url
snapshot name aside), so file hashes and artifact hashes stay stable
and clients hash-diff them as current.

the whole zip is always repacked from built + carried files
(packaging, not building) so v1 updaters stay coherent; snapshot
still bumps per publish, and a carried shell keeps its older
`.snapshot.<n>` stamp -- freshness is the manifest snapshot,
identity is the component version, hash-current is the truth. a
module-only publish is downloadable/swappable through the
module.update path (and hub_update plan) with no shell/daemon
download.

pr and plain workflow_dispatch build everything; dispatch with
`simulate_paths` is a dry run (selection + carry verification,
nothing builds or publishes) for evidence without a fake commit.
remaining whole-build cases: contracts/core changes (shell + all
modules), versioning/workflow changes, unknown paths,
missing/unverifiable previous release, pr/dispatch validation.

## declared artifacts

updates should pull any arbitrary artifact from ci, not only the
tiers that happen to have a hardcoded build step (oz jan 1 2027).
a declared artifact is registered by one entry in
`deploy/component-versions.json` -- the same file daemon/shell/
modules declare in, so versioning, selection, and building read one
declaration and cannot drift apart. no workflow edit, no client
edit: the workflow and the client are generic over declarations
(the first instance, `artifact:deck-auth`, appears by name only in
its declaration and its source).

the declaration:

```json
"artifact:<id>": {
  "base": "0.1",
  "inputs": ["go/cmd/<id>", "go/internal/<shared>"],
  "excludes": ["go/cmd/<id>/**/*_test.go"],
  "history_path": "go/cmd/<id>",
  "build": {
    "argv": ["go", "build", "-trimpath", "-ldflags", "-s -w",
             "-o", "{staging}/<id>.exe", "./cmd/<id>"],
    "cwd": "go",
    "env": {"CGO_ENABLED": "0", "GOOS": "windows",
            "GOARCH": "amd64"}
  },
  "outputs": [{"src": "<id>.exe", "dest": "<id>.exe"}],
  "restart": "none"
}
```

- `base`/`inputs`/`excludes`/`history_path` mean exactly what they
  mean for every component: own semver + input-commit build counter
  (`deploy/component_versions.py`). artifact inputs are excluded
  from the daemon/shell counters, so an artifact-only commit moves
  only the artifact's counter.
- `build.argv` is an argv list, never a shell string; `cwd`/`env`
  ride along. `{staging}` in an argv token expands to the
  artifact's staging dir (`dist-artifacts/<id>/`); outputs are read
  from there. `deploy/build_artifacts.py` is the generic
  build/package helper (python because it joins the existing deploy
  tooling; each artifact builds with its declared argv).
- `outputs[].dest` is the install-relative path the artifact owns.
  dests must be safe relative paths, never inside `modules/`, never
  a shell/daemon exe name, and unique across artifacts -- refused
  at declaration load (`deploy/artifact_decls.py`) and again by the
  client's manifest validation, because the manifest is remote
  input.
- `restart` is `none` (default: plain verified file swap, no shell
  handoff, no daemon reload), `shell`, or `daemon` (that tier
  restarts after the swap even if its own files did not move).

how it flows, all generic:

- **selection**: artifact inputs own their paths -- precedence over
  the daemon `go/**` and shell `wpf/**` generic rules, so a shared
  input like `go/internal/authclient` rebuilds only its artifact,
  not the daemon. explicit module/shared-dep rules still fire
  additionally. versioning/packaging/workflow changes build
  everything, artifacts included.
- **snapshot publish**: the artifact is a manifest v2 component
  (`kind: "artifact"`, `id: "artifact:<id>"`, `restart`, artifact
  zip `casu-deck-artifact-<id>.zip` with zip entries = dests,
  per-file sha256). its dests also ride the whole zip, so v1
  installs get the files too. unselected artifacts carry from the
  previous edge release hash-verified, channel-ahead entry winning,
  exactly like modules.
- **channel publish**: a build set of only modules/artifacts is
  `component-channel` (the generalized module-channel): each
  changed artifact publishes `artifact-<id>.json` + its zip to its
  own rolling release `artifact-<id>`, snapshot untouched. the
  snapshot manifest carries `artifact_channels` pointers beside
  `module_channels`; a previous snapshot without pointers for a
  kind in the build set falls back to a snapshot publish that
  bootstraps them.
- **client**: validation accepts `kind: "artifact"` with the tier
  rules above (plus updater-protected names refused); the planner
  hash-diffs it like any component; scoped apply generalizes to
  component ids (`artifact:<id>` pulls only that artifact, artifact
  + file hashes verified before any swap; module scope keeps
  working as before). a refused artifact entry skips that artifact
  only -- manifest-incomplete still means daemon/shell, unchanged.
  `hub_update` (unscoped) applies changed artifacts with the rest
  of the plan.

first instance: `artifact:deck-auth` -- the unified-auth pair cmd
(`go/cmd/deck-auth` + `go/internal/authclient`), windows amd64
console build (the pair flow is interactive; no `windowsgui`),
dest `deck-auth.exe` beside the shell, `restart: "none"`. grant
placement/pairing is a separate lane; this slice only makes the
binary arrive and stay current.

## module channels

update scoping: a module update never drags a shell download.
surfaces (tray/palette check, options) walk scoped steps -- module
channel first (`moduleOnly` plan), shell snapshot as its own
explicit prompt/step after; declining or failing one never runs the
other. mcp `module.update` was already scoped; `hub_update` remains
the explicit all-tiers action. inside `module.update`, a pull can
scope further to named modules only (per-module component-scoped
pull, dec 28 2026): `modules: ["la.pet"]` applies exactly those
module components -- other changed modules, daemon, and shell stay
put and are named in the result detail as not applied. no `modules`
list means all modules, as before.

selective builds alone still regenerated a whole snapshot per
publish: edge release recreated, whole zip repacked, snapshot
number bumped — even for a 39kb pet change. module channels
remove that:

- **publish mode** is decided by selection
  (`deploy/select_components.py`): build set non-empty and all
  `module:*`/`artifact:*` -> `component-channel` (named
  `module-channel` before declared artifacts generalized it);
  anything touching daemon/shell,
  repack-only docs, unknown paths, pr/dispatch -> `snapshot` as
  before. docs changed alongside a module ride the next snapshot
  (the whole zip's docs copy lags, named).
- **channel manifest** per module: `module-<id>.json` in its own
  rolling github release `module-<id>`, mirrored at
  `up.casuconsulto.click/deck/module-<id>.json`. shape:
  `{channel_version: 1, module_id, base_snapshot, sha, published_at,
  component: {...}}` where `component` is the exact manifest-v2
  component entry (own version/build/history, artifact urls
  github-first, mirror fallback -- mirror filename carries the
  module's own build, `casu-deck-module-<id>-<build>.zip` --
  per-file hashes). `base_snapshot` is background, never a freshness
  gate.
- **snapshot manifest** gains `module_channels` pointers
  (`{id, urls: [mirror, github]}` per module dir) on the next
  snapshot publish; that publish is the bootstrap. a module-only ci
  run whose previous snapshot lacks pointers (or has no previous
  snapshot) falls back to a full snapshot publish instead of
  publishing an undiscoverable channel.
- **client merge** (`ModuleChannelFeed` core +
  `UpdateService.MergeModuleChannelsAsync`): check fetches each
  channel (github first, mirror fallback), validates the component
  through the same v2 rules (tier ownership, safe paths, hashes),
  and merges it over the snapshot entry only when the module's own
  build is strictly newer -- a stale channel never downgrades.
  fetch/parse failure leaves the snapshot entry standing, logged.
  availability for tray/options is hash-based (channel ahead of
  snapshot but already installed is not an update; no prompt loop,
  no restart wording). hub_update/module.update apply the merged
  plan exactly as before; module-only channel updates swap the
  module generation only.
- **compatibility**: pre-channel clients ignore `module_channels`
  and keep reading the snapshot entry (module lags until the next
  snapshot -- the old behavior, not a break). v1 whole-zip path
  unchanged. the next snapshot publish is channel-aware on carry: a
  carried module whose channel is ahead carries the channel entry +
  artifact (hash-verified), so the whole zip never regresses a
  channel-published module.
- **mirror sync** (`deploy/deck-edge-sync.sh`): channels sync every
  run, even when the snapshot is unchanged -- artifact verified
  first, channel json flips last; failure leaves the mirror channel
  standing and the snapshot pointers' github url covers clients.
- **proof shape**: module-only commit -> ci log
  `publish_mode=component-channel`, channel release build
  increments, edge `version.json` build unchanged.

the remaining snapshot bumps are the real ones: daemon, shell,
contracts/core (shell plus modules), workflow/versioning, and
docs-only repack. every extracted module automatically gets its
own channel, version, and snapshot-free publishes; the boundary
rule that decides what is a module is in
[hot-swap.md](hot-swap.md).

## external modules (own repo, own channel)

la.logos is the first module that lives in its own repo
(`casuconsulto/la-logos`: go brain + wpf module) instead of
`modules/<id>` here. the rule: **external repo plus its own
channel publish, not monorepo.** the client already merges a channel
component absent from the snapshot (`ModuleChannelFeed.Merge` adds
it), pointers are generic urls, and the artifact is just a zip of
files with hashes -- nothing in the feed requires the module source
to live here. monorepo would force deck ci to build another repo's
go brain at a pinned rev and couple its release cadence to snapshot
publishes, for no client-side gain.

shape:

- registry: `deploy/external-modules.json` in this repo lists
  external modules + channel urls. snapshot publishes append their
  `module_channels` pointers beside the in-repo modules. that
  pointer is the whole deck-side enrollment.
- publish (external repo ci): rolling release `module-<id>` with
  `module-<id>.json` (channel manifest, same shape) + artifact zip
  `casu-deck-module-<id>-<build>.zip`. artifact contents for
  la.logos: `CasuDeck.LaLogos.dll`, private deps, `logos-brain.exe`
  (declared sidecar), `module.json` (contract 16, `dependencies`
  with the brain sha256). per-file hashes in the component entry
  cover dll and brain alike; the host re-verifies the sidecar hash
  before every start. model/python are settings
  (`{ini:logos.model_dir}` arg placeholders), never artifact
  contents.
- mirror sync reads the pointer's github fallback url instead of
  assuming the casu-deck repo, so external channels mirror to
  `up.casuconsulto.click/deck/` like in-repo ones. failure leaves
  the mirror standing.
- contracts distribution: external modules compile against a
  vendored compile-only reference subset (`Private=false`, never
  ships; host assembly is truth, identity pinned). the subset is a
  drift risk by construction -- la.logos vendored 210 lines against
  a ~2700-line contracts file and was already stale at contract 16
  -- so the external repo's ci must carry a drift gate: contract
  version it declares must exist in the deck release it targets, and
  every member it uses must be in the subset it vendored from that
  release. a nuget package is the upgrade path if a second external
  module appears; one consumer does not justify package
  infrastructure yet.

## client apply (shell)

decision logic is pure core
(`wpf/Laplaya.Core/Hub/UpdateComponents.cs`:
`ComponentManifest.Parse/Validate`,
`UpdatePlanner.Plan/VerifyArtifact/VerifyStaged`,
`PendingModuleSwap`); io is `wpf/Services/Hub/UpdateService.cs`
(`TryComponentApplyAsync`). config: `[hub] update_component_feed`
(default true, env `LAPLAYA_UPDATE_COMPONENT_FEED`; false forces
whole-zip), `[hub] modules_dir` (default `modules` beside the exe,
env `LAPLAYA_MODULES_DIR`; remaps the canonical `modules/<id>/...`
tree), feed url stays `[hub] update_url` -- no feed url is hardcoded
in the client beyond the existing config defaults, and component
urls come from the manifest.

flow on apply (hub_update, tray, options, scoped module pull --
same path; a scoped pull's plan holds only its named modules):

1. hash installed files for every manifest entry (daemon resolves
   against the configured daemon target; modules under
   `modules_dir`). plan = only components whose file hashes differ
   or are missing. plan line logs + rides the result detail
   (`plan[daemon=current, shell=current, module:la.pet=changed]
   module-only`).
2. nothing changed -> already-current-by-hash result, no download,
   no restart, shell stays. (hub/module actions reach apply on a v2
   feed even when the build number is not newer; tray/options check
   stays build-gated.)
3. download every changed component artifact before applying any:
   github first, mirror fallback, Range resume, fresh-url re-resolve
   per attempt (the whole-zip download discipline). artifact size +
   sha256 verify, extract, per-file staged hash verify. any mismatch
   refuses the whole apply, nothing changed, refusal logged +
   returned.
4. apply only the changed tiers:
   - daemon changed -> swap daemon files (rename-aside when locked,
     `.bak` set kept), `__holder-reload` brain generation swap.
     daemon unchanged -> **no brain reload, no generation bump.**
   - shell changed -> swap shell files, overlap shell handoff (slice
     5 shape). shell unchanged -> **no shell handoff, this shell
     keeps running.**
   - module changed -> stage the verified tree to
     `<modules_dir>/<id>.staged-<module-build>/`, then the module
     swap trigger only (below).
   - only a daemon (brain-reload) selective swap requires the holder
     split live (`UpdateHandoff.DecideComponentApply`); without it,
     a daemon change falls back to the v1 whole-zip restart path.
     shell-only (daemon untouched, modules may ride along) and
     module-only never need the split and never fall back to the
     path that stops the daemon: apply restarts the shell only
     (overlap handoff; `hub.restart-shell` finishes a failed
     handoff, daemon untouched).
   - the applying-report contract is unchanged for daemon/shell
     tiers (`beforeRestart` reports hub-action-done phase=applying
     before the swap); module-only and hash-current report a final
     result with the plan detail, which is also the audit detail
     daemon-side.

### module swap trigger + pending marker

`UpdateService.ModuleSwapTrigger` is the host seam:
`(moduleId, stagedDir) -> swapped`, wired by shell composition to
the tier 2 module host: swap runs on the ui thread via
`ModuleHost.ReloadFrom`, then the staged tree promotes into
`<modules_dir>/<id>` and the staged dir + any marker are cleared.
generations load from a private copy, so neither tree is file-locked
by the running generation. if the swap refuses/fails (or modules are
disabled), the changed module stages beside the install plus a
marker `<modules_dir>/<id>.pending.json`:

```json
{"module_id": "la.pet", "build": 9, "snapshot": 273,
 "version": "0.3.9+build.9.abc1234",
 "staged_dir": "la.pet.staged-9",
 "artifact_sha256": "<hex>",
 "staged_at": "2026-12-19T20:00:00Z"}
```

`staged_dir` is a dir name under the modules dir, never an absolute
path (the install can move). the result detail names the refusal
explicitly; nothing pretends the module swapped. the host wires the
trigger (live swap, marker never written on success) and consumes
pending markers at startup -- both shapes are this contract, both
built.

## approval: module.update class

daemon-side (`go/internal/daemon/policy.go`, `dialogue.go`): `__hub`
action `module-update` -> held command `hub-module-update`,
daemon-assigned classes `module.update`, `module` -- deliberately
not under `hub.lifecycle`, so it inherits neither the lifecycle veto
default nor the card-bus standing auto-yes. default policy is
**ask** (hot-swap principle: module-install class stays ask, never
standing-answer by default);
`[approval] policy.module.update=veto:<secs>` (or `policy.module=`)
is your explicit move, resolved through the existing policy
machinery, invalid values fail closed to ask.

presentation floor is toast (module prefix). approval queues the
`module-update` hub action for the shell, which applies with the
plan restricted to module components -- `module.update` never
authorizes a daemon/shell swap; if those tiers also changed, the
result detail says so and `hub_update` owns them. audit: card +
executed/failed events carry class, policy, and the shell's plan
detail.

per-module scope rides the same contract:
`__hub {"action":"module-update","modules":["la.pet","la.irc"],"reason":...}`
applies exactly the named modules. the daemon validates the list
before any card parks -- an array of 1-32 ids, each
`^[a-z0-9][a-z0-9._-]*$` and at most 64 chars, deduped -- and
refuses a malformed scope by name; `modules` on any other hub
action refuses too, never ignored. the card names the scope
(`modules: la.pet, la.irc only`, or `modules: all modules` when
unscoped), card identity keeps the scope (a different module set
is a different card; the same set reordered coalesces), and the
scope rides `hub_actions` in status plus pending-card persistence,
so a brain swap cannot widen it. shell-side, the plan holds only
the named module components; a requested module the feed does not
carry fails the pull by name with nothing downloaded or changed,
and the result detail names the scope plus any other changed
modules/tiers left unapplied. the casu-mcp `module_update` tool
surface is landing in the casu-mcp lane; its contract is to post
this same `__hub` module-update action, with `modules` when the
caller names a scope.

local tray/options update remains user-initiated and ungated, as
today.

## mirror sync

`up.casuconsulto.click/deck/` is served from the box; a box cron
pulls the github edge release (`deploy/deck-edge-sync.sh` in this
repo is the canonical script). the deployed script predates
components: it syncs `casu-deck-<build>.zip` + `version.json` only,
so component mirror urls 404 until the updated script (component
artifacts + per-component verify + prune) is deployed box-side.

that deploy is outside this repo and still owed. in the interim,
component downloads fall back to the github urls in the manifest,
the same as an unsynced whole zip. the sync script rewrites only
`zip_url`/`zip_urls` in the mirrored `version.json`; component
entries pass through verbatim because ci already writes
github-first urls.

the repo script backfills: its early exit requires every
component mirror artifact present, so a zip-synced but
component-failed build retries components on the next run instead
of declaring itself done.

## fallbacks

- v1 feed, component feed disabled, incomplete manifest, or
  daemon/shell change without a live holder split -> whole-zip path
  exactly as before (in-place handoff when eligible, staged-updater
  restart otherwise). the whole zip never goes away.
- hash mismatch anywhere -> refuse all, apply nothing.
- scoped pull naming a module the feed does not carry -> refuse
  by name, download nothing, change nothing; the rest of the
  scope does not apply piecemeal.
- partial swap failure mid-apply -> `.bak` rollback set kept, result
  names the tier and the restart-to-finish move; no silent
  half-state.
- module host absent -> staged + marker + named gap.

## tests

core `ComponentVersionTests`: stamp parse/display,
snapshot-is-not-shell-build, legacy freshness;
`UpdateComponentTests`: manifest v1/v2 parse, per-artifact
version/build/history fields, non-http history refusal,
malformed/traversal/protected refusal, hash-diff plan all tier
combinations (none/daemon/shell/module/daemon+module/all),
module-only restriction, per-module scoped plan (only the named
modules, missing module named, all-missing plans nothing),
manifest-incomplete rules, artifact +
staged hash mismatch refusal, modules-dir remap, pending marker
round-trip, hub-action parse incl. modules scope +
malformed-scope refusal. daemon `policy_test`: module.update
default ask, hub.lifecycle cannot ungate it, explicit veto config,
bus standing-answer absence + translation, presentation floor, hub
action queueing, scoped pull card/queue/identity, scope
validation refusals; `cards_persist_test`: scope survives brain
swap, invalid persisted scope drops.

checking on hardware: options and diagnostics show shell, daemon,
and la.pet at their own versions, not the snapshot; a docs-only
snapshot resolves to hash-current nothing-to-do; a daemon-only
change bumps the brain generation with the shell pid unchanged; a
shell-only change does the overlap handoff with the generation
unchanged; a module-only change swaps the module with music and
windows untouched.

the app-bar subtitle during an update is a concise human line
only ("already up to date", "applying update…", download
current/total) and auto-clears in seconds. the full plan detail
stays in the toast, the log, and the hub report — a wall of plan
text under now-playing reads as an update failure even when the
update worked.
