#!/usr/bin/env python3
"""generate wpf/laplaya.ico from the la.playa touch icon.

oz dec 14 2026: the wpf app wears the player icon
(vercel-apps/player apple-touch-icon / assets/icon-512.png),
not a drawn placeholder. multi-size ico with png-compressed
entries (vista+): 16/24/32/48/64/128/256.

usage: make-icon.py [source.png] [out.ico]
defaults assume the workspace layout:
  ~/workspace/laplaya-remote/wpf/tools/make-icon.py
  ~/workspace/vercel-apps/player/assets/icon-512.png
"""
import io
import struct
import sys
from pathlib import Path

from PIL import Image

SIZES = [16, 24, 32, 48, 64, 128, 256]
HERE = Path(__file__).resolve().parent


def main() -> int:
    source = Path(sys.argv[1]) if len(sys.argv) > 1 else (
        HERE / ".." / ".." / ".." / "vercel-apps" / "player"
        / "assets" / "icon-512.png")
    out = Path(sys.argv[2]) if len(sys.argv) > 2 else (
        HERE / ".." / "laplaya.ico")
    source = source.resolve()
    out = out.resolve()

    img = Image.open(source).convert("RGBA")
    if img.width != img.height or img.width < 256:
        print(f"source must be square and >=256px, got {img.size}",
              file=sys.stderr)
        return 1

    entries = []
    for size in SIZES:
        resized = img.resize((size, size), Image.LANCZOS)
        buf = io.BytesIO()
        resized.save(buf, format="PNG", optimize=True)
        entries.append((size, buf.getvalue()))

    # ico: ICONDIR + ICONDIRENTRY[] + png payloads
    header = struct.pack("<HHH", 0, 1, len(entries))
    offset = len(header) + 16 * len(entries)
    directory = b""
    payload = b""
    for size, png in entries:
        directory += struct.pack(
            "<BBBBHHII",
            size % 256, size % 256,  # 0 means 256
            0, 0,                    # palette, reserved
            1, 32,                   # planes, bits per pixel
            len(png), offset)
        payload += png
        offset += len(png)
    out.write_bytes(header + directory + payload)
    print(f"{out} from {source}: sizes {SIZES}, "
          f"{out.stat().st_size} bytes")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
