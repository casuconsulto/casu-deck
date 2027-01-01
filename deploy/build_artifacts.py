#!/usr/bin/env python3
"""build + package manifest-declared artifacts
(docs/module-feed.md declared artifacts).

generic over deploy/component-versions.json
artifact:<id> declarations (artifact_decls.py): the
workflow names no artifact; it asks this helper to
build the selected ones, package them into the
snapshot manifest, or package their channel manifests.
python because it joins the existing deploy tooling
(component_versions/select_components); each artifact
builds with its declared argv, no shell string.

subcommands:
  list
      print declared artifact ids, comma-separated.
  build --ids a,b [--staging dist-artifacts]
        [--dist dist-wpf]
      run each selected artifact's argv (cwd/env from
      the declaration; {staging} in an argv token is
      replaced with the artifact's staging dir), verify
      every declared output exists in staging, copy
      outputs to <dist>/<dest> so the whole zip carries
      them. ids may be bare (deck-auth) or full
      (artifact:deck-auth).
  package-snapshot --selection selection.json
        --versions component-versions.out.json
        --dist dist-wpf --prev-dir prev-release
        --gh-base URL --mirror URL --snapshot N
        --out artifacts-components.json
      one manifest component entry per declared
      artifact: built ones zip <dist>/<dest> files
      (zip entry = dest) with per-file sha256; carried
      ones reuse the previous release's artifact zip +
      entry verbatim (hash-verified; a channel-ahead
      entry file in --prev-dir wins, same rule as
      modules). writes {"components": [...],
      "assets": [...]} for the workflow to merge.
  package-channel --ids a,b --versions ...
        --dist dist-wpf --repo owner/name
        --mirror URL --base-snapshot N --sha SHA7
      per artifact: casu-deck-artifact-<id>.zip +
      artifact-<id>.json channel manifest in cwd,
      ready for the workflow to publish to the
      artifact-<id> rolling release.
"""

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import sys
import zipfile
from datetime import datetime, timezone

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import artifact_decls


