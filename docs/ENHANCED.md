# Enhanced graphics mode

The original mode (authentic 320×200, 32 colours) stays the default and is untouched. Enhanced mode is an
optional presentation layer with three levels:

| Level | What | Owner |
|---|---|---|
| **A — Filters** | Real-time pixel-art scaling shaders (xBRZ, ScaleFX, CRT…) applied to the final 320×200 frame in the client. No assets needed. | web client `js/filters/`, desktop host |
| **B — HD renderer** | The game emits a *draw list* (sprite/picture/text/fill commands in 320×200 coordinates) alongside the indexed frame; the host redraws it at high resolution using an **HD asset pack**, falling back to the original asset (nearest/xBRZ-upscaled) when a pack entry is missing. | `Engine/Rendering/`, web client `js/enhanced/`, desktop host |
| **C — HD pack builder** | Offline tool that generates the HD asset pack **locally from the user's own `.lha`** (de-dither, AI upscaling of pictures/terrain/sprites, depixelize/vector icons & UI, vector font). The pack is never distributed. | `src/Colonization.Enhance` (+ `tools/enhance/` helpers) |

## Optional hybrid pack (Enhanced only)

Use a complete Amiga Enhanced pack as the base and a new directory as output.
Python needs Pillow and NumPy; the Windows CD reader also needs `7z` on PATH.
Run from the repository root, substituting the directory of your local installation:

```sh
game="/path/to/Sid Meier's Colonization"
python3 tools/enhance/hybrid.py enhanced-pack enhanced-pack-hybrid \
  --iso "$game/CD/COLONIZE.ISO" --dos "$game/MPS/COLONIZE"
COLONIZATION_HDPACK="$PWD/enhanced-pack-hybrid" dotnet run --project src/Colonization.Web --urls http://localhost:5080
```

Either input may be omitted. Select **Enhanced (HD)** in the browser, or pass
`--enhanced --hdpack enhanced-pack-hybrid` to the desktop app. To revert, select the
base pack instead. Keep generated packs local. The importer reads resources as data;
it does not install Windows or run the CD programs.

The reviewed CD selections are eight buildings and 34 map icons. They retain the
Amiga bounding boxes; remapped images are protected. DOS woodcuts 01–13 contribute
colour to the high-resolution Amiga engravings only when the images align. The
manifest's `hybrid` table records each override. Unselected entries, including
woodcut 14, keep their original files. Rebuild from the base into a fresh directory
after changes. Run `python3 -m unittest discover -s tools/enhance -p test_hybrid.py`
for the pack checks.

To compare **original sources**, export the Amiga archive to `assets` with
`Colonization.Extract` (README), then run `python3 tools/enhance/native_gallery.py "$game"`
from the repository root. This needs both PC editions and DejaVu Sans regular/bold.
Open `artifacts/enhanced/native-gallery.html` locally. The ten sheets use indexed
Amiga exports, DOS MADSPACK images and Windows CD resources, never the HD packs.

## A — Filters (implemented)

Real-time libretro shaders run over the final 320×200 RGBA frame. The game and server are unchanged, and the
**Original** mode (2D canvas, nearest/sharp-bilinear) stays the default and pixel-identical.

| Filter | Passes (`js/filters/presets.js` ≡ `Colonization.App/Rendering/FilterPresets.cs`) | Licence |
|---|---|---|
| `xbrz` (Auto = window size, or 2–6×) | `xbrz-freescale` (→ `stock` bilinear to the window for fixed factors) | GPL-3.0 (Hyllian parts MIT) |
| `scalefx` (3×) | `scalefx-pass0..4` (passes 0–1 in RGBA16F targets) → `stock` | MIT |
| `omniscale` (HQx-like) | `omniscale` at window size | MIT |
| `crt` | `crt-lottes` (flat, warp 0, so the pointer stays aligned) | public domain |
| `smooth` | `stock` with bilinear sampling | public domain |
| `+crt` over xbrz/scalefx/omniscale/smooth | upscaler → `crt-overlay` (lottes scanlines + mask) | public domain |

The `.glsl` files in `src/Colonization.Web/wwwroot/js/filters/shaders/` are the libretro `glsl-shaders` sources, used
unchanged apart from a stage prelude that selects VERTEX or FRAGMENT and sets highp. Provenance and licences are in
`js/filters/ATTRIBUTION.md`. The desktop host embeds the same files. xBRZ is GPL-3.0, so a binary distribution
including it must comply with the GPL. Dropping the shader removes the obligation.

**Web** (`js/filters/`, `js/settings.js`):
- `FilterMode` is registered as render mode `filtered`. It draws with WebGL2 into its own canvas, overlaid on
  `#screen`, at device pixels inside the `js/viewport.js` letterbox, on frame arrival in the renderer's rAF (no
  extra latency).
- Without WebGL2, or on a compile failure or context loss, it falls back to Original with a toast.
- ⚙ in the toolbar opens the settings dialog:
  - Display = Original | Filtered | Enhanced. Enhanced needs WebGL2 (B registers it).
  - Scaling = Auto | Fit window | Integer.
  - Layout = Classic 320×200 | Widescreen (default: Widescreen in Filtered/Enhanced, Classic in Original; see WEB.md).
  - Filter, xBRZ factor, CRT overlay.
- Settings persist in `localStorage['colz.display']`. URL parameters override them for the page load:
  `?display=`, `?scaling=`, `?filter=`, `?filterScale=`, `?crt=`, `?layout=`.
- Frames and draw lists may be wider than 320 (widescreen, up to 480×200): `frame.width`/`frame.height` and the
  draw-list header give the size.
