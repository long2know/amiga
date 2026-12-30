"""Quality-review outputs of the raster pipeline: contact sheets (original 4x nearest vs HD), de-dither before/after
and an HD terrain test map with seam metrics. Written to <pack>/review/ (not part of the pack contract)."""
from __future__ import annotations

import json
import os
import re

import numpy as np
from PIL import Image, ImageDraw

import rasterlib as rl

MAX_W = 2400


def _img(rgb: np.ndarray) -> Image.Image:
    return Image.fromarray(np.clip(np.rint(rgb * 255), 0, 255).astype(np.uint8))


def _pair(a: np.ndarray, b: np.ndarray, label: str) -> Image.Image:
    ia, ib = _img(a), _img(b)
    out = Image.new("RGB", (ia.width + ib.width + 4, max(ia.height, ib.height) + 13), (24, 24, 24))
    out.paste(ia, (0, 13))
    out.paste(ib, (ia.width + 4, 13))
    ImageDraw.Draw(out).text((2, 0), label, fill=(230, 230, 230))
    return out


def _grid(tiles: list[Image.Image]) -> Image.Image:
    rows, row, w = [], [], 0
    for t in tiles:
        if row and w + t.width > MAX_W:
            rows.append(row)
            row, w = [], 0
        row.append(t)
        w += t.width + 6
    if row:
        rows.append(row)
    W = max(sum(t.width + 6 for t in r) for r in rows)
    H = sum(max(t.height for t in r) + 6 for r in rows)
    out = Image.new("RGB", (W, H), (12, 12, 12))
    y = 0
    for r in rows:
        x = 0
        for t in r:
            out.paste(t, (x, y))
            x += t.width + 6
        y += max(t.height for t in r) + 6
    return out


def safe(name: str) -> str:
    return re.sub(r"[^A-Za-z0-9._-]+", "_", name)


def contact_sheet(review_dir: str, job: dict, frames, scale: int) -> None:
    cls = job["class"]
    tiles, dd = [], []
    for f in frames:
        orig = rl.to_rgb(f.idx, f.pal)
        m = f.mask.astype(np.float32)
        a = rl.composite(rl.nearest(orig, scale), rl.nearest(m, scale) if not f.mask.all() else None)
        b = rl.composite(f.hd_rgb, f.hd_alpha)
        tiles.append(_pair(a, b, f.key.split(":", 1)[1]))
        if f.dither is not None and f.dither.any():
            dd.append(_pair(rl.composite(rl.nearest(orig, scale), None), rl.composite(rl.nearest(f.src, scale), None),
                            f"{f.key} de-dither {f.dither.mean():.0%}"))
    d = os.path.join(review_dir, cls)
    os.makedirs(d, exist_ok=True)
    _grid(tiles).save(os.path.join(d, safe(job["id"]) + ".png"))
    if dd:
        d2 = os.path.join(review_dir, "dedither")
        os.makedirs(d2, exist_ok=True)
        _grid(dd).save(os.path.join(d2, safe(job["id"]) + ".png"))


def _base_frame(t: int) -> int:
    """TerrainCodes.BaseFrame after forests are reduced to their open-land type (forests are separate overlays)."""
    if t in (9, 0x11):
        return 8
    if 8 <= t < 0x18:
        return t & 7
    return t - 15 if t >= 0x18 else t


def test_map(review_dir: str, pack: str, spec: dict, scale: int, region=(4, 18, 24, 16)) -> None:
    """Renders part of Amer2.mp with base tiles and terrain edge overlays (simplified FUN_0003d08c: no rivers,
    forests, hills or coast rules) at original x scale (nearest) and with the HD tiles, side by side."""
    if not all(os.path.exists(os.path.join(pack, spec["sheetDir"], f"{n}.png")) for n in range(108)):
        return  # partial build (--only): not every tile/overlay the map needs exists yet
    raw = open(spec["mp"], "rb").read()
    w, h = raw[0] | raw[1] << 8, raw[2] | raw[3] << 8
    layer = np.frombuffer(raw[6:6 + w * h], np.uint8).reshape(h, w)
    frames = {f["index"]: f for f in json.load(open(spec["frames"]))}
    x0, y0, tw, th = region
    T = 16
    orig = np.zeros((th * T * scale, tw * T * scale, 3), np.float32)
    hd = orig.copy()
    cache: dict[int, tuple] = {}

    def load(n):
        if n not in cache:
            f = frames[n]
            idx, pal = rl.read_indexed(f["input"])
            o = rl.to_rgb(idx, pal)
            om = (idx >= 0).astype(np.float32)
            p = os.path.join(pack, spec["sheetDir"], f"{n}.png")
            im = np.asarray(Image.open(p).convert("RGBA"), np.float32) / 255
            cache[n] = (rl.nearest(o, scale), rl.nearest(om, scale), im[..., :3], im[..., 3], f["x"], f["y"])
        return cache[n]

    def draw(n, tx, ty):
        o, om, c, a, fx, fy = load(n)
        px, py = (tx * T + fx) * scale, (ty * T + fy) * scale
        hh, ww = o.shape[:2]
        orig[py:py + hh, px:px + ww] = o * om[..., None] + orig[py:py + hh, px:px + ww] * (1 - om[..., None])
        hd[py:py + hh, px:px + ww] = c * a[..., None] + hd[py:py + hh, px:px + ww] * (1 - a[..., None])

    def ttype(x, y):
        return int(layer[y, x]) & 0x1F

    dirs = [(0, -1), (1, 0), (0, 1), (-1, 0)]
    for ty in range(th):
        for tx in range(tw):
            x, y = x0 + tx, y0 + ty
            own = _base_frame(ttype(x, y))
            draw(own, tx, ty)
            for i, (dx, dy) in enumerate(dirs):
                nx, ny = x + dx, y + dy
                if not (0 <= nx < w and 0 <= ny < h):
                    continue
                nb = _base_frame(ttype(nx, ny))
                if nb in (10, 11) or nb == own:
                    continue
                draw(12 + 8 * nb + i, tx, ty)
    d = os.path.join(review_dir, "terrain")
    os.makedirs(d, exist_ok=True)
    _img(hd).save(os.path.join(d, "testmap-hd.png"))
    _img(orig).save(os.path.join(d, "testmap-original.png"))
