#!/usr/bin/env python3
"""Generate deck theme catalogue from site theme definitions.

Source of truth: ~/workspace/themes/themes/<id>.json (24 themes),
pet feature table in ~/workspace/themes/pet.js (FEATURES), font
catalogue in ~/workspace/themes/fonts/manifest.json. Never
hand-edit modules/la.themes/themes.generated.json;
run this. --check
exits 1 if generated file drifts from source.

Carries, per theme: colors/palettes/font slug (slices 1-2) plus
texture/overlay/animation material and the pet feature row
(not-yets slice dec 20 2026) so the deck renders material from
the same definitions the site does -- never a hand-copied
second catalogue. Font subset files themselves are converted
to ttf by deploy/sync-theme-fonts.py (wpf cannot load woff2).
"""
import argparse, hashlib, json, pathlib, re, sys

KEEP = ("id", "name", "description", "origin", "scheme", "font",
        "colors", "colorsDark", "palettes", "animation")


def pet_features(themes_root: pathlib.Path) -> dict:
    """Parse the FEATURES table out of pet.js.

    Rows are single-line object literals; glyphs may be the
    FULL identifier (hub/vhs) which we resolve to the FULL
    ramp string defined just above the table.
    """
    src = (themes_root / "pet.js").read_text()
    full = re.search(r'var FULL = "((?:[^"\\]|\\.)*)";', src)
    full_ramp = json.loads('"' + full.group(1) + '"') \
        if full else ""
    table = re.search(r"var FEATURES = \{(.*?)\n  \};",
                      src, re.S)
    features = {}
    if not table:
        return features
    for m in re.finditer(r"(\w+):\s*\{(.*)\},?\s*$",
                         table.group(1), re.M):
        tid, body = m.group(1), m.group(2)
        row = {}
        for key in ("toy", "color", "motion", "accessory",
                    "bg"):
            km = re.search(rf"{key}: '([^']*)'", body)
            if km:
                row[key] = km.group(1)
        gm = re.search(r"glyphs: (FULL|'[^']*')", body)
        if gm:
            row["glyphs"] = full_ramp if gm.group(1) == \
                "FULL" else gm.group(1)[1:-1] \
                .replace("\\\\", "\\")
        for key in ("hue", "hue2", "dim", "glow", "sparse",
                    "colsFactor", "chroma", "bleed"):
            km = re.search(rf"{key}: ([\d.-]+)", body)
            if km:
                row[key] = float(km.group(1))
        sm = re.search(r"shades: \[([^\]]*)\]", body)
        if sm:
            row["shades"] = re.findall(r"'([^']*)'",
                                       sm.group(1))
        features[tid] = row
    return features


def font_catalogue(themes_root: pathlib.Path) -> list:
    manifest = json.loads(
        (themes_root / "fonts" / "manifest.json")
        .read_text())
    fonts = []
    for face in manifest.get("faces", []):
        files = []
        for w in face.get("weights", []):
            # subset preferred; gohu ships full only
            name = w.get("subset") or w.get("full", "")
            if name:
                files.append(name)
        fonts.append({"slug": face["slug"],
                      "family": face["family"],
                      "files": files})
    return fonts


def build(src: pathlib.Path) -> str:
    themes_root = src.parent
    pet = pet_features(themes_root)
    themes = []
    for f in sorted(src.glob("*.json")):
        raw = f.read_bytes()
        d = json.loads(raw)
        t = {k: d[k] for k in KEEP if k in d}
        st = d.get("structure", {})
        tex = st.get("texture", {})
        ovl = st.get("overlay", {})
        t["structure"] = {
            "radius": st.get("radius", {}),
            "borderWidth": st.get("border", {})
            .get("width", "1px"),
            "texture": {
                "kind": tex.get("kind", ""),
                "intensity": tex.get("intensity", 0),
                "scale": tex.get("scale", ""),
                "resting": tex.get("resting", ""),
                "effects": tex.get("effects", ""),
            },
            "overlay": {
                "kind": ovl.get("kind", ""),
                "intensity": ovl.get("intensity", 0),
            },
            "marker": st.get("markers", {})
            .get("section", ""),
        }
        if d["id"] in pet:
            t["pet"] = pet[d["id"]]
        t["sourceSha256"] = hashlib.sha256(raw).hexdigest()
        themes.append(t)
    themes.sort(key=lambda t: t["id"])
    return json.dumps(
        {"generatedBy": "deploy/sync-themes.py",
         "source": "themes/themes/<id>.json + pet.js "
                   "FEATURES + fonts/manifest.json",
         "fonts": font_catalogue(themes_root),
         "themes": themes}, indent=1) + "\n"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--source", default=str(
        pathlib.Path.home() / "workspace/themes/themes"))
    ap.add_argument("--check", action="store_true")
    a = ap.parse_args()
    out = pathlib.Path(__file__).resolve().parent.parent / \
        "modules/la.themes/themes.generated.json"
    text = build(pathlib.Path(a.source))
    if a.check:
        if not out.exists() or out.read_text() != text:
            print("themes.generated.json drifted; run "
                  "deploy/sync-themes.py", file=sys.stderr)
            return 1
        print("themes catalogue in sync")
        return 0
    out.write_text(text)
    print(f"wrote {out} "
          f"({len(json.loads(text)['themes'])} themes)")
    return 0


if __name__ == "__main__":
    sys.exit(main())
