"""Compare local MPS/COLONIZE MADS graphics against the Amiga Enhanced pack."""

from pathlib import Path
import os
import struct

from PIL import Image, ImageDraw, ImageFont

DOS = Path(os.environ.get("COLONIZATION_DOS", "MPS/COLONIZE"))
PACK = Path("enhanced-pack")


def fab(data, size):
    if data[:4] != b"FAB\x0c":
        raise ValueError("Expected 12-bit FAB")
    stream = iter(data[4:])
    word = next(stream) | next(stream) << 8
    left = 16

    def bit():
        nonlocal word, left
        value = word & 1
        word >>= 1
        left -= 1
        if not left:
            word = next(stream) | next(stream) << 8
            left = 16
        return value

    result = bytearray()
    while len(result) < size:
        if bit():
            result.append(next(stream))
            continue
        if bit():
            lo, hi = next(stream), next(stream)
            offset = (lo | (hi & 240) << 4) - 4096
            length = (hi & 15) + 2
            if length == 2:
                count = next(stream)
                if count == 0:
                    break
                if count == 1:
                    continue
                length = count + 1
        else:
            length = 2 + bit() * 2 + bit()
            offset = next(stream) - 256
        for _ in range(length):
            result.append(result[offset])
    if len(result) != size:
        raise ValueError((size, len(result)))
    return bytes(result)


def blocks(path):
    data = path.read_bytes()
    if not data.startswith(b"MADSPACK 2.0"):
        raise ValueError(path)
    start = 176
    parts = []
    for i in range(data[14]):
        mode, size, packed = struct.unpack_from("<BxII", data, 16 + 10 * i)
        chunk = data[start:start + packed]
        parts.append(fab(chunk, size) if mode else chunk)
        start += packed
    return parts


def indexed(width, height, pixels, palette):
    image = Image.frombytes("P", (width, height), bytes(pixels))
    image.putpalette(bytes(round(c * 255 / 63) for c in palette[:768]))
    return image


def picture(name, dos=DOS):
    header, pixels, *palettes = blocks(dos / (name.upper() + ".PIK"))
    height, width = struct.unpack_from("<HH", header)
    palette = palettes[0] if palettes else (dos / "VICEROY.PAL").read_bytes()
    return indexed(width, height, pixels, palette).convert("RGB")


def sprites(name, dos=DOS):
    _, table, palette, payload = blocks(dos / (name.upper() + ".SS"))
    if len(palette) != 768:
        # WIN-FWRK stores a count followed by RGB triples with three extra bytes.
        count = int.from_bytes(palette[:2], "little")
        if len(palette) != 2 + 6 * count:
            raise ValueError("Unknown palette format")
        palette = b"".join(palette[i:i + 3] for i in range(2, len(palette), 6))
    for start, size, width, height in struct.iter_unpack("<II4xHH", table):
        stream = iter(payload[start:start + size])
        pixels = bytearray()
        for y in range(height):
            mode = next(stream)
            if mode != 255:
                if mode not in (253, 254):
                    raise ValueError((name, start, y, mode))
                while (token := next(stream)) != 255:
                    if mode == 253:
                        pixels.extend([next(stream)] * token)
                    elif token == 254:
                        count = next(stream)
                        pixels.extend([next(stream)] * count)
                    else:
                        pixels.append(token)
            pad = (y + 1) * width - len(pixels)
            if pad < 0:
                raise ValueError((name, start, y, pad))
            pixels.extend([253] * pad)
        image = indexed(width, height, pixels, palette)
        image.info["transparency"] = 253
        yield image.convert("RGBA")


def enhanced(name, frame=0):
    return Image.open(PACK / "sheets" / name / f"{frame}.png").convert("RGBA")


