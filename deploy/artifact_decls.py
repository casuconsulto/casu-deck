#!/usr/bin/env python3
"""manifest-declared ci artifacts for casu-deck
(docs/module-feed.md declared artifacts).

an artifact:<id> entry in deploy/component-versions.json
-- the same declaration file daemon/shell/module:<id>
already live in, so versioning, selection, and building
read one declaration and cannot drift apart -- is the
whole registration: base/inputs/excludes for its own
version counter (component_versions.py), plus build argv
(no shell string), outputs [{src, dest}], and restart
(none|shell|daemon, default none). ci builds it, packages
it as its own component (kind=artifact), carries it
hash-verified when unselected, and publishes it on its
own channel when it is the only thing that changed --
no workflow or client edit per artifact.

this module is the shared reader/validator for those
declarations: select_components.py (input ownership),
component_versions.py (counters), and build_artifacts.py
(build + package) all go through it. python because the
deploy tooling it joins is python (ecosystem-forced;
the artifacts themselves build with whatever argv the
declaration names).
"""

import fnmatch
import json
import os
import re

HERE = os.path.dirname(os.path.abspath(__file__))
DEFAULT_CONFIG = os.path.join(HERE, "component-versions.json")

# same id shape the client/daemon accept for modules
# (HubAction.IsValidModuleId / dialogue.go validModuleID).
ID_RE = re.compile(r"^[a-z0-9][a-z0-9._-]*$")
RESTARTS = ("none", "shell", "daemon")
# install-relative dests an artifact may never claim:
# the shell/daemon tiers own these names (client
# Validate refuses them too; failing at declaration
# time is earlier and clearer).
RESERVED_LEAVES = ("casu-deck.exe", "casu-deck-shell.exe",
                   "laplaya-wpf.exe", "casu-supervisor.exe",
                   "casu-daemon.exe", "laplaya.exe")


def is_safe_relative(path):
    """install-relative dest: no traversal, drive, unc,
    empty/dot segments, or backslashes."""
    if not path or not isinstance(path, str):
        return False
    if "\\" in path or path.startswith("/"):
        return False
    for seg in path.split("/"):
        if seg in ("", ".", "..") or ":" in seg:
            return False
    return True


def validate(cid, spec):
    """raise ValueError with a named reason, or return
    the normalized declaration dict."""
    if not cid.startswith("artifact:"):
        raise ValueError("not an artifact id: %r" % cid)
    aid = cid[len("artifact:"):]
    if len(aid) > 64 or not ID_RE.match(aid):
        raise ValueError(
            "artifact id must match %s (max 64): %r"
            % (ID_RE.pattern, cid))
    if not isinstance(spec, dict):
        raise ValueError("%s: declaration not an object" % cid)
    base = spec.get("base", "")
    if not re.match(r"^\d+\.\d+$", str(base)):
        raise ValueError("%s: base must be major.minor: %r"
                         % (cid, base))
    inputs = spec.get("inputs") or []
    if not inputs or not all(
            isinstance(p, str) and p and
            is_safe_relative(p) for p in inputs):
        raise ValueError(
            "%s: inputs must be non-empty safe "
            "repo-relative paths" % cid)
    excludes = spec.get("excludes") or []
    if not all(isinstance(p, str) and p for p in excludes):
        raise ValueError("%s: excludes must be strings" % cid)
    build = spec.get("build") or {}
    argv = build.get("argv") or []
    if not isinstance(argv, list) or not argv or not all(
            isinstance(a, str) and a for a in argv):
        raise ValueError(
            "%s: build.argv must be a non-empty argv list "
            "(no shell string)" % cid)
    cwd = build.get("cwd", ".")
    if cwd != "." and not is_safe_relative(cwd):
        raise ValueError("%s: build.cwd unsafe: %r"
                         % (cid, cwd))
    env = build.get("env") or {}
    if not isinstance(env, dict) or not all(
            isinstance(k, str) and isinstance(v, str)
            for k, v in env.items()):
        raise ValueError(
            "%s: build.env must be a string map" % cid)
    outputs = spec.get("outputs") or []
    if not outputs:
        raise ValueError("%s: outputs must be non-empty" % cid)
    seen_dest = set()
    norm_outputs = []
    for o in outputs:
        src = (o or {}).get("src", "")
        dest = (o or {}).get("dest", "")
        if not is_safe_relative(src):
            raise ValueError(
                "%s: output src unsafe: %r" % (cid, src))
        if not is_safe_relative(dest):
            raise ValueError(
                "%s: output dest unsafe: %r" % (cid, dest))
        if dest == "modules" or dest.startswith("modules/"):
            raise ValueError(
                "%s: output dest %r inside modules/ "
                "(module tier owns it)" % (cid, dest))
        leaf = dest.rsplit("/", 1)[-1].lower()
        if leaf in RESERVED_LEAVES:
            raise ValueError(
                "%s: output dest %r is a shell/daemon "
                "exe name" % (cid, dest))
        if dest.lower() in seen_dest:
            raise ValueError(
                "%s: duplicate output dest %r" % (cid, dest))
        seen_dest.add(dest.lower())
        norm_outputs.append({"src": src, "dest": dest})
    restart = spec.get("restart", "none")
    if restart not in RESTARTS:
        raise ValueError(
            "%s: restart must be one of %s: %r"
            % (cid, "|".join(RESTARTS), restart))
    return {
        "id": cid,
        "artifact_id": aid,
        "base": base,
        "derivation": spec.get("derivation", ""),
        "inputs": list(inputs),
        "excludes": list(excludes),
        "history_path": spec.get("history_path", inputs[0]),
        "build": {"argv": list(argv), "cwd": cwd,
                  "env": dict(env)},
        "outputs": norm_outputs,
        "restart": restart,
    }


def declarations(config):
    """{artifact:<id>: normalized declaration} from a
    parsed component-versions config, in file order.
    dest collisions across artifacts are refused: two
    components writing one install path would make the
    hash-diff planner lie about ownership."""
    out = {}
    dest_owner = {}
    for cid, spec in (config.get("components") or {}).items():
        if not cid.startswith("artifact:"):
            continue
        decl = validate(cid, spec)
        for o in decl["outputs"]:
            key = o["dest"].lower()
            if key in dest_owner:
                raise ValueError(
                    "output dest %r claimed by both %s "
                    "and %s" % (o["dest"],
                                dest_owner[key], cid))
            dest_owner[key] = cid
        out[cid] = decl
    return out


def load(config_path=DEFAULT_CONFIG):
    with open(config_path) as f:
        return declarations(json.load(f))


def matches_input(path, decl):
    """path is one of the artifact's declared inputs
    (under an input dir, excludes honored)."""
    p = path.strip().replace("\\", "/")
    for pat in decl["excludes"]:
        # git pathspec **/ spans zero or more dirs;
        # fnmatch needs the collapsed form too.
        if (fnmatch.fnmatch(p, pat) or
                fnmatch.fnmatch(p, pat.replace("**/", ""))):
            return False
    for inp in decl["inputs"]:
        if p == inp or p.startswith(inp.rstrip("/") + "/"):
            return True
    return False


def owners(path, decls):
    """artifact component ids whose inputs own path."""
    return [cid for cid, decl in decls.items()
            if matches_input(path, decl)]
