"""Diffusion detail pass (raster pipeline step 2b): SD 1.5 img2img + ControlNet Tile over an already upscaled image.

The ESRGAN result is the img2img input *and* the ControlNet Tile condition, so composition, outlines and colours
stay where they are while the model paints texture at moderate denoise. Large images are processed in overlapping
tiles (Ultimate-SD-Upscale style) and feather-blended; tileable textures are processed as one periodic canvas with
circular convolutions and per-step latent synchronisation, so the result tiles exactly.

Models (diffusers format) are downloaded on first use into $HF_HOME (<cache>/models/hf); see models.json "diffusion".
"""
from __future__ import annotations

import os
import numpy as np
from PIL import Image

_PIPES: dict = {}


def _load(base: str, controlnet: str, device: str):
    key = (base, controlnet)
    if key in _PIPES:
        return _PIPES[key]
    import torch
    from diffusers import ControlNetModel, StableDiffusionControlNetImg2ImgPipeline, DPMSolverMultistepScheduler
    from diffusers.utils import logging as dlog
    dlog.set_verbosity_error()
    dtype = torch.float16 if device == "cuda" else torch.float32
    variant = "fp16" if device == "cuda" else None
    cn = _from_pretrained(ControlNetModel, controlnet, dtype, variant)
    pipe = _from_pretrained(StableDiffusionControlNetImg2ImgPipeline, base, dtype, variant, controlnet=cn,
                            safety_checker=None, requires_safety_checker=False)
    pipe.scheduler = DPMSolverMultistepScheduler.from_config(
        pipe.scheduler.config, algorithm_type="dpmsolver++", solver_order=2, use_karras_sigmas=True, final_sigmas_type="zero")
    pipe.set_progress_bar_config(disable=True)
    pipe.to(device)
    _PIPES.clear()
    _PIPES[key] = pipe
    return pipe


def _from_pretrained(cls, repo: str, dtype, variant, **kw):
    # prefer the fp16 safetensors variant; some repos (ControlNet 1.1 tile) only ship full-precision weights
    try:
        return cls.from_pretrained(repo, torch_dtype=dtype, variant=variant, **kw)
    except (OSError, ValueError):
        if variant is None:
            raise
        return cls.from_pretrained(repo, torch_dtype=dtype, **kw)


def _set_circular(pipe, on: bool) -> None:
    import torch
    for model in (pipe.unet, pipe.vae, pipe.controlnet):
        for m in model.modules():
            if isinstance(m, torch.nn.Conv2d):
                m.padding_mode = "circular" if on else "zeros"


