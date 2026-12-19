# casu-deck per-module shipping feed + hash-diff update apply

status: built dec 19 2026 (manifest v2 in ci, hash-diff
plan + selective apply in shell, module.update approval
class in daemon). module artifacts activate when the
module extraction lane lands `modules/<id>/*.csproj`
projects -- ci discovery is conditional and says so in
the log; until then the manifest ships daemon+shell
only. module swap trigger is a seam
(`UpdateService.ModuleSwapTrigger`) awaiting the module
host lane; until wired, changed modules stage with a
pending-swap marker (named gap, below). box mirror sync
for component assets is owed box-side (below); github
fallback covers the interim. device proof owed.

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

## manifest v2 (version.json)

the rolling `edge` release still publishes one
`version.json`. v2 adds fields beside the v1 whole-zip
fields; nothing v1 changes shape, so pre-v2 updaters
keep working untouched (they read `build`/`zip_url`/
`zip_urls`/`zip_sha256`/`zip_size` and ignore the rest).

```json
{
  "build": 213,
  "version": "0.1.0+build.213.abc1234",
  "sha": "abc1234",
  "zip_url": "https://up.casuconsulto.click/deck/casu-deck-213.zip",
  "zip_urls": ["<mirror>", "<github casu-deck.zip>"],
  "zip_sha256": "<whole-zip sha256>",
  "zip_size": 12345678,
  "manifest_version": 2,
  "components": [
    {
      "id": "daemon",
      "kind": "daemon",
      "version": "0.1.0+build.213.abc1234",
      "build": 213,
      "artifact_name": "casu-deck-daemon.zip",
      "artifact_urls": [
        "https://up.casuconsulto.click/deck/casu-deck-daemon-213.zip",
        "https://github.com/ozmos343/laplaya-remote/releases/download/edge/casu-deck-daemon.zip"
      ],
      "artifact_sha256": "<artifact zip sha256>",
      "artifact_size": 123456,
      "files": [
        {"path": "laplaya.exe",
         "artifact_path": "laplaya.exe",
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
- `artifact_urls` is mirror-first, github fallback --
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
- component `version`/`build` track the edge build that
  published them. build identity on device stays the
  shell's embedded build; hash-current is the truth for
  "already updated" (a docs-only build newer than the
  shell resolves to nothing-to-do by hash).

## ci (build-wpf.yml)

- module discovery, not a hardcoded list: every
  `modules/<id>/*.csproj` publishes
  (`dotnet publish -r win-x64 --self-contained false`,
  informational version stamped like the shell) to
  `dist-modules/<id>/`, joins the whole zip under
  `modules/<id>/` (v1 installs receive modules too),
  and ships as `casu-deck-module-<id>.zip`. no
  `modules/` tree = step logs that honestly and the
  manifest ships daemon+shell only. **this is the
  activation point for the extraction lane: land
  `modules/la.pet/*.csproj` and the next edge build
  carries `module:la.pet` with no ci change.**
- daemon artifact = `laplaya.exe`; shell artifact =
  `casu-deck.exe` + `laplaya-wpf.exe` forwarder stub.
- publish verification covers every asset (whole zip,
  alias zip, component zips, version.json): uploaded
  size + digest must match local or the job fails --
  the builds 114/115 truncated-download gate, extended
  to components.
- `modules/**` joins the workflow path triggers.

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
   applying any: mirror first, github fallback, Range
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
     `<modules_dir>/<id>.staged-<build>/`, then the
     module swap trigger only (below).
   - daemon/shell selective swap requires the holder
     split live (`UpdateHandoff.Decide`, same gate as
     slice 4); without it, a daemon/shell change falls
     back to the v1 whole-zip restart path. module-only
     never needs the split.
   - the applying-report contract is unchanged for
     daemon/shell tiers (`beforeRestart` reports
     hub-action-done phase=applying before the swap);
     module-only and hash-current report a final result
     with the plan detail, which is also the audit
     detail daemon-side.

### module swap trigger + pending-host gap

`UpdateService.ModuleSwapTrigger` is the host seam:
`(moduleId, stagedDir) -> swapped`, wired by shell
composition when the collectible-ALC module host lands.
until then it is null and a changed module stages beside
the install plus a marker
`<modules_dir>/<id>.pending.json`:

```json
{"module_id": "la.pet", "build": 213,
 "version": "0.1.0+build.213.abc1234",
 "staged_dir": "la.pet.staged-213",
 "artifact_sha256": "<hex>",
 "staged_at": "2026-12-19T20:00:00Z"}
```

`staged_dir` is a dir name under the modules dir, never
an absolute path (the install can move). the result
detail names the pending-host gap explicitly; nothing
pretends the module swapped. when the host lands it
either wires the trigger (live swap, marker never
written on success) or consumes pending markers at
startup -- both shapes are this contract.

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
verbatim because ci already writes mirror-first urls.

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

core `UpdateComponentTests`: manifest v1/v2 parse,
malformed/traversal/protected refusal, hash-diff plan
all tier combinations (none/daemon/shell/module/
daemon+module/all), module-only restriction,
manifest-incomplete rules, artifact + staged hash
mismatch refusal, modules-dir remap, pending marker
round-trip, hub-action parse. daemon `policy_test`:
module.update default ask, hub.lifecycle cannot ungate
it, explicit veto config, bus standing-answer absence +
translation, presentation floor, hub action queueing.

device proof owed (lenovo): docs-only build ->
hash-current nothing-to-do; daemon-only change ->
brain generation bumps, shell pid unchanged; shell-only
-> overlap handoff, generation unchanged; module-only
(once la.pet extraction lands) -> staged + marker, or
host swap once wired, music/windows untouched.
