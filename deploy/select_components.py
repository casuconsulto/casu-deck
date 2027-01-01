#!/usr/bin/env python3
"""selective per-component ci builds for casu-deck
(docs/module-feed.md selective ci; oz dec 19 2026: build
only the module that changed, download only that).

given the changed paths in a push, decide which shippable
components (daemon / shell / module:<id>) must rebuild.
unselected components are carried from the previous edge
release, hash-verified against its manifest, and their
manifest entries merge into the new snapshot verbatim
(mirror url snapshot name aside). this is the monorepo
answer to per-submodule builds: path filters + an explicit
dependency graph, no subrepos, contracts changes stay
atomic across shell + modules.

dependency graph (explicit, fail-safe):
- artifact:<id> <- its declared inputs
                   (deploy/component-versions.json;
                   docs/module-feed.md declared
                   artifacts). artifact ownership takes
                   precedence over the daemon go/** and
                   shell wpf/** generic rules below: a
                   path an artifact owns rebuilds that
                   artifact, not the daemon/shell.
                   explicit module/shared-dep rules
                   still fire additionally (compile
                   deps are not ownership).
- daemon        <- go/** (tests/testdata excluded: they
                   do not change the artifact; build-go.yml
                   still runs go tests on any go change),
                   except the shell's go stubs below and
                   artifact-owned paths above
- shell         <- wpf/** (wpf/tests/** excluded) +
                   go/cmd/bootstrapper/** (casu-deck.exe
                   launcher) + go/cmd/alias/**
                   (laplaya-wpf.exe forwarder) +
                   go/cmd/supervisor/** +
                   go/internal/supervisor/**
                   (casu-supervisor.exe, default off):
                   all ship in the shell component, not
                   the daemon
- module:<id>   <- modules/<id>/** + its declared
                   inputs in component-versions.json
                   (legacy pre-extraction paths count
                   in the module's version counter --
                   wpf/MainWindow.Toasts.cs is a
                   la.toasts input -- so they rebuild
                   the module too; carrying the old
                   manifest against the moved stamp
                   fails the publish gate) + shared
                   deps wpf/CasuDeck.Contracts/** and
                   wpf/Laplaya.Core/** (modules compile
                   against both; a contracts/core change
                   rebuilds shell AND every module)
- everything    <- deploy/component-versions.json,
                   deploy/component_versions.py,
                   deploy/select_components.py,
                   deploy/artifact_decls.py,
                   deploy/build_artifacts.py,
                   .github/workflows/build-wpf.yml
                   (versioning/packaging/selection itself
                   changed: no carry-over trust)
- repack only   <- docs/**, root README.md,
                   laplaya-remote.ini.example
                   (whole-zip content; no component
                   rebuild, snapshot still bumps)
- unknown path  <- everything (fail safe: a path this
                   graph does not know might ship)

publish mode (oz dec 20 2026: "updating a module
shouldn't regenerate a whole snapshot"): when the build
set is non-empty and every built component is a module
or a declared artifact, publish_mode is
"component-channel" -- ci publishes only each changed
component's own channel manifest + artifact
(docs/module-feed.md component channels), the edge
snapshot and whole zip are not touched, no snapshot
bump. any daemon/shell build (or repack-only docs)
publishes a snapshot as before.

usage: select_components.py --changed-file PATH
       [--modules la.pet,other] [--config PATH] [--all]
changed file: one repo-relative path per line.
artifact declarations come from --config (default the
component-versions.json beside this script).
prints json: {build: [ids], carry: [ids], repack_only,
publish_mode: "snapshot"|"component-channel",
reasons: {id: [paths]}}.
"""

import argparse
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import artifact_decls

SHARED_MODULE_DEPS = ("wpf/CasuDeck.Contracts/",
                      "wpf/Laplaya.Core/")
ALL_TRIGGERS = ("deploy/component-versions.json",
                "deploy/component_versions.py",
                "deploy/select_components.py",
                "deploy/artifact_decls.py",
                "deploy/build_artifacts.py",
                ".github/workflows/build-wpf.yml")
REPACK_ONLY = ("docs/", "README.md",
               "laplaya-remote.ini.example")


SHELL_GO_STUBS = ("go/cmd/bootstrapper/", "go/cmd/alias/",
                  "go/cmd/supervisor/",
                  "go/internal/supervisor/")


def is_daemon_input(p):
    if not p.startswith("go/"):
        return False
    if p.startswith(SHELL_GO_STUBS):
        return False
    if p.endswith("_test.go") or "/testdata/" in p:
        return False
    return True


def is_shell_input(p):
    if p.startswith(SHELL_GO_STUBS):
        return not p.endswith("_test.go")
    return p.startswith("wpf/") and not p.startswith("wpf/tests/")


