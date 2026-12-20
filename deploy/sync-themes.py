#!/usr/bin/env python3
"""Generate deck theme catalogue from site theme definitions.

Source of truth: ~/workspace/themes/themes/<id>.json (24 themes).
Never hand-edit wpf/Themes/themes.generated.json; run this.
--check exits 1 if generated file drifts from source.
"""
import argparse, hashlib, json, pathlib, sys

KEEP = ("id", "name", "description", "origin", "scheme", "font",
        "colors", "colorsDark", "palettes")

def build(src: pathlib.Path) -> str:
    themes = []
    for f in sorted(src.glob("*.json")):
        raw = f.read_bytes()
        d = json.loads(raw)
        t = {k: d[k] for k in KEEP if k in d}
        st = d.get("structure", {})
        t["structure"] = {
            "radius": st.get("radius", {}),
            "borderWidth": st.get("border", {}).get("width", "1px"),
            "texture": st.get("texture", {}).get("kind", ""),
            "overlay": st.get("overlay", {}).get("kind", ""),
            "marker": st.get("markers", {}).get("section", ""),
        }
        t["sourceSha256"] = hashlib.sha256(raw).hexdigest()
        themes.append(t)
    themes.sort(key=lambda t: t["id"])
    return json.dumps({"generatedBy": "deploy/sync-themes.py",
                       "source": "themes/themes/<id>.json",
                       "themes": themes}, indent=1) + "\n"

def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--source", default=str(
        pathlib.Path.home() / "workspace/themes/themes"))
    ap.add_argument("--check", action="store_true")
    a = ap.parse_args()
    out = pathlib.Path(__file__).resolve().parent.parent / \
        "wpf/Themes/themes.generated.json"
    text = build(pathlib.Path(a.source))
    if a.check:
        if not out.exists() or out.read_text() != text:
            print("themes.generated.json drifted; run "
                  "deploy/sync-themes.py", file=sys.stderr)
            return 1
        print("themes catalogue in sync")
        return 0
    out.write_text(text)
    print(f"wrote {out} ({len(json.loads(text)['themes'])} themes)")
    return 0

if __name__ == "__main__":
    sys.exit(main())
