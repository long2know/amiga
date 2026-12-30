"""Read the Windows CD's NE resources as data, without loading DLLs."""

import io
import json
import struct
import subprocess
from pathlib import Path

from PIL import Image


def resources(iso):
    result = {}
    for index in range(9):
        data = subprocess.check_output([
            "7z", "e", "-so", str(Path(iso).resolve()), f"INSTALL/COLDATA{index}.DLL"
        ])
        if len(data) < 64 or data[:2] != b"MZ":
            raise ValueError(f"Missing or invalid COLDATA{index}.DLL")
        ne = struct.unpack_from("<I", data, 60)[0]
        if data[ne:ne + 2] != b"NE":
            raise ValueError("Expected a Windows 3.x NE module")
        start, end = struct.unpack_from("<HH", data, ne + 36)
        table = data[ne + start:ne + end]
        shift = struct.unpack_from("<H", table)[0]
        p = 2
        while (kind := struct.unpack_from("<H", table, p)[0]):
            count = struct.unpack_from("<H", table, p + 2)[0]
            p += 8
            name = {0xff01: b"CVPC", 0xff02: b"SPRT"}.get(kind)
            for _ in range(count):
                offset, size, _, ordinal = struct.unpack_from("<4H", table, p)
                p += 12
                if not name:
                    continue
                if (offset + size) << shift > len(data):
                    raise ValueError("Truncated graphics resource")
                key = name, ordinal & 0x7fff
                if key in result:
                    raise ValueError(f"Ambiguous graphics resource {key}")
                result[key] = data[offset << shift:(offset + size) << shift]
    return result


def _header(data):
    width, height, depth, mask = struct.unpack_from(">HHBB", data)
    if not 1 <= depth <= 8 or mask != (1 << depth) - 1 or not 0 < width * height <= 4096**2:
        raise ValueError("Invalid CVPC header")
    return width, height, depth, data[6:6 + 3 * (mask + 1)]


def canvas(res, id):
    data = res[b"CVPC", id]
    width, height, depth, palette = _header(data)
    # CVPC uses GIF-style sub-blocks and LZW; supply the container to Pillow.
    size = struct.pack("<HH", width, height)
    gif = (b"GIF89a" + size + bytes([127 + depth, 0, 0]) + palette +
           b"," + bytes(4) + size + bytes([0, depth]) + data[6 + len(palette):] + b"\0;")
    with Image.open(io.BytesIO(gif)) as image:
        return image.convert("RGB")


def sprite(res, id, palette_id, offset, key):
    data = res[b"SPRT", id]
    palette = _header(res[b"CVPC", palette_id])[3]
    width, height, _, top, _, bottom = struct.unpack_from("<6H", data, 8)
    if not 0 < width * height <= 4096**2 or not top <= bottom <= height:
        raise ValueError("Invalid sprite dimensions")
    image = Image.new("RGBA", (width, height))
    p = 25
    for y in range(top, bottom):
        x, count = struct.unpack_from("<HH", data, p)
        p += 4
        if x + count > width or p + count > len(data):
            raise ValueError("Invalid sprite run")
        for dx, value in enumerate(data[p:p + count]):
            if value == key:
                continue
            i = (value - offset) * 3
            if not 0 <= i <= len(palette) - 3:
                raise ValueError("Invalid sprite palette index")
            image.putpixel((x + dx, y), tuple(palette[i:i + 3]))
        p += count
    return image


def original(pack, key):
    entry = json.loads((pack / "manifest.json").read_text())["entries"][key]
    with Image.open(pack / entry["file"]) as image:
        return image.convert("RGBA")