- Plug-in API for B: `registerRenderMode(name, impl)` (interface documented at the top of `settings.js`).
  `upscaleImage(source, factor, {filter})` in `filters/index.js` runs a filter on any image or canvas into a new
  canvas.

**Desktop:** `--filter none|xbrz[:2-6]|scalefx|omniscale|crt|smooth[+crt]`; **F11** cycles through none → xbrz →
scalefx → omniscale → crt → smooth → xbrz+crt. If a shader fails, the host prints a message and uses the normal
presenter (see HOST.md).

**Performance:** measured with `tests/web-e2e/filters.mjs` in headless Chrome with SwiftShader (CPU rendering),
canvas 3456×2160, in ms per frame.

| Filter | ms/frame |
|---|---|
| smooth | 12–18 |
| xbrz 2× | 28–44 |
| scalefx | 29–35 |
| xbrz auto | 310–390 |
| omniscale | 340–400 |
| xbrz+crt | 440–470 |
| crt | 950–1330 |

At 1280×800, CPU submit time is under 0.5 ms. The heavy per-output-pixel shaders (xbrz auto, omniscale, crt) are
meant for a real GPU. On a CPU-only renderer, prefer xbrz 2–3× or scalefx, whose shader cost scales with the
source size.

## HD asset pack contract (shared by B and C)

A pack is a directory (default `enhanced-pack/` next to the data, or `COLONIZATION_HDPACK`):

```
enhanced-pack/
  manifest.json
  sheets/<SheetName>/<frame>.png        # e.g. sheets/Terrain/12.png
  sheets/<SheetName>/<frame>.remap.png  # optional remap layer
  pictures/<PikName>.png                # e.g. pictures/OpenMenu.png
  pictures/<PikName>.remap.png          # optional
  fonts/<name>-<size>.(ttf|otf|png+json) # vector font or HD glyph atlas
  ui/...                                # optional extra UI pieces (frames, gadgets) keyed in manifest
```

`manifest.json`:

```json
{
  "format": 1,
  "scale": 4,                          // HD pixels per original pixel (integer, same for all entries)
  "generator": "Colonization.Enhance 1.0",
  "source": { "archive": "Colonization_v1.1_AGA_0452.lha", "sha256": "…" },
  "entries": {
    "sheet:Terrain.ss/12": { "file": "sheets/Terrain/12.png", "remap": null, "method": "esrgan-4x" },
    "pik:OpenMenu":        { "file": "pictures/OpenMenu.png", "remap": null, "method": "esrgan-4x+dedither" },
    "font:fonttiny/8":     { "file": "fonts/fonttiny-8.ttf", "kind": "ttf" }
  }
}
```

Rules:
* **Keys**: `sheet:<file name as in GameAssets.Sheet, with .ss>/<frame index>`, `pik:<name without .pik>`,
  `font:<name>/<size>`, `ui:<id>`. Names are case-insensitive.
* **Registration**: an HD image covers exactly the original image's box × `scale` (same origin, same frame
  offsets × scale). Original transparent pixels (index 32) → alpha 0; edges may be anti-aliased (partial alpha).
* **Colours**: HD images are RGBA baked with the asset's default palette (`PaletteResolver`).
* **Remap layer** (optional, for pixels whose colour is decided at run time — nation colours/flag boxes, pens
  0–3/17–19, any index remapped via `Surface.Blit(remap)`): 8-bit greyscale PNG at HD size where value = original
  palette index (0–31) for remappable pixels and 255 elsewhere. The renderer recolours those pixels with the
  current palette/remap, modulating by HD luminance relative to the original colour so shading survives.
* **Palette effects** (fades, per-screen palettes): the renderer applies them to HD output as a colour transform
  derived from (current palette vs. the palette the asset was baked with).
* Missing entries are normal: the renderer falls back to the original asset upscaled on the fly.

## B — HD renderer (implemented)

**Recording** (`src/Colonization.Game/Engine/Rendering/`). `Surface.EnableRecording()` (or
`Surface.BeginRecordingScope()` for every surface created on the thread) makes each `Surface` keep an ordered
`DrawList` alongside its pixels. Every drawing primitive records a `DrawCommand` (Fill, Image with optional remap
table / reduction, Solid silhouette, Text run, Line, Pixels, Tiled, Xor, Copy, Magnify) with the effective clip.
- **Identity**: `AssetTags` attaches keys to the images `GameAssets` loads (`sheet:<file>.ss/<i>`, `pik:<name>`,
  `ui:…`) and the asset file whose default palette they are baked with; fonts are `font:<name>/<size>`. Pixel
  output is unchanged.
- **Offscreen surfaces**: blitting a recorded surface into another inlines its list (translated and clipped);
  crops, scaled copies and surfaces whose pixels were changed directly become untagged raw bitmaps (`key ""`).
  The game's own pixel-level writers were converted, so lists stay exact.
- **Exactness**: `DrawListReplayer` replays a list at 1× with the original assets; `DrawListVerifier` compares
  with the real pixels. `DrawListTests` runs it over the main menu, map at all zooms, colony, Europe, reports,
  pedia, popups and woodcuts; `COLONIZATION_VERIFY_DRAWLIST=1` checks every frame of any run.

**HD rendering** — `HdRenderer` (C# reference: desktop, tests) and `js/enhanced/gl.js` (WebGL2) draw a list at
the output's native resolution: S = output device px / logical width W (fractional, e.g. 4.8 at 1920×960, 10.8
at 4K; W = 320…480 with the widescreen layout, height 200). The pack scale only describes the entries; any pack
scale works:
- Output pixel X samples original coordinate (X+0.5)/S; rect edges round to device px, so tiles never gap. When the
  canvas is stretched to the window (viewport `fill`) and differs from round(W·S)×round(200·S) by a few px, the
  WebGL renderer draws at the canvas size (layout space mapped by the vertex shader), so presentation stays 1:1.
