#!/bin/bash
# mirror casu-deck edge release from github to this box.
# oz's machine dies mid-download from github assets
# (~10-21mb in, builds 114/115/117); box serves the zips
# with range support via caddy file_server at
# https://up.casuconsulto.click/deck/
# github version.json zip_url + component artifact_urls
# point here (build-specific filenames); this script
# keeps the mirror current. canonical copy lives in the
# laplaya-remote repo (deploy/deck-edge-sync.sh); the box
# cron runs a deployed copy -- redeploy on change.
# manifest v2 (docs/module-feed.md): component artifacts
# (daemon/shell/module:<id>) sync beside the whole zip,
# each verified against its manifest sha256+size before
# version.json flips. a component that fails to sync
# does not block the whole-zip mirror: its mirror url
# 404s and clients fall back to the github url in the
# manifest, honestly.
set -u
DIR=/srv/deck-edge
BASE=https://up.casuconsulto.click/deck
GH=https://github.com/ozmos343/laplaya-remote/releases/download/edge
mkdir -p "$DIR"
exec 9>"$DIR/.sync.lock"; flock -n 9 || exit 0
tmp=$(mktemp -d "$DIR/.tmp.XXXXXX"); trap 'rm -rf "$tmp"' EXIT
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
    name = urls[0].rstrip("/").rsplit("/", 1)[-1]
    if not os.path.isfile(os.path.join(d, name)):
        sys.exit(1)
PYEOF
  then exit 0; fi
  echo "sync: build $build zip present, component artifacts missing; backfilling"
fi
curl -fsSL --max-time 600 "$GH/casu-deck.zip" -o "$tmp/casu-deck-$build.zip" || { echo "sync: zip download failed build $build"; exit 1; }
# component artifacts: name -> build-specific mirror name.
# mirror name derives from the manifest's first artifact
# url basename, so new module ids need no script change.
python3 - "$tmp" <<'PY' > "$tmp/components.txt"
import json, os, sys
tmp = sys.argv[1]
v = json.load(open(f"{tmp}/gh-version.json"))
for c in v.get("components", []):
    urls = c.get("artifact_urls") or []
    if not urls or not c.get("artifact_name"):
        continue
    mirror_name = urls[0].rstrip("/").rsplit("/", 1)[-1]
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
v["zip_url"] = f"{base}/casu-deck-{build}.zip"
v["zip_urls"] = [v["zip_url"], f"{gh}/casu-deck.zip"]
# component entries pass through verbatim: ci already
# writes mirror-first artifact_urls.
json.dump(v, open(f"{tmp}/version.json", "w"), indent=2)
print(f"sync: build {build} verified {len(data)} bytes")
PY
mv "$tmp/casu-deck-$build.zip" "$DIR/casu-deck-$build.zip"
cp "$DIR/casu-deck-$build.zip" "$DIR/casu-deck.zip.tmp" && mv "$DIR/casu-deck.zip.tmp" "$DIR/casu-deck.zip"
# component artifacts land before version.json flips, so
# a client reading the new manifest finds them (or an
# honest 404 + github fallback for any that failed).
for f in "$tmp"/casu-deck-*-"$build".zip; do
  [ -e "$f" ] || continue
  mv "$f" "$DIR/$(basename "$f")"
done
cp "$tmp/version.json" "$DIR/version.json.tmp" && mv "$DIR/version.json.tmp" "$DIR/version.json"
# keep newest 3 builds of each artifact family
for pat in 'casu-deck-[0-9]*.zip' 'casu-deck-daemon-*.zip' \
           'casu-deck-shell-*.zip'; do
  ls -t "$DIR"/$pat 2>/dev/null | tail -n +4 | xargs -r rm -f
done
# module artifacts: several ids per build, keep more
ls -t "$DIR"/casu-deck-module-*.zip 2>/dev/null | tail -n +13 | xargs -r rm -f
echo "sync: mirrored build $build"
