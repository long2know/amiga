"""Image operations for the raster HD pipeline (de-dither, ESRGAN upscaling, alpha, tiling, remap layers).

Images are numpy arrays: indexed (H, W) int16 with -1 = transparent (index 32 in the game data), RGB float32
(H, W, 3) in 0..1, alpha float32 (H, W) in 0..1.
"""
from __future__ import annotations

import hashlib
import json
import os
import urllib.request
from dataclasses import dataclass

import numpy as np
from PIL import Image

TRANSPARENT = 32


# ----------------------------------------------------------------------------------------------- I/O

def read_indexed(path: str) -> tuple[np.ndarray, np.ndarray]:
    """Reads an indexed PNG written by the C# side. Returns (idx with -1 = transparent, palette float (N,3))."""
    im = Image.open(path)
    if im.mode != "P":
        raise ValueError(f"{path}: expected an indexed PNG, got {im.mode}")
    idx = np.array(im, dtype=np.int16)
    pal = np.array(im.getpalette(), dtype=np.float32).reshape(-1, 3)[: max(33, idx.max() + 1)] / 255.0
    idx[idx == TRANSPARENT] = -1
    return idx, pal


def to_rgb(idx: np.ndarray, pal: np.ndarray) -> np.ndarray:
    return pal[np.clip(idx, 0, None)].astype(np.float32)


def save_rgba(path: str, rgb: np.ndarray, alpha: np.ndarray | None) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    rgb8 = np.clip(np.rint(rgb * 255), 0, 255).astype(np.uint8)
    if alpha is None:
        alpha = np.ones(rgb.shape[:2], np.float32)
    a8 = np.clip(np.rint(alpha * 255), 0, 255).astype(np.uint8)
    rgb8[a8 == 0] = 0
    Image.fromarray(np.dstack([rgb8, a8]), "RGBA").save(path, optimize=False, compress_level=6)


def save_grey(path: str, g: np.ndarray) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    Image.fromarray(g.astype(np.uint8), "L").save(path)


# ----------------------------------------------------------------------------------------------- helpers

def box_sum(a: np.ndarray, r: int) -> np.ndarray:
    """Sum over a (2r+1)^2 window (zero padded)."""
    p = np.pad(a.astype(np.float32), r)
    c = p.cumsum(0).cumsum(1)
    c = np.pad(c, ((1, 0), (1, 0)))
    k = 2 * r + 1
    return c[k:, k:] - c[:-k, k:] - c[k:, :-k] + c[:-k, :-k]


def nearest(a: np.ndarray, s: int) -> np.ndarray:
    return np.repeat(np.repeat(a, s, 0), s, 1)


def area_down(a: np.ndarray, s: int) -> np.ndarray:
    h, w = a.shape[0] // s, a.shape[1] // s
    return a[: h * s, : w * s].reshape(h, s, w, s, *a.shape[2:]).mean((1, 3))


def resize(a: np.ndarray, w: int, h: int, method=Image.BICUBIC) -> np.ndarray:
    """Float image resize through PIL (per channel, mode F)."""
    if a.ndim == 2:
        return np.array(Image.fromarray(a.astype(np.float32), "F").resize((w, h), method), np.float32)
    return np.dstack([resize(a[..., c], w, h, method) for c in range(a.shape[2])])


def smoothstep(lo: float, hi: float, x: np.ndarray) -> np.ndarray:
    t = np.clip((x - lo) / max(hi - lo, 1e-6), 0, 1)
    return t * t * (3 - 2 * t)


def bleed(rgb: np.ndarray, mask: np.ndarray, iterations: int = 64) -> np.ndarray:
    """Fills transparent pixels with the average of nearby opaque colours so upscalers see no false edges."""
    out = rgb.copy()
    known = mask.astype(bool).copy()
    if known.all():
        return out
    if not known.any():
        return out
    for _ in range(iterations):
        if known.all():
            break
        k = known.astype(np.float32)
        s = np.dstack([box_sum(out[..., c] * k, 1) for c in range(3)])
        n = box_sum(k, 1)
        grow = (~known) & (n > 0)
        out[grow] = s[grow] / n[grow, None]
        known |= grow
    out[~known] = rgb[mask.astype(bool)].mean(0)
    return out


