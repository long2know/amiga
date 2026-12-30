"""Font review sheet: bitmap font (nearest ×scale) above the traced TTF, laid out with the bitmap metrics.

usage: font_sheet.py job.json out.png
"""
import json
import os
import sys

from PIL import Image, ImageDraw, ImageFont

SAMPLES = [
    "The quick brown fox jumps over the lazy dog 0123456789",
    "Colonization: Hernan Cortes, Peter Minuit; 1492 (Tory) 100% [ok]",
    "Fran\u00e7ais \u00c9t\u00e9 \u00e0 \u00e8 \u00ea \u00e9 \u00f4 \u00fb \u00e7 \u00c7 \u00e2 \u00ee \u00ef \u00eb",
    "Deutsch \u00c4rger \u00d6l \u00dcber Gr\u00f6\u00dfe \u00e4 \u00f6 \u00fc \u00df",
]


def main():
    job = json.load(open(sys.argv[1], encoding="utf-8"))
    s, pack = job["scale"], job["packDir"]
    panels = []
    for f in job["fonts"]:
        ys, base = f["ySize"], f["baseline"]
        g = {x["code"]: x for x in f["glyphs"][:-1]}
        miss = f["glyphs"][-1]
        chars = "".join(chr(c) for c in sorted(g))
        lines = SAMPLES + [chars[i:i + 64] for i in range(0, len(chars), 64)]
        width = max(sum((g.get(ord(c), miss)["spacing"] + g.get(ord(c), miss)["kerning"]) for c in ln) for ln in lines) + 8
        height = len(lines) * (ys + 2) * 2 + 4
        bmp = Image.new("RGBA", (width * s, height * s), (40, 30, 20, 255))
        ttf = ImageFont.truetype(os.path.join(pack, f["ttf"]), size=ys * s, layout_engine=ImageFont.Layout.BASIC)
        d = ImageDraw.Draw(bmp)
        for li, ln in enumerate(lines):
            for row, mode in ((li * 2, "bmp"), (li * 2 + 1, "ttf")):
                y0 = 2 + row * (ys + 2)
                x = 4
                for c in ln:
                    gl = g.get(ord(c), miss)
                    if mode == "bmp":
                        for yy in range(ys):
                            for b in range(gl["bitWidth"]):
                                if f["strike"][yy][gl["bitOffset"] + b] == "1":
                                    px, py = (x + gl["kerning"] + b) * s, (y0 + yy) * s
                                    d.rectangle([px, py, px + s - 1, py + s - 1], fill=(255, 230, 160, 255))
                    else:
                        d.text((x * s, (y0 + base + 1) * s), c, font=ttf, anchor="ls", fill=(255, 230, 160, 255))
                    x += gl["spacing"] + gl["kerning"]
        panels.append(bmp)
    out = Image.new("RGBA", (max(p.width for p in panels), sum(p.height for p in panels)), (0, 0, 0, 255))
    y = 0
    for p in panels:
        out.paste(p, (0, y))
        y += p.height
    out.save(sys.argv[2])


if __name__ == "__main__":
    main()
