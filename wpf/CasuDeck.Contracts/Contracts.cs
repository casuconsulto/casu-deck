using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace CasuDeck.Contracts
{
    // casu-deck hot-swap tier 2 contracts (docs/hot-swap.md,
    // oz go dec 19 2026). this assembly lives in the default
    // load context forever; a module generation lives in a
    // collectible context and may only touch the shell
    // through these types (+ Laplaya.Core pure logic).
    // anything module-typed that leaks into shell statics,
    // event handlers, or dispatcher queues pins the old
    // generation -- the host therefore only ever holds
    // these interfaces, drops them at drain, and verifies
    // unload by weak reference.
    //
    // compatibility is a plain integer contract version,
    // checked twice (manifest, then the constructed
    // module) with an honest refusal naming both numbers.
    // bump Current only for breaking shape changes; the
    // host accepts [MinSupported, Current].
    // v2 (oz dec 19 2026): host subscriptions --
    // SubscribeAudio (audio reactivity) +
    // SubscribeKeycaps/CeremonyActive (keyboard
    // transform). additive for the shell, but a v2
    // module calling them on a v1 shell would die with
    // a missing method mid-activation, so the manifest
    // gate refuses it by name instead and the last-good
    // generation keeps running until the shell updates.
    // v1 modules still load: MinSupported stays 1.
    // v3 (oz dec 20 2026 "extract"): la.keys
    // headless module -- host lends the bar window
    // handle, the resolved bind table, hotkey dispatch,
    // and a registration report sink. a v3 module on a
    // v2 shell is refused by name at the manifest gate;
    // last-good keeps the chords until the shell updates.
    // v1/v2 modules still load.
    // v4 (oz dec 20 2026 continue extractions):
    // la.irc windowed module -- host lends the
    // resolved bouncer/editor config snapshot,
    // toast + panel-opened notification sink,
    // share-image upload, passkey login, vim shell,
    // window pin chrome, text-selection mechanics,
    // and foreground bring-to-front. a v4 module on
    // a v3 shell is refused by name at the manifest
    // gate; last-good (or the bundled artifact on a
    // v4 shell) keeps irc until the shell updates.
    // v1/v2/v3 modules still load: MinSupported
    // stays 1, deliberately -- older generations
    // are last-good candidates, not compat debt.
    // v5 (oz dec 20 2026 continue extractions):
    // la.approvals windowed module -- host lends
    // the daemon pending-dialogue feed, daemon
    // verb send/query, tray/bar badge, approval
    // toast sink (route-routed clicks, so toasts
    // survive a generation swap without pinning
    // it), fullscreen probe, bind display, window
    // drag + shortcut tooltips, read-only text +
    // dialogue field controls, and the proposal
    // passkey signing seam (fetch canonical ->
    // render -> sign only on hash match; secrets
    // never cross, snapshot, or log). a v5 module
    // on a v4 shell is refused by name at the
    // manifest gate; last-good/bundled holds
    // approvals until the shell updates.
    // MinSupported stays 1.
    // v6 (oz dec 20 2026 continue extractions):
    // la.palette windowed module -- host lends
    // the one composed command registry snapshot
    // (shell code + manifest + every loaded
    // module, theme commands and pet.preview
    // included; core search logic shared, no
    // module registry copy), command dispatch,
    // the resolved bind table + rebind
    // persistence, keybinds-module capture
    // suspend/resume, pet preview entries,
    // transient focus, and pin intent. a v6
    // module on a v5 shell is refused by name
    // at the manifest gate; last-good/bundled
    // holds the palette until the shell updates.
    // MinSupported stays 1.
    // v7 (oz dec 20 2026 continue extractions):
    // la.prompt windowed module -- host lends
    // the resolved prompt/editor config snapshot
    // (no token/onboarding secret ever crosses),
    // the prompt manifest slot snapshot + change
    // subscription (manifest file watching stays
    // shell; the module owns the renderer +
    // composer), and the harness dispatch seam
    // (bootstrap assembly, auth selection, http,
    // history/outbox append stay shell-side with
    // the secrets; the outcome crosses with its
    // provenance line + harness-agent title
    // already computed, never tacitus). a v7
    // module on a v6 shell is refused by name
    // at the manifest gate; last-good/bundled
    // holds the prompt until the shell updates.
    // MinSupported stays 1.
    // v8 (oz dec 20 2026 continue extractions):
    // la.options windowed module -- host lends
    // the settings-registry snapshot (raw ini
    // values for every registry row, secrets
    // present/absent only, never the value),
    // apply/persist ini with live side effects
    // shell-side (secret writes are write-only:
    // they cross once from the typed field to
    // the ini and never ride a snapshot, log,
    // or status line), module list/reload/
    // rollback, theme catalogue/apply + picker
    // seam (themes extraction later), auth/
    // passkey seam (passcode + token stay
    // shell-side; only stored/not crosses),
    // connection/audio/daemon/update seams,
    // and window registration/pin/focus. a v8
    // module on a v7 shell is refused by name
    // at the manifest gate; last-good/bundled
    // holds options until the shell updates.
    // MinSupported stays 1.
    // v9 (oz dec 20 2026 continue extractions):
    // la.library windowed module -- host lends
    // the catalog seam (shell LibraryService
    // stale-while-revalidate memory/disk cache,
    // stale 10m, shared with search/pond/bar so
    // no module copy can drift; daemon resync
    // 15m stays daemon-side), the playlists api
    // fetch, typed queue/player verbs (atomic
    // track-id blocks, display order; daemon
    // resolves ids and names unknown tracks +
    // resyncs, module never invents a track),
    // the cast action seam (single/selection/
    // playlist cast; la.cast extraction later
    // reroutes this seam, library does not
    // change), queue-slideout request, and
    // window registration ceremony/fullscreen
    // + pin. a v9 module on a v8 shell is
    // refused by name at the manifest gate;
    // last-good/bundled holds library until the
    // shell updates. MinSupported stays 1.
    // v10 (oz dec 20 2026 continue extractions):
    // la.cast windowed module -- host lends the
    // resolved cast config snapshot ([cast]
    // layout + restore switch; device/ip/
    // media-assistant rows stay daemon rows,
    // association persists daemon-side), the
    // daemon cast-state feed (association/
    // label/last/error + station mode, from
    // the shell status poll; subscribing never
    // discovers or casts), and typed daemon
    // cast verbs (pair/status discovery,
    // youtube/launch/remote/text/input/
    // volume/mute/power ecp control, send/
    // stream/playlist/tracks dlna-or-media-
    // assistant player path, cast mode).
    // discovery/dlna/player stay daemon-side;
    // the module owns the window/client
    // surface only. the v9 library cast seam
    // reroutes through the la.cast generation
    // with a direct-verb fallback when the
    // module is down, library unchanged. a
    // v10 module on a v9 shell is refused by
    // name at the manifest gate; last-good/
    // bundled holds cast until the shell
    // updates. MinSupported stays 1.
    // v11 (oz dec 20 2026 continue
    // extractions): la.screenshots headless
    // watcher + windowed search module --
    // host lends the resolved [screenshots]
    // config snapshot (watch dirs + state
    // dir resolved shell-side; the indexer
    // token, token_file, and provisioning
    // never cross -- token source/provisioned
    // only), the authenticated indexer http
    // seam (shell attaches the scoped bearer
    // + base_url to a relative path; the
    // module owns form fields, queue, dedupe,
    // search/merge), toast + clipboard
    // presentation (url copy no-clobber +
    // clickable toast shell-owned, so no
    // module callback pins a generation),
    // and the share/slice upload pending
    // pull/complete (irc share routes
    // through the la.screenshots generation;
    // module down = named failure, caller
    // keeps clipboard/save). a v11 module
    // on a v10 shell is refused by name at
    // the manifest gate; last-good/bundled
    // holds screenshots until the shell
    // updates. MinSupported stays 1.
    // v12 (oz dec 20 2026 continue
    // extractions): la.search windowed
    // module -- host lends the resolved
    // search config snapshot (catalog
    // source url for the loading line +
    // [hub] restore_state; catalog
    // endpoints/tokens never cross), the
    // shared catalog seam (same shell
    // LibraryService stale-while-
    // revalidate cache la.library reads,
    // so search/library/pond/bar never
    // drift), the playlists api fetch
    // (system playlists derived module-
    // side through core, merged/deduped
    // exactly as the compiled-in window
    // did), typed queue/player verbs with
    // the compiled-in search semantics
    // (single-track play/queue, playlist
    // load play-or-append, queue-build
    // unshuffled limit 200 -- the v9
    // library verbs shuffle and batch, so
    // search gets its own names rather
    // than bending library's), and the
    // queue slideout request. a v12
    // module on a v11 shell is refused by
    // name at the manifest gate; last-
    // good/bundled holds search until the
    // shell updates. MinSupported stays 1.
    // v13 (oz dec 20 2026 23:55 cst process
    // themes): la.themes windowed +
    // cross-cutting module -- themes touch
    // every window, so the seam splits
    // ownership from lending: the module owns
    // catalogue interpretation (core
    // ThemeCatalogue/ThemeMaterial, generated
    // definitions + drift gate unchanged),
    // picker, hub.theme commands, material
    // (texture tile + ambient drift +
    // theme-enter) and font-chain decisions;
    // the shell lends what only it can own --
    // Application resource dictionary mutation
    // (brush instances every window already
    // references, texture brush slot), open-
    // window enumeration, bundled-font
    // application, the options manual font
    // pick, ini, and the pet/options
    // notification. Theme.xaml compiled
    // defaults are the ground: module absent =
    // named failure, current brushes keep
    // rendering, never an unstyled deck. site
    // preference sync stays the named not-yet
    // (cookie shape only, no transport). a v13
    // module on a v12 shell is refused by name
    // at the manifest gate; last-good/bundled
    // holds themes until the shell updates.
    // MinSupported stays 1.
    // v14 (oz dec 20 2026 23:55 cst process
    // toasts, final in sequence): la.toasts
    // windowed + cross-cutting module -- every
    // surface raises toasts, so the seam splits
    // ownership from lending: the module owns
    // the toast windows/stack/routing/durations/
    // drag-dismiss/hover-pause/aggregate
    // dwelling (core ToastRouter/ToastDurations/
    // ToastDrag/ToastText unchanged); the shell
    // lends the raise entry points every surface
    // already calls (approval/irc/screenshot/
    // info/error sinks reroute through one shell
    // bridge into the generation), click-target
    // dispatch back to shell/modules by route
    // string (approval:<id>:queue|card,
    // irc:<conversation>, screenshot:<url>,
    // copy:<text>; legacy callback toasts ride a
    // shell-held click token, never a module
    // callback, so pending toasts survive a
    // generation swap in the snapshot without
    // pinning it), the visible-approval-target
    // report the approve/veto keybinds read
    // (queue > card > recent visible toast,
    // core ApprovalsQueue precedence), ini
    // config, window registration (ceremony
    // topmost drop + reassert; toasts are not
    // fullscreen-suppressed -- approval
    // visibility wins), and the appbar subtitle
    // flash fallback. module absent = named
    // raise failure in the log + subtitle flash;
    // approval queue/badge/card paths are
    // untouched, so approval visibility never
    // depends on the toast stack. a v14 module
    // on a v13 shell is refused by name at the
    // manifest gate; last-good/bundled holds
    // toasts until the shell updates.
    // MinSupported stays 1.
    // v15 (oz dec 21 2026 01:04 + 02:16-02:17
    // cst): la.trackist + la.midi, two new
    // windowed modules in one snapshot, one
    // contract bump covering both seams.
    // la.trackist embeds
    // trackist.casuconsulto.click in a
    // slide-out webview2 window (embed, don't
    // rebuild); la.midi is the trackist typing
    // keyboard as a deck submodule (regular
    // piano / flat chromatic / scale degree
    // rows -> winmm midi out). the shell lends
    // what it already lends every windowed
    // module (cache dir for the webview2 user
    // data, ini, window registration/pin/
    // focus, commands/settings/toast) plus
    // the resolved [trackist]/[midi] config
    // snapshots below, so neither module opens
    // the ini for knobs. webview2 assemblies
    // are NOT lent through contracts: the
    // module references the shell's nuget
    // version compile-only (Private=false,
    // nothing ships in the artifact) and the
    // collectible context resolves them from
    // the shell's single-file bundle in the
    // default context, native loader included.
    // a v15 module on a v14 shell is refused
    // by name at the manifest gate; there is
    // no last-good/bundled predecessor (both
    // surfaces are new), so the declared
    // palette rows name the dead module until
    // the shell updates. MinSupported stays 1.
    // v16 (oz dec 25 2026): declared module
    // dependencies with host lifecycle -- a module
    // declares sidecar/daemon processes it needs
    // (ICasuModule.Dependencies, mirrored in
    // module.json "dependencies"); the HOST starts
    // them before Activate, restarts them on crash
    // while the generation runs (backoff + cap),
    // and kills them when the generation drains/
    // unloads. supervision is the host's job, never
    // each module hand-rolling spawn/attach (first
    // consumer: la.logos, whose go brain is a
    // sidecar behind loopback endpoints; the deck
    // module declares it instead of attaching to /
    // spawning it itself). a v16 module on a v15
    // shell is refused by name at the manifest
    // gate -- an older host would load the module
    // and silently never start its brain, which is
    // exactly the failure the gate exists to name.
    // MinSupported stays 1.
    // v17 (oz dec 25 2026, la.lay spec): overlay
    // element registration -- a tenant module
    // registers overlay elements (id, title, surface
    // factory as object, preferred size/anchor,
    // pinnable, focus + lifecycle callbacks) with
    // the host during Initialize; the shell
    // aggregates registrations across generations
    // and lends the active-generation snapshot to
    // la.lay, which hosts the surfaces over
    // borderless games and never references a
    // tenant assembly. a v17 module on a v16 shell
    // is refused by name at the manifest gate -- an
    // older host would load the tenant and silently
    // never surface its element, and la.lay would
    // summon an empty overlay. MinSupported stays 1.
    // v18 (oz dec 26 2026): conditional enter for
    // hold binds -- consumer arms bare-enter swallow
    // for its bind slug while a session is live
    // (IModuleHostContext.SetHoldEnterArmed, beside
    // v16 SetHoldEscArmed); enter then dispatches
    // action+"-enter" and never reaches the
    // foreground app (la.logos: enter ends the take,
    // text inserts, enter synthesized = end + send).
    // unlike esc, enter is armed ONLY by the
    // consumer, never merely because the hold key
    // is down, and modified enter (shift/ctrl/...)
    // always passes untouched. a v18 module on a
    // v17 shell is refused by name at the manifest
    // gate -- an older host would load it and enter
    // would silently reach the app mid-take.
    // MinSupported stays 1.
    // v19 (oz dec 27 2026, core-extraction spec):
    // la.broker capability matching -- a module
    // declares capabilities it provides, needs
    // (required; degrade or refuse load per
    // declaration), and wants (optional; lights up
    // when a provider appears) through
    // IModuleHostContext.Broker, with provider and
    // receiver methods registered on both sides;
    // the host-side broker matches by capability
    // name + version, routes calls through the
    // registered methods, and neither side holds a
    // reference to the other. events, absence-as-
    // value, the capability graph, and grant checks
    // for acts-on-behalf calls ride the same seam
    // (BrokerContracts.cs). a v19 module on a v18
    // shell is refused by name at the manifest
    // gate -- an older host would load it and its
    // needs would silently never match, which is
    // exactly the failure the gate exists to name.
    // MinSupported stays 1.
    // v20 (oz dec 27 2026, surfaces spec slice 1):
    // declared module surfaces -- a module lists
    // every place it presents itself on
    // ICasuModule.Surfaces (SurfaceDescriptor: id,
    // kind, title, zone, priority, sizes, collapse
    // steps, visibility, hide policy, content
    // factory, lifecycle callbacks), the static
    // part (id/kind/title/zone) mirrored in
    // module.json "surfaces" with refusal on
    // disagreement (the v16 dependencies
    // precedent). one bump covers every kind in
    // the vocabulary; the host refuses by name a
    // kind it cannot host yet, so a module never
    // loads and silently never surfaces. slice 1
    // hosts status-chip + tray-item: the chip
    // seam generalizes to any declared chip id
    // (undeclared ids refused by name, the
    // pet-keyboard special case deletes), the
    // tray menu builds from declarations (shell
    // declares its own under shell.), and the
    // tray badge is a tray-item claim instead of
    // the SetApprovalsBadge bespoke seam. a v20
    // module on a v19 shell is refused by name at
    // the manifest gate -- an older host would
    // load it and its chips/tray items would
    // silently never appear. MinSupported stays 1.
    // v21 (oz dec 27 2026, core-extraction step
    // 3): per-module *Commands definitions leave
    // Laplaya.Core; each module declares its
    // commands in-module and the host persists
    // the declared descriptors. older generations
    // of the sixteen command-owning modules
    // reference the removed core types, so their
    // floors rise to 21 and they refuse by name
    // instead of dying on load. la.pet (commands
    // already in-module, step 2) and la.keys
    // (inline descriptors) are untouched.
    // v22 (oz dec 27 2026, core-extraction step
    // 4): the irc domain (Irc*, SlashComplete,
    // ShareImage, AnsiViewerSize) leaves core for
    // modules/la.irc, and the shared upload rules
    // leave core for la.broker as the upload.rules
    // capability (la.irc + la.screenshots want it).
    // floors for la.irc/la.broker/la.screenshots
    // rise to 22: older generations reference the
    // removed core types or provide/want nothing.
    // v23 (oz dec 27 2026, core-extraction step
    // 5): midi domain (keyboard/ports/scales) and
    // cast domain (layout/remote-nav/youtube
    // search) leave core for their modules;
    // MidiConfigSnapshot.Root is raw ini text
    // la.midi validates. floors la.midi/la.cast
    // rise to 23. la.trackist had no core domain
    // left (commands moved step 3), untouched.
    // surfaces slice 2 (oz dec 27 2026, still
    // v20 vocabulary): the host now also hosts
    // appbar-segment -- zones, priority, user
    // order, collapse steps, overflow, both
    // orientations; shell segments (grip,
    // station, transport, now-playing, downloads,
    // status, volume) declare through the same
    // allocator as module segments, chips, and
    // action buttons. descriptor fields grew
    // additively (Flexible, Truncatable,
    // Orientation, OnCollapseChanged) and the
    // host context gained SetSurfaceActive; no
    // version bump -- a segment-declaring module
    // on a slice-1 shell is refused by name as
    // an unhosted kind, which is the gate working.
    // v24 (oz jan 1 2027, core-extraction step
    // 8): config-section registration -- a module
    // declares the ini sections it owns
    // (ICasuModule.ConfigSections, with its
    // written/state excluded keys) beside its
    // settings rows, and the host persists the
    // declared set (declared-settings.json) so
    // options + config-set keep resolving the
    // rows while the generation is down. rows
    // gain Apply + slider bounds so a declared
    // row carries the whole static-registry
    // shape and core keeps mechanism only. a
    // v24 module on a v23 shell is refused by
    // name at the manifest gate -- an older
    // host would load it and its section would
    // silently never register. MinSupported
    // stays 1; per-module floors rise as each
    // domain leaves core under this contract.
    // v25 (oz jan 1 2027, core-extraction step
    // 6): declared config sections may claim
    // named keys inside a shared section
    // (ModuleConfigSectionDescriptor.Keys;
    // empty = whole section, the v24 shape) and
    // may declare pattern rows for claimed
    // pattern keys (la.approvals policy.*).
    // themes keys live in shared [ui], so the
    // whole-section claim could not express
    // that move. a v25 module on a v24 shell is
    // refused by name at the manifest gate --
    // the older descriptor has no Keys property
    // to set. MinSupported stays 1.
    public static class ContractVersion
    {
        public const int Current = 26;
        public const int MinSupported = 1;

        // per-module floors (dec 27 2026, la.pet
        // extraction): removing a module's domain
        // types from Laplaya.Core is a binary break
        // for every older generation of that module
        // (and of consumers that referenced the
        // types), even though the contract shape
        // only grew. an old generation staged as
        // last-good against the new core died with
        // TypeLoadException (Laplaya.Core.Pet.
        // PetCommands) instead of a named refusal.
        // the floor refuses it at the manifest gate
        // by name, before any load, and the host
        // falls through to the bundled generation.
        // every future core extraction adds its
        // module (and type consumers) here at the
        // contract version the extraction shipped.
        private static readonly
            Dictionary<string, int> ModuleFloors =
            new Dictionary<string, int>(
                StringComparer.OrdinalIgnoreCase)
            {
                // pet brain out of core (v19), then
                // theme catalogue out of core (v25,
                // step 6): la.pet referenced core
                // ThemeCatalogue for its palette
                // feature, so its floor rises again.
                ["la.pet"] = 25,
                // commands out of core (v21): every
                // module that declared from a core
                // *Commands list.
                ["la.approvals"] = 21,
                // irc domain + upload.rules (v22)
                ["la.broker"] = 22,
                ["la.cast"] = 23,
                ["la.irc"] = 22,
                // modal chords (v26): descriptor
                // Kind/Sequence + armed-indicator
                // callback; a pre-v26 la.keys would
                // register sequence leaves as chords.
                ["la.keys"] = 26,
                ["la.lay"] = 21,
                ["la.library"] = 21,
                // logia domain + [logia] section
                // out of core (v24, step 6)
                ["la.logia"] = 24,
                ["la.midi"] = 23,
                ["la.options"] = 21,
                ["la.palette"] = 21,
                ["la.prompt"] = 21,
                // screenshots domain + section out of
                // core (v24, step 8)
                ["la.screenshots"] = 24,
                ["la.search"] = 21,
                // themes+material domain + [ui] key
                // claim out of core (v25, step 6)
                ["la.themes"] = 25,
                ["la.toasts"] = 21,
                ["la.trackist"] = 21,
            };

        public static int FloorFor(string? moduleId) =>
            moduleId != null &&
            ModuleFloors.TryGetValue(moduleId,
                out var floor)
                ? floor
                : MinSupported;

        public static bool IsCompatible(int version,
            out string error) =>
            IsCompatibleFor(null, version, out error);

        public static bool IsCompatibleFor(
            string? moduleId, int version,
            out string error)
        {
            var floor = FloorFor(moduleId);
            if (version >= floor &&
                version <= Current)
            {
                error = "";
                return true;
            }
            error = "contract version " + version +
                " not supported for " +
                (string.IsNullOrEmpty(moduleId)
                    ? "module"
                    : moduleId) +
                " (host accepts " + floor + ".." +
                Current + (floor > MinSupported
                    ? "; older generations reference " +
                      "core types an extraction removed"
                    : "") + ")";
            return false;
        }
    }

    // one palette/keybind/cheatsheet command, as data.
    // mirrors Laplaya.Core CommandDef field for field so
    // the host can fold module commands into the one
    // registry atomically; dispatch routes by Action to
    // the owning module's ExecuteCommand.
    public sealed class ModuleCommandDescriptor
    {
        public string Id { get; set; } = "";      // pet.toggle
        public string Module { get; set; } = "";  // pet
        public string Title { get; set; } = "";
        public string Description { get; set; } = "";
        public string Action { get; set; } = "";  // pet-toggle
        public string Keywords { get; set; } = "";
        // explicit legacy-id declaration (v21,
        // step 3): true only for pre-extraction
        // hub./player. spellings the module owns
        // (bar-button ini rows + keybind slugs
        // point at them). the host refuses a
        // hub./player. id without this flag, and
        // any other foreign prefix regardless --
        // core no longer holds the legacy id list,
        // the descriptor itself declares it.
        public bool LegacyId { get; set; }
    }

    // one settings row a module declares. kind mirrors
    // the options registry vocabulary
    // (bool|int|double|enum|text|secret); the shell owns
    // rendering + ini persistence, the module owns the
    // meaning. rows are declared up front so the host can
    // validate + list them before activation.
    public sealed class ModuleSettingsRowDescriptor
    {
        public string Section { get; set; } = "";
        public string Key { get; set; } = "";
        public string Label { get; set; } = "";
        public string Group { get; set; } = "";
        public string Kind { get; set; } = "text";
        public string Default { get; set; } = "";
        public string Help { get; set; } = "";
        public double? Min { get; set; }
        public double? Max { get; set; }
        // slider/stepper increment; null derives
        // in the row (int 1, double range/100)
        public double? Step { get; set; }
        // slider travel narrower than Min/Max
        // (the static registry's SliderMin/
        // SliderMax); null derives in the row
        public double? SliderMin { get; set; }
        public double? SliderMax { get; set; }
        public string[] Choices { get; set; } =
            Array.Empty<string>();
        // how a change takes effect, static-
        // registry vocabulary: "" (legacy rows)
        // or "live" | "daemon-reload" |
        // "restart" (contract v24). "" reads as
        // live, the pre-v24 module-row rule;
        // an unknown value refuses at load.
        public string Apply { get; set; } = "";
    }

    // one written/state key inside a module-
    // owned config section: the app persists it
    // itself, it is not a user option, and the
    // reason rides the declaration (the static
    // registry's Excluded shape, owner-declared).
    // key may be a pattern ('*') covering a
    // family, like the static excluded list.
    public sealed class ModuleConfigExcludedKeyDescriptor
    {
        public string Key { get; set; } = "";
        public string Reason { get; set; } = "";
    }

    // one ini section a module owns (contract
    // v24, core-extraction step 8): declaring a
    // section claims it -- every settings row
    // the module declares must live in a
    // declared section, the static registry
    // must carry no rows/excluded keys for it,
    // and no other module may claim it. the
    // host persists sections + rows + excluded
    // keys as the declared-settings table, so
    // the section keeps resolving in options +
    // config-set while the generation is down
    // (the declared-commands precedent). the
    // module resolves the section's values
    // itself (GetIniSection + env); core keeps
    // the registry mechanism only.
    public sealed class ModuleConfigSectionDescriptor
    {
        public string Section { get; set; } = "";
        // contract v25: claimed keys inside a
        // shared section. empty = whole section
        // (v24). non-empty = exactly these keys
        // (exact or pattern, e.g. policy.*); the
        // static registry and other modules keep
        // the rest of the section, and overlap
        // with either refuses by name. declared
        // rows + excluded keys must fall inside
        // the claimed keys.
        public string[] Keys { get; set; } =
            Array.Empty<string>();
        public ModuleConfigExcludedKeyDescriptor[]
            ExcludedKeys { get; set; } =
            Array.Empty<
                ModuleConfigExcludedKeyDescriptor>();
    }

    // a module window the shell tracks. the shell owns
    // topmost policy, the passkey-ceremony topmost drop,
    // and fullscreen tracking for every registered
    // window; the module owns the window itself.
    // defaultPinned is the module's ask (pet: the named
    // always-on-top exception, oz dec 19 2026); the
    // ceremony drop overrides it temporarily regardless.
    public sealed class ModuleWindowDescriptor
    {
        public string Key { get; set; } = "";   // pet
        public string Title { get; set; } = "";
        public bool DefaultPinned { get; set; }
        public bool HideOnFullscreen { get; set; }
        // click-through overlay (per-pixel alpha / ws_ex
        // transparent): shell never focuses it, ceremony
        // drop still clears its topmost.
        public bool ClickThrough { get; set; }
    }

    // one overlay element a tenant module registers
    // for la.lay hosting (contract v17, oz dec 25
    // 2026 la.lay spec). the element is the contract
    // unit, not the tenant: a module may register
    // several (a full pane now, a badge/strip
    // later), each independently placeable and
    // pinnable. registration happens during
    // Initialize through
    // IModuleHostContext.RegisterOverlayElement;
    // the shell stamps tenant module id + generation
    // (a descriptor cannot claim another tenant's
    // identity) and aggregates the active
    // generations into the snapshot la.lay reads.
    //
    // id is "<tenant-short>.<element>" (la.irc ->
    // "irc.full"); the host refuses ids outside the
    // registering module's prefix by name, so two
    // tenants can never collide or squat. the
    // surface factory crosses as object (wpf
    // control; contracts has no wpf reference) and
    // is called by la.lay on the ui thread, possibly
    // before the element is ever shown; the surface
    // must tolerate sizes other than preferred.
    // separate surface instances per host: a control
    // is never reparented between the tenant's own
    // window and the overlay.
    //
    // lifecycle callbacks are la.lay -> tenant
    // notifications (summoned/dismissed/pinned/
    // unpinned) plus host -> tenant drain. a tenant
    // starts/stops rendering work on them; it never
    // connects/disconnects its underlying session,
    // which lives independent of any host surface.
    // focus is a callback, not a control reference
    // the host reaches into: la.lay calls it after
    // summon so keyboard focus lands where the
    // tenant wants it (la.irc composer). every
    // callback runs on the ui thread and must not
    // block; the host drops all of them at drain,
    // so they cannot pin a dead generation.
    public sealed class OverlayElementDescriptor
    {
        public string Id { get; set; } = "";   // irc.full
        public string Title { get; set; } = "";
        // () -> wpf control, as object
        public Func<object>? CreateSurface { get; set; }
        public double PreferredWidth { get; set; } = 720;
        public double PreferredHeight { get; set; } = 480;
        // center | top-left | top-center | top-right |
        // center-left | center-right | bottom-left |
        // bottom-center | bottom-right
        public string Anchor { get; set; } = "center";
        // pinning is slice 2 (click-through display
        // while the overlay is closed); the flag is
        // contract-shaped now so tenants declare
        // intent before the pin layer ships.
        public bool Pinnable { get; set; }
        public Action? Focus { get; set; }
        public Action? OnSummoned { get; set; }
        public Action? OnDismissed { get; set; }
        public Action? OnPinned { get; set; }
        public Action? OnUnpinned { get; set; }
        // host calls this as the tenant generation
        // drains, before the module's own Drain:
        // stop rendering into overlay surfaces; the
        // snapshot already excludes this generation,
        // so la.lay has removed (or is removing) its
        // surfaces before the next generation
        // activates.
        public Action? OnDrain { get; set; }
    }

    // one registered element in the snapshot lent
    // to la.lay: descriptor + shell-stamped tenant
    // identity. generation lets la.lay tell a
    // tenant swap (same element id, new generation,
    // surface must be rebuilt) from an unchanged
    // registration it already hosts.
    public sealed class OverlayElementSnapshot
    {
        public string TenantModuleId { get; set; } = "";
        public int Generation { get; set; }
        public OverlayElementDescriptor Element
            { get; set; } =
            new OverlayElementDescriptor();
    }

    // shell-side registration for one overlay
    // element. dispose unregisters early; the host
    // force-unregisters a whole generation at
    // drain, so a module that forgets cannot pin
    // itself through the shell or leave a surface
    // from a drained generation in the overlay.
    public interface IOverlayElementHandle :
        IDisposable
    {
        string Id { get; }
    }

    // surface kinds (contract v20, surfaces spec):
    // the full vocabulary lands in one contract
    // bump; the host refuses by name a kind it
    // cannot host yet (slice 1 hosts status-chip +
    // tray-item, slice 2 adds appbar-segment), so
    // declaring ahead of the host is a named
    // refusal, never a silent absence.
    public static class SurfaceKinds
    {
        public const string AppbarSegment =
            "appbar-segment";
        public const string Window = "window";
        public const string OverlayElement =
            "overlay-element";
        public const string TrayItem = "tray-item";
        public const string ContextMenuItem =
            "context-menu-item";
        public const string PaletteCommands =
            "palette-commands";
        public const string SettingsPage =
            "settings-page";
        public const string StatusChip = "status-chip";
        public const string ToastRoute = "toast-route";

        public static readonly string[] All =
        {
            AppbarSegment, Window, OverlayElement,
            TrayItem, ContextMenuItem,
            PaletteCommands, SettingsPage,
            StatusChip, ToastRoute,
        };
    }

    // one declared surface (contract v20, surfaces
    // spec slice 1): every place a module presents
    // itself is declared up front on
    // ICasuModule.Surfaces, read at stage time
    // before anything is visible. the host
    // allocates the place and renders the chrome
    // around it; the module owns the content and
    // what a click does. no module gets a bespoke
    // seam into shell chrome.
    //
    // id is "<module-short>.<surface>"
    // (la.pet -> "pet.keyboard"); the host refuses
    // ids outside the declaring module's prefix
    // by name, as overlay registration already
    // does. the shell is also a provider, under
    // the "shell." prefix, through the same
    // allocator. a surface id is stable across
    // generations: it is the key for persisted
    // order, geometry, pin, and visibility.
    //
    // the static part (id, kind, title, zone) is
    // mirrored in module.json "surfaces"; the host
    // refuses a generation whose code and manifest
    // disagree, by name, before cutover (the v16
    // dependencies precedent). the mirror is what
    // lets the host name a module's surfaces in
    // diagnostics before any module code runs and
    // after a load failure. factories, probes, and
    // callbacks exist only in code.
    //
    // slice 1 hosts two kinds:
    //   status-chip: a small labeled button in the
    //     bar's chip row (trailing zone), set and
    //     cleared at runtime through
    //     SetStatusChip; the host renders the
    //     label, click dispatches Action or opens
    //     OptionsGroup (exactly one declared).
    //   tray-item: one tray menu item, built from
    //     declarations each time the menu opens so
    //     checked state and counts read live.
    //     click dispatches Action. a tray badge
    //     (count on the icon + tooltip) is a claim
    //     field: exactly one surface holds it at a
    //     time, by priority.
    // slice 2 hosts a third:
    //   appbar-segment: a cell in the bar. the
    //     host places it in its zone (leading |
    //     primary | trailing; actions is the
    //     command-button zone), in priority order
    //     modified by user order (ctrl+drag,
    //     persisted by surface id), horizontal or
    //     vertical with the strip. when the bar
    //     cannot fit every visible segment, cells
    //     collapse through their declared steps,
    //     lowest priority first, into an overflow
    //     affordance that names what is hidden;
    //     nothing is clipped. CreateSurface
    //     supplies the content; the host owns
    //     allocation, ordering, and collapse.
    //     visibility when-active / on-demand
    //     segments render only while the module
    //     holds them active (SetSurfaceActive).
    //     hide policy on-fullscreen is honored;
    //     on-overlay is declared and named but
    //     inert until slice 4 lands the la.lay
    //     summon broadcast.
    // absence is a rendering state: a drained or
    // never-loaded module's chips hide, its tray
    // items withdraw (badge claim included), and
    // its segments collapse with the bar reflowing
    // -- no gap, no dead cell.
    public sealed class SurfaceDescriptor
    {
        public string Id { get; set; } = "";
        public string Kind { get; set; } = "";
        // human label, lowercase; tray item text /
        // chip's declared name (the live chip label
        // is set at runtime)
        public string Title { get; set; } = "";
        // appbar only: leading | primary |
        // trailing (status-chip is trailing;
        // actions is the command-button zone, no
        // surface declares it); "" for tray-item
        public string Zone { get; set; } = "";
        // ordering weight within the zone / tray
        // menu, and collapse importance in the
        // bar: lower orders earlier and collapses
        // later. ties break by module id, then
        // surface id -- never by load order. user
        // order (ctrl+drag) beats priority.
        public int Priority { get; set; }
        public double MinWidth { get; set; }
        public double MinHeight { get; set; }
        public double PreferredWidth { get; set; }
        public double PreferredHeight { get; set; }
        // steps it can shrink through, in order:
        // full -> compact -> icon -> hidden
        // (appbar-segment; a subsequence starting
        // at full). a segment with no steps left
        // hides into overflow.
        public string[] CollapseSteps { get; set; } =
            Array.Empty<string>();
        // always | when-active | on-demand
        public string Visibility { get; set; } =
            "always";
        // never | on-fullscreen | on-overlay |
        // on-fullscreen-or-overlay. on-fullscreen
        // is host-enforced for segments and chips;
        // on-overlay is inert (named in the log)
        // until slice 4's la.lay summon broadcast.
        public string HidePolicy { get; set; } =
            "never";
        // appbar-segment: flexible segments share
        // the bar's slack and shrink to Min size
        // before anything collapses. Preferred
        // size caps the growth; 0 = uncapped (the
        // star column). exactly the segments that
        // declare themselves flexible share slack.
        public bool Flexible { get; set; }
        // appbar-segment: text may ellipsize at
        // allocated sizes below preferred instead
        // of the segment collapsing sooner.
        // controls never half-render either way.
        public bool Truncatable { get; set; }
        // appbar-segment: "" (both orientations) |
        // horizontal | vertical. a segment that
        // cannot render in the strip's orientation
        // collapses there rather than rendering
        // wrong.
        public string Orientation { get; set; } = "";
        // command action a click dispatches
        // (tray-item always; status-chip when it
        // does not open a settings page)
        public string Action { get; set; } = "";
        // settings group a chip click opens
        // instead of dispatching (pet.keyboard)
        public string OptionsGroup { get; set; } = "";
        // tray-item: separator above this item
        public bool SeparatorBefore { get; set; }
        // tray-item badge claim (count drawn on
        // the tray icon, count in the tooltip and
        // item text); nouns name the count:
        // "3 approvals pending"
        public bool ClaimsBadge { get; set; }
        public string BadgeNounSingular { get; set; }
            = "";
        public string BadgeNounPlural { get; set; }
            = "";
        // tray-item checked-state probe, read live
        // at menu open; null = no check mark. a
        // probe that throws is named in the log
        // and the item collapses for that open.
        public Func<bool>? IsChecked { get; set; }
        // tray-item live title probe, read at menu
        // open; null (or a null/blank return) keeps
        // the declared Title, which stays the
        // static mirror / absent-module name. for
        // toggle items whose verb flips with state
        // (start daemon <-> stop daemon, oz dec 28
        // 2026: one dynamic entry, never a start
        // row and a stop row). a probe that throws
        // is named in the log and the item
        // collapses for that open, like IsChecked.
        public Func<string?>? LiveTitle { get; set; }
        // shell-provider click callback. module
        // surfaces dispatch Action through the
        // command registry instead; the host
        // refuses OnInvoke from a module.
        public Action? OnInvoke { get; set; }
        // () -> content, as object; called on the
        // ui thread, per host instance. kinds the
        // host renders itself (status-chip,
        // tray-item) must leave this null.
        public Func<object>? CreateSurface
            { get; set; }
        // lifecycle callbacks, ui thread, must not
        // block; the host drops them at drain so
        // they cannot pin a dead generation.
        // OnOrientationChanged receives vertical;
        // OnCollapseChanged receives the step name
        // the allocator placed the segment at
        // (full | compact | icon | hidden).
        public Action? OnShown { get; set; }
        public Action? OnHidden { get; set; }
        public Action<bool>? OnOrientationChanged
            { get; set; }
        public Action<string>? OnCollapseChanged
            { get; set; }
        public Action? OnDrain { get; set; }
        // context-menu-item submenu children,
        // themselves context-menu-item
        // declarations (anchor -> positions).
        // empty = leaf. children carry their own
        // ids/actions; parent needs no action.
        public SurfaceDescriptor[] Children
            { get; set; } =
            Array.Empty<SurfaceDescriptor>();
    }

    // one sidecar/daemon process a module declares
    // as a dependency (contract v16, oz dec 25
    // 2026). declaration is data, in two carriers
    // that must agree: this descriptor from the
    // constructed module, and module.json
    // "dependencies" in the artifact manifest (so
    // the host can hash-verify + name the sidecar
    // before any module code runs, and diagnostics
    // can list it for a module that failed to
    // load). the host owns the lifecycle:
    // start before Activate, restart on crash
    // while the generation is active, kill at
    // drain/unload. the module never spawns,
    // attaches to, or kills its own sidecar.
    //
    // executable is a plain file name beside the
    // module assembly in the artifact dir -- never
    // a path, never a system binary: the artifact
    // ships the sidecar and the manifest pins its
    // sha256, verified before every (re)start
    // exactly like the assembly hash. args are
    // passed verbatim (no shell). the host sets
    // CASU_DECK_MODULE_ID / CASU_DECK_DEPENDENCY_ID
    // / CASU_DECK_GENERATION in the environment,
    // working directory = artifact dir, stdin is a
    // pipe the host closes to ask for graceful
    // shutdown (EOF = stop; kill tree after
    // StopTimeoutMs), stderr lines ride the deck
    // log prefixed, stdout is drained + discarded
    // (a sidecar must not log content to stderr).
    public sealed class ModuleDependencyDescriptor
    {
        // stable within the module: "brain"
        public string Id { get; set; } = "";
        public string Executable { get; set; } = "";
        public string Sha256 { get; set; } = "";
        public string[] Args { get; set; } =
            Array.Empty<string>();
        // optional loopback health endpoint the
        // module itself polls (la.logos brain
        // /status); host lifecycle is process
        // state, health is module-read readiness.
        // declared here so diagnostics/docs name
        // one endpoint, not two.
        public string HealthUrl { get; set; } = "";
        // required (default): a start failure fails
        // Activate and the swap rolls back -- the
        // module without its brain is not the
        // module. optional: module loads degraded,
        // state named in diagnostics + context.
        public bool Required { get; set; } = true;
        // always | on-failure | never. always and
        // on-failure both restart any exit while the
        // generation is active, clean exit 0
        // included: a daemon that exits 0 while its
        // module runs is down either way (the
        // overlap-handoff brain bind-conflict exits
        // 0), and drain is the only requested stop.
        // the two names stay for declaration
        // compatibility. never = start once, any
        // exit is the final named failed state.
        public string Restart { get; set; } =
            "on-failure";
        // crash-loop cap: at most MaxRestarts
        // restarts inside RestartWindowSeconds, then
        // state=failed until the generation reloads.
        // 0 = no cap (backoff still applies).
        public int MaxRestarts { get; set; } = 5;
        public int RestartWindowSeconds { get; set; }
            = 60;
        // first restart delay; doubles per
        // consecutive crash, capped at 30s, resets
        // after a run survives the restart window.
        public int BackoffMs { get; set; } = 500;
        // graceful-stop budget after stdin EOF
        // before the host kills the process tree.
        public int StopTimeoutMs { get; set; } = 3000;
    }

    // host-reported state of one declared
    // dependency, as data (diagnostics + the
    // module's own surface read the same shape).
    // state: starting | running | restarting |
    // failed | stopped. text, never colour alone.
    public sealed class ModuleDependencyState
    {
        public string Id { get; set; } = "";
        public string State { get; set; } = "stopped";
        public int Pid { get; set; }
        public int Restarts { get; set; }
        public int? LastExitCode { get; set; }
        public string LastError { get; set; } = "";

        public string Describe() =>
            Id + " " + State +
            (Pid > 0 ? " pid " + Pid : "") +
            (Restarts > 0
                ? " restarts " + Restarts : "") +
            (LastExitCode.HasValue
                ? " last-exit " + LastExitCode.Value
                : "") +
            (LastError == "" ? "" : " -- " + LastError);
    }

    // shell-side registration for one module window.
    // dispose unregisters; the host force-unregisters a
    // whole generation at drain, so a module that forgets
    // cannot pin itself through the shell. fullscreen
    // changes arrive via the callback handed to
    // RegisterWindow (shell probe, module reaction) --
    // the handle only reports current state.
    public interface IModuleWindowHandle : IDisposable
    {
        string Key { get; }
        bool IsFullscreenHidden { get; }
        void SetPinned(bool pinned);
    }

    // one ini write. value null removes the key.
    public sealed class ModuleIniWrite
    {
        public string Section { get; set; } = "";
        public string Key { get; set; } = "";
        public string? Value { get; set; }
    }

    // one audio-analysis frame the host publishes to
    // subscribed modules (oz dec 19 16:16 cst: pet
    // audio reactivity, la.playa source now,
    // system-wide loopback later behind this same
    // seam -- source swaps, frame shape does not).
    // bands are 0..1 energies; spectrum/scope/wave
    // are downsampled render arrays (spectrum 0..1
    // ratios log-freq, scope -1..1, wave peak
    // envelope 0..1). local analysis only: nothing
    // here is stored or transmitted by the host.
    public sealed class AudioBandsFrame
    {
        public bool Playing { get; set; }
        public string Source { get; set; } = "";
        public double Bass { get; set; }
        public double Mids { get; set; }
        public double Highs { get; set; }
        public double Level { get; set; }
        public double[] Spectrum { get; set; } =
            Array.Empty<double>();
        public double[] Scope { get; set; } =
            Array.Empty<double>();
        public double[] Wave { get; set; } =
            Array.Empty<double>();
    }

    // one physical keycap press/release the host
    // observer forwards to subscribed modules (oz
    // dec 19 2026 keyboard transform). scan code
    // (set 1) + extended flag is the position
    // identity; virtual key rides along as fallback.
    // privacy contract, binding on host + consumer:
    // local render state only -- no buffer, history,
    // log, persistence, or transmission of key data
    // ever; identity lights that keycap that frame
    // and is dropped. the host observer exists only
    // while a module subscribes (the pet subscribes
    // only under its opt-in setting, default off),
    // stops forwarding during the passkey ceremony,
    // and best-effort excludes password fields
    // (imperfect, named in docs/la-pet.md).
    public sealed class KeycapEvent
    {
        public int ScanCode { get; set; }
        public bool Extended { get; set; }
        public int VirtualKey { get; set; }
        public bool Down { get; set; }
    }

    // one resolved keybind, as data (la.keys,
    // contract v3). the shell owns bind resolution
    // (registry defaults + ini [keys] overrides +
    // palette capture/rebind rows); the keybinds module
    // owns RegisterHotKey + the passive double-tap hook
    // and reports back. modifiers is the core
    // HotkeyModifiers flag value, carried as int so
    // contracts stays dependency-free.
    public sealed class HotkeyBindDescriptor
    {
        public string Slug { get; set; } = "";
        public string Action { get; set; } = "";
        public string Label { get; set; } = "";
        public string Display { get; set; } = "";
        public int Modifiers { get; set; }
        public int VirtualKey { get; set; }
        public bool DoubleTap { get; set; }
        // press/release suppress bind (contract v16,
        // oz dec 25 2026): la.keys hook swallows the
        // key, dispatches Action on press,
        // Action+"-release" on release (raw edges,
        // auto-repeat suppressed), Action+"-esc" on
        // conditional esc, Action+"-enter" on
        // conditional enter (v18). a v16 descriptor on a
        // pre-v16 shell is refused at the manifest
        // gate by contract version, never silently
        // downgraded to a chord.
        public bool Hold { get; set; }
        // modal chords (contract v26, oz 2027-01-01):
        // node kind in the prefix tree -- "command"
        // (leaf; also every plain chord/double-tap/
        // hold bind), "modal-prefix" (one-shot),
        // "mode-prefix" (sticky). Sequence is the
        // display string: a space-separated step
        // sequence for tree binds (win+/ f), the
        // plain spec otherwise. a v26 descriptor on a
        // pre-v26 shell is refused at the manifest
        // gate by contract version, never silently
        // downgraded to chords.
        public string Kind { get; set; } = "command";
        public string Sequence { get; set; } = "";
    }

    // registration outcome the keybinds module reports
    // after every (re)register: logical binds taken /
    // total + named failures (1409 another app owns it,
    // hook install refused). shell diagnostics +
    // palette rebind result read this, never a guess.
    public sealed class HotkeyRegistrationReport
    {
        public int Registered { get; set; }
        public int Total { get; set; }
        public string[] Failures { get; set; } =
            Array.Empty<string>();
    }


    // resolved la.irc config, as data (contract v4).
    // the shell owns ini/env resolution (AppConfig);
    // the module reads this snapshot at construct +
    // every OnConfigChanged and never opens the ini
    // for knobs. session/token are NOT here: the
    // client reads [bouncer] session/token through
    // the host ini seam at connect time and neither
    // value ever rides a snapshot, log, or toast.
    public sealed class IrcConfigSnapshot
    {
        public string BouncerBaseUrl { get; set; } = "";
        public string BouncerUploadTokenUrl { get; set; } = "";
        public string BouncerUser { get; set; } = "";
        public bool BouncerNotifyTacitus { get; set; }
        public double BouncerNotifyCoalesceSecs { get; set; } = 10;
        public int BouncerMaxMessages { get; set; } = 1000;
        public int BouncerReconnectMaxSecs { get; set; } = 30;
        public double UploadImageCapMb { get; set; } = 10;
        public double UploadMediaCapMb { get; set; } = 50;
        public double UploadTextCapMb { get; set; } = 5;
        public double AnsiFontCap { get; set; } = 20;
        public double AnsiFontFloor { get; set; } = 8;
        public string ComposerPrompt { get; set; } = "";
        public string ComposerFont { get; set; } = "";
        public int ComposerHistoryMax { get; set; } = 500;
        public bool ComposerShowSendButton { get; set; }
        public string CaretStyle { get; set; } = "halfblock";
        public int CaretBlinkMs { get; set; }
        public double CaretGapPx { get; set; } = 2;
        // core EditorModes name (readline|vim); the
        // module normalizes through core, contracts
        // stays dependency-free.
        public string EditorMode { get; set; } = "readline";
        public string VimShell { get; set; } = "wsl";
        public bool VimNormalEnterSends { get; set; } = true;
        public bool SelectAllDoubleCtrlA { get; set; } = true;
        // [hub] restore_state: module restart-restore
        // (ini [bouncer] restore.json) honours the
        // same switch the shell ui snapshot does.
        public bool RestoreState { get; set; } = true;
    }

    // passkey login outcome (contract v4): body is
    // the server session json on success (the module
    // persists it to ini [bouncer] session, never
    // logs it), error is the honest refusal text.
    public sealed class PasskeyLoginResult
    {
        public string Body { get; set; } = "";
        public string Error { get; set; } = "";
    }


    // resolved la.approvals config, as data
    // (contract v5). the shell owns ini/env
    // resolution (AppConfig); the module reads
    // this snapshot at construct + every
    // OnConfigChanged. the proposal relay url is
    // NOT here: signing is a shell seam below and
    // the module never holds relay credentials
    // (there are none -- the assertion is the
    // credential, and it never crosses either).
    public sealed class ApprovalsConfigSnapshot
    {
        public bool Escalation { get; set; } = true;
        public int EscalationFinalSecs { get; set; } = 60;
        public bool CardRespectFullscreen { get; set; } = true;
        // [hub] restore_state: module restart-
        // restore (ini [approval] restore.json)
        // honours the same switch the shell ui
        // snapshot does.
        public bool RestoreState { get; set; } = true;
    }

    // daemon verb query outcome (contract v5):
    // raw protocol json on success (the module
    // parses through core, e.g. approval
    // history), error text otherwise.
    public sealed class DaemonVerbResult
    {
        public bool Ok { get; set; }
        public string RawJson { get; set; } = "";
        public string Error { get; set; } = "";
    }

    // local-agent proposal fetch outcome
    // (contract v5): the canonical bytes rendered
    // for oz to read BEFORE the passkey picker,
    // plus their sha256. signing re-fetches
    // shell-side and refuses on hash mismatch, so
    // what was rendered is what gets signed.
    // nonce/challenge/assertion never cross.
    public sealed class ProposalFetchResult
    {
        public bool Ok { get; set; }
        public string[] Problems { get; set; } =
            Array.Empty<string>();
        public string CanonicalRender { get; set; } = "";
        public string CanonicalHash { get; set; } = "";
    }

    // resolved la.palette config, as data
    // (contract v6). the shell owns ini/env
    // resolution (AppConfig [ui]
    // palette_group_by_owner, double-tap
    // window); the module reads this snapshot
    // on every refresh/capture so options
    // saves apply live, and never opens the
    // ini for knobs.
    public sealed class PaletteConfigSnapshot
    {
        public bool GroupByOwner { get; set; } = true;
        public int DoubleTapMs { get; set; } = 350;
    }

    // the one command registry + resolved bind
    // table, as a snapshot (contract v6).
    // registry/binds cross as objects (core
    // CommandRegistry / KeybindDef list, shared
    // core identity like the approvals feed):
    // composition stays shell-owned and atomic,
    // search/rebind-plan logic stays core, and
    // the module owns only the surface -- no
    // duplicate registry to drift. a snapshot
    // is taken when the palette opens (and on
    // rebind), matching the compiled-in
    // surface's freshness.
    public sealed class PaletteRegistrySnapshot
    {
        public object? Registry { get; set; }
        public IReadOnlyList<object> Binds
            { get; set; } = Array.Empty<object>();
    }

    // rebind outcome (contract v6): the shell
    // persisted [keys] + re-registered via
    // la.keys; message is the registration
    // report line, binds the fresh resolved
    // table (core KeybindDef objects) the
    // surface re-renders from.
    public sealed class PaletteBindResult
    {
        public string Message { get; set; } = "";
        public IReadOnlyList<object> Binds
            { get; set; } = Array.Empty<object>();
    }

    // resolved la.prompt config, as data
    // (contract v7). the shell owns ini/env
    // resolution (AppConfig [prompt] + editor
    // knobs shared with la.irc); the module
    // reads this snapshot at construct + every
    // refresh. the [prompt] token, onboarding
    // token, and [bouncer] session are NOT
    // here: dispatch auth is a shell seam
    // below and secrets never cross into a
    // collectible generation, snapshot, or log.
    public sealed class PromptConfigSnapshot
    {
        // named config error; non-empty disables
        // dispatch (never a silent fallback)
        public string Error { get; set; } = "";
        public bool DispatchEnabled { get; set; } = true;
        // endpoint host only, for the idle status
        // line naming where prompt text leaves to
        public string EndpointHost { get; set; } = "";
        public string Pack { get; set; } = "medium";
        public string Tier { get; set; } = "public";
        public string RoutingClass { get; set; } =
            "decision";
        public bool LocalFirst { get; set; } = true;
        public bool CarryContextDefault { get; set; }
        // core EditorModes name (plain|readline|
        // vim); module normalizes through core
        public string EditorMode { get; set; } =
            "readline";
        public string VimShell { get; set; } = "wsl";
        public bool VimNormalEnterSends { get; set; } =
            true;
        public bool SelectAllDoubleCtrlA { get; set; } =
            true;
        // [hub] restore_state: module restart-
        // restore (ini [prompt] restore.json)
        // honours the same switch the shell ui
        // snapshot does.
        public bool RestoreState { get; set; } = true;
    }

    // the prompt interface manifest slot, as a
    // snapshot (contract v7). manifest + state
    // cross as objects (core InterfaceManifest
    // / ManifestStateStore, shared core
    // identity like the palette registry): the
    // shell owns file resolution/watching/
    // last-good validation, the module owns
    // rendering the surface + composer state
    // by object id. ok=false means the last
    // edit was rejected and manifest is the
    // last good still up (error banner text in
    // LastError), matching the compiled-in
    // surface's hot-reload contract.
    public sealed class PromptManifestSnapshot
    {
        public object? Manifest { get; set; }
        public object? State { get; set; }
        public string SourceLabel { get; set; } = "";
        public string LastError { get; set; } = "";
        public bool Ok { get; set; } = true;
    }

    // harness dispatch outcome (contract v7):
    // status answered|failed|cancelled|
    // outbox_only, error kind verbatim from
    // the route/harness, and the provenance
    // line + title computed shell-side from
    // the core outcome (provider/model/pack/
    // tier/routing/bootstrap stamps/usage) so
    // what the module renders is exactly what
    // the history jsonl recorded. title names
    // the harness agent + model, never
    // tacitus. prompt/reply cross for the
    // carry-context history the module owns;
    // neither is logged by the seam.
    public sealed class PromptDispatchResult
    {
        public string Status { get; set; } = "failed";
        public string Prompt { get; set; } = "";
        public string Reply { get; set; } = "";
        public string Title { get; set; } = "";
        public string Provenance { get; set; } = "";
        public string ErrorKind { get; set; } = "";
        public string ErrorDetail { get; set; } = "";
        public long LatencyMs { get; set; }
        public bool OutboxAppended { get; set; }
    }

    // resolved la.options snapshot, as data
    // (contract v8). the shell owns ini/env
    // resolution (AppConfig), the registry raw
    // values, and every secret: RawValues keys
    // are "section\0key" for non-secret registry
    // rows (pattern entries included), secret
    // rows appear only in SecretPresent as the
    // same key shape -- presence, never value.
    // registry crosses as an object (core
    // CommandRegistry, shared core identity
    // like the palette seam) for the bar-button
    // checklist + keybind reset slugs.
    public sealed class OptionsSnapshot
    {
        public string ApiBaseRaw { get; set; } = "";
        public string PlayerBaseRaw { get; set; } = "";
        public string ResolvedApi { get; set; } = "";
        public string ResolvedWeb { get; set; } = "";
        // token stored or not; the token itself
        // never crosses
        public bool TokenStored { get; set; }
        public string Anchor { get; set; } = "";
        public bool AppbarOn { get; set; }
        public double StripWidth { get; set; }
        public string Accent { get; set; } = "";
        public string[] ThemeIds { get; set; } =
            Array.Empty<string>();
        public string CurrentThemeId { get; set; } =
            "";
        public bool AlwaysOnTop { get; set; }
        public bool Fade { get; set; }
        public bool CrossfadeOn { get; set; }
        public double CrossfadeSecs { get; set; }
        public bool EqOn { get; set; }
        public string DaemonPath { get; set; } = "";
        public string UpdateStatusText { get; set; } =
            "";
        public string CurrentDescribe { get; set; } =
            "";
        public string ConfigPath { get; set; } = "";
        public int DoubleTapMs { get; set; } = 350;
        public string[] BarButtonIds { get; set; } =
            Array.Empty<string>();
        public object? Registry { get; set; }
        public string UiFont { get; set; } = "";
        public string UiFontEmphasis { get; set; } =
            "";
        public bool FontLock { get; set; }
        public string[] SystemMonospace { get; set; } =
            Array.Empty<string>();
        public bool ShowDebug { get; set; }
        // [hub] restore_state: module restart-
        // restore (ini [options] restore.json)
        // honours the same switch the shell ui
        // snapshot does.
        public bool RestoreState { get; set; } = true;
        public bool ModulesEnabled { get; set; } = true;
        public IReadOnlyDictionary<string, string>
            RawValues { get; set; } =
            new Dictionary<string, string>();
        public string[] SecretPresent { get; set; } =
            Array.Empty<string>();
        // settings rows declared by active module
        // generations (external modules included);
        // la.options merges them over the static
        // registry (ModuleSettings.ExtraDefs)
        public ModuleSettingsRowDescriptor[]
            ModuleSettingsRows { get; set; } =
            Array.Empty<ModuleSettingsRowDescriptor>();
    }

    // one options action outcome (contract v8):
    // status line text, error text ("" = ok;
    // the surface mirrors it to status + toast
    // exactly as the compiled-in window's Guard
    // did), and the fresh snapshot fields the
    // surface re-renders from when the action
    // changed them. no secret ever rides here.
    public sealed class OptionsResult
    {
        public string Status { get; set; } = "";
        public string Error { get; set; } = "";
        public string ResolvedApi { get; set; } = "";
        public bool? TokenStored { get; set; }
        public OptionsSnapshot? Snapshot { get; set; }
    }

    // one module row for the options debug
    // section (contract v8): describe/detail
    // are pre-rendered shell-side from the host
    // state (text, never colour alone); reload/
    // rollback route back through the seam by
    // id, so the surface never holds host state.
    public sealed class OptionsModuleRow
    {
        public string Id { get; set; } = "";
        public string Describe { get; set; } = "";
        public string Detail { get; set; } = "";
    }

    public sealed class OptionsModulesSnapshot
    {
        public bool Enabled { get; set; } = true;
        public OptionsModuleRow[] Rows { get; set; } =
            Array.Empty<OptionsModuleRow>();
    }

    // daemon/debug outcome (contract v8):
    // status line + the raw status text the
    // surface renders as the JsonView tree
    // (core logic, module-side), config path
    // for the debug-info fetch.
    public sealed class OptionsDaemonResult
    {
        public string Status { get; set; } = "";
        public string StatusText { get; set; } = "";
        public string ConfigPath { get; set; } = "";
    }

    // update check outcome (contract v8): the
    // pending update itself stays shell-side
    // (generation-scoped); the surface gets the
    // status text + apply-button label only.
    public sealed class OptionsUpdateCheck
    {
        public string Status { get; set; } = "";
        public string ApplyLabel { get; set; } = "";
        public bool CanApply { get; set; }
    }

    // update apply outcome (contract v8):
    // QuitShell = staged updater swaps +
    // relaunches, the surface asks the shell
    // to quit through QuitOptionsShell after
    // painting the status line.
    public sealed class OptionsUpdateApply
    {
        public string Status { get; set; } = "";
        public string Error { get; set; } = "";
        public bool QuitShell { get; set; }
        // scoped updates (oz dec 26 2026): after a
        // module-only apply, a shell snapshot may
        // still be pending as its own explicit
        // step; label for the apply button then.
        // empty = nothing pending.
        public string NextApplyLabel { get; set; } = "";
    }

    // resolved la.library config, as data
    // (contract v9). the shell owns ini/env
    // resolution (AppConfig [player]
    // sort_default + [hub] restore_state); the
    // module reads this at window construct +
    // every refresh and never opens the ini
    // for knobs. catalog endpoints/tokens are
    // NOT here: catalog + playlists fetches are
    // shell seams below.
    public sealed class LibraryConfigSnapshot
    {
        public string SortDefault { get; set; } =
            "none:asc";
        // data.json url, for the loading status
        // line naming its source (never a token:
        // the catalog fetch is shell-side)
        public string CatalogSourceUrl { get; set; } =
            "";
        // [hub] restore_state: module restart-
        // restore (ini [library] restore.json)
        // honours the same switch the shell ui
        // snapshot does.
        public bool RestoreState { get; set; } = true;
    }

    // one catalog load outcome (contract v9):
    // snapshot crosses as an object (core
    // LibrarySnapshot, shared core identity
    // like the palette registry / approvals
    // feed): tracks, source, loaded-at,
    // refreshing + refresh-error state the
    // surface renders verbatim. cache version
    // is the shell's identity for this exact
    // catalog generation (loaded-at ticks +
    // track count + source): it rides the
    // module snapshot handoff so a swapped
    // generation can tell whether its restored
    // query/selection was made against the
    // catalog it is about to repaint, and a
    // fresher catalog repaints over it either
    // way (stale-while-revalidate).
    public sealed class LibraryCatalogSnapshot
    {
        public object? Snapshot { get; set; }
        public string SourceUrl { get; set; } = "";
        public string CacheVersion { get; set; } = "";
        // daemon library-refresh verb error on
        // a recheck ("" = ok / not a recheck);
        // the shell cache refresh still ran, so
        // the surface can name both halves.
        public string DaemonError { get; set; } = "";
    }

    // playlists api fetch outcome (contract
    // v9): user playlists cross as objects
    // (core PlaylistInfo list, shared core
    // identity); system playlists are derived
    // module-side from the catalog through
    // core Playlists.SystemFromLibrary +
    // Merge, exactly as the compiled-in
    // window did, so counts/dedupe cannot
    // drift from search/queue.
    public sealed class LibraryPlaylistsSnapshot
    {
        public IReadOnlyList<object> Playlists
            { get; set; } = Array.Empty<object>();
        public string Error { get; set; } = "";
        // identity gate (oz jan 1 2027): api
        // playlists are identity content; when
        // the device is not paired (or lacks
        // tunes scopes) the shell does not even
        // fetch them -- Playlists is empty,
        // IdentityGated is true, Error names
        // the reason, and the surface shows a
        // pair affordance instead of items it
        // cannot load. additive field.
        public bool IdentityGated { get; set; }
    }

    // resolved la.cast config, as data
    // (contract v10). the shell owns ini/env
    // resolution ([cast] layout + [hub]
    // restore_state); the module reads this
    // at window construct + every config
    // change and never opens the ini for
    // knobs. enabled/device/ip/
    // media_assistant_id are daemon rows and
    // deliberately absent: association is
    // daemon state, read through the cast
    // state feed below, never a module copy.
    public sealed class CastConfigSnapshot
    {
        // [cast] layout raw csv (core
        // CastLayout.Parse owns the grammar;
        // "" = every element, pair first)
        public string Layout { get; set; } = "";
        // [hub] restore_state: module restart
        // restore (ini [cast] restore.json)
        // honours the same switch the shell
        // ui snapshot does.
        public bool RestoreState { get; set; } = true;
    }

    // daemon cast readout (contract v10),
    // as the shell status poll last saw it:
    // association (known/device/base),
    // label (idle/youtube/<channel>/paused/
    // unreachable), last outcome, error, and
    // the station mode (direct/stream/cast;
    // transport + mode persist daemon-side,
    // boot never auto-casts). state shown by
    // label, never color alone.
    public sealed class CastStateSnapshot
    {
        public bool Enabled { get; set; }
        public bool Known { get; set; }
        public string Device { get; set; } = "";
        public string Base { get; set; } = "";
        public string Label { get; set; } = "";
        public string Last { get; set; } = "";
        public string Error { get; set; } = "";
        public string Mode { get; set; } = "";
    }


    // la.screenshots shell-seam facts (contract
    // v11, shrunk v24): token provisioning state
    // + the shell restore switch, the only
    // [screenshots]-adjacent facts the shell
    // owns. the module resolves its claimed
    // section itself (step 8); token/token_file
    // values never cross, ride a snapshot, or
    // log -- only the token source name +
    // provisioned flag cross, for status + the
    // worker gate.
    public sealed class ScreenshotsConfigSnapshot
    {
        // env | dpapi | missing (never a value)
        public string TokenSource { get; set; } =
            "missing";
        public bool TokenProvisioned { get; set; }
        public bool RestoreState { get; set; } = true;
    }

    // one authenticated indexer http call
    // (contract v11): relative path under
    // [screenshots] base_url (POST /img,
    // GET /screenshots/search|recent). the
    // shell attaches the scoped bearer;
    // file bytes + form fields are the
    // module's contract construction.
    public sealed class ScreenshotHttpRequest
    {
        public string Method { get; set; } = "GET";
        public string Path { get; set; } = "";
        public byte[]? FileBytes { get; set; }
        public string FileName { get; set; } = "";
        public string FileContentType { get; set; } =
            "";
        public Dictionary<string, string> Fields
            { get; set; } =
            new Dictionary<string, string>();
        public int TimeoutSecs { get; set; } = 30;
    }

    // indexer http outcome: Error "" means
    // an http response arrived (any status;
    // the module owns status semantics --
    // 413/415 park, auth/network retry).
    // Error set = no response: token not
    // provisioned (named), transport, or
    // drained generation.
    public sealed class ScreenshotHttpResult
    {
        public int StatusCode { get; set; }
        public string Body { get; set; } = "";
        public string Error { get; set; } = "";
    }

    // one pending share/slice upload the
    // shell parked for the la.screenshots
    // generation (contract v11): irc share
    // png + name + title; the module pulls
    // it by id, uploads through the same
    // indexer seam, completes with the url
    // ("" = failed/unprovisioned, caller
    // keeps clipboard/save).
    public sealed class ScreenshotShareRequest
    {
        public string Id { get; set; } = "";
        public byte[] Png { get; set; } =
            Array.Empty<byte>();
        public string FileName { get; set; } = "";
        public string Title { get; set; } = "";
    }

    // resolved la.search config, as data
    // (contract v12). the shell owns
    // ini/env resolution; the module reads
    // this at window construct + every
    // refresh and never opens the ini for
    // knobs. catalog endpoints/tokens are
    // NOT here: catalog + playlists
    // fetches are shell seams below.
    public sealed class SearchConfigSnapshot
    {
        // data.json url, for the loading
        // status line naming its source
        // (never a token: the catalog fetch
        // is shell-side)
        public string CatalogSourceUrl { get; set; } =
            "";
        // [hub] restore_state: module
        // restart-restore (ini [search]
        // restore.json) honours the same
        // switch the shell ui snapshot does.
        public bool RestoreState { get; set; } = true;
    }

    // la.themes shell facts, as data (contract
    // v13, shrunk v25 step 6): theme/palette/
    // palettes/accent/motion/font_lock are
    // la.themes' partial [ui] claim, resolved
    // in-module from ini; what crosses here is
    // only shell-owned facts -- the [ui] font
    // chains (shell rows) and the [hub]
    // restore_state switch. catalogue
    // definitions are module data (embedded
    // generated json in la.themes, drift-gated
    // against the site catalogue).
    public sealed class ThemesConfigSnapshot
    {
        public string UiFont { get; set; } = "";
        public string UiFontEmphasis { get; set; } =
            "";
        public bool RestoreState { get; set; } = true;
    }

    // resolved la.toasts config, as data
    // (contract v14). the shell owns ini/env
    // resolution ([hub] toast_secs +
    // toast_<kind>_secs per kind, toast_stack_max,
    // balloon_throttle_secs, legacy
    // balloon_clickable_secs seeding toast_secs);
    // the module reads this at every raise (the
    // compiled-in tray sink read live config per
    // toast, so options saves apply to the next
    // toast) and never opens the ini for knobs.
    // durations: 0 = persistent, per-kind -1
    // inherits toast_secs, approval/proposal
    // dwell by default (core ToastDurations).
    public sealed class ToastsConfigSnapshot
    {
        public int ToastSecs { get; set; }
        public int ToastApprovalSecs { get; set; } = -1;
        public int ToastProposalSecs { get; set; } = -1;
        public int ToastIrcSecs { get; set; } = -1;
        public int ToastScreenshotSecs { get; set; } = -1;
        public int ToastInfoSecs { get; set; } = -1;
        public int ToastErrorSecs { get; set; } = -1;
        // max lifetime cap (oz dec 25 2026):
        // bounds persistent kinds too; 0 =
        // unlimited. additive field, old module
        // generations ignore it (uncapped until
        // they update).
        public int ToastMaxSecs { get; set; }
        public int ToastStackMax { get; set; } = 8;
        public int BalloonThrottleSecs { get; set; } = 20;
        public bool RestoreState { get; set; } = true;
        // the bar's live screen bounds, lent so the
        // toast stack never anchors over it (oz
        // jan 1 2027: stack covered the library
        // button, hover/click landed on a toast).
        // additive fields: old shells leave them
        // zero and placement keeps the legacy
        // bottom-right corner; zero width/height
        // or BarVisible=false means no bar to avoid.
        public double BarLeft { get; set; }
        public double BarTop { get; set; }
        public double BarWidth { get; set; }
        public double BarHeight { get; set; }
        public bool BarVisible { get; set; }
    }

    // resolved la.trackist config, as data
    // (contract v15). the shell owns ini/env
    // resolution ([trackist] url +
    // [hub] restore_state); the module reads
    // this at window construct, reload, and
    // config change, and never opens the ini
    // for knobs. url is validated http(s)
    // shell-side with a named fallback to the
    // default embed origin.
    public sealed class TrackistConfigSnapshot
    {
        public string Url { get; set; } =
            "https://trackist.casuconsulto.click/";
        public bool RestoreState { get; set; } = true;
    }

    // resolved la.midi config, as data
    // (contract v15). the shell owns ini/env
    // resolution ([midi] port/channel/
    // velocity/mode/root/octave +
    // [hub] restore_state); the module reads
    // this at activate + config change and
    // never opens the ini for knobs. port is
    // a name (exact/substring match against
    // winmm outputs; empty = auto-pick a
    // virtual-style port only, core
    // MidiPorts). mode is a trackist scale
    // id ('chromatic' = regular piano).
    // root is a pitch class 0..11.
    public sealed class MidiConfigSnapshot
    {
        public string Port { get; set; } = "";
        public int Channel { get; set; } = 1;
        public int Velocity { get; set; } = 100;
        public string Mode { get; set; } =
            "chromatic";
        // raw [midi] root text (v23, step 5):
        // la.midi parses/validates in-module
        public string Root { get; set; } = "C";
        public int Octave { get; set; } = 4;
        public bool RestoreState { get; set; } = true;
    }

    // one toast raise, shell -> la.toasts
    // generation (contract v14). route is the
    // click target identity the shell dispatches
    // on click (approval:<id>:queue|card,
    // irc:<conversation>, screenshot:<url>,
    // copy:<text>, info, error); kind is the
    // duration/eviction class (core
    // ToastDurations vocabulary). clickToken is
    // set only for legacy callback raises
    // (pre-v14 ShowIrcToast closures): the
    // callback itself stays shell-side keyed by
    // token, so the toast (and its snapshot
    // handoff across a toasts generation swap)
    // carries no module reference. aggregateKey
    // non-empty = dwelling aggregate (irc
    // messages stack as one, latest wins).
    public sealed class ToastRaiseRequest
    {
        public string Title { get; set; } = "";
        public string Body { get; set; } = "";
        public string Route { get; set; } = "";
        public string Kind { get; set; } = "";
        public string ClickToken { get; set; } = "";
        public string AggregateKey { get; set; } = "";
    }

    // the la.toasts generation's sink, held
    // shell-side for exactly one generation
    // (subscribe in Initialize, dropped at drain
    // dispose, so it cannot pin a dead
    // generation). raises/dismisses that arrive
    // before Activate (boot load order, swap
    // cutover) queue module-side and flush after
    // the snapshot restore, in arrival order.
    public interface IToastSink
    {
        void Raise(ToastRaiseRequest request);
        void DismissRoutePrefix(string prefix);
        void DismissAggregate(string aggregateKey);
        void DismissClickToken(string clickToken);
    }

    // dialogue field controls (contract v5):
    // shell-owned renderer shared with agent
    // views (one yes/no/other renderer, never a
    // module copy that can drift). root crosses
    // as object (wpf StackPanel); answers cross
    // as json (field id -> core FieldAnswer
    // shape). dispose unhooks focus callbacks so
    // a drained generation cannot be pinned.
    public interface IApprovalFieldControls : IDisposable
    {
        object Root { get; }
        string CollectJson();
        void RestoreJson(string? answersJson);
        bool SetDecision(string decision,
            bool focusOther);
        bool FocusOther();
        event Action<bool>? OtherFocusChanged;
    }

    // what the shell lends a module generation. every
    // member is shell-owned and generation-scoped: the
    // context is dropped with the generation, and calls
    // after drain are refused by the shell implementation
    // (logged, no-op) rather than reaching into a dead
    // generation's behalf.
    public interface IModuleHostContext
    {
        string ModuleId { get; }
        int Generation { get; }
        // where this generation was loaded from
        // (modules_dir override, bundled install artifact,
        // or last-good store) -- diagnostics honesty.
        string Source { get; }
        string ModuleDir { get; }
        string InstallDir { get; }
        string CacheDir { get; }

        // declared-dependency state for THIS
        // generation (contract v16): the module
        // reads whether its sidecar is running /
        // restarting / failed instead of probing
        // or spawning it. unknown id = stopped
        // state naming the miss, never a throw.
        ModuleDependencyState GetDependencyState(
            string dependencyId) =>
            new ModuleDependencyState
            {
                Id = dependencyId,
                State = "stopped",
                LastError = "host does not supervise " +
                    "dependencies (pre-v16 shell)",
            };

        IReadOnlyList<ModuleDependencyState>
            GetDependencyStates() =>
            Array.Empty<ModuleDependencyState>();

        // keybind capture suspend (contract v16):
        // palette capture suspends la.keys
        // chords; modules with their own keyboard
        // hooks (la.logos caps gesture hook) must
        // stand down too, or capturing a caps bind
        // toggles dictation. host broadcasts via
        // ICasuModule.OnKeybindCaptureSuspendChanged
        // and lends current state here for a
        // generation activating mid-capture.
        bool KeybindCaptureSuspended => false;

        // conditional esc for hold binds (contract
        // v16): consumer arms esc swallow for its bind
        // slug while a take/session is live (la.logos
        // recording after a toggle tap, caps already
        // up); esc then dispatches action+"-esc" and
        // never reaches the foreground app. disarm on
        // session end. capture suspend disarms all.
        void SetHoldEscArmed(string slug, bool armed) { }

        // conditional enter for hold binds (contract
        // v18): consumer arms bare-enter swallow for
        // its bind slug exactly while a take/session
        // is live (la.logos recording); enter then
        // dispatches action+"-enter" and never reaches
        // the foreground app, so the consumer can end
        // the session, insert, and synthesize its own
        // enter (end + send). armed ONLY by the
        // consumer -- hold key down alone never arms
        // enter -- and modified enter always passes
        // untouched. disarm on session end. capture
        // suspend disarms all.
        void SetHoldEnterArmed(string slug, bool armed) { }

        void Log(string message);
        void LogError(string message, Exception? error);

        // ini is the shared config/state store; modules
        // read their section and write state keys through
        // here, never by opening the file themselves.
        string? GetIniValue(string section, string key);
        IReadOnlyDictionary<string, string>
            GetIniSection(string section);
        Task SetIniValuesAsync(
            IReadOnlyList<ModuleIniWrite> writes);

        // register a wpf Window (as object: contracts has
        // no wpf reference) for shell topmost / ceremony /
        // fullscreen tracking. onFullscreenChanged(true)
        // means a fullscreen app owns the screen and the
        // module should step aside; false = come back.
        IModuleWindowHandle RegisterWindow(object window,
            ModuleWindowDescriptor descriptor,
            Action<bool>? onFullscreenChanged = null);

        // la.lay overlay seam (contract v17).
        // default members keep older hosts/modules
        // compatible; a v17 module never runs on
        // them (manifest gate), so defaults are
        // inert only. generation-scoped like the
        // rest: drained generations are refused by
        // the shell implementation.
        //
        // tenant side: register one overlay element
        // during Initialize. the shell validates +
        // stamps tenant identity; an invalid or
        // duplicate descriptor throws with the
        // reason, failing Initialize by name (the
        // running generation keeps serving) rather
        // than silently never surfacing. la.lay
        // itself is the host, not a tenant: its own
        // registrations are refused by name.
        IOverlayElementHandle RegisterOverlayElement(
            OverlayElementDescriptor descriptor) =>
            new ContractsDeadOverlayHandle(
                descriptor?.Id ?? "");

        // host side (la.lay only; other modules get
        // an empty snapshot + dead subscription,
        // logged shell-side): the aggregated
        // active-generation element snapshot, and a
        // change subscription fired whenever the
        // snapshot's membership changes (tenant
        // cutover, drain, rollback). the callback
        // may fire on the thread driving the swap;
        // la.lay marshals to its ui thread and must
        // not block. dispose unsubscribes; drain
        // disposes, so a dead la.lay generation is
        // never called and tenants are untouched by
        // la.lay draining.
        IReadOnlyList<OverlayElementSnapshot>
            GetOverlayElements() =>
            Array.Empty<OverlayElementSnapshot>();

        IDisposable SubscribeOverlayElements(
            Action<IReadOnlyList<
                OverlayElementSnapshot>> onChanged) =>
            new ContractsDeadDisposable();

        // la.broker capability seam (contract v19):
        // this generation's broker session, identity
        // shell-stamped. declare provides/needs/wants
        // during Initialize; matching considers
        // active generations only, flips at cutover,
        // and the host withdraws every registration
        // at drain. default is the dead session:
        // inert on pre-v19 hosts, which the manifest
        // gate keeps v19 modules off anyway.
        IBrokerSession Broker =>
            new ContractsDeadBrokerSession(
                ModuleId, Generation);

        // ask the shell to open options focused on a
        // settings group (pet.settings). unknown groups
        // open plain options.
        void RequestOptions(string focusGroup);

        // ask the shell to open the command palette in
        // a named sub-mode (pet.preview registry
        // dispatch, oz dec 19). unknown modes open the
        // plain palette.
        void RequestPalette(string mode);

        // status chip on the app bar (oz dec 19
        // 20:23 cst: keyboard indicator lives on
        // la.playa/app bar, NOT attached to the
        // pet; generalized contract v20, surfaces
        // slice 1). id must name a status-chip
        // surface this generation declared on
        // ICasuModule.Surfaces -- an undeclared id
        // is refused by name in the log, never
        // silently dropped. label null hides.
        // click behavior is the declaration's
        // (Action dispatch or OptionsGroup); the
        // optionsGroup argument is the pre-v20
        // shape and is ignored. default no-op so
        // older hosts/modules stay compatible.
        void SetStatusChip(string id, string? label,
            string tooltip, string optionsGroup) { }

        // tray badge count for a tray-item surface
        // that declared ClaimsBadge (contract
        // v20). id must name this generation's own
        // badge-claiming tray item; anything else
        // is refused by name. the count renders
        // only while this surface holds the claim
        // (highest priority claim wins). default
        // no-op so older hosts stay compatible.
        void SetSurfaceBadge(string surfaceId,
            int count) { }

        // hold an appbar-segment surface active or
        // release it (contract v20, surfaces slice
        // 2): a segment declaring visibility
        // when-active / on-demand renders only
        // while active; an always segment ignores
        // this. id must name an appbar-segment
        // this generation declared -- anything
        // else is refused by name in the log.
        // default no-op so older hosts stay
        // compatible.
        void SetSurfaceActive(string surfaceId,
            bool active) { }

        // subscribe to host audio bands (~20fps cap,
        // ui thread). dispose unsubscribes; the host
        // stops analysis polling when the last
        // subscriber leaves. frames keep arriving
        // while paused (Playing=false) so consumers
        // decay instead of snapping.
        IDisposable SubscribeAudio(
            Action<AudioBandsFrame> onFrame);

        // passkey ceremony (windows hello / picker)
        // is up right now. shell-owned: the same
        // drop/restore that clears topmost sets it.
        bool CeremonyActive { get; }

        // subscribe to physical keycap events (ui
        // thread) + ceremony changes. dispose
        // unsubscribes; the host raw-input observer
        // unregisters when the last subscriber
        // leaves, so no subscription = no key
        // observation anywhere in the shell.
        // onCeremonyChanged(true) means forwarding
        // has already stopped; consumers end any
        // key-driven form immediately.
        IDisposable SubscribeKeycaps(
            Action<KeycapEvent> onKeycap,
            Action<bool> onCeremonyChanged);

        // la.keys seam (contract v3, headless: no
        // window of its own). the bar window handle
        // RegisterHotKey posts WM_HOTKEY to; IntPtr.Zero
        // until the shell window exists, module defers
        // and the shell re-triggers registration.
        // default members keep older hosts/modules
        // compatible; a v3 module never runs on them
        // (manifest gate), so defaults are inert only.
        IntPtr HotkeyWindowHandle => IntPtr.Zero;

        // resolved binds + double-tap window, read at
        // every (re)register so rebinds/overrides the
        // shell resolved are what actually registers.
        IReadOnlyList<HotkeyBindDescriptor> GetKeybinds(
            out int doubleTapMs)
        {
            doubleTapMs = 350;
            return Array.Empty<HotkeyBindDescriptor>();
        }

        // a chord/double-tap fired: shell dispatches
        // the action through the one command registry.
        void DispatchHotkey(string action) { }

        // registration outcome sink (diagnostics +
        // rebind result). generation-scoped like the
        // rest: drained generations are refused.
        void ReportHotkeys(
            HotkeyRegistrationReport report) { }

        // modal chord armed indicator (contract
        // v26): la.keys reports the armed path +
        // live children as text while the tree is
        // armed, null on close/timeout/cancel. shell
        // renders it in the status segment; la.keys
        // stays headless. hook-thread caller: the
        // shell queues onto the ui thread.
        void NotifyModalChordArmed(string? indicator) { }

        // [keys] modal_timeout_ms, read at every
        // (re)register beside the binds.
        int ModalTimeoutMs => 3000;


        // la.irc seam (contract v4). default members
        // keep older hosts/modules compatible; a v4
        // module never runs on them (manifest gate),
        // so defaults are inert only. generation-
        // scoped like the rest: drained generations
        // are refused by the shell implementation.
        IrcConfigSnapshot GetIrcConfig() =>
            new IrcConfigSnapshot();

        // deck-owned toast window (tray route/kind
        // irc, coalesce + duration policy shell-side);
        // click runs onClick on the ui thread. the
        // shell dismisses irc toasts at generation
        // drain so a click callback cannot pin the
        // old generation.
        void ShowIrcToast(string title, string text,
            Action onClick) { }

        // panel opened: shell clears pending irc
        // notifications (oz dec 18 2026).
        void NotifyIrcPanelOpened() { }

        // share-image upload via the shell screenshot
        // indexer; returns public url or "" when
        // unprovisioned/failed (module keeps the png
        // on the clipboard either way).
        Task<string> ShareUploadAsync(byte[] png,
            string fileName, string altText) =>
            Task.FromResult("");

        // native webauthn passkey login against the
        // bouncer auth base; shell owns the ceremony
        // (topmost drop included).
        Task<PasskeyLoginResult> PasskeyLoginAsync(
            string baseUrl, IntPtr hwnd) =>
            Task.FromResult(new PasskeyLoginResult
            {
                Error = "passkey login unavailable",
            });

        // vim :!cmd local shell (user-typed in the
        // composer; shell owns process spawning).
        Task<string> RunVimShellAsync(string shell,
            string command) =>
            Task.FromResult("shell unavailable");

        // pin chrome for a module window: pin button
        // + [windows] topmost.<key>/geometry ini
        // persistence, shell-owned like every deck
        // window. key is the persistence key (irc,
        // ansi). registration for ceremony/fullscreen
        // is RegisterWindow, separately.
        void AttachWindowPin(object window, string key) { }

        // foreground bring-to-front (shell transient-
        // focus ladder: z-order + foreground borrow).
        void BringWindowToFront(object window,
            string label) { }

        // click-drag text selection mechanics over
        // read-only text blocks (shell SelectableText;
        // one live selection across all scopes).
        // scope/blocks cross as object (wpf types,
        // contracts has no wpf reference); the mouse
        // event arg crosses as object too.
        // interceptDown returns a token handed back
        // to clickFallback on a plain click;
        // ignoreDown scopes the selection must not
        // claim. dispose unhooks + clears a live
        // selection this scope owns.
        IDisposable AttachTextSelection(object scope,
            Func<IReadOnlyList<object>> blocks,
            Func<object, object?>? interceptDown = null,
            Action<object?>? clickFallback = null,
            Func<object, bool>? ignoreDown = null) =>
            new ContractsDeadDisposable();

        IReadOnlyList<object> TextBlocksUnder(
            object root) => Array.Empty<object>();

        string CurrentTextSelection => "";
        void ClearTextSelection() { }

        // visual-tree ancestor helpers that survive
        // inline (Run/Hyperlink) original sources.
        object? VisualParentOf(object? node) => null;
        object? ContainerFromElement(object control,
            object? source) => null;


        // la.approvals seam (contract v5). default
        // members keep older hosts/modules
        // compatible; a v5 module never runs on
        // them (manifest gate), so defaults are
        // inert only. generation-scoped like the
        // rest: drained generations are refused by
        // the shell implementation.
        ApprovalsConfigSnapshot GetApprovalsConfig() =>
            new ApprovalsConfigSnapshot();

        // daemon pending-dialogue feed: the shell
        // status poll pushes the parsed core
        // PendingDialogue list (objects, shared
        // core identity) on every poll. the daemon
        // owns the cards; this is presentation
        // input only. dispose unsubscribes; drain
        // disposes. a module that is down simply
        // misses polls -- cards stay parked
        // daemon-side and re-present on load.
        IDisposable SubscribeApprovalsFeed(
            Action<IReadOnlyList<object>> onPending) =>
            new ContractsDeadDisposable();

        // daemon verb send (dialogue-answer /
        // dialogue-pause): args as json object
        // text ("" = no args), returns "" on
        // success or the daemon/transport error.
        // never respawns the daemon: a card answer
        // to a dead daemon surfaces, it does not
        // resurrect one.
        Task<string> SendDaemonVerbAsync(string verb,
            string argsJson) =>
            Task.FromResult("daemon verb unavailable");

        // daemon verb query (approval history):
        // raw response json for core parsing.
        Task<DaemonVerbResult> QueryDaemonVerbAsync(
            string verb, string argsJson) =>
            Task.FromResult(new DaemonVerbResult
            {
                Error = "daemon verb unavailable",
            });

        // tray count badge + bar approvals button
        // (shell-owned chrome; module owns the
        // count's meaning). superseded contract
        // v20: the badge is a tray-item claim on
        // the declared approvals surface and the
        // count source is the shell's daemon poll,
        // so la.approvals no longer pushes it. the
        // member stays so a pre-v20 approvals
        // generation (last-good rollback) still
        // loads; the shell routes it to the
        // generic badge claim, no approvals-shaped
        // chrome remains.
        void SetApprovalsBadge(int count) { }

        // approval toast sink: deck-owned toast
        // window (toasts slice extracts later;
        // this seam is its coordinate). click
        // routing is by route string shell-side
        // (approval:<id>:queue|card -> module
        // action), never a module callback, so a
        // persistent toast survives a generation
        // swap and cannot pin the old generation.
        void ShowApprovalToast(string title,
            string body, string route, string kind) { }
        void DismissApprovalToasts(
            string routePrefix) { }
        IReadOnlyList<string>
            VisibleApprovalToastIds() =>
            Array.Empty<string>();

        // foreground fullscreen probe (card pop
        // deferral; shell owns the win32 walk).
        bool ForegroundIsFullscreen() => false;

        // resolved bind display for an action
        // ("ctrl+alt+win+s" / "unbound").
        string GetBindDisplay(string action) =>
            "unbound";

        // alt-drag window chrome + shortcut
        // tooltips (shell-owned, bind-aware).
        void AttachWindowDrag(object window) { }
        void ApplyShortcutTooltip(object control,
            string label, string action) { }
        void ApplyShortcutTooltipText(object control,
            string label, string text) { }

        // plain selectable read-only text block
        // (card body / args / canonical bytes).
        object? MakeReadOnlyText(string text,
            bool muted = false,
            double fontSize = 12) => null;

        // dialogue field controls for one card;
        // fields is the core DialogueField list
        // (objects, shared core identity).
        IApprovalFieldControls CreateFieldControls(
            object fields, Action onChanged,
            bool bigDecision,
            Action<string>? decisionPicked) =>
            new ContractsDeadFieldControls();

        // proposal passkey seam: fetch + verify
        // canonical payload shell-side, render
        // crosses for display; sign re-fetches,
        // refuses on canonical-hash mismatch or
        // verification problems, then runs the
        // native webauthn ceremony (rp
        // approve.casuconsulto.click, user
        // verification required, topmost drop
        // shell-owned) and posts the signed
        // answer. returns the status line; throws
        // with the refusal text. no plain yes
        // exists on either side of this seam.
        Task<ProposalFetchResult> FetchProposalAsync(
            string requestId, string expectedKind) =>
            Task.FromResult(new ProposalFetchResult
            {
                Problems = new[]
                {
                    "proposal signing unavailable",
                },
            });

        Task<string> SignProposalAsync(
            string requestId, string expectedKind,
            bool approve, IntPtr hwnd,
            string expectedCanonicalHash) =>
            Task.FromResult(
                "proposal signing unavailable");

        // la.palette seam (contract v6). default
        // members keep older hosts/modules
        // compatible; a v6 module never runs on
        // them (manifest gate), so defaults are
        // inert only. generation-scoped like the
        // rest: drained generations are refused
        // by the shell implementation.
        PaletteConfigSnapshot GetPaletteConfig() =>
            new PaletteConfigSnapshot();

        // composed registry + resolved binds
        // snapshot (see PaletteRegistrySnapshot).
        PaletteRegistrySnapshot
            GetPaletteRegistry() =>
            new PaletteRegistrySnapshot();

        // run one registry action through the
        // shell dispatcher -- the same path a
        // keybind takes, module actions and
        // theme-set:<id> included. unknown/dead
        // module actions are named shell-side,
        // never silent.
        void DispatchCommand(string action) { }

        // persist one [keys] override (value
        // null removes it) + re-register chords
        // through la.keys. the module plans
        // first through core KeybindEdit
        // (duplicates block, overlaps warn);
        // this seam only persists + rebinds.
        Task<PaletteBindResult> ApplyPaletteBindAsync(
            string slug, string? iniValue) =>
            Task.FromResult(new PaletteBindResult
            {
                Message =
                    "keybind editing unavailable",
            });

        // capture suspend/resume: while the
        // palette listens for actual keys, the
        // la.keys generation unregisters
        // every chord + the double-tap hook so
        // capturing ctrl+alt+win+c cannot fire
        // the palette; resume re-registers from
        // ini. drain during capture resumes --
        // a half-captured chord never persists
        // and chords never stay suspended.
        void SuspendHotkeysForCapture() { }
        Task ResumeHotkeysAfterCaptureAsync() =>
            Task.CompletedTask;

        // retired pet preview seam: la.palette reads
        // preview entries through the pet.preview
        // broker capability since core-extraction
        // step 2 (oz dec 27 2026; PetContracts.cs).
        // the member stays so a pre-v19 la.palette
        // generation degrades to an empty preview
        // instead of a missing method; the shell no
        // longer implements it.
        IReadOnlyList<object>
            GetPetPreviewEntries() =>
            Array.Empty<object>();

        // transient-window foreground focus
        // (shell TransientFocus ladder: borrow
        // foreground rights, focus the box,
        // verify, retry, log the verdict when
        // log is set). box crosses as object
        // (wpf TextBox).
        void FocusTransientWindow(object window,
            object? box, string label, bool log) { }

        // explicit pin intent for a module
        // window: like AttachWindowPin, but the
        // caller's pinned value (snapshot
        // handoff, else ini [windows]
        // topmost.<key>, else the surface
        // default) is authoritative for this
        // attach -- the async ini re-read does
        // not override it. toggles still
        // persist to ini shell-side.
        void AttachWindowPin(object window,
            string key, bool pinned) =>
            AttachWindowPin(window, key);

        // current pin intent (registry intent,
        // not the ceremony-dropped Topmost
        // flag): snapshot handoff reads this so
        // a swap mid-ceremony keeps the pin.
        bool IsWindowPinned(object window) => false;

        // la.prompt seam (contract v7). default
        // members keep older hosts/modules
        // compatible; a v7 module never runs on
        // them (manifest gate), so defaults are
        // inert only. generation-scoped like the
        // rest: drained generations are refused
        // by the shell implementation.
        PromptConfigSnapshot GetPromptConfig() =>
            new PromptConfigSnapshot();

        // current manifest slot snapshot (see
        // PromptManifestSnapshot). read at
        // window construct + every change.
        PromptManifestSnapshot
            GetPromptManifest() =>
            new PromptManifestSnapshot();

        // manifest hot-reload subscription:
        // fires after every load attempt (ok =
        // surface swapped, !ok = rejected, last
        // good stays up) on the watcher thread;
        // the module marshals to its ui thread.
        // dispose unsubscribes; drain disposes,
        // so a dead generation is never called
        // and cannot pin itself through the
        // shell watcher.
        IDisposable SubscribePromptManifest(
            Action<PromptManifestSnapshot>
                onChanged) =>
            new ContractsDeadDisposable();

        // stateless cold dispatch to 343-harness
        // via the api host (docs/prompt-
        // harness.md): shell assembles the
        // onboarding bootstrap fresh, selects
        // auth ([prompt] token override, else
        // [bouncer] passcode session; neither =
        // honest auth_unavailable, never sends
        // bare), posts, maps the error kind
        // verbatim, and appends the history
        // jsonl (+ outbox fallback when
        // configured). carried prompt/reply are
        // the module's explicit carry-context
        // history, marked as carried shell-side
        // and recorded in the log. phase reports
        // "assembling bootstrap"/"dispatching";
        // cancel aborts and logs cancelled (no
        // outbox fallback -- oz chose to stop).
        Task<PromptDispatchResult>
            DispatchPromptAsync(string prompt,
                string? carriedPrompt,
                string? carriedReply,
                Action<string>? phase,
                CancellationToken cancel) =>
            Task.FromResult(new PromptDispatchResult
            {
                Status = "failed",
                Prompt = prompt,
                ErrorKind = "dispatch_unavailable",
                ErrorDetail =
                    "prompt dispatch unavailable",
            });

        // transient focus with the caret/
        // selection preserved exactly (prompt
        // draft across dismiss/reopen + swap
        // handoff); the v6 overload resets the
        // caret to the end, which would move a
        // restored selection.
        void FocusTransientWindow(object window,
            object? box, string label, bool log,
            bool preserveCaret) =>
            FocusTransientWindow(window, box,
                label, log);

        // la.options seam (contract v8). default
        // members keep older hosts/modules
        // compatible; a v8 module never runs on
        // them (manifest gate), so defaults are
        // inert only. generation-scoped like the
        // rest: drained generations are refused
        // by the shell implementation. secrets
        // are write-only across this seam: a
        // typed secret/passcode crosses once
        // into the shell apply/auth call and is
        // never returned, snapshotted, or logged
        // by either side.
        Task<OptionsSnapshot>
            GetOptionsSnapshotAsync() =>
            Task.FromResult(new OptionsSnapshot());

        // [hub] restore_state, resolved sync for
        // module Activate/drain (the snapshot
        // carries it too, but that load is async).
        bool GetOptionsRestoreState() => true;

        // validate + persist one registry row +
        // live side effects (refresh, accent,
        // start-on-login, daemon reload) shell-
        // side; value null clears the key.
        // returns the row's inline error or the
        // status note.
        Task<OptionsResult> SaveOptionsSettingAsync(
            string section, string key,
            string? value) =>
            Task.FromResult(new OptionsResult
            {
                Error = "options unavailable",
            });

        // connection save: persist api/player
        // bases + daemon reload-config.
        Task<OptionsResult>
            SaveOptionsConnectionAsync(
                string apiRaw, string playerRaw) =>
            Task.FromResult(new OptionsResult
            {
                Error = "options unavailable",
            });

        // auth seam: passcode (null when
        // usePasskey) + minted token stay shell-
        // side; the shell persists token +
        // connection and pushes set-token to the
        // daemon. hwnd is the options window
        // handle for the passkey ceremony
        // (topmost drop shell-owned).
        Task<OptionsResult>
            AuthenticateOptionsAsync(string apiRaw,
                string playerRaw, string? passcode,
                bool usePasskey, IntPtr hwnd) =>
            Task.FromResult(new OptionsResult
            {
                Error = "auth unavailable",
            });

        Task<OptionsResult> ResetOptionsTokenAsync() =>
            Task.FromResult(new OptionsResult
            {
                Error = "auth unavailable",
            });

        // bar placement/appearance applies; the
        // result snapshot carries the synced
        // anchor/appbar/theme/font state.
        Task<OptionsResult> ApplyOptionsAnchorAsync(
            string anchor) =>
            Task.FromResult(new OptionsResult
            {
                Error = "options unavailable",
            });

        Task<OptionsResult> ApplyOptionsAppbarAsync(
            bool on) =>
            Task.FromResult(new OptionsResult
            {
                Error = "options unavailable",
            });

        // theme catalogue/apply seam (themes
        // extraction later; the picker window
        // stays shell-side until then).
        Task<OptionsResult> ApplyOptionsThemeAsync(
            string themeId) =>
            Task.FromResult(new OptionsResult
            {
                Error = "theme unavailable",
            });

        void ShowOptionsThemePicker() { }

        // ask the shell to re-read config and
        // notify modules (contract v15): a
        // module that wrote ini state another
        // module renders (theme picker -> pet
        // glyph palette, oz dec 21 2026) gets
        // live apply without owning the
        // refresh. shell marshals to ui.
        void RequestConfigRefresh() { }

        // accent apply: throws-as-error (bad hex
        // returns Error, ini untouched), exactly
        // the compiled-in Guard behaviour.
        Task<OptionsResult> ApplyOptionsAccentAsync(
            string accent) =>
            Task.FromResult(new OptionsResult
            {
                Error = "options unavailable",
            });

        // live font swap ([ui] font chains the
        // surface persisted via ini writes).
        void ApplyOptionsFonts(string bodyChain,
            string emphasisChain) { }

        // live-apply from config after ini writes
        // (bar buttons, ui checks, settings).
        void RefreshOptionsFromConfig() { }

        // audio apply: crossfade + eq-on to the
        // daemon, ini fallback when offline.
        Task<OptionsResult> ApplyOptionsAudioAsync(
            bool crossfadeOn, double crossfadeSecs,
            bool eqOn) =>
            Task.FromResult(new OptionsResult
            {
                Error = "options unavailable",
            });

        // daemon/debug actions: start|stop|
        // restart|status|health|debug-info.
        Task<OptionsDaemonResult> OptionsDaemonAsync(
            string action) =>
            Task.FromResult(new OptionsDaemonResult
            {
                Status = "daemon unavailable",
            });

        void ShowOptionsLogs() { }

        // open wpf-log|daemon-log|config-folder
        // in the os shell; returns the status
        // line to show ("" = opened, silent).
        string OpenOptionsPath(string kind) =>
            "open unavailable";

        // updates: check holds the pending
        // update shell-side; apply polls
        // OptionsUpdateProgress for the live
        // status text (no module callback for
        // the shell to pin at drain).
        Task<OptionsUpdateCheck>
            CheckOptionsUpdateAsync() =>
            Task.FromResult(new OptionsUpdateCheck
            {
                Status = "updates unavailable",
            });

        Task<OptionsUpdateApply>
            ApplyOptionsUpdateAsync() =>
            Task.FromResult(new OptionsUpdateApply
            {
                Error = "updates unavailable",
            });

        string OptionsUpdateProgress => "";

        void QuitOptionsShell() { }

        // re-register chords after a [keys]
        // ini write; returns the registration
        // report line.
        Task<string> RebindOptionsHotkeysAsync() =>
            Task.FromResult(
                "keybind editing unavailable");

        // module list/reload/rollback for the
        // debug section (hidden unless debug is
        // requested, surface-side).
        OptionsModulesSnapshot GetOptionsModules() =>
            new OptionsModulesSnapshot();

        void ReloadOptionsModule(string id) { }
        void RollbackOptionsModule(string id) { }

        // la.library seam (contract v9). default
        // members keep older hosts/modules
        // compatible; a v9 module never runs on
        // them (manifest gate), so defaults are
        // inert only. generation-scoped like the
        // rest: drained generations are refused
        // by the shell implementation, and a
        // catalog onUpdated callback is dropped
        // at drain so it cannot pin the old
        // generation. every verb returns "" on
        // success or the daemon/transport error
        // text; track ids cross in display order
        // as one atomic block per action.
        LibraryConfigSnapshot GetLibraryConfig() =>
            new LibraryConfigSnapshot();

        // stale-while-revalidate catalog load:
        // cached (memory, else daemon disk
        // cache) paints immediately, stale
        // (>10m) or force starts one shared
        // background refresh and onUpdated fires
        // when it settles. only a cache-less
        // first load waits on the network.
        Task<LibraryCatalogSnapshot>
            LoadLibraryCatalogAsync(bool force,
                Action<LibraryCatalogSnapshot>?
                    onUpdated) =>
            Task.FromResult(
                new LibraryCatalogSnapshot
                {
                    DaemonError =
                        "library catalog unavailable",
                });

        // recheck to completion (palette/button
        // recheck): daemon library-refresh
        // resync verb first, then the shell
        // cache force-refresh awaited, joining
        // an in-flight refresh instead of
        // refetching. daemon error rides the
        // result; the cache outcome still
        // reports honestly.
        Task<LibraryCatalogSnapshot>
            RecheckLibraryAsync() =>
            Task.FromResult(
                new LibraryCatalogSnapshot
                {
                    DaemonError =
                        "library recheck unavailable",
                });

        Task<LibraryPlaylistsSnapshot>
            FetchLibraryPlaylistsAsync() =>
            Task.FromResult(
                new LibraryPlaylistsSnapshot
                {
                    Error =
                        "playlists unavailable",
                });

        // queue/player verbs. play/queue/remove
        // act on the whole multi-selection
        // atomically; remove is queue-only --
        // library tracks are never deleted.
        // unknown ids are the daemon's to name
        // (it resyncs its library and reports),
        // never silently dropped shell-side.
        Task<string> PlayLibraryTracksAsync(
            string[] trackIds) =>
            Task.FromResult("player unavailable");
        Task<string> QueueLibraryTracksAsync(
            string[] trackIds, bool next) =>
            Task.FromResult("player unavailable");
        Task<string>
            RemoveLibraryTracksFromQueueAsync(
                string[] trackIds) =>
            Task.FromResult("player unavailable");
        Task<string> PlayLibraryArtistAsync(
            string artist, bool shuffle,
            string sort) =>
            Task.FromResult("player unavailable");
        Task<string> LoadLibraryPlaylistAsync(
            string playlistId, bool shuffle,
            bool append, bool next, string sort) =>
            Task.FromResult("player unavailable");
        Task<string> BuildLibraryQueueAsync(
            string source, string query) =>
            Task.FromResult("player unavailable");
        Task<string> SaveLibraryPlaylistAsync(
            string name) =>
            Task.FromResult("player unavailable");
        Task<string> LoadLibraryM3uAsync(
            string path) =>
            Task.FromResult("player unavailable");

        // cast action seam (contract v9;
        // rerouted through the la.cast
        // generation at v10, direct-verb
        // fallback when the module is down so
        // library cast survives, library
        // surface unchanged):
        // one track casts directly, a selection
        // casts as a named selection playlist,
        // a system playlist casts by id, an api
        // playlist loads first then casts the
        // queue (daemon names it). right-click
        // in library/queue is the entry point.
        Task<string> CastLibraryTracksAsync(
            string[] trackIds) =>
            Task.FromResult("cast unavailable");
        Task<string> CastLibraryPlaylistAsync(
            string playlistId) =>
            Task.FromResult("cast unavailable");

        // queue slideout is shell bar chrome;
        // the library window asks, never owns.
        void ShowLibraryQueue() { }

        // la.cast seam (contract v10). default
        // members keep older hosts/modules
        // compatible; a v10 module never runs
        // on them (manifest gate), so defaults
        // are inert only. generation-scoped
        // like the rest: drained generations
        // are refused by the shell
        // implementation and the state-feed
        // callback is dropped at drain so it
        // cannot pin the old generation.
        // every verb returns "" on success or
        // the daemon/transport error text;
        // the outcome itself lands as toast +
        // bar tv chip via daemon status.
        // oz-initiated verbs are direct (no
        // card); agent-initiated cast cards
        // daemon-side under policy.cast --
        // nothing here changes that gate.
        CastConfigSnapshot GetCastConfig() =>
            new CastConfigSnapshot();

        // daemon cast-state feed: the shell
        // status poll republishes association/
        // label/mode; subscribe replays the
        // last known state at once. read-only
        // -- subscribing never discovers,
        // pairs, or casts (no auto-cast on
        // swap/boot).
        IDisposable SubscribeCastState(
            Action<CastStateSnapshot> onState) =>
            new ContractsDeadDisposable();

        // discovery/association ladder
        // (daemon-side: per-interface ssdp,
        // then unicast subnet scan for ecp
        // :8060, then manual ip; found tv
        // persists to [cast] ip/device).
        // ip "" = discover; set = manual
        // association, discovery bypassed.
        Task<string> CastPairAsync(string ip) =>
            Task.FromResult("cast unavailable");
        Task<string> CastStatusAsync() =>
            Task.FromResult("cast unavailable");

        // ecp control verbs (daemon is the
        // only part that talks to the tv;
        // no channel installs ever -- the tv
        // is shared, dlna pull is the
        // no-install fallback).
        Task<string> CastYouTubeAsync(
            string url) =>
            Task.FromResult("cast unavailable");
        Task<string> CastLaunchAsync(
            string name) =>
            Task.FromResult("cast unavailable");
        Task<string> CastRemoteAsync(
            string key) =>
            Task.FromResult("cast unavailable");
        Task<string> CastTextAsync(
            string text) =>
            Task.FromResult("cast unavailable");
        Task<string> CastInputAsync(
            string input) =>
            Task.FromResult("cast unavailable");
        // direction: up | down | mute
        Task<string> CastVolumeAsync(
            string direction) =>
            Task.FromResult("cast unavailable");
        Task<string> CastPowerAsync() =>
            Task.FromResult("cast unavailable");

        // player path (daemon-side: media
        // assistant push when installed, else
        // dlna MediaServer pull through Roku
        // Media Player, else named error; pls
        // resolved daemon-side, playlists
        // chained/container per receiver).
        // trackId "" = current track.
        Task<string> CastSendAsync(
            string trackId) =>
            Task.FromResult("cast unavailable");
        Task<string> CastStreamAsync() =>
            Task.FromResult("cast unavailable");
        // playlistId "" = queue from current
        // index; sys: id casts directly.
        Task<string> CastPlaylistAsync(
            string playlistId) =>
            Task.FromResult("cast unavailable");
        // atomic selection block, display
        // order, cast as a named playlist.
        Task<string> CastTracksAsync(
            string[] trackIds, string name) =>
            Task.FromResult("cast unavailable");
        // cast mode: playback lives on the
        // tv, transport controls the tv;
        // entering casts station stream (from
        // stream) or queue (else), daemon
        // state machine owns the rest.
        Task<string> CastModeAsync() =>
            Task.FromResult("cast unavailable");


        // la.screenshots seam (contract v11).
        // default members keep older hosts/
        // modules compatible; a v11 module
        // never runs on them (manifest gate),
        // so defaults are inert only.
        // generation-scoped like the rest:
        // drained generations are refused by
        // name. the indexer token never
        // crosses this seam in either
        // direction.
        ScreenshotsConfigSnapshot
            GetScreenshotsConfig() =>
            new ScreenshotsConfigSnapshot();

        // authenticated indexer http: shell
        // attaches base_url + scoped bearer
        // to the relative path. cancellation
        // is the module drain/search
        // supersede signal and must abort
        // the send (a drained generation
        // never completes an upload behind
        // the new generation's queue).
        Task<ScreenshotHttpResult>
            ScreenshotIndexerHttpAsync(
                ScreenshotHttpRequest request,
                CancellationToken ct) =>
            Task.FromResult(
                new ScreenshotHttpResult
                {
                    Error = "screenshots indexer " +
                        "seam unavailable",
                });

        // upload landed: shell owns the url
        // clipboard no-clobber decision
        // (clipboardSeq = sequence at capture
        // detect; text copied since is never
        // clobbered, the snipping-tool image
        // is replaced on purpose), the
        // clickable toast (click copies
        // again, shell callback so no module
        // generation is pinned), and the info
        // line. [screenshots] copy_url is
        // read shell-side.
        void ShowScreenshotUploaded(string url,
            uint clipboardSeq) { }

        // search-window enter/double-click
        // copy: shell clipboard + info/error
        // line; true = copied.
        bool CopyScreenshotUrl(string url) => false;

        // status readout: shell log + info
        // first line + balloon, as the
        // compiled-in surface did.
        void ShowScreenshotStatus(string text) { }

        // share/slice pending pull/complete:
        // the shell parks the png and routes
        // an internal action to this
        // generation; take removes it (null =
        // already taken/expired), complete
        // resolves the irc caller exactly
        // once. drain completes "" by name.
        ScreenshotShareRequest?
            TakeScreenshotShare(string id) => null;
        void CompleteScreenshotShare(string id,
            string url) { }

        // la.search seam (contract v12).
        // default members keep older hosts/
        // modules compatible; a v12 module
        // never runs on them (manifest
        // gate), so defaults are inert only.
        // generation-scoped like the rest:
        // drained generations are refused by
        // the shell implementation, and a
        // catalog onUpdated callback is
        // dropped at drain so it cannot pin
        // the old generation. catalog +
        // playlists outcomes reuse the v9
        // snapshot types: one shared catalog
        // identity, never a search copy.
        // every verb returns "" on success
        // or the daemon/transport error
        // text, with the compiled-in search
        // window's exact arg shapes.
        SearchConfigSnapshot GetSearchConfig() =>
            new SearchConfigSnapshot();

        // stale-while-revalidate catalog
        // load, same shell cache as v9:
        // cached paints immediately, stale
        // (>10m) or force starts one shared
        // background refresh and onUpdated
        // fires when it settles.
        Task<LibraryCatalogSnapshot>
            LoadSearchCatalogAsync(bool force,
                Action<LibraryCatalogSnapshot>?
                    onUpdated) =>
            Task.FromResult(
                new LibraryCatalogSnapshot
                {
                    DaemonError =
                        "search catalog unavailable",
                });

        // user playlists from the api;
        // system playlists derive module-
        // side from the catalog through core
        // Playlists.SystemFromLibrary +
        // Merge. error set = api fetch
        // failed, system lists still
        // searchable (compiled-in parity).
        Task<LibraryPlaylistsSnapshot>
            FetchSearchPlaylistsAsync() =>
            Task.FromResult(
                new LibraryPlaylistsSnapshot
                {
                    Error =
                        "playlists unavailable",
                });

        // enter/double-click play: track
        // plays now, playlist loads + plays
        // (unshuffled). shift/ctrl+enter
        // queue: track queues next/last,
        // playlist appends next/last.
        Task<string> PlaySearchTrackAsync(
            string trackId) =>
            Task.FromResult("player unavailable");
        Task<string> QueueSearchTrackAsync(
            string trackId, bool next) =>
            Task.FromResult("player unavailable");
        Task<string> LoadSearchPlaylistAsync(
            string playlistId, bool append,
            bool next) =>
            Task.FromResult("player unavailable");

        // queue all results: queue-build
        // from the current query (source
        // "search", or "all" for the empty
        // query), unshuffled, limit 200 --
        // deliberately not the v9 library
        // build, which shuffles.
        Task<string> BuildSearchQueueAsync(
            string source, string query) =>
            Task.FromResult("player unavailable");

        // queue slideout is shell bar
        // chrome; the search window asks
        // after a queue-build, never owns.
        void ShowSearchQueue() { }

        // la.themes seam (contract v13).
        // default members keep older hosts/
        // modules compatible; a v13 module
        // never runs on them (manifest
        // gate), so defaults are inert only.
        // generation-scoped like the rest:
        // drained generations are refused by
        // the shell implementation, so a
        // dead generation can never re-skin
        // the deck behind the new one. the
        // brush dictionary itself never
        // crosses: the module computes token
        // -> brush-key hex values through
        // core and the shell mutates the
        // shared brush instances every open
        // window already references (static
        // + dynamic resource alike re-skin
        // live). the texture brush is
        // module-built material (framework
        // DrawingBrush, no module types) and
        // crosses as object for the shell to
        // slot into the dictionary; overlays
        // referencing it by key survive a
        // generation swap, and a module-down
        // deck keeps the last applied theme
        // rendering on the compiled defaults.
        ThemesConfigSnapshot GetThemesConfig() =>
            new ThemesConfigSnapshot();

        // mutate shared brushes: map is
        // brush key -> hex (core BrushMap
        // output); accentHex non-null wins
        // the Accent key (ini override,
        // module-normalized); halftoneTintHex
        // re-tints the halftone tile ground.
        void ApplyThemeBrushes(
            IReadOnlyDictionary<string, string>
                brushes,
            string? accentHex,
            string halftoneTintHex) { }

        // slot the module-built texture tile
        // brush into the shared dictionary
        // (ThemeTextureBrush key).
        void SetThemeTextureBrush(object brush) { }

        // structure tokens (oz dec 21 2026:
        // themes are reskins, palettes are
        // sub-themes): radius/borderWidth from
        // the generated definition, applied to
        // the shared style resources so controls
        // re-shape with the theme, not just
        // re-color. shadow/density/chrome are
        // not in the definitions (named gaps);
        // accent/font_lock/manual overrides are
        // the escape hatch and stay untouched.
        void ApplyThemeStructure(
            double radiusCardPx,
            double radiusControlPx,
            double radiusSheetPx,
            double borderWidthPx) { }

        // every open deck window, as objects
        // (wpf Window): texture overlay
        // attach + theme-enter targets. the
        // module owns the material, the
        // shell owns which windows exist.
        IReadOnlyList<object> GetOpenWindows() =>
            Array.Empty<object>();

        // bundled-font resource application:
        // chains are the module's decision
        // (theme preferred face vs font_lock
        // vs manual pick), the pack-uri font
        // families are shell resources.
        void ApplyThemeFonts(string bodyChain,
            string emphasisChain) { }

        // options manual font pick (local
        // until the next theme change, cookie
        // contract parity): shell-held state
        // the module reads for its font-chain
        // decision and clears on a theme pick.
        string? ManualFontChain => null;
        void ClearManualFontChain() { }

        // an apply landed: shell re-palettes
        // the pet off the ini change and
        // refreshes options/diagnostics
        // current-theme readouts.
        void NotifyThemeApplied(string themeId,
            string paletteId) { }

        // la.toasts seam (contract v14).
        // default members keep older hosts/
        // modules compatible; a v14 module
        // never runs on them (manifest gate),
        // so defaults are inert only.
        // generation-scoped like the rest:
        // drained generations are refused by
        // the shell implementation. only the
        // la.toasts generation may subscribe /
        // dispatch / report; every other
        // module raises through ShowToast (or
        // the older named sinks, which the
        // shell bridge reroutes into the same
        // stack).
        ToastsConfigSnapshot GetToastsConfig() =>
            new ToastsConfigSnapshot();

        IDisposable SubscribeToasts(
            IToastSink sink) =>
            new ContractsDeadDisposable();

        // a toast was clicked: shell dispatches
        // by route (queue/card/irc/screenshot/
        // copy) or fires the shell-held legacy
        // callback named by clickToken, exactly
        // once. unknown route/token is a named
        // log line, never a silent dead click.
        void DispatchToastClick(string route,
            string clickToken) { }

        // stack state report after every stack
        // change: approval ids whose toast is
        // actually on screen, most recent
        // first (the y/n/u visible-target
        // query reads this cache; precedence
        // queue > card > toast stays core),
        // plus the live stack count for
        // diagnostics honesty.
        void ReportToastState(
            IReadOnlyList<string>
                visibleApprovalIds,
            int stackCount) { }

        // a toast settled without a click
        // (dismissed/expired/evicted/resolved):
        // shell drops the legacy click callback
        // for clickToken. generation-swap drain
        // does NOT report settled -- pending
        // toasts ride the snapshot and their
        // tokens must survive it.
        void ToastSettled(string route,
            string clickToken, string how) { }

        // generic route-routed raise for any
        // module surface (contract v14):
        // click dispatch is by route string
        // shell-side, so the toast survives
        // both the raising module's swap and
        // the toasts swap. la.irc message/
        // share toasts raise here; the v4
        // ShowIrcToast callback sink remains
        // for older generations.
        void ShowToast(string title, string body,
            string route, string kind) { }

        // settle toasts by route prefix without
        // firing click targets (generic form
        // of DismissApprovalToasts).
        void DismissToasts(string routePrefix) { }

        // la.trackist + la.midi seams
        // (contract v15). default members keep
        // older hosts/modules compatible; a
        // v15 module never runs on them
        // (manifest gate), so defaults are
        // inert only. everything else both
        // modules need is already lent above:
        // CacheDir (webview2 user data),
        // RegisterWindow/AttachWindowPin/
        // BringWindowToFront/IsWindowPinned,
        // ini restore state, log, toast.
        TrackistConfigSnapshot
            GetTrackistConfig() =>
            new TrackistConfigSnapshot();

        MidiConfigSnapshot GetMidiConfig() =>
            new MidiConfigSnapshot();

        void ShowInfo(string message);
        void ShowError(string message);
    }

    // the module itself. lifecycle, driven by the host:
    //   construct (parameterless) -> read Id / Version /
    //   ContractVersion / Commands / SettingsRows
    //   (health check + shadow registry, nothing visible)
    //   -> Initialize(host) -> RestoreSnapshot(old json)
    //   -> Activate() -> [ExecuteCommand /
    //   OnConfigChanged]* -> Drain() -> Dispose()
    // snapshot is a json string the module owns the
    // schema of (version it inside the json); an
    // incompatible snapshot must mean fresh start +
    // log, never a crash loop.
    public interface ICasuModule : IDisposable
    {
        string Id { get; }              // la.pet
        string Version { get; }         // module's own
        int ContractVersion { get; }
        IReadOnlyList<ModuleCommandDescriptor> Commands
            { get; }
        IReadOnlyList<ModuleSettingsRowDescriptor>
            SettingsRows { get; }

        // declared sidecar/daemon dependencies
        // (contract v16): must mirror module.json
        // "dependencies" exactly -- the host
        // refuses a generation whose code and
        // manifest disagree, by name, before
        // cutover. host starts them before
        // Activate, restarts on crash, kills at
        // drain. default: none (every pre-v16
        // module, unchanged).
        IReadOnlyList<ModuleDependencyDescriptor>
            Dependencies =>
            Array.Empty<ModuleDependencyDescriptor>();

        // declared surfaces (contract v20): every
        // place this module presents itself,
        // declared up front and read at stage time
        // beside Commands/SettingsRows. the static
        // part (id/kind/title/zone) must mirror
        // module.json "surfaces" exactly -- the
        // host refuses a generation whose code and
        // manifest disagree, by name, before
        // cutover. declaring any surface requires
        // contract version >= 20. default: none
        // (every pre-v20 module, unchanged).
        IReadOnlyList<SurfaceDescriptor> Surfaces =>
            Array.Empty<SurfaceDescriptor>();

        // declared config sections (contract
        // v24): the ini sections this module
        // owns, read at stage time beside
        // Commands/SettingsRows. declaring any
        // section requires contract version
        // >= 24 and claims the section whole
        // (see ModuleConfigSectionDescriptor).
        // default: none (every pre-v24 module,
        // unchanged; its rows keep merging over
        // the static registry as before).
        IReadOnlyList<ModuleConfigSectionDescriptor>
            ConfigSections =>
            Array.Empty<ModuleConfigSectionDescriptor>();

        // keybind capture suspend broadcast
        // (contract v16): true while palette
        // keybind capture is listening. a module
        // owning a keyboard hook unhooks / ignores
        // edges until false; la.keys unregisters
        // chords + hook (synthetic releases first)
        // on this broadcast. press/release
        // suppress binds are a la.keys bind kind
        // (hold-<key>, oz dec 25 2026); gesture
        // timing stays consumer-side.
        void OnKeybindCaptureSuspendChanged(
            bool suspended) { }

        void Initialize(IModuleHostContext host);
        string? CaptureSnapshot();
        void RestoreSnapshot(string? snapshotJson);
        void Activate();
        void OnConfigChanged();

        // run one of this module's command actions.
        // returns an info message for the shell to show,
        // or null for silence. throw = error toast with
        // the message; the module stays loaded.
        string? ExecuteCommand(string action);

        // stop accepting work, persist state, close
        // windows/timers/hooks. after Drain returns the
        // host disposes and unloads the generation; any
        // root the module leaves behind makes it a
        // zombie, named in log + diagnostics.
        void Drain();
    }

    internal sealed class ContractsDeadDisposable :
        IDisposable
    {
        public void Dispose() { }
    }

    internal sealed class ContractsDeadOverlayHandle :
        IOverlayElementHandle
    {
        public ContractsDeadOverlayHandle(string id) =>
            Id = id;
        public string Id { get; }
        public void Dispose() { }
    }

    internal sealed class ContractsDeadFieldControls :
        IApprovalFieldControls
    {
        public object Root => new object();
        public string CollectJson() => "{}";
        public void RestoreJson(string? answersJson) { }
        public bool SetDecision(string decision,
            bool focusOther) => false;
        public bool FocusOther() => false;
        public event Action<bool>? OtherFocusChanged
        {
            add { }
            remove { }
        }
        public void Dispose() { }
    }
}
