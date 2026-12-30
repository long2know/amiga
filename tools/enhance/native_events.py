"""Compare original event art at 1:1. Run from the project root with Python 3."""

import argparse
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from dos import compare
from windows import common


OUT = Path("artifacts/enhanced")


def amiga(name):
    path = Path("assets/graphics/sprites") / name / f"{name}_000.png"
    with Image.open(path) as image:
        return image.convert("RGBA")


def sheet(name, title, note, rows):
    columns = ("Amiga", "DOS", "Windows")
    widths = [max(180, *(row[i][1].width for row in rows)) + 24 for i in range(3)]
    heights = [max(image.height for _, image in row) + 52 for row in rows]
    page = Image.new("RGB", (sum(widths), 74 + sum(heights)), "#20262d")
    draw = ImageDraw.Draw(page)
    bold = ImageFont.truetype("DejaVuSans-Bold.ttf", 17)
    text = ImageFont.truetype("DejaVuSans.ttf", 13)
    draw.text((12, 8), title + "   /   Native pixels 1:1", "#f0cc88", bold)
    draw.text((12, 32), note, "#d0dae2", text)
    y = 74
    for row, height in zip(rows, heights):
        x = 0
        draw.line((0, y, page.width, y), "#475666")
        for platform, (label, image), width in zip(columns, row, widths):
            if y == 74:
                draw.text((x + 12, 51), platform, "#88dfd3", bold)
            draw.text((x + 12, y + 8), f"{label}   {image.width}x{image.height}", "#ffffff", text)
            pos = (x + (width - image.width) // 2, y + 14 + (height - image.height) // 2)
            page.paste(image, pos, image if image.mode == "RGBA" else None)
            x += width
        y += height
    path = OUT / f"native-events-{name}.png"
    page.save(path)
    print(path)


def render(root, res):
    dos = root / "MPS/COLONIZE"
    OUT.mkdir(parents=True, exist_ok=True)
    rows = []
    for n in range(1, 14):
        name = f"WdCut{n:02}"
        win = common.canvas(res, 399 + n)
        # Only discard the uniform black surround, never artwork or DOS extra rows.
        if win.getbbox() != (131, 99, 507, 364):
            raise ValueError(f"Unexpected Windows framing for {name}")
        rows.append(((name, amiga(name)), (name, next(compare.sprites(name, dos))),
                     (f"CVPC {399 + n}", win.crop(win.getbbox()))))
        if n in (7, 13):
            sheet(f"{n - len(rows) + 1:02}-{n:02}", "Event woodcuts",
                  "DOS: full height. Windows: black margins removed from 640x480 at (131,99); framing differs.",
                  rows)
            rows = []

    sheet("14", "14   /   Declaration of Independence",
          "No DOS WDCUT14.SS or Windows CVPC 413. Related full screens below, not matching woodcut crops.",
          [[("WdCut14", amiga("WdCut14")), ("DECOIND.PIK", compare.picture("DECOIND", dos)),
            ("CVPC 310", common.canvas(res, 310))]])

    for i in (0, 5, 9, 11, 16, 19, 24):
        name = f"CC-{i:02}"
        # Congress palette starts at 16; sprite header byte 20 is the transparent index.
        key = res[b"SPRT", 700 + i][20]
        rows.append(((name, amiga(name)), (name, next(compare.sprites(name, dos))),
                     (f"SPRT {700 + i}", common.sprite(res, 700 + i, 750, 16, key))))
    sheet("portraits", "Founding fathers",
          "Full sprite bounds, including padding. Windows: Congress palette CVPC 750.", rows)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("install", type=Path)
    root = parser.parse_args().install
    render(root, common.resources(root / "CD/COLONIZE.ISO"))
