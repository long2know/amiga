"""Build a standalone Enhanced pack from an existing pack and locally owned artwork."""

import argparse
import hashlib
import json
import shutil
import tempfile
from pathlib import Path

from dos import woodcuts
from windows import buildings, common, map_art


def selections(base, iso, dos):
    if iso:
        res = common.resources(iso)
        yield "win-building", buildings.select(res, base)
        yield "win-map", map_art.select(res, base)
    if dos:
        if not dos.is_dir():
            raise NotADirectoryError(dos)
        yield "dos-chroma", woodcuts.select(dos, base)


def build(base, output, groups):
    if output.exists():
        raise FileExistsError(f"Choose a new output directory: {output}")
    manifest = json.loads((base / "manifest.json").read_text())
    if manifest["format"] != 1 or "hybrid" in manifest:
        raise ValueError("Expected an unmodified format 1 Enhanced base pack")
    entries = manifest["entries"]
    changes = {}
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as tmp:
        stage = Path(tmp)
        for family, images in groups:
            for key, image in images:
                previous = entries[key]
                if key in changes or previous.get("remap") or previous.get("glyphs"):
                    raise ValueError(f"Conflicting replacement: {key}")
                if image.mode != "RGBA" or not image.getbbox() or image.size != common.original(base, key).size:
                    raise ValueError(f"Invalid replacement: {key}")
                target = stage / "hybrid" / f"{len(changes):03}.png"
                target.parent.mkdir(exist_ok=True)
                image.save(target)
                changes[key] = family
                entries[key] = {
                    "file": target.relative_to(stage).as_posix(),
                    "remap": None,
                    "method": family,
                    "inputHash": hashlib.sha256(target.read_bytes()).hexdigest()[:32],
                }
        if not changes:
            raise ValueError("No compatible artwork selected")
        for key, entry in entries.items():
            if key in changes:
                continue
            for field in ("file", "remap", "glyphs", "svg"):
                if not (rel := entry.get(field)):
                    continue
                if Path(rel).is_absolute() or ".." in Path(rel).parts:
                    raise ValueError(f"Invalid pack path: {rel}")
                dest = stage / rel
                dest.parent.mkdir(parents=True, exist_ok=True)
                shutil.copyfile(base / rel, dest)
        manifest["hybrid"] = changes
        (stage / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n")
        stage.rename(output)
    return changes


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("base", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--iso", type=Path)
    parser.add_argument("--dos", type=Path, help="MPS/COLONIZE directory")
    args = parser.parse_args()
    if not (args.iso or args.dos):
        parser.error("Supply --iso or --dos or both")
    changes = build(args.base, args.output, selections(args.base, args.iso, args.dos))
    for family in sorted(set(changes.values())):
        print(f"{family}: {list(changes.values()).count(family)}")