def module_declarations(
        config_path=artifact_decls.DEFAULT_CONFIG):
    """{module:<id>: {inputs, excludes}} from the same
    declaration file the version counters read, so
    selection and versioning cannot drift apart."""
    with open(config_path) as f:
        config = json.load(f)
    out = {}
    for cid, spec in (config.get("components")
                      or {}).items():
        if not cid.startswith("module:"):
            continue
        inputs = (spec or {}).get("inputs") or []
        if inputs:
            out[cid] = {
                "inputs": inputs,
                "excludes": (spec or {}).get(
                    "excludes") or [],
            }
    return out


def select(changed, modules, artifacts=None,
           components=None):
    """changed: [paths], modules: [ids],
    artifacts: {artifact:<id>: declaration} (default:
    load the declarations beside this script),
    components: {module:<id>: {inputs, excludes}}
    (default: same) -> selection dict."""
    if artifacts is None:
        artifacts = artifact_decls.load()
    if components is None:
        components = module_declarations()
    all_ids = (["daemon", "shell"] +
               ["module:" + m for m in modules] +
               list(artifacts))
    build = set()
    reasons = {}

    def mark(cid, path):
        build.add(cid)
        reasons.setdefault(cid, []).append(path)

    for raw in changed:
        p = raw.strip().replace("\\", "/")
        if not p:
            continue
        if p in ALL_TRIGGERS:
            for cid in all_ids:
                mark(cid, p)
            continue
        if p.startswith(REPACK_ONLY) or p in REPACK_ONLY:
            continue
        # declared artifacts own their inputs: mark them
        # first, and their ownership suppresses the
        # daemon go/** + shell wpf/** generic rules for
        # that path (explicit module/shared-dep rules
        # below still fire additionally).
        owned = artifact_decls.owners(p, artifacts)
        for cid in owned:
            mark(cid, p)
        # declared module inputs (incl. legacy
        # pre-extraction shell paths) rebuild their
        # module in addition to whatever generic rule
        # fires below: the path counts in the module's
        # version counter, so a carried manifest would
        # fail the publish gate on the moved stamp
        # (main run 633: wpf/MainWindow.Toasts.cs
        # bumped la.toasts, selection carried it).
        for cid, decl in components.items():
            if cid in all_ids and \
                    artifact_decls.matches_input(
                        p, decl):
                mark(cid, p)
        # a readme under a component's input paths
        # (modules/<id>/, wpf/) still counts in that
        # component's version counter, so it rebuilds
        # the component: carrying the old manifest
        # against the moved computed stamp fails the
        # publish gate (dec 26 readme pass).
        if is_daemon_input(p) and not owned:
            mark("daemon", p)
        elif p.startswith("modules/"):
            rest = p[len("modules/"):]
            mid = rest.split("/", 1)[0]
            if mid in modules:
                mark("module:" + mid, p)
                # shared setting-row source link-compiles
                # into la.themes' pet settings tab (oz
                # dec 21 2026): an edit there rebuilds
                # both modules, never one stale. (the
                # action-probability editor left this
                # mapping at core-extraction step 2: it
                # is la.themes' own file now.)
                if p == "modules/la.options/SettingRow.cs":
                    mark("module:la.themes", p)
            else:
                # a module dir ci discovery does not know
                # yet: fail safe, build everything so the
                # new module cannot ship half-carried.
                for cid in all_ids:
                    mark(cid, p)
        elif p.startswith(SHARED_MODULE_DEPS):
            # contracts/core: shell ships them, every
            # module compiles against them.
            mark("shell", p)
            for m in modules:
                mark("module:" + m, p)
        elif is_shell_input(p) and not owned:
            mark("shell", p)
        elif owned:
            continue  # artifact-owned; nothing else ships it
        elif p.startswith("wpf/tests/") or (
                p.startswith("go/") and not is_daemon_input(p)):
            continue  # test-only: no artifact changes
        else:
            for cid in all_ids:
                mark(cid, p)

    build_list = [c for c in all_ids if c in build]
    # component-channel publish: no daemon/shell in the
    # build set means the snapshot (edge release + whole
    # zip + version.json) does not move at all; each
    # changed module/artifact publishes to its own
    # channel instead.
    channel_only = bool(build_list) and all(
        c.startswith("module:") or
        c.startswith("artifact:") for c in build_list)
    return {
        "build": build_list,
        "carry": [c for c in all_ids if c not in build],
        "repack_only": not build,
        "publish_mode": ("component-channel" if channel_only
                         else "snapshot"),
        "reasons": reasons,
    }


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--changed-file")
    ap.add_argument("--modules", default="")
    ap.add_argument("--config",
                    default=artifact_decls.DEFAULT_CONFIG)
    ap.add_argument("--all", action="store_true",
                    help="force build everything")
    args = ap.parse_args()
    modules = [m for m in args.modules.split(",") if m]
    if args.all:
        changed = list(ALL_TRIGGERS[:1])
    elif args.changed_file:
        with open(args.changed_file) as f:
            changed = f.read().splitlines()
    else:
        changed = sys.stdin.read().splitlines()
    print(json.dumps(
        select(changed, modules,
               artifact_decls.load(args.config)),
        indent=2))


if __name__ == "__main__":
    main()
