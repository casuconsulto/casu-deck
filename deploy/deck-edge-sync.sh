#!/bin/bash
# mirror casu-deck edge release from github to this box.
# github is the primary download source (oz dec 26 2026:
# mirror egress is metered); box mirror is fallback only,
# serving zips with range support via caddy file_server
# at https://up.casuconsulto.click/deck/ under
# build-specific filenames. this script keeps the
# fallback current. url order in manifests is
# github-first; mirror/github urls are picked by host,
# never by position. canonical copy lives in the
# laplaya-remote repo (deploy/deck-edge-sync.sh); the box
# cron runs a deployed copy -- redeploy on change.
# manifest v2 (docs/module-feed.md): component artifacts
# (daemon/shell/module:<id>) sync beside the whole zip,
# each verified against its manifest sha256+size before
# version.json flips. a component that fails to sync
# does not block the whole-zip mirror: its mirror url
# 404s and clients fall back to the github url in the
# manifest, honestly.
# component channels (dec 20 2026 modules; declared
# artifacts jan 1 2027): each module/artifact also has
# its own channel manifest (<kind>-<id>.json) + artifact
# zip published without a snapshot bump. channels sync
# every run -- even when the snapshot is unchanged --
# artifact first, channel json flips last, both
# hash-verified.
# retention (oz, dec 21 2026): only the current edge is
# kept -- rollback to a superseded mirror build is not a
# foreseen need, github still holds the releases. every
# run prunes to exactly the artifacts the current
# version.json + channel manifests reference: current
# whole zip, current shell/daemon, current artifact per
# module (snapshot-named and channel-named), current
# channel manifest per module. nothing accumulates.
set -u
DIR=${DECK_EDGE_DIR:-/srv/deck-edge}
BASE=https://up.casuconsulto.click/deck
GH=https://github.com/casuconsulto/casu-deck/releases/download/edge
mkdir -p "$DIR"
exec 9>"$DIR/.sync.lock"; flock -n 9 || exit 0
tmp=$(mktemp -d "$DIR/.tmp.XXXXXX"); trap 'rm -rf "$tmp"' EXIT

# sync per-component channels from their github
# releases. reads module_channels + artifact_channels
# pointers from the mirrored version.json when present
# (else the fetched one).
sync_channels() {
  local src="$1"
  [ -f "$src" ] || return 0
  python3 - "$src" <<'PY' > "$tmp/channels.txt"
import json, sys
try:
    v = json.load(open(sys.argv[1]))
except Exception:
    sys.exit(0)
for kind, key in (("module", "module_channels"),
                  ("artifact", "artifact_channels")):
    for ch in v.get(key, []):
        if ch.get("id"):
            urls = ch.get("urls") or []
            # github url picked by host; external modules
            # (la.logos) publish their channel from their
            # own repo, in-repo components from casu-deck.
            fb = next((u for u in urls
                       if "github" in u), "")
            print(kind + "\t" + ch["id"] + "\t" + fb)
PY
  while IFS=$'\t' read -r kind mid fburl; do
    [ -n "$mid" ] || continue
    local tag="$kind-$mid"
    local ghchan="https://github.com/casuconsulto/casu-deck/releases/download/$tag"
    if [ -n "$fburl" ]; then
      ghchan="${fburl%/*}"
    fi
    if ! curl -fsSL --max-time 60 "$ghchan/$tag.json?t=$(date +%s)" -o "$tmp/$tag.json" 2>/dev/null; then
      echo "sync: channel $tag manifest fetch failed; mirror channel stands, github fallback in snapshot pointers"
      continue
    fi
    # skip when mirror already at this channel build and
    # its artifact is present.
    if python3 - "$DIR" "$tmp" "$tag" <<'PY'
import json, os, sys
d, tmp, tag = sys.argv[1], sys.argv[2], sys.argv[3]
try:
    new = json.load(open(f"{tmp}/{tag}.json"))
    cur = json.load(open(f"{d}/{tag}.json"))
except Exception:
    sys.exit(1)
nb = new.get("component", {}).get("build")
cb = cur.get("component", {}).get("build")
urls = new.get("component", {}).get("artifact_urls") or []
mu = next((u for u in urls if "//up." in u), "")
name = mu.rstrip("/").rsplit("/", 1)[-1] if mu else ""
sys.exit(0 if nb == cb and name and
         os.path.isfile(os.path.join(d, name)) else 1)
PY
    then
      continue
    fi
    read -r asset mirror_name sha size <<EOF2
$(python3 - "$tmp" "$tag" <<'PY'
import json, sys
tmp, tag = sys.argv[1], sys.argv[2]
c = json.load(open(f"{tmp}/{tag}.json"))["component"]
urls = c.get("artifact_urls") or []
print(c["artifact_name"],
      (next((u for u in urls if "//up." in u), "")
       .rstrip("/").rsplit("/", 1)[-1]),
      c.get("artifact_sha256", ""), c.get("artifact_size", 0))
PY
)
EOF2
    if [ -z "$asset" ] || [ -z "$mirror_name" ]; then
      echo "sync: channel $tag manifest malformed; skipped"
      continue
    fi
    if curl -fsSL --max-time 600 "$ghchan/$asset" -o "$tmp/$mirror_name" && python3 -c "
import hashlib, sys
data = open('$tmp/$mirror_name','rb').read()
assert len(data) == $size, (len(data), $size)
assert hashlib.sha256(data).hexdigest() == '$sha'
"; then
      mv "$tmp/$mirror_name" "$DIR/$mirror_name"
      cp "$tmp/$tag.json" "$DIR/$tag.json.tmp" && mv "$DIR/$tag.json.tmp" "$DIR/$tag.json"
      echo "sync: channel $tag mirrored as $mirror_name + $tag.json"
    else
      echo "sync: channel $tag artifact verify/download failed; mirror channel stands"
      rm -f "$tmp/$mirror_name"
    fi
  done < "$tmp/channels.txt"
}

