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
- daemon        <- go/** (tests/testdata excluded: they
                   do not change the artifact; build-go.yml
                   still runs go tests on any go change),
                   except the shell's go stubs below
- shell         <- wpf/** (wpf/tests/** excluded) +
                   go/cmd/bootstrapper/** (casu-deck.exe
                   launcher) + go/cmd/alias/**
                   (laplaya-wpf.exe forwarder) +
                   go/cmd/supervisor/** +
                   go/internal/supervisor/**
                   (casu-supervisor.exe, default off):
                   all ship in the shell component, not
                   the daemon
- module:<id>   <- modules/<id>/** + shared deps
                   wpf/CasuDeck.Contracts/** and
                   wpf/Laplaya.Core/** (modules compile
                   against both; a contracts/core change
                   rebuilds shell AND every module)
- everything    <- deploy/component-versions.json,
                   deploy/component_versions.py,
                   deploy/select_components.py,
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
set is non-empty and every built component is a module,
publish_mode is "module-channel" -- ci publishes only
each changed module's own channel manifest + artifact
(docs/module-feed.md module channels), the edge snapshot
and whole zip are not touched, no snapshot bump. any
daemon/shell build (or repack-only docs) publishes a
snapshot as before.

usage: select_components.py --changed-file PATH
       [--modules la.pet,other] [--all]
changed file: one repo-relative path per line.
prints json: {build: [ids], carry: [ids], repack_only,
publish_mode: "snapshot"|"module-channel",
reasons: {id: [paths]}}.
"""

import argparse
import json
import sys

SHARED_MODULE_DEPS = ("wpf/CasuDeck.Contracts/",
                      "wpf/Laplaya.Core/")
ALL_TRIGGERS = ("deploy/component-versions.json",
                "deploy/component_versions.py",
                "deploy/select_components.py",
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


def select(changed, modules):
    """changed: [paths], modules: [ids] -> selection dict."""
    all_ids = ["daemon", "shell"] + ["module:" + m for m in modules]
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
        elif p.startswith(REPACK_ONLY) or p in REPACK_ONLY:
            continue
        # a readme under a component's input paths
        # (modules/<id>/, wpf/) still counts in that
        # component's version counter, so it rebuilds
        # the component: carrying the old manifest
        # against the moved computed stamp fails the
        # publish gate (dec 26 readme pass).
        elif is_daemon_input(p):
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
        elif is_shell_input(p):
            mark("shell", p)
        elif p.startswith("wpf/tests/") or (
                p.startswith("go/") and not is_daemon_input(p)):
            continue  # test-only: no artifact changes
        else:
            for cid in all_ids:
                mark(cid, p)

    build_list = [c for c in all_ids if c in build]
    # module-only publish: no daemon/shell in the build
    # set means the snapshot (edge release + whole zip +
    # version.json) does not move at all; each changed
    # module publishes to its own channel instead.
    module_only = bool(build_list) and all(
        c.startswith("module:") for c in build_list)
    return {
        "build": build_list,
        "carry": [c for c in all_ids if c not in build],
        "repack_only": not build,
        "publish_mode": ("module-channel" if module_only
                         else "snapshot"),
        "reasons": reasons,
    }


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--changed-file")
    ap.add_argument("--modules", default="")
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
    print(json.dumps(select(changed, modules), indent=2))


if __name__ == "__main__":
    main()