class Diffuser:
    def __init__(self, models: dict, device: str | None = None):
        import torch
        self.models = models
        self.device = device or ("cuda" if torch.cuda.is_available() else "cpu")

    def _pipe(self, d: dict):
        spec = self.models[d.get("model", "dreamshaper8")]
        return _load(spec["repo"], self.models[d.get("controlnet", "tile")]["repo"], self.device)

    def _run(self, pipe, img: np.ndarray, d: dict, seed: int, callback=None) -> np.ndarray:
        import torch
        h, w = img.shape[:2]
        pil = Image.fromarray((np.clip(img, 0, 1) * 255 + 0.5).astype(np.uint8))
        g = torch.Generator(device="cpu").manual_seed(int(seed))
        kw = {}
        if callback is not None:
            kw = {"callback_on_step_end": callback, "callback_on_step_end_tensor_inputs": ["latents"]}
        out = pipe(prompt=d.get("prompt", ""), negative_prompt=d.get("negative", ""), image=pil, control_image=pil,
                   strength=float(d.get("strength", 0.4)), num_inference_steps=int(d.get("steps", 30)),
                   guidance_scale=float(d.get("cfg", 6.0)),
                   controlnet_conditioning_scale=float(d.get("controlScale", 1.0)),
                   guess_mode=False, width=w, height=h, generator=g, output_type="np", **kw).images[0]
        return out.astype(np.float32)

    def refine(self, img: np.ndarray, d: dict, seed_key: str = "") -> np.ndarray:
        """Tiled img2img over an RGB float image (any size; padded to multiples of 8 internally)."""
        pipe = self._pipe(d)
        _set_circular(pipe, False)
        tile, ov = int(d.get("tile", 768)), int(d.get("overlap", 128))
        H, W = img.shape[:2]
        ph, pw = (-H) % 8, (-W) % 8
        src = np.pad(img, ((0, ph), (0, pw), (0, 0)), mode="reflect" if min(H, W) > 8 else "edge")
        H2, W2 = src.shape[:2]
        th, tw = min(tile, H2), min(tile, W2)
        ys = _starts(H2, th, ov)
        xs = _starts(W2, tw, ov)
        acc = np.zeros_like(src)
        wsum = np.zeros(src.shape[:2] + (1,), np.float32)
        base = int(d.get("seed", 1234)) + _hash(seed_key)
        for iy, y in enumerate(ys):
            for ix, x in enumerate(xs):
                out = self._run(pipe, src[y:y + th, x:x + tw], d, base + 1000 * iy + ix)
                wt = _feather(th, tw, ov, y > 0, y + th < H2, x > 0, x + tw < W2)[..., None]
                acc[y:y + th, x:x + tw] += out * wt
                wsum[y:y + th, x:x + tw] += wt
        return (acc / np.maximum(wsum, 1e-6))[:H, :W]

    def refine_periodic(self, mosaic: np.ndarray, period: tuple[int, int], d: dict, seed_key: str = "") -> np.ndarray:
        """img2img over a canvas made of identical cells (period h, w in pixels, multiples of 8): circular convs on
        the whole canvas + copying the centre latent cell to all cells after every step make the result exactly
        periodic."""
        import torch
        pipe = self._pipe(d)
        ph, pw = period
        assert ph % 8 == 0 and pw % 8 == 0 and mosaic.shape[0] % ph == 0 and mosaic.shape[1] % pw == 0
        lh, lw = ph // 8, pw // 8

        def sync(p, i, t, kw):
            # copy the centre cell everywhere (averaging the cells would also average their independent noise down
            # by sqrt(cells) and the sampler would then paint a blurred result)
            lat = kw["latents"]
            b, c, LH, LW = lat.shape
            ny, nx = LH // lh, LW // lw
            cy, cx = ny // 2, nx // 2
            cell = lat[:, :, cy * lh:(cy + 1) * lh, cx * lw:(cx + 1) * lw]
            kw["latents"] = cell.repeat(1, 1, ny, nx).contiguous()
            return kw

        _set_circular(pipe, True)
        try:
            out = self._run(pipe, mosaic, d, int(d.get("seed", 1234)) + _hash(seed_key), sync)
        finally:
            _set_circular(pipe, False)
        return out


def _starts(n: int, t: int, ov: int) -> list[int]:
    if n <= t:
        return [0]
    k = int(np.ceil((n - ov) / (t - ov)))
    return [round(i * (n - t) / (k - 1)) for i in range(k)]


def _feather(h: int, w: int, ov: int, top: bool, bottom: bool, left: bool, right: bool) -> np.ndarray:
    def ramp(n, a, b):
        r = np.ones(n, np.float32)
        f = np.linspace(0.02, 1, ov, dtype=np.float32) if ov > 0 else None
        if a and f is not None:
            r[:ov] = np.minimum(r[:ov], f)
        if b and f is not None:
            r[-ov:] = np.minimum(r[-ov:], f[::-1])
        return r
    return np.outer(ramp(h, top, bottom), ramp(w, left, right))


def _hash(s: str) -> int:
    h = 2166136261
    for ch in s.encode():
        h = ((h ^ ch) * 16777619) & 0xFFFFFFFF
    return h % 100000