# prune to the current referenced set. manifest-driven,
# never mtime-driven: a file survives iff version.json
# or a current channel manifest names it. unparseable
# version.json = no prune (fail safe, keep everything).
prune_retention() {
  python3 - "$DIR" <<'PYEOF'
import glob, json, os, sys
d = sys.argv[1]
try:
    v = json.load(open(os.path.join(d, "version.json")))
except Exception:
    print("sync: retention skipped, version.json unparseable")
    sys.exit(0)
keep = {"casu-deck.zip", "version.json"}
def base(url):
    return url.rstrip("/").rsplit("/", 1)[-1] if url else ""
for u in [v.get("zip_url", "")] + (v.get("zip_urls") or []):
    if "//up." in u and base(u):
        keep.add(base(u))
for c in v.get("components", []):
    for u in c.get("artifact_urls") or []:
        if "//up." in u and base(u):
            keep.add(base(u))
for kind, key in (("module", "module_channels"),
                  ("artifact", "artifact_channels")):
  for ch in v.get(key, []):
    mid = ch.get("id")
    if not mid:
        continue
    keep.add(f"{kind}-{mid}.json")
    try:
        c = json.load(open(os.path.join(
            d, f"{kind}-{mid}.json")))["component"]
        for u in c.get("artifact_urls") or []:
            if "//up." in u and base(u):
                keep.add(base(u))
    except Exception:
        pass
pruned = freed = 0
for pat in ("casu-deck*.zip", "module-*.json",
            "artifact-*.json", "*.tmp"):
    for f in glob.glob(os.path.join(d, pat)):
        name = os.path.basename(f)
        if name in keep or not os.path.isfile(f):
            continue
        freed += os.path.getsize(f)
        os.remove(f)
        pruned += 1
        print(f"sync: retention pruned {name}")
# casu-deck.zip is an alias of the current whole zip:
# hardlink it, never a second full copy.
mu = next((u for u in [v.get("zip_url", "")]
           + (v.get("zip_urls") or []) if "//up." in u), "")
whole = os.path.join(d, base(mu))
alias = os.path.join(d, "casu-deck.zip")
try:
    if os.path.isfile(whole) and (
            not os.path.exists(alias) or
            os.stat(whole).st_ino != os.stat(alias).st_ino):
        if os.path.exists(alias):
            freed += os.path.getsize(alias)
            os.remove(alias)
        os.link(whole, alias)
        print("sync: retention hardlinked casu-deck.zip alias")
except OSError as e:
    print(f"sync: retention alias hardlink failed: {e}")
print(f"sync: retention pruned {pruned} files, "
      f"freed {freed / 1048576:.1f}mb, kept {len(keep)} referenced")
PYEOF
}

# fixture tests source the functions without running sync
if [ "${DECK_EDGE_SYNC_LIB:-}" = 1 ]; then return 0 2>/dev/null || exit 0; fi

