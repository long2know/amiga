"""Compare game backgrounds at 1:1, without sampling the Enhanced pack."""

import argparse
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

from dos.compare import picture
from windows.common import canvas, resources


def render(amiga, dos, res, output):
    rows = [
        ("Europe", 251, "The docks, controls and market dividers are part of the artwork."),
        ("Colony", 250, "DOS and Windows store only the lower strip, not the full Amiga scene."),
        ("Ccbkgd", 750, "Congress: a different room and floor. The Amiga screen has its own palette remap."),
    ]
    sheet = Image.new("RGB", (1376, 62 + len(rows) * (480 + 82)), "#121b27")
    draw = ImageDraw.Draw(sheet)
    title = ImageFont.truetype("DejaVuSans-Bold.ttf", 21)
    label = ImageFont.truetype("DejaVuSans.ttf", 16)
    draw.text((24, 14), "ORIGINAL BACKGROUNDS   /   One source pixel per image pixel", "#fff6dc", title)
    y = 62
    for name, ordinal, note in rows:
        draw.text((24, y), f"{name}    /    {note}", "#e1eaf2", label)
        with Image.open(amiga / f"{name}.png") as image:
            a = image.convert("RGB")
        images = [(24, "Amiga AGA", a), (368, "DOS VGA", picture(name, dos)),
                  (712, f"Windows 3.1   CVPC {ordinal}", canvas(res, ordinal))]
        for x, system, image in images:
            draw.text((x, y + 28), f"{system}   {image.width} x {image.height}", "#85ddcf", label)
            sheet.paste(image, (x, y + 56))
        y += max(im.height for _, _, im in images) + 82
    output.parent.mkdir(parents=True, exist_ok=True)
    sheet.crop((0, 0, sheet.width, y)).save(output)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path, help="Directory containing CD and MPS")
    parser.add_argument("--amiga", type=Path, default=Path("assets/graphics/screens"))
    parser.add_argument("--out", type=Path, default=Path("artifacts/enhanced/native-screens.png"))
    args = parser.parse_args()
    render(args.amiga, args.game / "MPS/COLONIZE", resources(args.game / "CD/COLONIZE.ISO"), args.out)