# ----------------------------------------------------------------------------------------------- de-dither

@dataclass
class DeditherOptions:
    enabled: bool = True
    # Maximum RGB distance (0..1, Euclidean / sqrt(3)) between the two colours of a dither pair; larger contrasts
    # are treated as intentional texture.
    max_pair_distance: float = 0.30
    # Analysis window radius (window = (2r+1)^2 pixels).
    radius: int = 2
    # Fraction of the window that must repeat with period 2 or 4 both horizontally and vertically.
    periodicity: float = 0.92
    # Minimum pixels of the minority colour in the window (rejects flat areas with a stray pixel).
    min_minority: int = 2
    # Second pass with a 3x3 window that only accepts perfect 50 % checkerboards (catches dithered edges between
    # three colours, e.g. cloud borders, that the larger window rejects).
    small_checker: bool = True
    # 0..1 blend between original and smoothed colour on detected pixels.
    strength: float = 1.0

    @staticmethod
    def from_json(d: dict | None) -> "DeditherOptions":
        o = DeditherOptions()
        if d is None or d.get("enabled") is False:
            o.enabled = False
            return o
        for k, v in d.items():
            if hasattr(o, k):
                setattr(o, k, v)
        return o


def _shift(a: np.ndarray, dy: int, dx: int, fill) -> np.ndarray:
    """out[y, x] = a[y + dy, x + dx] (fill outside)."""
    h, w = a.shape
    out = np.full_like(a, fill)
    ys, yd = (slice(dy, h), slice(0, h - dy)) if dy >= 0 else (slice(0, h + dy), slice(-dy, h))
    xs, xd = (slice(dx, w), slice(0, w - dx)) if dx >= 0 else (slice(0, w + dx), slice(-dx, w))
    out[yd, xd] = a[ys, xs]
    return out


def dither_mask(idx: np.ndarray, pal: np.ndarray, o: DeditherOptions) -> np.ndarray:
    m = _dither_mask(idx, pal, o.radius, o.periodicity, o.min_minority, o.max_pair_distance, (2, 4))
    if o.small_checker:
        m |= _dither_mask(idx, pal, 1, 1.0, 4, o.max_pair_distance, (2,))
    return m