curl -fsSL --max-time 60 "$GH/version.json?t=$(date +%s)" -o "$tmp/gh-version.json" || exit 0
build=$(python3 -c "import json;print(json.load(open('$tmp/gh-version.json'))['build'])" 2>/dev/null) || exit 0
[ -n "$build" ] || exit 0
# early exit only when the whole zip AND every component
# mirror artifact for this build are present: a run that
# synced the zip but failed a component (module artifact
# 404s, dec 19 2026) must retry the components next
# minute, not declare the build done forever.
if [ -f "$DIR/casu-deck-$build.zip" ] && [ -f "$DIR/version.json" ]; then
  if python3 - "$DIR" <<'PYEOF'
import json, os, sys
d = sys.argv[1]
try:
    v = json.load(open(f"{d}/version.json"))
except Exception:
    sys.exit(1)
for c in v.get("components", []):
    urls = c.get("artifact_urls") or []
    if not urls:
        continue
    mu = next((u for u in urls if "//up." in u), "")
    name = mu.rstrip("/").rsplit("/", 1)[-1]
    if name and not os.path.isfile(os.path.join(d, name)):
        sys.exit(1)
PYEOF
  then sync_channels "$DIR/version.json"; prune_retention; exit 0; fi
  echo "sync: build $build zip present, component artifacts missing; backfilling"
fi
curl -fsSL --max-time 600 "$GH/casu-deck.zip" -o "$tmp/casu-deck-$build.zip" || { echo "sync: zip download failed build $build"; exit 1; }
# component artifacts: name -> build-specific mirror name.
# mirror name derives from the manifest's mirror-host
# artifact url basename, so new module ids need no
# script change.
python3 - "$tmp" <<'PY' > "$tmp/components.txt"
import json, os, sys
tmp = sys.argv[1]
v = json.load(open(f"{tmp}/gh-version.json"))
for c in v.get("components", []):
    urls = c.get("artifact_urls") or []
    if not urls or not c.get("artifact_name"):
        continue
    mu = next((u for u in urls if "//up." in u), "")
    mirror_name = mu.rstrip("/").rsplit("/", 1)[-1]
    print(c["artifact_name"], mirror_name,
          c.get("artifact_sha256", ""), c.get("artifact_size", 0))
PY
while read -r asset mirror_name sha size; do
  [ -n "$asset" ] || continue
  if curl -fsSL --max-time 600 "$GH/$asset" -o "$tmp/$mirror_name"; then
    if python3 -c "
import hashlib, sys
data = open('$tmp/$mirror_name','rb').read()
assert len(data) == $size, (len(data), $size)
assert hashlib.sha256(data).hexdigest() == '$sha'
"; then
      echo "sync: component $asset verified as $mirror_name"
    else
      echo "sync: component $asset verify failed; mirror url will 404, github fallback stands"
      rm -f "$tmp/$mirror_name"
    fi
  else
    echo "sync: component $asset download failed; github fallback stands"
    rm -f "$tmp/$mirror_name"
  fi
done < "$tmp/components.txt"
python3 - "$tmp" "$build" "$BASE" "$GH" <<'PY' || { echo "sync: verify failed build $build"; exit 1; }
import json, hashlib, os, sys
tmp, build, base, gh = sys.argv[1], int(sys.argv[2]), sys.argv[3], sys.argv[4]
v = json.load(open(f"{tmp}/gh-version.json"))
assert v["build"] == build
p = f"{tmp}/casu-deck-{build}.zip"
data = open(p, "rb").read()
assert len(data) == v["zip_size"], (len(data), v["zip_size"])
assert hashlib.sha256(data).hexdigest() == v["zip_sha256"]
v["zip_url"] = f"{gh}/casu-deck.zip"
v["zip_urls"] = [v["zip_url"],
                 f"{base}/casu-deck-{build}.zip"]
# component entries pass through verbatim: ci writes
# github-first artifact_urls, mirror fallback.
json.dump(v, open(f"{tmp}/version.json", "w"), indent=2)
print(f"sync: build {build} verified {len(data)} bytes")
PY
mv "$tmp/casu-deck-$build.zip" "$DIR/casu-deck-$build.zip"
ln -f "$DIR/casu-deck-$build.zip" "$DIR/casu-deck.zip"
# component artifacts land before version.json flips, so
# a client reading the new manifest finds them (or an
# honest 404 + github fallback for any that failed).
for f in "$tmp"/casu-deck-*-"$build".zip; do
  [ -e "$f" ] || continue
  mv "$f" "$DIR/$(basename "$f")"
done
cp "$tmp/version.json" "$DIR/version.json.tmp" && mv "$DIR/version.json.tmp" "$DIR/version.json"
sync_channels "$DIR/version.json"
prune_retention
echo "sync: mirrored build $build"