- Pack entry → HD image resampled to the exact drawn size (C#: separable premultiplied area filter when shrinking,
  Catmull-Rom when enlarging; WebGL: trilinear mipmaps when shrinking, 16-tap Catmull-Rom when enlarging; remap
  layers nearest). Entries with an `"svg"` are rasterized from the SVG at the target size (C# `SvgRaster`: the
  pack's path/clipPath subset with anti-aliased coverage; browser: `<img>` → canvas); the PNG is used when sizes
  match or the SVG is unsupported.
- Missing entry → the original indexed image drawn "sharp" (area-weighted nearest: exact at integer S, no uneven
  pixel widths at fractional S); web: replaced asynchronously by an xBRZ upscale from `filters/upscaleImage`
  (factor ⌈S⌉, 2–6, then mipmapped/bicubic), with a nearest index layer as its remap layer.
- Generated smooth images (`AssetTags.MarkSmooth`, e.g. the widescreen side backdrop) are de-dithered with a
  [1 2 2 2 1]/8 filter in the current palette and interpolated instead of drawn sharp. On the web and desktop the
  sides are additionally covered by a GPU-blurred overlay of the HD-rendered centre's edges (docs/WEB.md *Widescreen*).
- **Colour model**: T = current palette after remap, S = the asset's baked palette. Remap-layer pixels with index
  r become `T[r] · lum(c)/lum(S[r])` (additive shift for near-black S[r]); other pixels get, when T ≠ S on the
  colours the asset uses, the shift `T[i] − S[i]` of the nearest baked colours (weights 1/(d²+1)²). Fades and
  per-screen palettes therefore work on HD art.
- **Text**: pack TTF/OTF (em = height·S, baseline at y + Baseline + 1, glyph origin = original pen x, advances
  from the original font so layout is identical), else a pack glyph atlas (`{"glyphs":{"<code>":[x,y,w,h]}}`
  in HD px, origin at (pen, y), `-1` = missing glyph), else the original glyphs as crisp blocks.
- Fills, horizontal/vertical lines are crisp rects at device px; diagonal lines anti-aliased; reductions (`div > 1`)
  box-filtered; Xor re-renders what lies under it with the XOR mapping; Magnify renders its sub-list at HD.
- TTF glyphs are rasterized anti-aliased (C#: scanline coverage, 16 vertical × exact horizontal subsamples;
  web: canvas `fillText`), no hinting.
- **Unit outlines**: the idiom "4 Solid silhouettes at (±1,0),(0,±1) + the sprite" (`HdRenderer.OutlineAt`,
  `gl.js outlineAt`) is drawn as an anti-aliased disk dilation of the HD alpha (radius 1 original px) instead of
  four blocky shifted silhouettes; without an HD entry the silhouettes are drawn as recorded.

**Web.** Selecting Enhanced sends `DISPLAY 1`; the server then streams `DRAWLIST` messages instead of `FRAME`
(format, delta coding and `/hdpack/` serving in WEB.md). `js/enhanced/index.js` registers the `enhanced` render
mode, loads `/hdpack/manifest.json` (none → upscaled fallbacks), decodes and acks lists, and renders into an
overlay canvas at the canvas's device pixels (the plug-in sets `autoScaling: 'fit'`, so `scaling=auto` fills the
window instead of snapping to an integer scale). Before the first list (or against an old server) it shows the pixel
frames upscaled. `?hdpack=off` forces the fallback, `?hdscale=n` caps S (fractional allowed), `?hdfilter=nearest|xbrz|scalefx|omniscale`
picks the fallback upscaler. Debug: `window.colz.enhanced` (`stats`, `replayHash()` = frame hash of the 1×
replay). Original mode bytes and behaviour are unchanged (DISPLAY is 0 on every connection).

**Desktop.** `--enhanced`, `--hdpack <dir|off>`, `--hd-scale s` (HOST.md): windowed renders at the viewport's
native size (S = viewport width / W, `--hd-scale` caps it; Auto scaling becomes Fit); headless screenshots get
`-hd.png` twins at S = `--hd-scale` (default: pack scale).

