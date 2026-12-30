"""Raster HD pack builder — invoked by `Colonization.Enhance build` (src/Colonization.Enhance/Raster/RasterPipeline.cs).

    python enhance_raster.py <jobs.json>

jobs.json (written by the C# side):
{
  "scale": 4, "packDir": "...", "reviewDir": "..." | null, "cacheDir": "...", "results": ".../results.jsonl",
  "remappable": [0, 1, 2, 3, 17, 18, 19],
  "contextTiles": ["work/Terrain.ss/0.png", ...],        # base terrain tiles (for terrain overlays)
  "testMap": { "mp": ".../Amer2.mp", "frames": ".../Terrain.ss/frames.json", "sheetDir": "sheets/Terrain" } | null,
  "jobs": [ { "id": "Terrain.ss#terrain-tile", "class": "terrain-tile", "settings": {...},
              "frames": [ { "key": "sheet:Terrain.ss/0", "input": ".../0.png", "x": 0, "y": 0,
                            "out": "sheets/Terrain/0.png", "remapOut": "sheets/Terrain/0.remap.png" } ] } ]
}

Each finished job appends one JSON line per frame to results: {"key", "file", "remap", "method"}.
Class settings (tools/enhance/raster/settings.json) control: model, dedither, diffusion, colorFix, crispBlend, alpha,
context.
"""
from __future__ import annotations

import fnmatch
import json
import os
import sys
import time
import zlib

import numpy as np

sys.path.insert(0, os.path.dirname(__file__))
import rasterlib as rl  # noqa: E402
import review  # noqa: E402

HERE = os.path.dirname(os.path.abspath(__file__))


class Frame:
    def __init__(self, spec: dict):
        self.spec = spec
        self.key = spec["key"]
        self.idx, self.pal = rl.read_indexed(spec["input"])
        self.mask = self.idx >= 0
        self.x, self.y = spec.get("x", 0), spec.get("y", 0)
        self.hd_rgb: np.ndarray | None = None
        self.hd_alpha: np.ndarray | None = None
        self.dither: np.ndarray | None = None
        self.src: np.ndarray | None = None  # de-dithered RGB


def method_name(s: dict, key: str = "") -> str:
    parts = [f"esrgan-4x:{s['model']}" if s["model"] != "none" else "bicubic"]
    if s.get("dedither"):
        parts.append("dedither")
    d = diffusion_for(s.get("diffusion"), key) if key else s.get("diffusion")
    if d:
        sd = f"sd:{d.get('model', 'dreamshaper8')}+cn-tile@{float(d.get('strength', 0.4)):g}"
        if d.get("workScale"):
            sd += f"/x{int(d['workScale'])}"
        if d.get("second"):
            sd += f"+{float(d['second']):g}"
        parts.append(sd)
    if s.get("context") in ("wrap", "terrain", "atlas"):
        parts.append(s["context"])
    if s.get("vectorBase"):
        parts.append(f"depixelize{float(s['vectorBase'].get('weight', 0.5)):g}")
        if s["vectorBase"].get("outlineLock") is not None:
            parts.append("outline")
    if s.get("crispBlend", 0) > 0:
        parts.append(f"epx{s['crispBlend']:g}")
    if s.get("colorFix", 0) > 0:
        parts.append("colorfix")
    return "+".join(parts)


def diffusion_for(d: dict | None, key: str) -> dict | None:
    """Class diffusion settings with the first matching "assets" override (glob on the manifest key) merged in;
    an override of {"strength": 0} (or null) disables the pass for that asset."""
    if not d:
        return None
    d = dict(d)
    for pattern, o in (d.pop("assets", None) or {}).items():
        if fnmatch.fnmatchcase(key, pattern):
            if not o:
                return None
            d.update(o)
            break
    return d if float(d.get("strength", 0)) > 0 else None