def sha256_file(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def resolve_ids(raw, decls):
    ids = []
    for token in (raw or "").split(","):
        token = token.strip()
        if not token:
            continue
        cid = token if token.startswith("artifact:") \
            else "artifact:" + token
        if cid not in decls:
            raise SystemExit(
                "unknown artifact %r (declared: %s)"
                % (token, ", ".join(decls) or "none"))
        if cid not in ids:
            ids.append(cid)
    return ids


def asset_name(aid):
    return "casu-deck-artifact-%s.zip" % aid


def cmd_list(args, decls):
    print(",".join(d["artifact_id"] for d in decls.values()))
    return 0


def cmd_build(args, decls):
    for cid in resolve_ids(args.ids, decls):
        decl = decls[cid]
        staging = os.path.join(
            args.staging, decl["artifact_id"])
        os.makedirs(staging, exist_ok=True)
        staging_abs = os.path.abspath(staging)
        argv = [a.replace("{staging}", staging_abs)
                for a in decl["build"]["argv"]]
        env = dict(os.environ)
        env.update(decl["build"]["env"])
        print("artifact %s: %s (cwd %s)"
              % (cid, " ".join(argv), decl["build"]["cwd"]))
        subprocess.run(argv, cwd=decl["build"]["cwd"],
                       env=env, check=True)
        for o in decl["outputs"]:
            src = os.path.join(staging, o["src"])
            if not os.path.isfile(src):
                raise SystemExit(
                    "%s: declared output %s missing after "
                    "build (staging %s)"
                    % (cid, o["src"], staging))
            dest = os.path.join(args.dist, o["dest"])
            os.makedirs(os.path.dirname(dest) or ".",
                        exist_ok=True)
            shutil.copyfile(src, dest)
            print("artifact %s: %s -> %s (%d bytes, "
                  "sha256 %s)"
                  % (cid, o["src"], dest,
                     os.path.getsize(dest),
                     sha256_file(dest)))
    return 0


def file_entries(decl, dist):
    entries = []
    for o in decl["outputs"]:
        path = os.path.join(dist, o["dest"])
        if not os.path.isfile(path):
            raise SystemExit(
                "%s: %s missing in %s (not built/carried?)"
                % (decl["id"], o["dest"], dist))
        entries.append({
            "path": o["dest"],
            "artifact_path": o["dest"],
            "sha256": sha256_file(path),
            "size": os.path.getsize(path),
        })
    return entries


def write_zip(decl, dist, asset):
    # deterministic-ish: fixed entry order = declared
    # outputs, entry name = install dest.
    with zipfile.ZipFile(asset, "w",
                         zipfile.ZIP_DEFLATED) as z:
        for o in decl["outputs"]:
            z.write(os.path.join(dist, o["dest"]),
                    o["dest"])


def built_entry(decl, versions, dist, urls):
    ver = (versions.get("components") or {}).get(decl["id"])
    if not ver:
        raise SystemExit(
            "no computed version for %s" % decl["id"])
    asset = asset_name(decl["artifact_id"])
    write_zip(decl, dist, asset)
    return {
        "id": decl["id"],
        "kind": "artifact",
        "version": ver["version"],
        "build": ver["build"],
        "history_url": ver["history_url"],
        "history_paths": list(ver["inputs"]),
        "restart": decl["restart"],
        "artifact_name": asset,
        "artifact_urls": urls,
        "artifact_sha256": sha256_file(asset),
        "artifact_size": os.path.getsize(asset),
        "files": file_entries(decl, dist),
    }, asset


def cmd_package_snapshot(args, decls):
    with open(args.selection) as f:
        selection = json.load(f)
    with open(args.versions) as f:
        versions = json.load(f)
    carry = set(selection.get("carry") or [])
    prev = None
    prev_path = os.path.join(args.prev_dir, "version.json")
    if os.path.isfile(prev_path):
        with open(prev_path) as f:
            prev = json.load(f)
    components = []
    assets = []
    for cid, decl in decls.items():
        aid = decl["artifact_id"]
        asset = asset_name(aid)
        mirror_name = "casu-deck-artifact-%s-%d.zip" % (
            aid, args.snapshot)
        urls = ["%s/%s" % (args.gh_base, asset),
                "%s/%s" % (args.mirror, mirror_name)]
        if cid in carry:
            entry = None
            # channel-ahead carry (select step verified
            # it): the artifact's channel entry replaces
            # the stale snapshot entry, same rule as
            # modules.
            chan_file = os.path.join(
                args.prev_dir,
                "%s.channel-entry.json" % aid)
            if os.path.isfile(chan_file):
                with open(chan_file) as f:
                    entry = json.load(f)
                print("artifact %s carries channel entry "
                      "build %s" % (cid, entry["build"]))
            elif prev:
                for e in prev.get("components") or []:
                    if e.get("id") == cid:
                        entry = e
                        break
            if not entry:
                raise SystemExit(
                    "carry %s missing from previous "
                    "manifest" % cid)
            src = os.path.join(args.prev_dir,
                               entry["artifact_name"])
            shutil.copyfile(src, asset)
            if sha256_file(asset) != entry["artifact_sha256"]:
                raise SystemExit(
                    "carry %s artifact hash drift" % cid)
            merged = dict(entry)
            merged["artifact_name"] = asset
            merged["artifact_urls"] = urls
            merged.setdefault("restart", decl["restart"])
            components.append(merged)
            assets.append(asset)
            print("artifact %s carried %s (not rebuilt, "
                  "artifact reused)"
                  % (cid, entry["version"]))
            continue
        entry, asset = built_entry(decl, versions,
                                   args.dist, urls)
        components.append(entry)
        assets.append(asset)
        print("artifact %s -> %s (%d files)"
              % (cid, asset, len(entry["files"])))
    with open(args.out, "w") as f:
        json.dump({"components": components,
                   "assets": assets}, f, indent=2)
        f.write("\n")
    return 0


def cmd_package_channel(args, decls):
    with open(args.versions) as f:
        versions = json.load(f)
    for cid in resolve_ids(args.ids, decls):
        decl = decls[cid]
        aid = decl["artifact_id"]
        ver = (versions.get("components") or {}).get(cid)
        if not ver:
            raise SystemExit(
                "no computed version for %s" % cid)
        asset = asset_name(aid)
        urls = [
            "https://github.com/%s/releases/download/"
            "artifact-%s/%s" % (args.repo, aid, asset),
            # mirror filename carries the artifact's own
            # build, never a snapshot number.
            "%s/casu-deck-artifact-%s-%d.zip"
            % (args.mirror, aid, ver["build"]),
        ]
        entry, asset = built_entry(decl, versions,
                                   args.dist, urls)
        channel = {
            "channel_version": 1,
            "component_id": cid,
            "artifact_id": aid,
            "base_snapshot": args.base_snapshot,
            "sha": args.sha,
            "published_at": datetime.now(timezone.utc)
                .strftime("%Y-%m-%dT%H:%M:%SZ"),
            "component": entry,
        }
        channel_file = "artifact-%s.json" % aid
        with open(channel_file, "w") as f:
            json.dump(channel, f, indent=2)
            f.write("\n")
        print("artifact channel %s packaged build %s "
              "(%s + %s)"
              % (cid, ver["build"], asset, channel_file))
    return 0


def main(argv=None):
    ap = argparse.ArgumentParser()
    ap.add_argument("--config",
                    default=artifact_decls.DEFAULT_CONFIG)
    sub = ap.add_subparsers(dest="cmd", required=True)
    sub.add_parser("list")
    b = sub.add_parser("build")
    b.add_argument("--ids", required=True)
    b.add_argument("--staging", default="dist-artifacts")
    b.add_argument("--dist", default="dist-wpf")
    p = sub.add_parser("package-snapshot")
    p.add_argument("--selection", required=True)
    p.add_argument("--versions", required=True)
    p.add_argument("--dist", default="dist-wpf")
    p.add_argument("--prev-dir", default="prev-release")
    p.add_argument("--gh-base", required=True)
    p.add_argument("--mirror", required=True)
    p.add_argument("--snapshot", type=int, required=True)
    p.add_argument("--out", required=True)
    c = sub.add_parser("package-channel")
    c.add_argument("--ids", required=True)
    c.add_argument("--versions", required=True)
    c.add_argument("--dist", default="dist-wpf")
    c.add_argument("--repo", required=True)
    c.add_argument("--mirror", required=True)
    c.add_argument("--base-snapshot", type=int, default=0)
    c.add_argument("--sha", default="")
    args = ap.parse_args(argv)
    decls = artifact_decls.load(args.config)
    return {
        "list": cmd_list,
        "build": cmd_build,
        "package-snapshot": cmd_package_snapshot,
        "package-channel": cmd_package_channel,
    }[args.cmd](args, decls)


if __name__ == "__main__":
    sys.exit(main())
