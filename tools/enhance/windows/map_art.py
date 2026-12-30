"""Reviewed CVPC 201 map icons. Keep terrain, goods, flags and unlisted units."""

import json

import numpy as np
from PIL import Image

from . import common
from raster.rasterlib import scale2x


# Each row: orange top rule, vertical rules, zero-based Icons.ss frames.
# NamesENG @UNIT stores frame + 1. The nation/order box is drawn separately;
# the red and blue regular/continental uniforms are part of the figures.
ROWS = (
    (96, (662, 695, 728, 761, 794, 827), (5, 6, 7, 14, 15)),
    (211, (897, 918, 949, 981, 1000, 1031), (125, 126, 127, 128, 129)),
    (169, (728, 761), (8,)),  # Wagon train
    (202, (728, 761, 794), (9, 65)),  # Artillery, intact and damaged
    (235, (728, 761), (16,)),  # Treasure
    (206, (1164, 1181, 1201, 1231, 1262, 1277), (73, 74, 75, 76, 77)),
    (53, (825, 848), (81,)),  # Farmer
    (53, (890, 907, 925), (85, 86)),  # Trapper, lumberjack
    # Skip the two ambiguous miners and the fisherman with his wide cast.
    (53, (1022, 1041, 1056, 1073, 1088, 1101, 1115), range(93, 99)),
    (53, (1129, 1145), (101,)),  # Hardy pioneer
    (53, (1176, 1206, 1237, 1250, 1263, 1279), range(103, 108)),
)


def _icon(cell, size):
    # Key the grey before enlarging so it cannot leak into the alpha edge.
    pixels = np.array(cell.convert("RGBA"))
    pixels[(pixels[:, :, :3] == 132).all(axis=2)] = 0
    # EPX must compare entire pixels, not independent colour channels.
    doubled = scale2x(pixels.view(np.uint32)[:, :, 0])
    art = Image.fromarray(doubled.view(np.uint8).reshape(*doubled.shape, 4))
    bounds = art.getbbox()
    if not bounds:
        raise ValueError("Empty Windows map icon")
    return art.crop(bounds).resize(size, Image.Resampling.BICUBIC)


def select(res, pack):
    """Yield only fixed-colour sprites on the original pack's canvas."""
    if (b"CVPC", 201) not in res:
        return
    atlas = common.canvas(res, 201)
    entries = json.loads((pack / "manifest.json").read_text())["entries"]
    for top, rules, frames in ROWS:
        for left, right, frame in zip(rules[:-1], rules[1:], frames, strict=True):
            key = f"sheet:Icons.ss/{frame}"
            if key not in entries or entries[key].get("remap"):
                continue
            if any(atlas.getpixel((x, y)) != (255, 132, 0)
                   for x in (left, right) for y in (top, top + 33)):
                raise ValueError(f"Unexpected CVPC 201 cell for {key}")
            cell = atlas.crop((left + 1, top + 1, right, top + 33))
            old = common.original(pack, key)
            bounds = old.getbbox()
            if not bounds:
                continue
            x, y, end_x, end_y = bounds
            image = Image.new("RGBA", old.size)
            image.paste(_icon(cell, (end_x - x, end_y - y)), (x, y))
            yield key, image