**Pack coverage diagnostics** (`PackCoverage`). Every image, silhouette, tile, copy and text command of a list is
classified as a pack *hit*, a *miss* (tagged asset without a usable entry: `no entry`, `unreadable`, `aspect …`)
, *raw* (untagged bitmap, keyed `raw:W×H`) or *generated* (smooth generated image, `smooth:W×H`; not expected in a
pack). Reported by the desktop (each missing key logged once to stderr;
headless screenshots get a `-hd.txt` summary + per-command dump), the web (`/debug/sessions` `packCoverage`),
`DrawListTests` (0 misses and 0 raw pixels per scene with the test pack; real-pack report printed when
`enhanced-pack/` exists) and `enhanced.mjs`. With the real pack every screen is 0 misses / 0 raw: where art looks
pixelated it is the pack entry itself (check with the dump's key), not a renderer fallback. The web session starts
recording before the next render (never mid-frame), so selecting Enhanced on a static screen does not publish a
raw snapshot of the screen (`DrawListsSelectedMidSceneAreRecordedNotRaw`).

**Test pack.** `Colonization.App --make-test-pack <dir>` (`TestPackGenerator`): every sheet frame, picture and
tool icon nearest-upscaled 4× (tool icons with full remap layers), font glyph atlases, and a visible diagonal
hatch on `sheet:Terrain.ss/0`, `sheet:Terrain.ss/1`, `pik:Title`, `ui:toolicon/1/0` so pack hits are visible.

**Tests and evidence.** `DrawListTests` (1× exactness), `HdRendererTests` (nearest pack = upscaled frame, marked
entries, remap/palette transform, TTF and atlas text, fallbacks), `DrawListProtocolTests` (encode → decode →
replay = frame, `/hdpack` serves only manifest files), `tests/web-e2e/enhanced.mjs` (exact replay on every
screen, HD canvas drawn, Enhanced → Original pixel-identical, no-pack fallback, map at three zooms and colony at
desktop / phone sizes, bandwidth). Measured: 12 menu steps FRAME ≈ 110 KB vs DRAWLIST ≈ 32 KB (excluding
audio); WebGL render ≈ 1–4 ms per frame at 1280×800 in SwiftShader (C# reference re-renders only changed frames).

## C — vector pipeline (`--pipeline vector`)

Code: `src/Colonization.Enhance/Vector/VectorPipeline.cs`, with the Python helpers in `tools/enhance/vector/`. The Python
dependencies are in `requirements.txt` and are installed into the shared venv by `PythonEnv`.

**Images** (Icons.ss sheet frames and `ui:toolicon/*`) go through `depixelize.py`. It is our own implementation of
Kopf & Lischinski, *Depixelizing Pixel Art* (SIGGRAPH 2011), written for palette art:
* Similarity graph on equal palette indices. Crossings are resolved with the curves, sparse-pixels and islands
  heuristics. Checkerboard dithers stay squares, and redundant diagonals are pruned so rectangles and bevels keep
  sharp corners.
* Reshaped cell graph, then quadratic B-splines through the region boundaries.
* Taubin relaxation of the control points; each point is clamped to ±0.3 px of its grid position.
* Long straight runs and sharp corners stay sharp.

Libraries were compared before writing our own. libdepixelize is GPL and has no maintained binding. vtracer and
potrace are not pixel-art aware: they round off 1-px details and merge palette colours.

* `svg/<same path as the PNG>.svg`: one `<path>` per same-colour region, painted with the baked palette colours.
  The `viewBox` is `0 0 W H`, the original frame box. Images with transparency get a clip path from the original
  silhouette. The manifest field is `"svg"`.
* PNG: the SVG rasterized with resvg at W×scale × H×scale (anti-aliased).
* `.remap.png`: written only when the frame uses a remappable index (0–3, 17–19). It is rendered from an index-coloured
  copy of the same SVG without anti-aliasing, so the remap layer follows the smoothed outlines exactly. Tool icons
  use pens 0–3 only, so their remap layer covers every pixel. Icons.ss frames have no remappable pixels.
* Method: `"vector-depixelize"`. Builds are incremental per entry (input hash = script sources + options + scale +
  pixels + palette).
* Tuning: `--set vector.<option>=<value>` passes Options fields through to the vectorizer, e.g.
  `vector.smooth_all=1` (paper look, no sharp corners), `vector.relax_iterations=0`, `vector.dither_squares=0`.
  `--set vector.keep-work=1` keeps the job files in `<cache>/vector-work/`.

**Fonts** (`font:fonttiny/6`, `font:fonttiny/8`, `font:fontintr/9`) become `fonts/<name>-<size>.ttf`, with
method `"vector-stroke-ttf"` and a specimen at `svg/fonts/<name>-<size>.svg`. The Amiga fonts are 1-px stroke
designs, and region tracing gives them uneven widths and notches. So `strokefont.py` instead works on the skeleton
through the pixel centres:
* Orthogonal neighbours are joined. Diagonal neighbours are joined only when they share no orthogonal ink pixel.
  Pixels inside 4×4 checkerboards (the missing glyph) stay squares.
* The skeleton is split at endpoints and junctions. Each chain becomes a quadratic B-spline. Turns of 90° or more
  stay sharp, so stems, bars and corners stay straight; 45° steps become curves.
* Each chain is stroked 1 px wide with shapely (mitre joins). Ends get the original pixel square, or a round cap
  on diagonal ends, and the strokes are unioned.
* The outlines are written to TrueType with fontTools.

`--set vector.font_outline=depixelize` restores the old region tracing, with method `"vector-depixelize-ttf"`.
The fonts are layout-compatible with `BitmapFont`:
* `unitsPerEm` = YSize × 64, so 64 units = 1 original pixel. Ascender = (Baseline + 1) × 64 and
  descender = ascender − YSize × 64.
* Advance = (Spacing + Kerning) × 64, or XSize × 64 for fixed-width fonts.
* The glyph origin is the pen x **before** kerning. The kerning offset is already baked into the outline, so the
  renderer must not add it again.
* The cmap covers every code from LoChar to HiChar that the Amiga font defines (Latin-1, including the accented
  letters it has). `.notdef` is the Amiga "missing" glyph. Characters missing from the original font render as
  `.notdef` too.
* The manifest entry is `{"file":"fonts/fonttiny-8.ttf","kind":"ttf","em":8,"baseline":5,...}`. The renderer
  scales by em → YSize × scale px and draws each glyph at its original pen x × scale, with the baseline at
  (y + baseline + 1) × scale.

**UI ids** provided: only `ui:toolicon/{1,2}/{0..17}` (ToolIcons.dat / ToolIcons2.dat, Viceroy palette, full
remap layer). Window frames, bevels, gadgets and popup frames are drawn procedurally (`Ui/Framework`), so the HD
renderer draws them crisply at full resolution and needs no pack entry. The wood texture (WoodTile.ss, Icons.ss/122)
and the parchment pictures are textures, so they go to the raster pipeline.

**Routing** (default rules appended after `sheet:*` → raster; reviewed on 4× contact sheets):

| Glob | Content |
|---|---|
| `sheet:Icons.ss/1[89]`, `sheet:Icons.ss/[2-4][0-9]`, `sheet:Icons.ss/5[0-7]` | boxes, goods, X/cross icons |
| `sheet:Icons.ss/6[3-9]`, `sheet:Icons.ss/11[89]`, `sheet:Icons.ss/12[0134]` | frames, buttons, markers, flag, crown |
| `font:*`, `ui:*` | fonts, tool icons |

Units, ships, colonies, faces (Icons.ss 0–17, 58–62, 70–117, 125–129) and Building.ss stay raster, because they
are shaded and dithered detail where ESRGAN does better.

**Review tools**:
* `python tools/enhance/vector/contact_sheet.py <job.json> out.png [cols]`: original at 4× nearest next to the
  vector render; "R" marks entries with a remap layer.
* `python tools/enhance/vector/font_sheet.py <job.json> out.png`: bitmap font vs TTF on EN/FR/DE sample lines.

A job file is what the pipeline writes with `--set vector.keep-work=1`.

**Tests**: `tests/Colonization.Enhance.Tests/Vector`. They check SVG validity and viewBox, PNG size and
registration, colours inside uniform areas, remap values, and TTF metrics (em, ascender, advance per glyph, every
glyph present, outlines inside the original cell). They skip when the .lha or a Python with the requirements is
missing.

**Licences** (the pack builder runs locally; nothing is redistributed):

| Component | Licence |
|---|---|
| `depixelize.py` / `strokefont.py` / `vectorize.py` | this repository (own implementation of the published algorithm) |
| fontTools | MIT |
| shapely (GEOS) | BSD-3-Clause (GEOS: LGPL-2.1) |
| resvg | Apache-2.0 OR MIT |
| resvg-py | MIT |
| Pillow | MIT-CMU (HPND) |

## C — pack builder CLI and raster pipeline (`--pipeline raster`)

### CLI

```
dotnet run --project src/Colonization.Enhance -c Release -- build <lha|dir> <out-pack> [--scale 4]   # enhanced-pack uses 8
    [--only <glob>[,<glob>…]] [--pipeline raster|vector] [--routing <file.json>] [--force] [--set key=value]…
dotnet run --project src/Colonization.Enhance -c Release -- routes <lha|dir> [--routing f.json] [--only …]
```

* **Incremental and resumable.** Every manifest entry stores an `inputHash`. It covers the source pixels, palette,
  scale, settings and helper script sources. Entries whose hash and files are unchanged are skipped. The raster
  pipeline writes each finished job to the manifest as it goes, so an interrupted build continues where it stopped.
  `--force` rebuilds everything.
* **Merge-safe manifest** (`PackManifest`). `Save` takes a lock file, re-reads `manifest.json` and applies only this
  instance's changes, then writes atomically. Entries from the raster and vector pipelines (or from parallel
  processes) never overwrite each other.
* **Routing** (`AssetRouting.cs`). It is an ordered glob → pipeline list (`raster`, `vector`, `none`); the last
  match wins. The defaults are `pik:*`, `sheet:*` → raster; `font:*`, `ui:*` and the flat Icons.ss globs (see the
  vector section) → vector. Overrides are read from `<out-pack>/routing.json`, then from `--routing f.json`:
  ```jsonc
  { "replaceDefaults": false,               // true drops the built-in rules
    "rules": [ { "match": "sheet:Icons.ss/7", "pipeline": "vector" }, { "match": "pik:Win", "pipeline": "none" } ] }
  ```
  `routes` prints the resolved table.
* **Cache** (`$COLONIZATION_ENHANCE_CACHE`, default `~/.cache/colonization-enhance`):
  * `venv/`: the shared Python venv, created by `PythonEnv` and pip-installed from each `tools/enhance/**/requirements.txt`.
  * `models/`: downloaded weights.
  * `work/`: per-build scratch files.

  `$COLONIZATION_ENHANCE_PYTHON` uses an existing interpreter as-is. `$COLONIZATION_ENHANCE_TOOLS` locates
  `tools/enhance` when the binary runs outside the repository.
* `enhanced-pack/` is gitignored. A pack is built from the user's own archive and must never be committed or
  distributed.

### Raster pipeline

Code: `src/Colonization.Enhance/Raster/RasterPipeline.cs` (classification, export, hashing, manifest) and
`tools/enhance/raster/`:
* `enhance_raster.py`: the job runner.
* `rasterlib.py`: de-dither, upscaler, alpha and colour fix.
* `review.py`: contact sheets and the test map.
* `settings.json`: classes.
* `models.json`: model registry.
* `compare.py`: model and settings comparisons.

The C# side groups the assets into jobs (one per source file and class) and exports indexed PNGs plus palettes.
It then runs one Python process for all jobs, so each model loads once.

**Steps per asset**
1. **De-dither** (`rasterlib.dedither`), palette-aware and run on the indexed image.
   * Which pixels qualify: those inside windows that contain exactly two palette colours, where the two colours are
     close (RGB distance ≤ `max_pair_distance`) and the pattern repeats with period 2 or 4 both horizontally and
     vertically. This covers checkerboards and 2×2/4×4 ordered dithers.
   * A second 3×3 pass catches perfect checkerboards on three-colour edges.
   * Each detected pixel is replaced by the average of its detected neighbours (kernel `[1 2 2 2 1]/8`, which
     averages any period-2/4 pattern exactly). Every other pixel is untouched, so irregular texture survives.
   * Options per class: `enabled`, `max_pair_distance`, `radius`, `periodicity`, `min_minority`, `small_checker`,
     `strength`.
   * `review/dedither/<id>.png` shows the original, the detection mask and the result.
2. **AI upscale ×4** on the GPU (PyTorch + spandrel, tiled at 384 px with overlap). If CUDA runs out of memory (the
   GPU may be shared), the tile size halves down to 64, then the upscale falls back to the CPU. At pack scale 8 the
   ESRGAN pass stays at 4× (`esrganPasses` 1; a second 4× pass only sharpened noise) and Lanczos takes it to 8×. The
   diffusion pass below supplies the detail at the full resolution.
3. **Diffusion detail pass** (`diffusion`, `tools/enhance/raster/diffuse.py`). It runs for pictures, woodcuts,
   portraits and terrain only; details are in the subsection below.
4. **Context** (`context` per class):
   * `none`: reflect padding.
   * `wrap`: the tile is upscaled in the middle of a 5×5 wrapped mosaic and cut back out, so it tiles seamlessly.
   * `terrain`: an overlay is composited onto the best-matching Terrain base tile, then wrapped. If no base tile
     matches well enough (`minContextMatch`), edge colours are bled out instead.
   * `atlas`: a whole sheet (all frames) is packed into one image with bled padding, so every frame of a sheet gets
     identical treatment.
5. **Colour fix** (`colorFix`): pulls the low frequencies back to the de-dithered source, removing model colour
   drift. **Crisp blend** (`crispBlend`): mixes in an EPX-based crisp upscale to keep outlines hard.
6. **Alpha**, computed from the original mask (index 32) and never from the model, so registration is exact. Modes:
   * `nearest`: exact pixel boxes.
   * `smooth`: bicubic mask through `smoothstep(lo, hi)`, giving anti-aliased edges.
   * `feather`: local coverage, used for the stippled terrain edge overlays, which become soft blends.

   In every mode, HD pixels farther than 2 px from any original opaque pixel stay at alpha 0.
7. **Remap layer**: `<file>.remap.png` (8-bit grey), nearest registration.
   * Value = original index for pixels whose index is in `remappable`, 255 elsewhere.
   * `remappable` defaults to `Palette.ReservedSlots` = 0–3, 17–19. Nation colours are drawn with FillRect, and no
     current `Surface.Blit` call passes a remap table, so these slots are the only run-time colours inside
     images.
   * Written only when such pixels exist. In the original data that is OpenMenu, Win, Background and Customiz.

**Classes** (`settings.json`; the first `classify` match wins):

| Class | Assets | Model | Context | Notes |
|---|---|---|---|---|
| picture | `pik:*` | fatalpixels | none | de-dither (pair distance 0.36), colour fix 0.6; diffusion 0.5 |
| woodcut | `WdCut*` | anime6b | atlas | de-dither 0.25; ultrasharp destroyed faces; diffusion 0.5 |
| portrait | `CC-*`, `Ind*`, `Mss*`, `Myr*` | anime6b | atlas | as woodcut; diffusion 0.55 |
| terrain-tile | Terrain.ss 0–11, Phys0/148 | ultrasharp | wrap | no de-dither (dither is the texture); diffusion 0.3 @4× + 0.15 |
| terrain-overlay | Terrain.ss 12+ | ultrasharp | terrain | feather alpha 0–0.6; diffusion as terrain-tile |
| terrain-feature | Phys0 rivers, mountains, hills, forests, coast, plough | ultrasharp | terrain | depixelized base 0.15 (no-squares options), outline lock, vector alpha; diffusion 0.4 @4× + 0.2 (rivers, coast 0.25) |
| terrain-resource | Phys0 0, 80–107 (roads, resources, animals) | ultrasharp | terrain | depixelized base 0.6, outline lock, vector alpha; no diffusion (it repaints the icons) |
| texture | Parch, WoodTile | remacri | wrap | de-dither 0.25 |
| sprite | other `sheet:*` (units, ships, colonies in Icons.ss) | remacri | atlas | depixelized base 0.6 (no-squares options), outline lock, vector alpha |
| sprite-face | Icons.ss 113–117 | remacri | atlas | depixelized base 0.7 (ESRGAN invents swirls in 16-px faces) |
| sprite-building | Building.ss | remacri | atlas | depixelized base 0.4, `corner_run` 1.5 (square windows), no-squares options; `alpha.borderScallop` (see below) |
| sprite-soft | Cloud.ss | remacri | atlas | depixelized base 0.5 (no outline lock), vector alpha |

**Sprites** (`vectorBase` in the class settings). Plain ESRGAN on 13–32 px sprites gave stair-stepped alpha (the
mask was upscaled per pixel) and blobby interiors. The fix reuses the vector pipeline's depixelizer
(`tools/enhance/vector/depixelize.py`, Kopf–Lischinski) through `rasterlib.vector_base`:
* **Colour base.** The sprite is depixelized and rendered at HD with resvg, giving exact palette colours inside
  smooth region shapes. The result is blended with the ESRGAN result, with `weight` as the depixelized share.
* **Alpha** (`"mode": "vector"`). The silhouette of the same depixelized shapes, anti-aliased by resvg over about
  1 HD px. It is an edge-aware upscale of the mask, so diagonals become straight lines instead of 4-px stairs.
  * Blocks whose 3×3 source neighbourhood is fully opaque or fully empty are still clamped to 255 or 0, so
    registration is unchanged.
  * Partial-alpha pixels carry the region's own colour, or the ESRGAN colour bled from the sprite's own pixels,
    so no foreign colour is premultiplied in.
* **Outline lock** (`outlineLock`). Dark outline pixels are found in the source: luminance < `dark` and at least
  `contrast` darker than a 4-neighbour or next to transparency. They are depixelized as a separate region, and HD
  pixels under that region take min(blend, depixelized colour), so 1-px dark contours stay dark and sharp.
* `options` are passed through to the depixelizer `Options` (e.g. `corner_run`, `smooth_all`).
  * All classes that use `vectorBase` set `dither_squares=0` and `prune_redundant=0`. Shaded and dithered areas
    then become smooth regions instead of 1-px squares, and L corners are no longer kept.
  * `smooth_all=1` is not used. It rounds the straight edges where lake and river pieces (Phys0) meet the tile
    border, and it rounds building windows.
  * A slight blur (1 HD px) of the base only made sprites look soft.
* `vectorBase` also applies to Phys*.ss (terrain-feature: resources, forests, hills, rivers) in the terrain
  context, and to Cloud.ss.
* **Grid alignment of alpha edges.** This is the share of HD alpha transitions on a source-pixel boundary:
  1.0 = nearest, about 0.25 = random. Medians per sheet, before → after round 2:

  | Sheet | Before | After |
  | --- | --- | --- |
  | Icons | 0.47 | 0.44 |
  | Phys0 | 0.71 | 0.42 |
  | Building | 0.58 | 0.54 |
  | Cloud | 0.57 | 0.31 |

  Building stays higher by design, because windows and walls stay square.
* The renderer draws unit outlines itself, as a dilation of the HD alpha. The outline lock only keeps the sprite's
  own dark contour lines sharp.

Alternatives evaluated on zoomed 4× crops (units 75/102/103, ship 5, colony 0, face 113, Building 3/8/9/12/13/20,
Phys0 5/16/40/66/81/87/98, Cloud 2):
* **remacri** or **fatalpixels** alone: fatalpixels repaints faces and riders with invented detail.
* **nxbrz** (ESRGAN trained on xBRZ): clean but soft and flat. As an alpha source it was about as smooth as the
  depixelized silhouette.
* **xBRZ** itself: the `xbrz.py` package needs a C++ build that fails here, so it was not used.
* **Pure depixelize**: crisp but flat. Building roofs lose their texture.

The blends kept outline crispness and alpha smoothness from the depixelized base and texture from ESRGAN. The
raster input hash includes `depixelize.py` and `vectorize.py` (the vector files it imports), so changing them rebuilds
the raster entries.

### Diffusion detail pass

An ESRGAN upscale alone sharpens what is there, so the pack looked "smoothed" rather than redrawn. The diffusion pass
adds painted detail at the pack resolution while keeping composition and registration:
* **Model.** It uses `StableDiffusionControlNetImg2ImgPipeline` (diffusers, fp16 on CUDA, about 3.5 GB VRAM) with
  DreamShaper 8 (an SD 1.5 fine-tune) plus ControlNet 1.1 Tile.
  * The ESRGAN result is both the img2img input and the control image. ControlNet Tile pins the local structure,
    and the denoise `strength` sets how much is repainted.
  * The scheduler is DPM++ 2M Karras, 30 steps. The safety checker is off.
  * Plain SD 1.5 changed almost nothing at strength 0.4. DreamShaper added real brushwork, faces and fabric.
* **Tiling.** The image is processed in 768-px tiles with 128-px overlap and feathered blending (Ultimate SD
  Upscale style). The seed is fixed (class `seed` + a hash of the asset key + tile index), so builds are
  deterministic.
* **Prompts.** Each class has its own prompt, and `assets` globs can override it per asset. Pictures get "detailed
  oil painting of …" with a per-screen subject. Woodcuts get "hand-carved 16th century woodcut engraving, sepia".
  Portraits get "oil painting portrait of …". Terrain tiles get "hand-painted top-down <terrain> texture, painterly
  game map".
* **Composition is kept** by the class colour fix after the pass (low frequencies come from the source),
  ControlNet Tile, and strength ≤ 0.55.
  * Lettering is protected by `keep` rectangles (source px), which restore the ESRGAN result there. The OpenMenu
    title uses one.
  * The remap layer and alpha are computed from the original indices and mask, so they are not affected.
  * Check: the HD image box-downscaled to the original size has a luminance SSIM against the original of about
    0.98 for portraits and about 0.975 for Europe.pik (`DiffusionTests`).
* **Terrain.**
  * Tiles are diffused as a wrapped mosaic with circular padding on every UNet, VAE and ControlNet convolution. After
    every denoising step, the centre latent cell is copied to all cells. The result is exactly periodic
    (`wrapError` 0.0).
  * Averaging the cells instead reduced the noise variance and gave flat results.
  * At 8× a 16-px tile fills SD's whole receptive field, and it invented abstract, saturated shapes (swamp,
    prairie, tundra). Terrain classes therefore diffuse at `workScale` 4 on a mosaic of at least 512 px, using an
    anti-abstract negative prompt, strength 0.3 and cfg 5. They are then Lanczos-resized to 8× and refined by a
    `second` pass at strength 0.15.
  * The marsh (6) and cactus desert (8) tiles use 0.2, so their objects keep their shapes.
  * Overlays and Phys0 features are diffused in their terrain context the same way.
  * At 0.5, river pieces turned into glyph-like shapes, so rivers and coast use 0.25.
