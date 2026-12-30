"""Vector pipeline helper for Colonization.Enhance (driven by src/Colonization.Enhance/Vector/VectorPipeline.cs).

usage: vectorize.py job.json        -> writes the files listed in the job and one result JSON line per item to
                                       job["results"] (stdout when absent)

job.json:
{
  "scale": 4,
  "packDir": "...",
  "images": [ { "key": "sheet:Icons.ss/3", "width": 21, "height": 16,
                "pixels": [..row-major palette indices, 32 = transparent..],
                "palette": ["#RRGGBB" x 32], "remappable": [0,1,2,3,17,18,19],
                "svg": "svg/sheets/Icons/3.svg", "png": "sheets/Icons/3.png", "remap": "sheets/Icons/3.remap.png" } ],
  "fonts":  [ { "key": "font:fonttiny/8", "name": "fonttiny", "ySize": 8, "xSize": 8, "baseline": 6,
                "proportional": true, "strikeWidth": 512, "strike": ["0101..." per row],
                "glyphs": [ {"code": 32, "bitOffset": 0, "bitWidth": 3, "spacing": 4, "kerning": 0}, ...,
                            {"code": -1, ...} ],   # last = missing glyph (.notdef)
                "ttf": "fonts/fonttiny-8.ttf", "svg": "svg/fonts/fonttiny-8.svg" } ]
}
"""
from __future__ import annotations

import io
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from depixelize import Depixelizer, Options, path_d  # noqa: E402

TRANSPARENT = 32
SEAM_STROKE = 0.25  # source pixels; hides anti-aliasing seams between adjacent regions


def build_svg(dp: Depixelizer, w, h, palette):
    """Colour SVG: viewBox = frame box; regions painted largest first; silhouette clip keeps exact alpha."""
    order = sorted(range(len(dp.regions)), key=lambda r: -len(dp.regions[r].pixels))
    body = []
    for r in order:
        reg = dp.regions[r]
        if reg.key == TRANSPARENT:
            continue
        col = palette[reg.key]
        d = path_d(dp.region_loops(r))
        body.append(f'<path fill="{col}" stroke="{col}" d="{d}"/>')
    has_alpha = any(k == TRANSPARENT for k in dp.k)
    out = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" width="{w}" height="{h}">']
    attrs = f'stroke-width="{SEAM_STROKE}" stroke-linejoin="round" fill-rule="evenodd"'
    if has_alpha:
        sil = path_d(dp.loops_for(lambda i: dp.k[i] != TRANSPARENT))
        out.append(f'<clipPath id="s"><path clip-rule="evenodd" d="{sil}"/></clipPath>')
        out.append(f'<g clip-path="url(#s)" {attrs}>')
    else:
        out.append(f'<g {attrs}>')
    out += body
    out.append("</g></svg>")
    return "\n".join(out)


def build_index_svg(dp: Depixelizer, w, h, remappable):
    """Grey = palette index for remappable regions, 255 elsewhere (rendered with crisp edges)."""
    out = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {w} {h}" width="{w}" height="{h}" '
           f'shape-rendering="crispEdges"><rect width="{w}" height="{h}" fill="#ffffff"/>']
    for r, reg in enumerate(dp.regions):
        if reg.key in remappable:
            v = f"#{reg.key:02x}{reg.key:02x}{reg.key:02x}"
            out.append(f'<path fill-rule="evenodd" fill="{v}" d="{path_d(dp.region_loops(r))}"/>')
    out.append("</svg>")
    return "\n".join(out)


def render(svg: str, w: int, h: int, crisp=False):
    import resvg_py
    from PIL import Image
    data = resvg_py.svg_to_bytes(svg_string=svg, width=w, height=h, skip_system_fonts=True,
                                 shape_rendering="crisp_edges" if crisp else "geometric_precision")
    return Image.open(io.BytesIO(bytes(data))).convert("RGBA")


