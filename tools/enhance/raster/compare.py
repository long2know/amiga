"""Model / setting comparison for the raster pipeline.

    python compare.py --out DIR [--models anime6b,ultrasharp,...] [--dedither] [--crop x,y,w,h] img1.png img2.png ...

For each indexed input PNG writes DIR/<name>.png: a labelled row of [original 4x nearest | de-dithered 4x nearest |
<model> …] (transparent pixels over a checkerboard), plus DIR/<name>.dither.png showing detected dither pixels.
"""
from __future__ import annotations

import argparse
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

sys.path.insert(0, os.path.dirname(__file__))
import rasterlib as rl  # noqa: E402


def label(img: np.ndarray, text: str) -> Image.Image:
    im = Image.fromarray(np.clip(img * 255, 0, 255).astype(np.uint8))
    out = Image.new("RGB", (im.width, im.height + 14), (20, 20, 20))
    out.paste(im, (0, 14))
    ImageDraw.Draw(out).text((3, 1), text, fill=(255, 255, 255))
    return out


def row(images: list[Image.Image], gap: int = 4) -> Image.Image:
    w = sum(i.width for i in images) + gap * (len(images) - 1)
    h = max(i.height for i in images)
    out = Image.new("RGB", (w, h), (20, 20, 20))
    x = 0
    for i in images:
        out.paste(i, (x, 0))
        x += i.width + gap
    return out


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("inputs", nargs="+")
    ap.add_argument("--out", required=True)
    ap.add_argument("--models", default="anime6b,ultrasharp,remacri,fatalpixels,nxbrz")
    ap.add_argument("--dedither", action="store_true")
    ap.add_argument("--crop", default=None, help="x,y,w,h crop of the source before upscaling")
    ap.add_argument("--cache", default=os.path.expanduser("~/.cache/colonization-enhance"))
    a = ap.parse_args()
    here = os.path.dirname(__file__)
    up = rl.Upscaler(os.path.join(here, "models.json"), os.path.join(a.cache, "models"))
    os.makedirs(a.out, exist_ok=True)
    for p in a.inputs:
        idx, pal = rl.read_indexed(p)
        if a.crop:
            x, y, w, h = map(int, a.crop.split(","))
            idx = idx[y:y + h, x:x + w]
        mask = idx >= 0
        rgb = rl.to_rgb(idx, pal)
        dd, dm = rl.dedither(idx, pal, rl.DeditherOptions(enabled=a.dedither))
        src = rl.bleed(dd, mask)
        alpha = rl.hd_alpha(mask, 4, "smooth", None, 0.3, 0.7) if not mask.all() else None
        tiles = [label(rl.composite(rl.nearest(rgb, 4), rl.nearest(mask.astype(np.float32), 4) if alpha is not None else None), "original 4x"),
                 label(rl.composite(rl.nearest(dd, 4), rl.nearest(mask.astype(np.float32), 4) if alpha is not None else None), f"de-dither ({dm.mean():.0%})"),
                 label(rl.composite(rl.nearest(np.where(dm[..., None], [1, 0, 1], rgb * 0.5), 4), None), "dither mask")]
        for m in a.models.split(","):
            hd = up.upscale_any(src, m, 4)
            tiles.append(label(rl.composite(hd, alpha), m))
        name = os.path.splitext(os.path.basename(p))[0]
        row(tiles).save(os.path.join(a.out, name + ".png"))
        print(name, idx.shape, f"dither {dm.mean():.1%}")


if __name__ == "__main__":
    main()