* **Sprites** (units, ships, buildings, faces, resources) have no diffusion. At 13–32 px the pass repaints what
  they are. At 8× they use the existing ESRGAN + depixelized-base pipeline, and zoomed crops matched the 4× quality.
* `--set diffusion=0` skips the pass (fast builds and CI). The entries' method and hash reflect it, so a later
  build with diffusion rebuilds them.
  * The entry `method` records the pass, e.g.
    `esrgan-4x:ultrasharp+sd:dreamshaper8+cn-tile@0.3/x4+0.15+wrap+colorfix`.
* Weights download to `<cache>/models/hf` (`HF_HOME`, about 4 GB) on first use and are never committed.

| Key | Model | Licence |
|---|---|---|
| dreamshaper8 | Lykon/dreamshaper-8 (SD 1.5 fine-tune) | CreativeML OpenRAIL-M |
| sd15 | stable-diffusion-v1-5/stable-diffusion-v1-5 (evaluated, not used) | CreativeML OpenRAIL-M |
| tile | lllyasviel/control_v11f1e_sd15_tile (ControlNet 1.1 Tile) | OpenRAIL |

**Overrides.** `<out-pack>/raster-settings.json`, or `--set raster.settings=<file>`, is merged over `settings.json`:
* Classes are merged key by key.
* Override `classify` rules are checked first.
* `"class": "skip"` excludes assets.