def strip(images, width, height, dos):
    result = Image.new("RGB", (width, height), "#273444")
    cell = width // len(images)
    for i, image in enumerate(images):
        scale = min(cell / image.width, height / image.height)
        size = tuple(round(n * scale) for n in image.size)
        tile = image.convert("RGBA").resize(size, Image.Resampling.NEAREST if dos else Image.Resampling.LANCZOS)
        result.paste(tile, (cell * i + (cell - tile.width) // 2, (height - tile.height) // 2), tile)
    return result


def compare():
    output = Path("artifacts/enhanced/dos-comparison.png")
    sheet = Image.new("RGB", (1024, 4000), "#121b27")
    draw = ImageDraw.Draw(sheet)

    def text(x, y, label, size=16, colour="#d1dce8", bold=False):
        font = ImageFont.truetype("DejaVuSans-Bold.ttf" if bold else "DejaVuSans.ttf", size)
        draw.text((x, y), label, fill=colour, font=font)

    text(24, 16, "COLONIZATION   /   Artwork outside the CD image", 27, "#faf3da", True)
    text(24, 60, "DOS   •   MPS/COLONIZE", 20, "#f3c57a", True)
    text(520, 60, "AMIGA   •   Enhanced pack", 20, "#85ddcf", True)
    text(24, 91, "Embedded VGA palettes; nearest-neighbour scaling. Enhanced PNGs reduced to fit. Static assets, not screenshots.")
    y = 136

    def row(title, note, left, right, height):
        nonlocal y
        text(24, y, title, 18, "#faf3da", True)
        text(24, y + 25, note)
        for x, images, dos in [(24, left, True), (520, right, False)]:
            sheet.paste(strip(images, 480, height, dos), (x, y + 54))
        y += height + 78

    for num, note in [
        (1, "Same composition. DOS keeps the blue water and red rigging; the Enhanced print uses sepia."),
        (5, "Compare the sky and clothing. Eight DOS prints are two rows taller; no DOS WDCUT14 was found."),
    ]:
        name = f"WdCut{num:02}"
        image = next(sprites(name))
        row(f"{name.upper()}.SS   /   {image.width} × {image.height}   •   {len(image.getcolors())} colours",
            note, [image], [enhanced(name)], 286)

    names = ["CC-00", "Ind0a0", "Mss0", "Myr0"]
    row("CC-00   /   IND0A0   /   MSS0   /   MYR0",
        "More shades in DOS portraits. The two busts include detached hands, so their complete frames will not align.",
        [next(sprites(n)) for n in names], [enhanced(n) for n in names], 268)
    for name, count, note in [
        ("Terrain", 8, "16 × 16 DOS tiles. Only 12 frames, versus 108 in Enhanced. No resolution gain."),
        ("Icons", 8, "Similar silhouettes at the same scale. The sheets contain 131 and 130 frames respectively."),
        ("Building", 3, "Same basic structures; DOS includes transparent padding. Compare cropped bounds before reuse."),
    ]:
        row(f"{name.upper()}.SS   /   frames 0–{count - 1}", note, list(sprites(name))[:count],
            [enhanced(name, k) for k in range(count)], 62)

    for name, note in [
        ("Europe", "Similar port layout. The DOS panel outlines and slot dividers are baked into the picture."),
        ("Colony", "DOS supplies only a 320 × 72 strip, shown centred here using VICEROY.PAL. Enhanced has a full scene."),
        ("Ccbkgd", "Alternate room: pale walls and a stone floor rather than panelling and a checkerboard."),
        ("OpenMenu", "Different title composition. Replacing the picture alone would not preserve menu placement."),
    ]:
        row(name.upper() + ".PIK", note, [picture(name)], [Image.open(PACK / "pictures" / f"{name}.png")], 300)

    text(24, y, "DOS extras   /   no same-named Enhanced sheets", 18, "#f3c57a", True)
    names = ["Ind0a1", "Ind0a2", "King", "KingWin", "Score01", "Score12"]
    sheet.paste(strip([next(sprites(n)) for n in names], 976, 216, True), (24, y + 36))
    for i, name in enumerate(names):
        text(26 + i * 162, y + 260, name.upper())
    y += 306
    text(24, y, "Other non-CD art   /   INSTALL.GIF (640 × 480) and soundtrack cover (1000 × 1000)", 18, "#f3c57a", True)
    cover = DOS.parents[1] / "Bonus Content" / "Soundtrack" / "Colonization.jpg"
    sheet.paste(strip([Image.open(DOS / "INSTALL.GIF"), Image.open(cover)], 976, 300, False), (24, y + 36))
    output.parent.mkdir(parents=True, exist_ok=True)
    sheet.crop((0, 0, 1024, y + 360)).save(output)


if __name__ == "__main__":
    compare()
