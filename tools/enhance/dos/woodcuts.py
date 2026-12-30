"""Transfer DOS woodcut colours onto matched Enhanced prints; never write the pack."""

import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

if __package__:
    from . import compare
else:
    import compare


def aligned(source, print_image):
    # The 115-row DOS prints contain two extra rows, not a stretched composition.
    if source.width != 192 or source.height not in (113, 115):
        return None
    target = np.asarray(print_image.convert("L").resize((192, 113)), dtype=float)
    candidates = []
    for top in range(source.height - 112):
        crop = source.crop((0, top, 192, top + 113))
        gray = np.asarray(crop.convert("L"), dtype=float)
        if gray.std() and target.std():
            score = np.corrcoef(target.ravel(), gray.ravel())[0, 1]
            candidates.append((score, crop))
    if candidates:
        score, crop = max(candidates, key=lambda pair: pair[0])
        if score >= 0.87:
            return crop
    return None


def colourise(source, print_image, number=None):
    pixels = np.asarray(source, dtype=np.float32)
    luma = pixels[:, :, :3] @ np.array([0.299, 0.587, 0.114], dtype=np.float32)
    chroma = pixels[:, :, :3] - luma[:, :, None]

    # Average palette noise without mixing colours across strong edges.
    smooth = np.zeros_like(chroma)
    weights = np.zeros_like(luma)
    for dy in range(-2, 3):
        for dx in range(-2, 3):
            dest = np.s_[max(-dy, 0):source.height - max(dy, 0),
                         max(-dx, 0):source.width - max(dx, 0)]
            src = np.s_[max(dy, 0):source.height - max(-dy, 0),
                        max(dx, 0):source.width - max(-dx, 0)]
            distance = (dx * dx + dy * dy) / 2.5
            weight = np.exp(-distance - ((luma[src] - luma[dest]) / 42) ** 2)
            weight *= pixels[src][:, :, 3] / 255
            smooth[dest] += chroma[src] * weight[:, :, None]
            weights[dest] += weight
    smooth /= np.maximum(weights[:, :, None], 1e-6)

    # Preserve the Enhanced engraving's luma; reduce saturation rather than
    # clipping individual channels at the darkest and lightest strokes.
    y = np.asarray(print_image.convert("L"), dtype=np.float32)
    if number == 8:
        # Lift midtones by up to eight levels without moving black or white.
        level = y / 255
        y = y + 32 * level * (1 - level)
    tint = np.stack([
        np.asarray(Image.fromarray(channel).resize(print_image.size, Image.Resampling.BICUBIC))
        for channel in smooth.transpose(2, 0, 1)
    ], axis=2)
    strength = np.minimum(1, y / np.maximum(1e-6, -tint.min(axis=2)))
    strength = np.minimum(strength, (255 - y) / np.maximum(1e-6, tint.max(axis=2)))
    if number == 12:
        # Feather above the horizon to exclude the similarly purple rooftop.
        row = np.arange(print_image.height, dtype=np.float32)[:, None] / print_image.height
        purple = tint[:, :, 2] - np.maximum(tint[:, :, 0], tint[:, :, 1])
        sky = np.clip((0.48 - row) / 0.09, 0, 1) * np.clip((purple - 15) / 35, 0, 1)
        strength *= 1 - 0.15 * sky
    rgb = np.rint(y[:, :, None] + strength[:, :, None] * tint)
    result = Image.fromarray(rgb.astype(np.uint8))
    result.putalpha(print_image.getchannel("A"))
    return result


def select(dos, pack):
    entries = json.loads((pack / "manifest.json").read_text())["entries"]
    for number in range(1, 14):
        name = f"WdCut{number:02}"
        key = f"sheet:{name}.ss/0"
        if key not in entries or not (dos / f"{name.upper()}.SS").is_file():
            continue
        path = pack / entries[key]["file"]
        if not path.is_file():
            continue
        with Image.open(path) as image:
            original = image.convert("RGBA")
        source = next(compare.sprites(name, dos), None)
        if source is not None:
            crop = aligned(source, original)
            if crop is not None:
                yield key, colourise(crop, original, number)


def preview():
    size = (384, 226)
    canvas = Image.new("RGB", (816, 64 + 13 * 264), "#121b27")
    draw = ImageDraw.Draw(canvas)
    title = ImageFont.truetype("DejaVuSans-Bold.ttf", 19)
    label = ImageFont.truetype("DejaVuSans.ttf", 16)
    draw.text((16, 14), "Enhanced   /   Original", font=title, fill="#f3c57a")
    draw.text((416, 14), "Enhanced   /   DOS colour", font=title, fill="#85ddcf")
    y = 54
    for key, image in select(compare.DOS, compare.PACK):
        name = key.split(":")[1].split(".")[0]
        draw.text((16, y), name.upper(), font=label, fill="#d1dce8")
        for x, tile in [(16, compare.enhanced(name)), (416, image)]:
            canvas.paste(tile.resize(size, Image.Resampling.LANCZOS), (x, y + 24))
        y += 264
    output = Path("artifacts/enhanced/dos-woodcuts.png")
    output.parent.mkdir(parents=True, exist_ok=True)
    canvas.crop((0, 0, canvas.width, y)).save(output)


if __name__ == "__main__":
    preview()