`--set review=0` turns off the review output.

**Models**: downloaded on first use from the URLs in `models.json`. Weights are never committed.

| Key | Model | Licence | Used for |
|---|---|---|---|
| fatalpixels | 4x-Fatal-Pixels (twittman) | CC-BY-NC-SA-4.0 | pictures |
| anime6b | RealESRGAN_x4plus_anime_6B (Xintao Wang) | BSD-3-Clause | portraits, woodcuts |
| ultrasharp | 4x-UltraSharp (Kim2091) | CC-BY-NC-SA-4.0 | terrain (its generated texture tiles seamlessly) |
| remacri | 4x_foolhardy_Remacri | CC-BY-NC-SA-4.0 | sprites, textures |
| nxbrz | 4x-NXbrz | CC-BY-NC-SA-4.0 | evaluated, not used (too flat) |

Several of these models are licensed for non-commercial use only. That is acceptable for a pack the user generates
locally and never distributes. A redistributable build would have to switch those classes to anime6b (BSD).

**Review output** (`<out-pack>/review/`, not part of the contract):
* `<class>/<id>.png`: contact sheets, with the original at 4× nearest beside the HD result over a checkerboard.
* `dedither/`: de-dither before/after images.
* `terrain/seams.json`: for every wrapped tile, `wrapError` = mean difference between the tile and its
  neighbours in the upscaled mosaic. `ok` means ≤ 0.01. With the periodic diffusion every tile measures 0.0.