def _dither_mask(idx: np.ndarray, pal: np.ndarray, r: int, periodicity: float, min_minority: int,
                 max_pair_distance: float, periods: tuple[int, ...]) -> np.ndarray:
    """Pixels inside regular two-colour dither patterns (50 % checkerboards and 2x2/4x4 ordered/Bayer patterns).

    A (2r+1)^2 window qualifies when it holds exactly two (opaque) colours whose RGB distance is at most
    max_pair_distance, the minority colour occurs at least min_minority times, and the window repeats with period
    2 or 4 both horizontally and vertically (fraction >= periodicity). Irregular speckle texture fails the
    periodicity test and is kept. Every pixel of a qualifying window is marked."""
    h, w = idx.shape
    k = (2 * r + 1) ** 2
    if h < 2 * r + 1 or w < 2 * r + 1:
        return np.zeros((h, w), bool)
    big = np.int16(999)
    a = np.where(idx < 0, big, idx)
    offs = [(dy, dx) for dy in range(-r, r + 1) for dx in range(-r, r + 1)]
    mn = np.full(a.shape, big, np.int16)
    mx = np.full(a.shape, -1, np.int16)
    for dy, dx in offs:
        s = _shift(a, dy, dx, big)
        mn = np.minimum(mn, s)
        mx = np.maximum(mx, np.where(s == big, -1, s))
    two = (mx >= 0) & (mn != mx) & (mx != big)
    ok = np.ones(a.shape, bool)
    cnt_mx = np.zeros(a.shape, np.int16)
    for dy, dx in offs:
        s = _shift(a, dy, dx, big)
        ok &= (s == mn) | (s == mx)
        cnt_mx += (s == mx)
    two &= ok
    minority = np.minimum(cnt_mx, k - cnt_mx)
    two &= minority >= min_minority
    d = np.sqrt(((pal[np.clip(mn, 0, len(pal) - 1)] - pal[np.clip(mx, 0, len(pal) - 1)]) ** 2).sum(-1) / 3.0)
    two &= d <= max_pair_distance

    def periodic(dy, dx):
        eq = (a == _shift(a, dy, dx, big)).astype(np.float32)
        # window of positions whose partner is also inside the window
        return box_sum(eq, r) / k

    ph = np.max([periodic(0, p) for p in periods], axis=0)
    pv = np.max([periodic(p, 0) for p in periods], axis=0)
    # cheap prefilter (window edges lose comparisons, hence the slack); exact test below
    centre = two & (ph >= periodicity - 0.5) & (pv >= periodicity - 0.5)
    # exact test on the window interior
    if centre.any():
        ys, xs = np.nonzero(centre)
        keep = np.zeros(len(ys), bool)
        for i, (y, x) in enumerate(zip(ys, xs)):
            win = a[max(0, y - r):y + r + 1, max(0, x - r):x + r + 1]
            best_h = max(_agree(win, 0, p) for p in periods)
            best_v = max(_agree(win, p, 0) for p in periods)
            keep[i] = best_h >= periodicity and best_v >= periodicity
        centre[:] = False
        centre[ys[keep], xs[keep]] = True
    mask = box_sum(centre.astype(np.float32), r) > 0
    return mask & (idx >= 0)


def _agree(win: np.ndarray, dy: int, dx: int) -> float:
    hh, ww = win.shape
    if dy >= hh or dx >= ww:
        return 1.0
    a = win[: hh - dy, : ww - dx]
    b = win[dy:, dx:]
    return float((a == b).mean())


def dedither(idx: np.ndarray, pal: np.ndarray, o: DeditherOptions) -> tuple[np.ndarray, np.ndarray]:
    """Returns (rgb, detected mask). Detected pixels get a weighted average of detected neighbours with the
    separable kernel [1 2 2 2 1]/8, which exactly averages any pattern of period 2 or 4; other pixels are untouched
    (real texture survives)."""
    rgb = to_rgb(idx, pal)
    if not o.enabled:
        return rgb, np.zeros(idx.shape, bool)
    m = dither_mask(idx, pal, o)
    if not m.any():
        return rgb, m
    k = np.array([1, 2, 2, 2, 1], np.float32)
    mf = m.astype(np.float32)

    def blur(x):
        p = np.pad(x, 2, mode="constant")
        x = sum(p[:, i:i + x.shape[1]] * k[i] for i in range(5))
        x = sum(x[i:i + p.shape[0] - 4] * k[i] for i in range(5))
        return x

    wsum = blur(mf)
    out = rgb.copy()
    for c in range(3):
        s = blur(rgb[..., c] * mf)
        v = np.where(wsum > 0, s / np.maximum(wsum, 1e-6), rgb[..., c])
        out[..., c] = np.where(m, rgb[..., c] + o.strength * (v - rgb[..., c]), rgb[..., c])
    return out, m


# ----------------------------------------------------------------------------------------------- crisp scaler

def scale2x(a: np.ndarray) -> np.ndarray:
    """Scale2x / EPX on any per-pixel comparable array (H, W) (indices) — edge-preserving 2x."""
    p = np.pad(a, 1, mode="edge")
    B, D, E, F, H = p[:-2, 1:-1], p[1:-1, :-2], p[1:-1, 1:-1], p[1:-1, 2:], p[2:, 1:-1]
    e0 = np.where((D == B) & (B != F) & (D != H), D, E)
    e1 = np.where((B == F) & (B != D) & (F != H), F, E)
    e2 = np.where((D == H) & (D != B) & (H != F), D, E)
    e3 = np.where((H == F) & (D != H) & (B != F), F, E)
    out = np.empty((a.shape[0] * 2, a.shape[1] * 2), a.dtype)
    out[0::2, 0::2], out[0::2, 1::2], out[1::2, 0::2], out[1::2, 1::2] = e0, e1, e2, e3
    return out