def write(path, data: bytes | str):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    mode = "w" if isinstance(data, str) else "wb"
    with open(path, mode, **({"encoding": "utf-8", "newline": "\n"} if mode == "w" else {})) as f:
        f.write(data)


def do_image(job, it, opts):
    from PIL import Image
    w, h, s = it["width"], it["height"], job["scale"]
    px = it["pixels"]
    dp = Depixelizer(px, w, h, opts)
    svg = build_svg(dp, w, h, it["palette"])
    pack = job["packDir"]
    write(os.path.join(pack, it["svg"]), svg)
    img = render(svg, w * s, h * s)
    os.makedirs(os.path.dirname(os.path.join(pack, it["png"])), exist_ok=True)
    img.save(os.path.join(pack, it["png"]), optimize=True)
    res = {"key": it["key"], "png": it["png"], "svg": it["svg"], "remap": None}
    remappable = set(it.get("remappable") or [])
    if it.get("remap") and any(p in remappable for p in px):
        grey = render(build_index_svg(dp, w, h, remappable), w * s, h * s, crisp=True)
        r = grey.getchannel("R")
        # crisp rendering can leave sub-pixel slivers of white along region boundaries; only accept palette values
        r = r.point(lambda v: v if v < 32 else 255)
        os.makedirs(os.path.dirname(os.path.join(pack, it["remap"])), exist_ok=True)
        r.save(os.path.join(pack, it["remap"]), optimize=True)
        res["remap"] = it["remap"]
    return res


# ------------------------------------------------------------------------------------------------ fonts
UPP = 64  # font units per original pixel


def glyph_loops(font, g, opts):
    """Traced ink loops of one glyph in pixel units relative to the glyph's bitmap origin."""
    w, h = g["bitWidth"], font["ySize"]
    if w <= 0:
        return []
    rows = font["strike"]
    keys = [1 if rows[y][g["bitOffset"] + x] == "1" else 0 for y in range(h) for x in range(w)]
    if not any(keys):
        return []
    dp = Depixelizer(keys, w, h, opts)
    return dp.loops_for(lambda i: dp.k[i] == 1)


def glyph_ink(font, g):
    rows = font["strike"]
    return {(x, y) for y in range(font["ySize"]) for x in range(max(g["bitWidth"], 0))
            if rows[y][g["bitOffset"] + x] == "1"}