* `diffusion-before-after/`: full-resolution crops per class (ESRGAN only vs with the diffusion pass). They come from the quality review, not from the builder.
* `terrain/testmap-{original,hd}.png`: a region of Amer2.mp rendered with base tiles plus edge overlays, for a
  visual seam check.

**Tests**: `tests/Colonization.Enhance.Tests`.
* `CoreTests.cs`: manifest merge and scale handling, routing defaults and overrides, raster class rules.
* `Raster/RasterPipelineTests.cs`: builds a small pack (Terrain.ss, some Phys0 and Icons frames, CC-00, Cloud.ss,
  Win, Icons 75/113, Building 42) with `diffusion=0`. It checks HD size = original × 4, alpha registration against the original mask, remap values,
  terrain seams (`seams.json` plus wrap-edge step versus interior steps), sprite edges that are not grid-aligned
  stair-steps, dark 1-px outlines that stay dark, a scalloped (not straight) canopy edge where Building 42 touches
  its frame border, contact sheets and incremental rebuilds. It is skipped without the .lha or a Python with torch
  and spandrel.
* `Raster/DiffusionTests.cs`: builds Terrain.ss/4 and CC-00 at scale 8 with diffusion. It checks the method,
  composition (luminance SSIM of the downscaled HD image ≥ 0.9 for portraits, ≥ 0.6 for the all-texture grass tile;
  mean luminance within 0.03) and an exactly periodic terrain tile. It is skipped unless the diffusion weights are
  cached.
