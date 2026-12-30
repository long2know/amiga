"""Generate a local gallery of original art, without reading any HD packs."""

import argparse
from pathlib import Path

import native_events
import native_screens
import native_sprites
from windows.common import resources


PAGES = {
    "sprites-map-1": "Ships and military",
    "sprites-map-2": "Units and specialists",
    "sprites-map-3": "Trades and professions",
    "sprites-buildings": "Buildings",
    "sprites-samples": "Terrain and goods",
    "events-01-07": "Events 1–7",
    "events-08-13": "Events 8–13",
    "events-14": "Declaration",
    "events-portraits": "Founding Fathers",
    "screens": "Backgrounds",
}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("install", type=Path, help="Directory containing CD and MPS")
    root = parser.parse_args().install
    res = resources(root / "CD/COLONIZE.ISO")
    out = Path("artifacts/enhanced")
    native_sprites.generate(root, res)
    native_events.render(root, res)
    native_screens.render(Path("assets/graphics/screens"), root / "MPS/COLONIZE", res,
                          out / "native-screens.png")
    links = " ".join(f'<a href="#{key}">{title}</a>' for key, title in PAGES.items())
    sections = "\n".join(
        f'<section id="{key}"><h2>{title}</h2><a href="native-{key}.png">'
        f'<img src="native-{key}.png" alt="{title}: Amiga, DOS, Windows"></a>'
        '<p><a href="#top">Back to index</a></p></section>' for key, title in PAGES.items()
    )
    (out / "native-gallery.html").write_text(f"""<!doctype html>
<html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Colonization | Original artwork</title>
<style>
body{{background:#121b27;color:#fff6dc;font:16px/1.6 system-ui;margin:2rem auto;width:94%;max-width:1640px}}
nav{{display:flex;flex-wrap:wrap;gap:1rem}}a{{color:#85ddcf}}img{{max-width:100%;height:auto}}
section{{border-top:1px solid #475666;margin-top:2rem}}
</style>
<h1 id="top">Original artwork: Amiga AGA / DOS VGA / Windows 3.1</h1>
<p>No Enhanced images. Open a sheet at full size to inspect individual pixels.
Sprite sheets use the same integer magnification across platforms. Illustrations and
backgrounds are 1:1 in the PNGs. These are stored pixels, not monitor aspect corrections.</p>
<nav>{links}</nav>{sections}</html>""", encoding="utf-8")


if __name__ == "__main__":
    main()