def do_font(job, f, opts):
    """TrueType font with the bitmap font's exact metrics. Outlines: "stroke" (default, smooth 1-px strokes along
    the pixel skeleton, see strokefont.py) or "depixelize" (region tracing as for images); job option font_outline."""
    from fontTools.fontBuilder import FontBuilder
    from fontTools.pens.ttGlyphPen import TTGlyphPen

    ys, base = f["ySize"], f["baseline"]
    asc, desc = (base + 1) * UPP, (ys - base - 1) * UPP
    glyphs = f["glyphs"]
    order = [".notdef"]
    cmap = {}
    names = {}
    for g in glyphs[:-1]:
        n = f"uni{g['code']:04X}"
        names[g["code"]] = n
        order.append(n)
        cmap[g["code"]] = n

    def to_font(p, kern):
        return (round((p[0] + kern) * UPP), round(asc - p[1] * UPP))

    stroke = str((job.get("options") or {}).get("font_outline", "stroke")).lower() != "depixelize"
    if stroke:
        import strokefont
    glyf, metrics, svg_parts = {}, {}, []
    pen_x = 0
    for g, name in [(glyphs[-1], ".notdef")] + [(g, names[g["code"]]) for g in glyphs[:-1]]:
        kern = g["kerning"] if f["proportional"] else 0
        adv = (g["spacing"] + g["kerning"]) if f["proportional"] else f["xSize"]
        pen = TTGlyphPen(None)
        if stroke:
            ink = glyph_ink(f, g)
            for c in strokefont.contours(ink, lambda p, k=kern: ((p[0] + k) * UPP, asc - p[1] * UPP)):
                pen.moveTo(c[0])
                for q in c[1:]:
                    pen.lineTo(q)
                pen.closePath()
            d = strokefont.svg_path(ink) if ink else ""
        else:
            loops = glyph_loops(f, g, opts)
            for lp in loops:
                # loops are clockwise in y-down pixel space = counter-clockwise in font space; TrueType wants
                # clockwise outer contours, so emit reversed
                pts = [lp[0]] + [s[-1] for s in lp[1:]]
                segs = lp[1:]
                pen.moveTo(to_font(pts[-1], kern))
                for j in range(len(segs) - 1, -1, -1):
                    s = segs[j]
                    dst = to_font(pts[j], kern)
                    if s[0] == "L":
                        pen.lineTo(dst)
                    else:
                        pen.qCurveTo(to_font(s[1], kern), dst)
                pen.closePath()
            d = path_d(loops) if loops else ""
        glyf[name] = pen.glyph()
        metrics[name] = adv * UPP
        if d and g["code"] >= 0:
            svg_parts.append((g["code"], pen_x + kern, d))
        pen_x += max(adv, 1) + 1

    fb = FontBuilder(UPP * ys, isTTF=True)
    fb.setupGlyphOrder(order)
    fb.setupCharacterMap(cmap)
    fb.setupGlyf(glyf)
    gt = fb.font["glyf"]
    fb.setupHorizontalMetrics({n: (metrics[n], getattr(gt[n], "xMin", 0) or 0) for n in order})
    fb.setupHorizontalHeader(ascent=asc, descent=-desc)
    family = f"Colonization {f['name']} {ys}"
    fb.setupNameTable({"familyName": family, "styleName": "Regular",
                       "uniqueFontIdentifier": f"{family} (traced from the original Amiga diskfont)",
                       "fullName": family, "psName": f"Colonization-{f['name']}{ys}",
                       "version": "Version 1.0"})
    fb.setupOS2(sTypoAscender=asc, sTypoDescender=-desc, sTypoLineGap=0, usWinAscent=asc, usWinDescent=desc,
                sxHeight=0, sCapHeight=0, achVendID="NONE", fsType=0)
    fb.setupPost()
    fb.setupHead(unitsPerEm=UPP * ys)
    pack = job["packDir"]
    path = os.path.join(pack, f["ttf"])
    os.makedirs(os.path.dirname(path), exist_ok=True)
    fb.save(path)
    res = {"key": f["key"], "ttf": f["ttf"], "svg": None}
    if f.get("svg"):
        # specimen of every traced glyph (each glyph in its own cell) for review
        width = pen_x
        out = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 {width} {ys}" width="{width}" height="{ys}">']
        for code, x, d in svg_parts:
            out.append(f'<path data-code="{code}" transform="translate({x} 0)" d="{d}"/>')
        out.append("</svg>")
        write(os.path.join(pack, f["svg"]), "\n".join(out))
        res["svg"] = f["svg"]
    return res


def main():
    with open(sys.argv[1], encoding="utf-8") as fh:
        job = json.load(fh)
    opts = parse_options(job.get("options") or {})
    results = open(job["results"], "w", encoding="utf-8") if job.get("results") else sys.stdout
    for kind, items, fn in (("images", job.get("images", []), do_image), ("fonts", job.get("fonts", []), do_font)):
        for it in items:
            try:
                res = fn(job, it, opts)
            except Exception as e:  # keep going; the C# side reports and skips the entry
                res = {"key": it["key"], "error": repr(e)}
            results.write(json.dumps(res) + "\n")
            results.flush()
    if results is not sys.stdout:
        results.close()


def parse_options(o):
    fields = Options.__dataclass_fields__
    kw = {}
    for k, v in o.items():
        if k not in fields:
            continue
        t = fields[k].type
        if t in ("bool", bool):
            kw[k] = str(v).lower() in ("1", "true", "yes")
        elif t in ("int", int):
            kw[k] = int(v)
        else:
            kw[k] = float(v)
    return Options(**kw)


if __name__ == "__main__":
    main()
