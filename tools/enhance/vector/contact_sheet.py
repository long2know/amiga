"""Contact sheet for reviewing the vector pipeline: original (nearest ×scale) next to the vector rendering.

usage: contact_sheet.py job.json out.png [columns]
Reads the job (same file given to vectorize.py) and the rendered PNGs in its packDir.
"""
import json
import os
import sys

from PIL import Image, ImageDraw


def main():
    job = json.load(open(sys.argv[1], encoding="utf-8"))
    out = sys.argv[2]
    cols = int(sys.argv[3]) if len(sys.argv) > 3 else 6
    s, pack = job["scale"], job["packDir"]
    items = [it for it in job.get("images", []) if os.path.exists(os.path.join(pack, it["png"]))]
    if not items:
        return
    cw = max(it["width"] for it in items) * s * 2 + 24
    ch = max(it["height"] for it in items) * s + 22
    rows = (len(items) + cols - 1) // cols
    sheet = Image.new("RGBA", (cols * cw, rows * ch), (58, 58, 84, 255))
    d = ImageDraw.Draw(sheet)
    for n, it in enumerate(items):
        w, h = it["width"], it["height"]
        pal = [tuple(int(c[i:i + 2], 16) for i in (1, 3, 5)) for c in it["palette"]]
        orig = Image.new("RGBA", (w, h))
        orig.putdata([(0, 0, 0, 0) if p == 32 else pal[p] + (255,) for p in it["pixels"]])
        orig = orig.resize((w * s, h * s), Image.NEAREST)
        hd = Image.open(os.path.join(pack, it["png"])).convert("RGBA")
        x, y = (n % cols) * cw, (n // cols) * ch
        sheet.alpha_composite(orig, (x + 4, y + 16))
        sheet.alpha_composite(hd, (x + 12 + w * s, y + 16))
        d.text((x + 4, y + 2), it["key"].split(":", 1)[-1] + (" R" if it.get("remap") and os.path.exists(
            os.path.join(pack, it["remap"])) else ""), fill=(255, 255, 0, 255))
    sheet.save(out)


if __name__ == "__main__":
    main()