class Builder:
    def __init__(self, cfg: dict):
        self.cfg = cfg
        self.scale = int(cfg["scale"])
        self.pack = cfg["packDir"]
        self.review_dir = cfg.get("reviewDir")
        self.up = rl.Upscaler(os.path.join(HERE, "models.json"), os.path.join(cfg["cacheDir"], "models"), log=self.log)
        self.remappable = set(cfg.get("remappable", []))
        self.context_tiles = [rl.read_indexed(p)[0] for p in cfg.get("contextTiles", [])]
        self.results = open(cfg["results"], "a", encoding="utf-8")
        self.seams: dict[str, dict] = {}
        self.hd_tiles: dict[int, np.ndarray] = {}
        self._diffuser = None
        os.environ.setdefault("HF_HOME", os.path.join(cfg["cacheDir"], "models", "hf"))

    @staticmethod
    def log(msg: str) -> None:
        print(msg, flush=True)

    # ------------------------------------------------------------------ core

    def prepare(self, f: Frame, s: dict) -> None:
        o = rl.DeditherOptions.from_json(s.get("dedither"))
        f.src, f.dither = rl.dedither(f.idx, f.pal, o)

    def upscale(self, rgb: np.ndarray, s: dict, key: str = "", period: tuple[int, int] | None = None,
                offset: tuple[int, int] = (0, 0)) -> np.ndarray:
        """ESRGAN to the pack scale, then (if the class has "diffusion") the SD + ControlNet Tile detail pass.
        period: the input is a mosaic of identical cells of that size (source px) and must stay exactly periodic.
        offset: where the asset's (0, 0) lies in `rgb` (source px; for the "keep" rectangles)."""
        hd = self.up.upscale_any(rgb, s["model"], self.scale, int(s.get("esrganPasses", 1)))
        d = diffusion_for(s.get("diffusion"), key)
        if not d:
            return hd
        if self._diffuser is None:
            import diffuse
            self.up.release()
            self._diffuser = diffuse.Diffuser(self.up.cfg["diffusion"])
        sc = self.scale
        ws = min(int(d.get("workScale", sc)), sc)
        if period:
            ph, pw = period
            if ws < sc:
                # small cells: SD invents abstract shapes when a 16-px tile fills its whole 128-px receptive field, so
                # diffuse a larger mosaic at a lower scale, wrap-resize one cell to the pack scale, then refine lightly
                cell = rgb[:ph, :pw]
                n = max(5, -(-512 // (min(ph, pw) * ws)))
                lo = self.up.upscale_any(np.tile(cell, (n, n, 1)), s["model"], ws, int(s.get("esrganPasses", 1)))
                lo = self._diffuser.refine_periodic(lo, (ph * ws, pw * ws), d, key)
                c = rl.resize(np.tile(lo[:ph * ws, :pw * ws], (3, 3, 1)), 3 * pw * sc, 3 * ph * sc, rl.Image.LANCZOS)
                c = c[ph * sc:2 * ph * sc, pw * sc:2 * pw * sc]
                out = np.tile(c, (rgb.shape[0] // ph, rgb.shape[1] // pw, 1))
            else:
                out = self._diffuser.refine_periodic(hd, (ph * sc, pw * sc), d, key)
            if d.get("second"):
                out = self._diffuser.refine_periodic(out, (ph * sc, pw * sc), {**d, "strength": d["second"]}, key + "#2")
        else:
            if ws < sc:
                lo = self.up.upscale_any(rgb, s["model"], ws, int(s.get("esrganPasses", 1)))
                lo = self._diffuser.refine(lo, d, key)
                out = rl.resize(lo, hd.shape[1], hd.shape[0], rl.Image.LANCZOS)
            else:
                out = self._diffuser.refine(hd, d, key)
            if d.get("second"):
                out = self._diffuser.refine(out, {**d, "strength": d["second"]}, key + "#2")
        for x, y, w, h in d.get("keep", []):
            # regions that must not be repainted (title lettering): the ESRGAN result, feathered over 2 source px
            m = np.zeros(hd.shape[:2], np.float32)
            y0, x0 = (y + offset[1]) * sc, (x + offset[0]) * sc
            m[max(y0, 0):max(y0 + h * sc, 0), max(x0, 0):max(x0 + w * sc, 0)] = 1
            r = 2 * sc
            m = np.clip(rl.box_sum(m, r) / (2 * r + 1) ** 2 * 2, 0, 1)[..., None]
            out = out * (1 - m) + hd * m
        return out

    def finish(self, f: Frame, hd: np.ndarray, s: dict, mask_hd: np.ndarray | None = None, color_fixed=False) -> None:
        sc = self.scale
        if not color_fixed:
            hd = rl.color_fix(hd, rl.bleed(f.src, f.mask), sc, float(s.get("colorFix", 0)))
        w = float(s.get("crispBlend", 0))
        if w > 0:
            crisp = self.crisp(f, sc)
            hd = (1 - w) * hd + w * crisp
        a = s.get("alpha", {})
        vb = s.get("vectorBase")
        if vb:
            # depixelized base: exact palette colours in smooth shapes + an edge-aware silhouette; the ESRGAN
            # result adds texture on top. Outside the (partial) silhouette the ESRGAN colour (bled from the sprite's
            # own pixels) is used, so no foreign colour enters the edges.
            vrgb, valpha, lock = rl.vector_base(f.idx, f.pal, sc, vb.get("options"), vb.get("outlineLock"))
            vrgb = vrgb * valpha[..., None] + hd * (1 - valpha[..., None])
            vw = float(vb.get("weight", 0.5))
            hd = vw * vrgb + (1 - vw) * hd
            if lock is not None:
                # 1-px dark outlines stay as dark and crisp as in the depixelized shape
                lw = (lock * valpha)[..., None]
                hd = hd * (1 - lw) + np.minimum(hd, vrgb) * lw
            if a.get("mode") == "vector":
                mask_hd = valpha
        f.hd_alpha = None if f.mask.all() else rl.hd_alpha(
            f.mask, sc, a.get("mode", "smooth"), mask_hd, float(a.get("lo", 0.35)), float(a.get("hi", 0.65)),
            float(a.get("keep", 0.0)), int(a.get("blur", 0)))
        bs = a.get("borderScallop")
        if bs and f.hd_alpha is not None:
            f.hd_alpha = rl.border_scallop(f.hd_alpha, f.idx, f.pal, sc, float(bs.get("depth", 1.5)),
                                           float(bs.get("period", 3.0)), zlib.crc32(f.key.encode()))
        f.hd_rgb = np.clip(hd, 0, 1)

    def crisp(self, f: Frame, sc: int) -> np.ndarray:
        """Edge-preserving EPX/Scale2x x2 of the de-dithered colours (palette indices keep the comparisons exact)."""
        base = rl.nearest(rl.bleed(f.src, f.mask), 4)
        idx4 = rl.scale4x_idx(f.idx)
        rgb4 = np.where((idx4 < 0)[..., None], base, rl.to_rgb(idx4, f.pal))
        # keep the smoothed colours where the source was de-dithered
        dm = rl.nearest(f.dither.astype(np.float32), 4)[..., None]
        out = rgb4 * (1 - dm) + base * dm
        if sc != 4:
            out = rl.resize(out, f.idx.shape[1] * sc, f.idx.shape[0] * sc)
        return out

    def write(self, f: Frame, s: dict) -> dict:
        sc = self.scale
        out = os.path.join(self.pack, f.spec["out"])
        rl.save_rgba(out, f.hd_rgb, f.hd_alpha)
        remap_rel = None
        if f.spec.get("remapOut") and self.remappable:
            g = rl.remap_layer(f.idx, sc, self.remappable, f.hd_alpha)
            if g is not None:
                remap_rel = f.spec["remapOut"]
                rl.save_grey(os.path.join(self.pack, remap_rel), g)
            else:
                p = os.path.join(self.pack, f.spec["remapOut"])
                if os.path.exists(p):
                    os.remove(p)
        r = {"key": f.key, "file": f.spec["out"], "remap": remap_rel, "method": method_name(s, f.key),
             "dither": round(float(f.dither.mean()), 4) if f.dither is not None else 0}
        return r

    # ------------------------------------------------------------------ contexts

    def run_single(self, frames: list[Frame], s: dict) -> None:
        """Each frame on its own; transparent areas bleed-filled, edges reflect-padded so borders are not darkened."""
        pad = int(s.get("pad", 8))
        for f in frames:
            self.prepare(f, s)
            src = rl.bleed(f.src, f.mask)
            p = np.pad(src, ((pad, pad), (pad, pad), (0, 0)), mode="reflect" if min(src.shape[:2]) > pad else "edge")
            hd = self.upscale(p, s, f.key, offset=(pad, pad))
            sc = self.scale
            hd = hd[pad * sc: (pad + f.idx.shape[0]) * sc, pad * sc: (pad + f.idx.shape[1]) * sc]
            self.finish(f, hd, s, self.mask_hd(f, s, pad))

    def mask_hd(self, f: Frame, s: dict, pad: int) -> np.ndarray | None:
        a = s.get("alpha", {})
        if f.mask.all() or a.get("source", "bicubic") != "model":
            return None
        m = np.repeat(f.mask.astype(np.float32)[..., None], 3, 2)
        m = np.pad(m, ((pad, pad), (pad, pad), (0, 0)), mode="edge")
        hd = self.up.upscale_any(m, s["model"], self.scale, int(s.get("esrganPasses", 1))).mean(2)
        sc = self.scale
        return hd[pad * sc: (pad + f.idx.shape[0]) * sc, pad * sc: (pad + f.idx.shape[1]) * sc]

    def run_wrap(self, frames: list[Frame], s: dict) -> None:
        """Seamless tiles: upscale a 5x5 wrapped mosaic of the tile and keep the centre."""
        sc = self.scale
        for f in frames:
            self.prepare(f, s)
            h, w = f.idx.shape
            # 5x5 mosaic: the centre tile and its four neighbours are far from the mosaic border
            mosaic = np.tile(rl.bleed(f.src, f.mask), (5, 5, 1))
            # colour fix on the mosaic too, so its low-frequency correction wraps as well
            hd = rl.color_fix(self.upscale(mosaic, s, f.key, period=(h, w)), mosaic, sc, float(s.get("colorFix", 0)))
            H, W = h * sc, w * sc

            def cell(i, j):
                return hd[i * H:(i + 1) * H, j * W:(j + 1) * W]

            centre = cell(2, 2)
            self.finish(f, centre, s, color_fixed=True)
            # the mosaic is continuous, so the centre tile is seamless when it matches its mosaic neighbours
            err = max(float(np.abs(centre - cell(i, j)).mean()) for i, j in ((1, 2), (3, 2), (2, 1), (2, 3)))
            m = seam_metrics(f.hd_rgb)
            self.seams[f.key] = {**m, "wrapError": round(err, 4), "ok": err <= 0.01}

    def run_terrain(self, frames: list[Frame], s: dict) -> None:
        """Terrain overlays: composite each overlay onto the base tile it was cut from (best match, wrapped around
        the frame box) and upscale that context, so the overlay's HD texture continues the HD base tile."""
        sc = self.scale
        pad = int(s.get("pad", 8))
        for f in frames:
            self.prepare(f, s)
            h, w = f.idx.shape
            ctx_idx, match = self.best_context(f)
            if ctx_idx is None or match < float(s.get("minContextMatch", 0.6)):
                ctx = rl.bleed(f.src, f.mask)
                big = np.pad(ctx, ((pad, pad), (pad, pad), (0, 0)), mode="edge")
            else:
                th, tw = ctx_idx.shape
                ys = (np.arange(-pad, h + pad) + f.y) % th
                xs = (np.arange(-pad, w + pad) + f.x) % tw
                big = rl.to_rgb(ctx_idx[np.ix_(ys, xs)], f.pal)
                inner = big[pad:pad + h, pad:pad + w]
                inner[f.mask] = f.src[f.mask]
            hd = self.upscale(big, s, f.key)[pad * sc:(pad + h) * sc, pad * sc:(pad + w) * sc]
            self.finish(f, hd, s, self.mask_hd(f, s, pad))

    def best_context(self, f: Frame) -> tuple[np.ndarray | None, float]:
        best, score = None, 0.0
        if not self.context_tiles or not f.mask.any():
            return None, 0.0
        h, w = f.idx.shape
        for t in self.context_tiles:
            th, tw = t.shape
            ys = (np.arange(h) + f.y) % th
            xs = (np.arange(w) + f.x) % tw
            c = t[np.ix_(ys, xs)]
            sc = float((c[f.mask] == f.idx[f.mask]).mean())
            if sc > score:
                best, score = t, sc
        return best, score

    def run_atlas(self, frames: list[Frame], s: dict) -> None:
        """Whole sheet in one atlas so every frame gets the same treatment (consistent animation frames)."""
        sc = self.scale
        pad = int(s.get("pad", 6))
        for f in frames:
            self.prepare(f, s)
        rows, x, y, rowh, maxw = [], 0, 0, 0, 1024
        pos = []
        for f in frames:
            h, w = f.idx.shape
            bw, bh = w + 2 * pad, h + 2 * pad
            if x > 0 and x + bw > maxw:
                x, y, rowh = 0, y + rowh, 0
            pos.append((x, y))
            x += bw
            rowh = max(rowh, bh)
        W = max(px + f.idx.shape[1] + 2 * pad for (px, _), f in zip(pos, frames))
        H = y + rowh
        atlas = np.zeros((H, W, 3), np.float32)
        matlas = np.zeros((H, W, 3), np.float32)
        for (px, py), f in zip(pos, frames):
            b = np.pad(rl.bleed(f.src, f.mask), ((pad, pad), (pad, pad), (0, 0)), mode="edge")
            atlas[py:py + b.shape[0], px:px + b.shape[1]] = b
            matlas[py + pad:py + pad + f.idx.shape[0], px + pad:px + pad + f.idx.shape[1]] = f.mask[..., None]
        hd = self.upscale(atlas, s, frames[0].key)
        use_model_mask = s.get("alpha", {}).get("source", "bicubic") == "model"
        mhd = self.up.upscale_any(matlas, s["model"], sc, int(s.get("esrganPasses", 1))).mean(2) if use_model_mask else None
        for (px, py), f in zip(pos, frames):
            h, w = f.idx.shape
            y0, x0 = (py + pad) * sc, (px + pad) * sc
            self.finish(f, hd[y0:y0 + h * sc, x0:x0 + w * sc], s,
                        mhd[y0:y0 + h * sc, x0:x0 + w * sc] if mhd is not None else None)

    # ------------------------------------------------------------------ driver

    def run(self) -> None:
        t0 = time.time()
        jobs = self.cfg["jobs"]
        for n, job in enumerate(jobs, 1):
            s = job["settings"]
            t = time.time()
            frames = [Frame(fs) for fs in job["frames"]]
            ctx = s.get("context", "none")
            {"none": self.run_single, "wrap": self.run_wrap, "terrain": self.run_terrain, "atlas": self.run_atlas}[ctx](frames, s)
            res = [self.write(f, s) for f in frames]
            for r in res:
                self.results.write(json.dumps(r) + "\n")
            self.results.flush()
            if self.review_dir:
                review.contact_sheet(self.review_dir, job, frames, self.scale)
            self.log(f"  [{n}/{len(jobs)}] {job['id']}: {len(frames)} frame(s), {method_name(s)} ({time.time() - t:.1f}s)")
        if self.review_dir and self.seams:
            os.makedirs(os.path.join(self.review_dir, "terrain"), exist_ok=True)
            with open(os.path.join(self.review_dir, "terrain", "seams.json"), "w") as fp:
                json.dump(self.seams, fp, indent=1)
        if self.review_dir and self.cfg.get("testMap"):
            review.test_map(self.review_dir, self.pack, self.cfg["testMap"], self.scale)
        self.log(f"raster: {len(jobs)} job(s) in {time.time() - t0:.1f}s")


def seam_metrics(rgb: np.ndarray) -> dict:
    """Wrap-around continuity of a tile: mean |colour step| across the wrap edge (last -> first column/row) versus
    the 95th percentile of the steps between interior neighbour columns/rows. A seamless tile's wrap step is no
    larger than its interior steps ("ok"); flat tiles get a floor of 2/255."""
    cols = [float(np.abs(rgb[:, i] - rgb[:, i + 1]).mean()) for i in range(rgb.shape[1] - 1)]
    rows = [float(np.abs(rgb[i] - rgb[i + 1]).mean()) for i in range(rgb.shape[0] - 1)]
    sx = float(np.abs(rgb[:, -1] - rgb[:, 0]).mean())
    sy = float(np.abs(rgb[-1] - rgb[0]).mean())
    px, py = float(np.percentile(cols, 95)), float(np.percentile(rows, 95))
    floor = 2 / 255
    return {"seamX": round(sx, 4), "seamY": round(sy, 4), "p95X": round(px, 4), "p95Y": round(py, 4),
            "ok": bool(sx <= max(px, floor) and sy <= max(py, floor))}


def main() -> None:
    if len(sys.argv) != 2:
        print(__doc__)
        sys.exit(1)
    cfg = json.load(open(sys.argv[1], encoding="utf-8"))
    Builder(cfg).run()


if __name__ == "__main__":
    main()
