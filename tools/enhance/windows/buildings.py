"""Reviewed Windows colony buildings. Unlisted frames keep their Amiga art."""

from PIL import Image, ImageChops, ImageFilter

from . import common


# Only these lots gained legible architectural detail in the side-by-side
# review. In particular, the waterfront, empty lots and livestock overlays
# do not register interchangeably with the Amiga layers.
FRAMES = (0, 9, 12, 19, 20, 27, 37, 38)


def _finish(source, size):
    # Average the Windows stipple in premultiplied colour, never the silhouette.
    smooth = source.convert("RGBa").filter(ImageFilter.GaussianBlur(0.72)).convert("RGBA")
    # The reds and blues of glass and bunting need more local contrast
    # than the stippled earth tones. Recover chroma, not checkerboard luma.
    color = smooth.convert("RGB")
    color = Image.blend(color.convert("L").convert("RGB"), color, 1.30)
    # Stretch luminance to match the darker, warmer Amiga ramps.
    shade = color.convert("L").point(lambda y: max(0, 190 - y))
    shadows = Image.merge("RGB", (shade.point(lambda v: v * .72), shade, shade))
    rgb = ImageChops.subtract(color, shadows)
    # Use a fixed midtone so transparent margins cannot bias the contrast.
    rgb = rgb.point(lambda v: 125 + (v - 125) * 1.10)
    rgb.putalpha(source.getchannel("A"))
    hd = rgb.resize(size, Image.Resampling.BICUBIC)
    sharpen = ImageFilter.UnsharpMask(radius=size[0] / source.width, percent=88, threshold=3)
    return hd.convert("RGBa").filter(sharpen).convert("RGBA")


def select(res, pack):
    """Yield only reviewed replacements, anchored to the existing visible bounds."""
    for frame in FRAMES:
        sprite_id = 351 + frame
        if (b"SPRT", sprite_id) not in res or (b"CVPC", 201) not in res:
            continue
        source = common.sprite(res, sprite_id, 201, 40, 120)
        key = f"sheet:Building.ss/{frame}"
        old = common.original(pack, key)
        bounds = old.getbbox()
        if not bounds or not source.getbbox():
            continue
        # Windows cells have different top padding and pixel aspect ratio.
        # Keep the pack's footprint and baseline, not the Windows cell margins.
        x, y, right, bottom = bounds
        image = Image.new("RGBA", old.size)
        image.paste(_finish(source.crop(source.getbbox()), (right - x, bottom - y)), (x, y))
        yield key, image
