#!/usr/bin/env python3
"""Bundle catalogue theme fonts for the deck.

Source: ~/workspace/themes/fonts/*-subset.woff2 (canonical
subsets, themes tools/subset-fonts.py) + gohufont-uni-14.ttf
from the gigglebitch source set (gohu ships full only,
WTFPL). wpf cannot load woff2, so subsets are converted to
ttf (same outlines, flavor stripped) into wpf/Fonts/ and
committed; ci has no access to the themes checkout.
Regenerate when themes/fonts/manifest.json changes.
Needs fonttools+brotli. --check verifies committed ttfs
match the catalogue file list in themes.generated.json.
"""
import argparse, json, pathlib, shutil, sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
FONTS = ROOT / "wpf" / "Fonts"


def catalogue_files():
    data = json.loads((ROOT / "modules/la.themes/"
                       "themes.generated.json").read_text())
    files = []
    for face in data.get("fonts", []):
        for name in face["files"]:
            files.append(name)
    return files


def ttf_name(woff2_name: str) -> str:
    return pathlib.Path(woff2_name).stem + ".ttf"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--themes", default=str(
        pathlib.Path.home() / "workspace/themes"))
    ap.add_argument("--gohu", default=str(
        pathlib.Path.home() / "workspace/vercel-apps/"
        "gigglebitch/assets/fonts/gohufont-uni-14.ttf"))
    ap.add_argument("--check", action="store_true")
    a = ap.parse_args()
    wanted = [ttf_name(f) for f in catalogue_files()]
    if a.check:
        missing = [f for f in wanted
                   if not (FONTS / f).exists()]
        if missing:
            print("missing bundled theme fonts: " +
                  ", ".join(missing), file=sys.stderr)
            return 1
        print(f"theme fonts bundled ({len(wanted)} faces)")
        return 0
    from fontTools.ttLib import TTFont
    FONTS.mkdir(parents=True, exist_ok=True)
    for name in catalogue_files():
        out = FONTS / ttf_name(name)
        if name.startswith("gohufont"):
            # gohu ships full only; ttf from source set
            shutil.copyfile(a.gohu, out)
        else:
            src = pathlib.Path(a.themes) / "fonts" / name
            font = TTFont(src)
            font.flavor = None
            font.save(out)
        print(f"{out.name} {out.stat().st_size} bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
