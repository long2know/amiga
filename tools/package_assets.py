"""Build private runtime ZIPs from the extractor output and optional hybrid pack."""
import argparse
import json
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile


def package(output, root, files):
    root = root.resolve()
    paths = sorted(files)
    for name in paths:
        path = (root / name).resolve()
        if not path.is_relative_to(root) or not path.is_file():
            raise ValueError(f"Missing or invalid asset: {name}")
    with ZipFile(output, "x", ZIP_DEFLATED) as archive:
        for name in paths:
            archive.write(root / name, name)
    print(f"{output}: {len(paths)} files")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--original", type=Path, default=Path("assets/original"))
    parser.add_argument("--hd", type=Path)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    files = {"Fonts/fonttiny/6", "Fonts/fonttiny/8", "Fonts/fontintr/9", "Exe/Viceroy.pal"}
    files.update(f"Exe/{p.name}" for p in (args.original / "Exe").iterdir()
                 if p.suffix.lower() in {".8", ".mod", ".mp", ".mov", ".pal", ".pik", ".ss", ".txt"})
    files.update({"Exe/Remap.dat", "Exe/ToolIcons.dat", "Exe/ToolIcons2.dat"})
    package(args.output / "colonization-amiga.zip", args.original, files)
    if args.hd:
        manifest = json.loads((args.hd / "manifest.json").read_text(encoding="utf-8"))
        files = {"manifest.json"}
        for entry in manifest["entries"].values():
            files.update(entry[key] for key in ("file", "remap", "svg", "glyphs") if entry.get(key))
        package(args.output / "colonization-hybrid-hd.zip", args.hd, files)
