#!/usr/bin/env python3
"""Makes the editor's icons from CrucibleIcon.png (ADR 0140, 0181).

Writes src/native/launcher/icons/Crucible.ico (16, 24, 32, 48, 64, 128 and
256 px, each a PNG inside the ICO), Crucible.png (256 px), and Crucible.icns
(16 to 1024 px, each a PNG inside the ICNS, for macOS app bundles). The small
sizes (32 px and under) are cut closer to the crucible, so its glow doesn't
cost them their size. Run it by hand when the art changes:

    python3 scripts/make_icons.py

Needs Pillow; nothing in the build runs it.
"""
import io
import struct
from pathlib import Path

from PIL import Image

ROOT = Path(__file__).resolve().parent.parent
SOURCE = ROOT / "CrucibleIcon.png"
OUT = ROOT / "src" / "native" / "launcher" / "icons"
SIZES = [256, 128, 64, 48, 32, 24, 16]
# ICNS types holding PNGs, by pixel size (IconFiles.IcnsTypes in the editor).
ICNS_TYPES = [(b"icp4", 16), (b"icp5", 32), (b"icp6", 64), (b"ic07", 128), (b"ic08", 256), (b"ic09", 512), (b"ic10", 1024)]
SMALL = 32  # this size and under are cut closer
CLOSE_ALPHA = 200  # the close cut: what's at least this opaque, the crucible itself


def square(image, box):
    """The box, grown to a square about its centre, transparent outside the image."""
    side = max(box[2] - box[0], box[3] - box[1])
    cx, cy = (box[0] + box[2]) // 2, (box[1] + box[3]) // 2
    left, top = cx - side // 2, cy - side // 2
    out = Image.new("RGBA", (side, side), (0, 0, 0, 0))
    out.paste(image.crop((left, top, left + side, top + side)), (0, 0))
    return out


def main():
    art = Image.open(SOURCE).convert("RGBA")
    whole = square(art, art.getchannel("A").getbbox())
    core = art.getchannel("A").point(lambda a: 255 if a >= CLOSE_ALPHA else 0).getbbox()
    margin = (core[2] - core[0]) // 16  # a thin rim of glow kept
    close = square(art, (core[0] - margin, core[1] - margin, core[2] + margin, core[3] + margin))
    OUT.mkdir(parents=True, exist_ok=True)
    pngs = []
    for size in SIZES:
        picture = (close if size <= SMALL else whole).resize((size, size), Image.LANCZOS)
        data = io.BytesIO()
        picture.save(data, "PNG", optimize=True)
        pngs.append((size, data.getvalue()))
        if size == 256:
            (OUT / "Crucible.png").write_bytes(data.getvalue())
    # An ICO of PNGs: its header, a directory entry each, then the images.
    ico = io.BytesIO()
    ico.write(struct.pack("<HHH", 0, 1, len(pngs)))
    offset = 6 + 16 * len(pngs)
    for size, data in pngs:
        ico.write(struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset))
        offset += len(data)
    for _, data in pngs:
        ico.write(data)
    (OUT / "Crucible.ico").write_bytes(ico.getvalue())
    # An ICNS of PNGs: "icns" and its length, then each image's type, length, and PNG.
    entries = []
    for kind, size in ICNS_TYPES:
        picture = (close if size <= SMALL else whole).resize((size, size), Image.LANCZOS)
        data = io.BytesIO()
        picture.save(data, "PNG", optimize=True)
        entries.append(kind + struct.pack(">I", 8 + len(data.getvalue())) + data.getvalue())
    icns = b"icns" + struct.pack(">I", 8 + sum(len(entry) for entry in entries)) + b"".join(entries)
    (OUT / "Crucible.icns").write_bytes(icns)
    print(f"Wrote {OUT / 'Crucible.ico'} ({', '.join(str(s) for s in SIZES)}), {OUT / 'Crucible.png'}, and {OUT / 'Crucible.icns'}")


if __name__ == "__main__":
    main()
