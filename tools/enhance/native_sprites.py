"""Compare native sprite cells without reading or building an Enhanced pack.

Run python tools/enhance/native_sprites.py [path to the installation root].
"""

import argparse
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFont

from dos import compare
from windows import buildings, common, map_art


ROOT = Path(__file__).resolve().parents[2]
SPRITES = ROOT / "assets/graphics/sprites"
OUTPUT = ROOT / "artifacts/enhanced"

# Zero-based Icons.ss IDs: NamesENG @UNIT uses one-based expert figures;
# the plain equivalents are separate frames (see UnitFigure.IconFrame).
ICONS = {
    5: "Caravel", 6: "Merchantman", 7: "Galleon", 14: "Privateer", 15: "Frigate",
    125: "Regular", 126: "Royal cavalry", 127: "Man-o-war",
    128: "Continental army", 129: "Continental cavalry",
    8: "Wagon train", 9: "Artillery", 65: "Damaged artillery", 16: "Treasure",
    73: "Pioneer", 74: "Soldier", 75: "Scout", 76: "Dragoon", 77: "Missionary",
    81: "Expert farmer", 85: "Fur trapper", 86: "Lumberjack",
    93: "Fur trader", 94: "Carpenter", 95: "Blacksmith", 96: "Gunsmith",
    97: "Preacher", 98: "Statesman", 101: "Hardy pioneer", 103: "Seasoned scout",
    104: "Veteran dragoon", 105: "Jesuit missionary", 106: "Indentured servant",
    107: "Petty criminal",
}
LOTS = {
    0: "Stockade", 9: "Town hall", 12: "Schoolhouse", 19: "Printing press",
    20: "Newspaper", 27: "Rum distiller's house", 37: "Church", 38: "Cathedral",
}
TERRAIN = {0: "Tundra", 1: "Desert", 4: "Grassland", 6: "Marsh"}
GOODS = {22: "Food", 25: "Cotton", 27: "Lumber", 30: "Horses", 36: "Tools", 37: "Muskets"}
SAMPLE_ROWS = (
    (38, tuple(range(17, 282, 33)), range(8)),
    (95, (832, 849, 872, 893, 917, 940, 973, 1000, 1021), range(22, 30)),
    (128, (832, 861, 880, 890, 908, 929, 952, 977, 991), range(30, 38)),
)


def cells(atlas, rows):
    for top, rules, frames in rows:
        for left, right, frame in zip(rules[:-1], rules[1:], frames, strict=True):
            if any(atlas.getpixel((x, y)) != (255, 132, 0)
                   for x in (left, right) for y in (top, top + 33)):
                raise ValueError(f"Unexpected CVPC 201 grid at {left},{top}")
            x, y = left + 1, top + 1
            pixels = np.array(atlas.crop((x, y, right, top + 33)).convert("RGBA"))
            pixels[(pixels[:, :, :3] == 132).all(axis=2), 3] = 0
            yield frame, f"CVPC 201 @ {x},{y}", Image.fromarray(pixels)


def originals(sheet, frame, dos):
    with Image.open(SPRITES / sheet / f"{sheet}_{frame:03}.png") as image:
        return image.convert("RGBA"), dos[sheet][frame]


def render(filename, title, rows, scale):
    label = ImageFont.truetype("DejaVuSans-Bold.ttf", 18)
    small = ImageFont.truetype("DejaVuSans.ttf", 16)
    heading = ImageFont.truetype("DejaVuSans-Bold.ttf", 25)
    width = max(272, max(im.width for _, _, images in rows for im in images) * scale + 24)
    heights = [max(im.height for im in images) * scale + 50 for _, _, images in rows]
    sheet = Image.new("RGB", (248 + 3 * width, 126 + sum(heights)), "#131d29")
    draw = ImageDraw.Draw(sheet)
    draw.text((18, 12), title, font=heading, fill="#ffffff")
    draw.text((18, 51), f"{scale}x nearest neighbor • Native canvas / visible bounds (px) • "
              "Checks = transparency, including all original padding", font=small, fill="#bfd4e6")
    draw.text((18, 89), "Frame (zero-based)", font=label, fill="#ffcf83")
    for i, platform in enumerate(("Amiga", "DOS", "Windows")):
        draw.text((248 + width * i + width // 2, 99), platform, font=label, anchor="mm")

    y = 122
    for (name, source, images), height in zip(rows, heights, strict=True):
        draw.line((0, y, sheet.width, y), fill="#41556b")
        draw.text((18, y + height // 2 - 23), name, font=label)
        draw.multiline_text((18, y + height // 2 + 7), source, font=small, fill="#9ecbe4")
        for i, image in enumerate(images):
            center = 248 + width * i + width // 2
            w, h = image.width * scale, image.height * scale
            x, top = center - w // 2, y + height - 38 - h
            tile = Image.new("RGB", (w, h), "#536376")
            checks = ImageDraw.Draw(tile)
            step = 2 * scale
            for j in range(0, h, step):
                for k in range((j // step % 2) * step, w, 2 * step):
                    checks.rectangle((k, j, k + step - 1, j + step - 1), fill="#697b90")
            art = image.resize((w, h), Image.Resampling.NEAREST)
            tile.paste(art, mask=art.getchannel("A"))
            sheet.paste(tile, (x, top))
            left, upper, right, lower = image.getbbox()
            text = f"{image.width}×{image.height} / {right-left}×{lower-upper}"
            draw.text((center, y + height - 19), text, font=small, anchor="mm")
        y += height
    path = OUTPUT / f"native-sprites-{filename}.png"
    sheet.save(path)
    print(f"{path}: {len(rows)} rows")


def generate(root, res):
    dos = {name: list(compare.sprites(name, root / "MPS/COLONIZE"))
           for name in ("Icons", "Building", "Terrain")}
    atlas = common.canvas(res, 201)
    OUTPUT.mkdir(parents=True, exist_ok=True)

    def row(sheet, frame, name, source, windows):
        return name, f"{sheet}.ss / {frame}\n{source}", (*originals(sheet, frame, dos), windows)

    icons = [row("Icons", f, ICONS[f], source, image)
             for f, source, image in cells(atlas, map_art.ROWS)]
    for start in range(0, len(icons), 12):
        page = start // 12 + 1
        render(f"map-{page}", f"Map icons   /   {start+1}–{min(start+12, len(icons))} of {len(icons)}",
               icons[start:start + 12], 5)

    lots = [row("Building", f, LOTS[f], f"SPRT {351+f}", common.sprite(res, 351+f, 201, 40, 120))
            for f in buildings.FRAMES]
    render("buildings", "Colony buildings", lots, 3)

    samples = []
    for f, source, image in cells(atlas, SAMPLE_ROWS):
        if f in TERRAIN:
            samples.append(row("Terrain", f, TERRAIN[f], source, image))
        elif f in GOODS:
            samples.append(row("Icons", f, GOODS[f], source, image))
    render("samples", "Terrain and full cargo samples", samples, 5)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("install", type=Path)
    root = parser.parse_args().install
    generate(root, common.resources(root / "CD/COLONIZE.ISO"))