* Both fixtures take a cross-process lock (`<cache>/enhance-tests.lock`, held until the test process exits), so
  concurrent `dotnet test` runs don't race on the bin-dir packs, the shared work dir or the GPU.

**Clipped foliage (Building.ss)**: many original Building.ss frames cut trees and canopies off at the frame box
(e.g. frames 21, 37, 42). At 1× the dithering hides the straight edge; with a smooth HD alpha it shows as a hard
vertical/horizontal cut in the colony view. `alpha.borderScallop` (`depth` 1.5 source px, `period` 3) fades the HD
alpha near a frame border along a jittered leaf-bump profile, seeded per asset key, wherever the border source
pixel is foliage (green dominant). Walls, roofs and other non-green border content keep their exact edge, and
registration is unchanged everywhere else.

**Known limitations**
* Gradients dithered with three or more colours (e.g. the sea in Europe.pik) are only partly smoothed: the detector
  only accepts two-colour windows.
* Terrain overlays become soft blends rather than the original stipple. This is intentional.
* Diffusion on woodcuts is subtle and slightly softens the engraved lines. Small Phys0 pieces (rivers, coast) get
  little added detail at the strengths that do not invent shapes.

**Build time.** On an RTX 3070 (8 GB, shared) with a 16-core CPU, the full scale-8 pack (`enhanced-pack/`, 563
entries) takes 26 min.
* The raster pipeline builds 471 entries in 83 jobs in 26 min. Of these, 305 entries get the diffusion pass:
  * pictures: about 45–55 s each;
  * woodcuts: about 26 s;
  * portraits: 5–27 s;
  * the 108 Terrain.ss frames: about 2 min.
* The vector pipeline builds 92 entries in 1 s.
* With `--set diffusion=0` the raster pipeline takes about 1 min.
* The pack is 89 MB, plus 88 MB of review output. A rerun with nothing changed takes under 1 s.