def scale4x_idx(idx: np.ndarray) -> np.ndarray:
    return scale2x(scale2x(idx))


# ----------------------------------------------------------------------------------------------- models

class Upscaler:
    """Loads ESRGAN-family models with spandrel and runs them on the GPU (fp16 when supported)."""

    def __init__(self, models_json: str, models_dir: str, log=print):
        import torch  # noqa: deferred so that --help works without torch
        self.torch = torch
        self.cfg = json.load(open(models_json))
        self.dir = models_dir
        self.log = log
        self.cache: dict[str, object] = {}
        self.device = "cuda" if torch.cuda.is_available() else "cpu"
        self.tile = 384
        if self.device == "cpu":
            log("warning: CUDA not available, upscaling on the CPU (slow)")

    def path(self, name: str) -> str:
        m = self.cfg[name]
        p = os.path.join(self.dir, m["file"])
        if not os.path.exists(p):
            os.makedirs(self.dir, exist_ok=True)
            self.log(f"downloading model {name} ({m['licence']}) from {m['url']}")
            tmp = p + ".part"
            urllib.request.urlretrieve(m["url"], tmp)
            if m.get("sha256"):
                h = hashlib.sha256(open(tmp, "rb").read()).hexdigest()
                if h != m["sha256"]:
                    os.remove(tmp)
                    raise RuntimeError(f"{name}: sha256 mismatch ({h})")
            os.replace(tmp, p)
        return p

    def model(self, name: str):
        if name not in self.cache:
            from spandrel import ModelLoader
            d = ModelLoader().load_from_file(self.path(name))
            if d.scale != 4:
                raise RuntimeError(f"{name}: expected a 4x model, got {d.scale}x")
            d = d.to(self.device).eval()
            half = self.device == "cuda" and d.supports_half
            if half:
                d = d.half()
            self.cache[name] = (d, half)
        return self.cache[name]

    def release(self) -> None:
        """Frees cached GPU blocks (before the diffusion models are loaded next to the ESRGAN ones)."""
        if self.device == "cuda":
            self.torch.cuda.empty_cache()

    def upscale(self, rgb: np.ndarray, name: str, tile: int | None = None, overlap: int = 24) -> np.ndarray:
        """4x upscale of an RGB float image. Large inputs are processed in overlapping tiles. On CUDA out-of-memory
        (the GPU may be shared) the tile size is halved down to 64 px, then the model falls back to the CPU."""
        torch = self.torch
        while True:
            t = tile or self.tile
            try:
                return self._upscale(rgb, name, t, overlap)
            except RuntimeError as e:  # torch.OutOfMemoryError / AcceleratorError("CUDA error: out of memory")
                if self.device != "cuda" or "out of memory" not in str(e):
                    raise
                torch.cuda.empty_cache()
                if t > 64:
                    self.tile = max(64, t // 2)
                    self.log(f"warning: CUDA out of memory, tile size {self.tile}")
                else:
                    self.log("warning: CUDA out of memory at the smallest tile size, continuing on the CPU")
                    self.device = "cpu"
                    self.cache.clear()
                    self.tile = 384
                tile = None

    def _upscale(self, rgb: np.ndarray, name: str, tile: int, overlap: int) -> np.ndarray:
        torch = self.torch
        d, half = self.model(name)
        h, w, _ = rgb.shape
        out = np.zeros((h * 4, w * 4, 3), np.float32)
        weight = np.zeros((h * 4, w * 4, 1), np.float32)
        step = tile - overlap
        ys = list(range(0, max(h - overlap, 1), step)) if h > tile else [0]
        xs = list(range(0, max(w - overlap, 1), step)) if w > tile else [0]
        for y0 in ys:
            for x0 in xs:
                y1, x1 = min(y0 + tile, h), min(x0 + tile, w)
                y0b, x0b = max(0, y1 - tile), max(0, x1 - tile)
                patch = rgb[y0b:y1, x0b:x1]
                t = torch.from_numpy(np.ascontiguousarray(patch.transpose(2, 0, 1)))[None].to(self.device)
                t = t.half() if half else t.float()
                with torch.inference_mode():
                    r = d(t).float().clamp(0, 1)[0].cpu().numpy().transpose(1, 2, 0)
                # feathered blending weights so tile borders do not show
                ph, pw = r.shape[:2]
                wy = np.minimum(np.arange(ph) + 1, np.arange(ph)[::-1] + 1).astype(np.float32)
                wx = np.minimum(np.arange(pw) + 1, np.arange(pw)[::-1] + 1).astype(np.float32)
                wgt = np.minimum.outer(np.minimum(wy, overlap * 4), np.minimum(wx, overlap * 4))[..., None]
                out[y0b * 4:y1 * 4, x0b * 4:x1 * 4] += r * wgt
                weight[y0b * 4:y1 * 4, x0b * 4:x1 * 4] += wgt
        return out / np.maximum(weight, 1e-6)

    def upscale_any(self, rgb: np.ndarray, name: str, scale: int, max_passes: int = 1) -> np.ndarray:
        """Upscale to an arbitrary integer scale: up to `max_passes` 4x passes, then Lanczos resampling to the target
        (scale 8: one 4x pass + Lanczos 2x; a second ESRGAN pass would only re-sharpen its own output, and the
        diffusion pass adds the real detail at the target resolution)."""
        h, w = rgb.shape[:2]
        if name == "none":
            return resize(rgb, w * scale, h * scale, Image.BICUBIC)
        cur, s = rgb, 1
        passes = 0
        while s < scale and passes < max(1, max_passes):
            passes += 1
            cur = self.upscale(cur, name)
            s *= 4
        if s != scale:
            cur = resize(cur, w * scale, h * scale, Image.LANCZOS)
        return np.clip(cur, 0, 1)


# ----------------------------------------------------------------------------------------------- post

def color_fix(hd: np.ndarray, src: np.ndarray, scale: int, strength: float) -> np.ndarray:
    """Pulls the HD image's low frequencies back to the source colours (ESRGAN tends to shift hue/brightness)."""
    if strength <= 0:
        return hd
    h, w = src.shape[:2]
    diff = src - area_down(hd, scale)
    up = resize(diff, w * scale, h * scale, Image.BILINEAR)
    return np.clip(hd + strength * up, 0, 1)


def hd_alpha(mask: np.ndarray, scale: int, mode: str, mask_hd_model: np.ndarray | None,
             lo: float, hi: float, feather_keep: float = 0.0, blur: int = 0) -> np.ndarray:
    """HD alpha from the original 1-bit mask.

    nearest: exact pixel boxes. feather: local mask coverage (for dithered overlay edges). vector: the given
    mask_hd_model is an anti-aliased edge-aware silhouette (vector_base) used as-is. smooth: bicubic (or model-upscaled, if given) mask through smoothstep(lo, hi),
    then clamped so that boxes of pixels whose 3x3 neighbourhood is entirely opaque/transparent keep alpha 1/0 —
    edges get anti-aliased, registration stays exact."""
    m = mask.astype(np.float32)
    if mode == "nearest":
        return nearest(m, scale)
    h, w = m.shape
    if mode == "feather":
        # stippled (dithered) mask edges become a soft gradient: local mask coverage, blurred at HD (two box passes
        # of ~1.5 source pixels), lo/hi remap the coverage range to 0..1; zero where the 5x5 source neighbourhood
        # has no opaque pixel
        r = max(1, int(round(scale * 0.75)))
        cov = nearest(m, scale)
        for _ in range(2):
            cov = box_sum(cov, r) / float((2 * r + 1) ** 2)
        a = smoothstep(lo, hi, cov)
        a = np.maximum(a, nearest(m, scale) * float(feather_keep))
        a[nearest((box_sum(m, 2) <= 0).astype(np.float32), scale) > 0] = 0.0
        return a
    else:
        up = mask_hd_model if mask_hd_model is not None else resize(m, w * scale, h * scale, Image.BICUBIC)
        a = up if mode == "vector" else smoothstep(lo, hi, up)
        if blur > 0:
            a = box_sum(a, blur) / float((2 * blur + 1) ** 2)
    n = box_sum(m, 1)
    full = nearest((n >= 9).astype(np.float32), scale) > 0
    empty = nearest((n <= 0).astype(np.float32), scale) > 0
    a[full] = 1.0
    a[empty] = 0.0
    return a


def foliage_mask(idx: np.ndarray, pal: np.ndarray) -> np.ndarray:
    """Opaque pixels whose palette colour is green (leaves, grass)."""
    rgb = to_rgb(idx, pal)
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    return (idx >= 0) & (g > r * 1.05) & (g > b * 1.05)


def border_scallop(alpha: np.ndarray, idx: np.ndarray, pal: np.ndarray, scale: int, depth: float = 1.5,
                   period: float = 3.0, seed: int = 0) -> np.ndarray:
    """Foliage cut off by the frame box (the original frames clip trees and canopies with straight lines) gets an
    organic edge: along each frame border where the source border pixel is foliage, alpha falls off over a profile
    of leaf-like semicircular bumps (radius ~period/2 source px, cut depth 0.1..`depth` source px). Only the outer
    `depth` source px at the frame border change; walls and other non-green content keep their straight edges."""
    h, w = idx.shape
    H, W = h * scale, w * scale
    fol = foliage_mask(idx, pal)
    rng = np.random.default_rng(seed)
    out = alpha.copy()

    def profile(n_src: int) -> np.ndarray:
        # cut depth along a border of n_src source px, sampled per HD px: bumps of jittered width
        s = (np.arange(n_src * scale) + 0.5) / scale
        d = np.empty_like(s)
        pos = -rng.uniform(0, period)
        while pos < n_src:
            wdt = period * rng.uniform(0.7, 1.3)
            sel = (s >= pos) & (s < pos + wdt)
            u = (s[sel] - pos) / wdt * 2 - 1
            d[sel] = 0.1 + (depth - 0.1) * (1 - np.sqrt(np.clip(1 - u * u, 0, 1)))
            pos += wdt
        return d

    feather = 1.2 / scale  # source px
    t = (np.arange(max(H, W)) + 0.5) / scale  # distance of HD px centres from the border, source px
    for side in ("left", "right", "top", "bottom"):
        if side in ("left", "right"):
            on = fol[:, 0 if side == "left" else -1]
            if not on.any():
                continue
            d = profile(h)[:, None]                                    # (H, 1)
            dist = (t[:W] if side == "left" else t[:W][::-1])[None, :]  # (1, W)
            gate = np.repeat(on, scale)[:, None]
        else:
            on = fol[0 if side == "top" else -1, :]
            if not on.any():
                continue
            d = profile(w)[None, :]
            dist = (t[:H] if side == "top" else t[:H][::-1])[:, None]
            gate = np.repeat(on, scale)[None, :]
        # soften the gate along the border so the effect fades in and out over about 1 source px
        k = np.ones(scale + 1, np.float32) / (scale + 1)
        g = np.convolve(gate.ravel().astype(np.float32), k, mode="same").reshape(gate.shape)
        f = np.clip((dist - d) / feather + 0.5, 0, 1)
        f = np.where(dist < depth + 1, f, 1.0)
        out = out * (1 - g * (1 - f))
    return out


def outline_mask(idx: np.ndarray, pal: np.ndarray, dark: float = 0.3, contrast: float = 0.25) -> np.ndarray:
    """Dark outline pixels: luminance < dark and at least `contrast` darker than a 4-neighbour (transparency counts
    as white), i.e. the 1-px dark contours of sprites."""
    m = idx >= 0
    lum = np.where(m, to_rgb(idx, pal) @ np.array([0.3, 0.59, 0.11], np.float32), 1.0)
    p = np.pad(lum, 1, constant_values=1.0)
    mx = np.maximum.reduce([p[:-2, 1:-1], p[2:, 1:-1], p[1:-1, :-2], p[1:-1, 2:]])
    return m & (lum < dark) & (mx - lum > contrast)


def vector_base(idx: np.ndarray, pal: np.ndarray, scale: int, options: dict | None = None,
                lock: dict | None = None) -> tuple[np.ndarray, np.ndarray, np.ndarray | None]:
    """Depixelized (Kopf & Lischinski, tools/enhance/vector/depixelize.py) render of a sprite at HD.

    Returns (rgb, silhouette alpha, outline-lock coverage or None). Colours are the exact palette colours inside
    smooth region boundaries; the silhouette follows the same curves (anti-aliased, ~1 HD px), so it is an
    edge-aware upscale of the mask. Where the silhouette is partial the rgb is the colour of the region itself
    (straight alpha), never a colour from outside the sprite."""
    import sys
    vdir = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "vector")
    if vdir not in sys.path:
        sys.path.insert(0, vdir)
    import vectorize  # noqa: E402
    from depixelize import Depixelizer  # noqa: E402

    h, w = idx.shape
    opts = vectorize.parse_options(options or {})
    keys = [int(v) if v >= 0 else TRANSPARENT for v in idx.ravel()]
    dp = Depixelizer(keys, w, h, opts)
    cols = ["#%02x%02x%02x" % tuple(int(round(c * 255)) for c in pal[i][:3]) for i in range(TRANSPARENT)]
    img = np.asarray(vectorize.render(vectorize.build_svg(dp, w, h, cols), w * scale, h * scale)).astype(np.float32) / 255
    rgb, alpha = img[..., :3], img[..., 3]
    if (idx >= 0).all():
        alpha = np.ones_like(alpha)
    cover = None
    if lock is not None:
        om = outline_mask(idx, pal, float(lock.get("dark", 0.3)), float(lock.get("contrast", 0.25)))
        if om.any():
            okeys = [TRANSPARENT if v < 0 else (1 if o else 2) for v, o in zip(idx.ravel(), om.ravel())]
            odp = Depixelizer(okeys, w, h, opts)
            r = vectorize.render(vectorize.build_svg(odp, w, h, ["#000000", "#ffffff", "#000000"]), w * scale, h * scale)
            cover = np.asarray(r).astype(np.float32)[..., 0] / 255
    return rgb, alpha, cover


def remap_layer(idx: np.ndarray, scale: int, remappable: set[int], alpha_hd: np.ndarray | None) -> np.ndarray | None:
    """Contract remap layer: original palette index for remappable pixels, 255 elsewhere (nearest registration)."""
    sel = np.isin(idx, list(remappable)) & (idx >= 0)
    if not sel.any():
        return None
    g = np.where(sel, idx, 255).astype(np.uint8)
    g = nearest(g, scale)
    if alpha_hd is not None:
        g[alpha_hd <= 0] = 255
    return g


def checker_bg(h: int, w: int, cell: int = 8) -> np.ndarray:
    yy, xx = np.mgrid[0:h, 0:w]
    c = (((yy // cell) + (xx // cell)) % 2).astype(np.float32)
    v = 0.55 + 0.15 * c
    return np.dstack([v, v * 0.95, v * 1.05]).clip(0, 1)


def composite(rgb: np.ndarray, alpha: np.ndarray | None, bg: np.ndarray | None = None) -> np.ndarray:
    if alpha is None:
        return rgb
    if bg is None:
        bg = checker_bg(*rgb.shape[:2])
    return rgb * alpha[..., None] + bg * (1 - alpha[..., None])
