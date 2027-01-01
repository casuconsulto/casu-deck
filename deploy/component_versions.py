#!/usr/bin/env python3
"""per-artifact version computation for casu-deck (docs/module-feed.md).

each shippable component (daemon / shell / module:<id>) owns its
version: semver ``<base>.<build>`` where base (major.minor feature
epoch) is declared in deploy/component-versions.json and build is
the count of commits touching that component's input paths -- so
the counter moves only when the artifact's own inputs change, with
no manual bump and no stored counter to drift. the informational
stamp is ``<semver>+build.<build>.<input-sha7>`` where input-sha is
the newest commit touching the inputs, not HEAD: an unchanged
module keeps a byte-stable identity across feed snapshots instead
of inheriting the whole deck's build number (oz dec 19 2026:
"la.pet is totally not on build 272").

the global ci run number survives only as the feed snapshot id
(top-level manifest ``build``/``snapshot``), never as a component
version. the shell stamp additionally carries ``.snapshot.<n>`` so
the updater can still gate "is the feed newer than my install"
without confusing it for the shell's own build.

usage: component_versions.py [--config PATH] [--snapshot N]
       [--repo owner/name] [--out PATH]
prints the computed json; --out also writes it for ci steps.
requires full history (ci checkout fetch-depth: 0).
"""

import argparse
import json
import os
import subprocess
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import artifact_decls

HERE = os.path.dirname(os.path.abspath(__file__))


def git(*args):
    return subprocess.check_output(
        ["git"] + list(args), text=True).strip()


def pathspec(inputs, excludes):
    return list(inputs) + [":(exclude)" + e for e in excludes]


def input_count(inputs, excludes):
    out = git("rev-list", "--count", "HEAD", "--",
              *pathspec(inputs, excludes))
    return int(out)


def input_sha(inputs, excludes):
    out = git("log", "-1", "--format=%h", "--",
              *pathspec(inputs, excludes))
    return out or "unknown"


def component_version(base, build, sha):
    """semver + informational stamp for one component."""
    semver = "%s.%d" % (base, build)
    return semver, "%s+build.%d.%s" % (semver, build, sha)


def history_url(repo, history_path):
    return "https://github.com/%s/commits/main/%s" % (
        repo, history_path)


def compute(config, repo, snapshot, modules):
    """modules: discovered module ids (modules/<id> dirs).
    artifact:<id> declarations compute like every other
    component; their inputs are excluded from the
    daemon/shell counters (the artifact owns them, the
    same way the shell's go stubs are excluded from the
    daemon), so an artifact-only commit moves only the
    artifact's build counter."""
    declared = config.get("components", {})
    default = config.get("module_default", {})
    artifacts = artifact_decls.declarations(config)
    specs = {}
    for cid in ("daemon", "shell"):
        if cid in declared:
            spec = dict(declared[cid])
            excludes = list(spec.get("excludes", []))
            for decl in artifacts.values():
                for inp in decl["inputs"]:
                    pat = inp.rstrip("/") + "/**"
                    if pat not in excludes:
                        excludes.append(pat)
            spec["excludes"] = excludes
            specs[cid] = spec
    for cid, decl in artifacts.items():
        specs[cid] = decl
    for mid in modules:
        cid = "module:" + mid
        if cid in declared:
            specs[cid] = declared[cid]
        else:
            specs[cid] = {
                "base": default.get("base", "0.1"),
                "derivation": default.get("derivation", ""),
                "inputs": ["modules/" + mid],
                "excludes": default.get("excludes", []),
                "history_path": "modules/" + mid,
            }
    out = {}
    for cid, spec in specs.items():
        inputs = spec["inputs"]
        excludes = spec.get("excludes", [])
        build = input_count(inputs, excludes)
        sha = input_sha(inputs, excludes)
        semver, info = component_version(
            spec["base"], build, sha)
        entry = {
            "id": cid,
            "base": spec["base"],
            "version": info,
            "semver": semver,
            "build": build,
            "input_sha": sha,
            "inputs": inputs,
            "excludes": excludes,
            "history_path": spec.get(
                "history_path", inputs[0]),
            "history_url": history_url(
                repo, spec.get("history_path", inputs[0])),
            "history_command": "git log --oneline -- " +
                " ".join('"%s"' % p if p.startswith(":")
                         else p
                         for p in pathspec(inputs, excludes)),
            "derivation": spec.get("derivation", ""),
        }
        if cid in artifacts:
            entry["restart"] = artifacts[cid]["restart"]
        if cid == "shell" and snapshot:
            # updater freshness gate only; never displayed as
            # the shell's version (docs/module-feed.md).
            entry["snapshot"] = snapshot
            entry["stamp"] = info + ".snapshot.%d" % snapshot
        else:
            entry["stamp"] = info
        out[cid] = entry
    return out


def discover_modules(root="."):
    mdir = os.path.join(root, "modules")
    if not os.path.isdir(mdir):
        return []
    ids = []
    for name in sorted(os.listdir(mdir)):
        path = os.path.join(mdir, name)
        if os.path.isdir(path) and any(
                f.endswith(".csproj")
                for f in os.listdir(path)):
            ids.append(name)
    return ids


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--config", default=os.path.join(
        HERE, "component-versions.json"))
    ap.add_argument("--snapshot", type=int, default=0)
    ap.add_argument("--repo", default=os.environ.get(
        "GITHUB_REPOSITORY", ""))
    ap.add_argument("--out", default="")
    args = ap.parse_args(argv)
    with open(args.config) as f:
        config = json.load(f)
    repo = args.repo or config.get(
        "repo", "casuconsulto/casu-deck")
    result = {
        "snapshot": args.snapshot,
        "components": compute(
            config, repo, args.snapshot, discover_modules()),
    }
    text = json.dumps(result, indent=2)
    if args.out:
        with open(args.out, "w") as f:
            f.write(text + "\n")
    print(text)
    return 0


if __name__ == "__main__":
    sys.exit(main())
