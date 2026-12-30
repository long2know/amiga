# Colonization (Amiga AGA) — format specification

Reverse-engineered from `Colonization_v1.1_AGA_0452.lha` (WHDLoad install of MicroProse's 1995
Amiga AGA release). Every format below is implemented in `src/Colonization.Formats` and verified
against all shipped files. Addresses refer to the relocated executable image (base `0x10000`, see
`analysis/hunkmap.json`).

The game reads these formats at run time through `GameAssets`; `src/Colonization.Extract` exports them to
ordinary files ([README](../README.md)). Save files: [SAVEFORMAT.md](SAVEFORMAT.md); globals:
[GLOBALS.md](GLOBALS.md); port status: [PORTING.md](PORTING.md).

## Container layers

| Layer | Details | Implementation |
|---|---|---|
| `.lha` | LHA level-1 headers, `-lh5-` (186 entries) and `-lh0-` (15); ISO-8859-1 names (`Français`); CRC-16 per entry | `Archive/LhaArchive.cs` |
| RNC ProPack method 1 | 133 of the data files. 18-byte header `RNC\x01`, BE unpacked/packed sizes, CRC-16 (poly 0xA001) of both; LSB-first bit stream over LE 16-bit words, 3 Huffman tables per chunk, byte-aligned literal runs. The game's own copy of the unpacker is at `0x16F7A` (hunk10). | `Compression/RncDecompressor.cs` |
| Hunk executable | `data/Colonization`: 98 hunks (96 CODE, 2 DATA), 9,141 RELOC32 entries; SAS/C small-data model with `A4 = DATA hunk + 0x8000 = 0x7B2D8` | `Amiga/HunkExecutable.cs` |

## Graphics

### Palettes (`*.pal`, `.pik` tail)
32 × big-endian `0x00RRGGBB` (128 bytes). Slots **0–3** (Intuition UI pens) and **17–19** (mouse
pointer) are never loaded from files — the flag table at `0x735A0` makes the palette loader
(`FUN_0001420A`) skip them, and the files hold magenta placeholders there. On pre-V36 Kickstart the
game sets pens with `SetRGB4` (`0x13EB2`): `#226688 #FFFFFF #000000 #DD5511`; on V36+ they come
from Workbench preferences (the screen has no `SA_Colors` tag). The exporter substitutes those pens
and the default pointer colours.

Which palette an image uses:

| Asset | Palette | Evidence |
|---|---|---|
| `Background.pik` | `AGA.pal` | `FUN_00019148` loads "AGA" + ".pal" via 32× `SetRGB32`, then draws "Background" |
| `Ccbkgd.pik`, `CC-*.ss` | embedded in `Ccbkgd.pik` | strings `CC-`/`CCBKGD` used together (Continental Congress) |
| `Customiz.pik` | embedded | |
| everything else | `Viceroy.pal` | loaded at start-up in `FUN_00035220` (hunk54) |

`Remap.dat` and the 256-byte table in 40384-byte `.pik` files map PC VGA colour indices to the
Amiga's 32 colours (the game's data derives from the PC version).

Nation colours: the @COUNTRY colour (0x76CDA: England 12, France 9, Spain 14, Netherlands 13) is a PC
colour index. FUN_00014eae fills through the current remap (0x799E8, installed by FUN_0001420a from
palette buffer + 0x80), which for Viceroy.pal is `Remap.dat` (loaded at start-up into 0x792FC, buffer
built by FUN_000159dc). `Remap.dat[0..15]` = 29,11,6,11,15,0,5,20,12,28,6,30,22,0,21,8, so England draws
Viceroy colour 22 (#AA7744, tan), France 28, Spain 21 and the Netherlands colour 0 (on AGA a Workbench
pen; the pre-V36 SetRGB4 values at 0x13eb2 only apply to Kickstart < 36). No code changes the remap or
pens 4-31 at run time, so the tan England boxes are the original's. The table itself is runtime state:
FUN_0003a532 sets the withdrawn "REF" nation (0x7A4AE) to colour 15 at the declaration (0x3b894) and
when loading a declared game (0x335a0); FUN_0003a544 restores the defaults (0x335a8). The port reads
it through `GameRules.NationColour(owner, header)`.

### Full-screen pictures (`*.pik`, RNC-packed)
Plane-sequential bitplanes, 5 planes, 40 bytes/row.

| Unpacked size | Layout |
|---|---|
| 40000 | 320×200, no palette |
| 40384 | 320×200 + 256-byte remap + 128-byte palette |
| 51200 | 320×256 (`Background.pik`) |

### Sprite sheets (`*.ss`, RNC-packed) — 72 sheets, 517 frames
```
u16  frameCount
frameCount × { u32 offset; i16 x; i16 y; u16 width; u16 height }      // directory
frame @ offset (24-byte header):
  u16 width, height, bytesPerRow     ; bytesPerRow = ceil(width/16)*2
  i16 x, y                           ; placement / hot-spot (same as directory)
  u16 flags                          ; 0x0020 = a mask plane follows the colour planes
  u8  storedPlanes, depth (=5)
  5 × { u8 plane, u8 mode }          ; mode 1 = use stored plane N, 2 = all ones, 3 = all zeros
  storedPlanes × (bytesPerRow*height) plane-sequential data, then the mask plane (1 = opaque)
```
Constant planes are omitted, e.g. woodcuts store 4 planes and force plane 4 to ones (colours
16–31); `Parch.ss` stores none (all pixels = index 20, parchment `#CCBB99`).

Terrain.ss: frames 0–11 are 16×16 base tiles, 12–107 are masked edge/blend overlays positioned
inside the 16×16 cell by `(x, y)`.

### Tool icons (`ToolIcons.dat`, `ToolIcons2.dat`)
Image data for 18 Intuition `Image` structs at `0x73FA2`: 17×15, depth 2, 4 bytes/row,
plane-sequential, 120 bytes each. Colours are UI pens 0–3. The second set is chosen by a
screen/pen check in `FUN_00017D4C`.

### Fonts (`Fonts/fonttiny/{6,8}`, `Fonts/fontintr/9`)
Standard AmigaOS diskfont hunk files (`DiskFontHeader` + `TextFont`, `FPF_PROPORTIONAL`), exported
as a 1-bit strike PNG plus per-glyph `bitOffset/bitWidth/spacing/kerning`.

## Audio

### Music (`Col*.mod`, RNC-packed) — "The Player 4.1A" (`P41A`)
```
"P41A" u8 realPatterns u8 positions u8 samples u8 0
u32 trackDataOffset, trackTableOffset, sampleDataOffset        ; relative to byte 4
samples × { u32 addr; u16 lenWords; u32 loopAddr; u16 loopLenWords; u8 0; u8 vol; i16 finetune*74 }
track table: positions × 4 × u16 offsets into track data
track event (4 bytes): note*2 | sampleHi, sampleLo<<4 | effect, param, c4
   c4 1..127 = skip rows, >=128 = repeat event (256-c4) times
   first byte 0x80 = back-reference: replay (c2+1) events from trackData + (c3<<8 | c4)
```
Converted losslessly to 31-sample "M.K." ProTracker modules (one pattern per position). The
conversion was cross-checked against libxmp's independent P41A loader: **0 differences** in pattern
events and sample data for all 23 songs. `Snd.bin` is the 68k replay routine itself (jump table
at offset 0; `+0x18` plays an effect).

Songs end with `F00` (stop); `ModPlayer` honours it.

### Sound effects (`<n>.8`, RNC-packed)
Raw signed 8-bit mono PCM. `Snd.bin` holds 32 effect descriptors (22 bytes each at `+0x2080`), all
with period **428** and volume 64 → PAL `3546895 / 428 = 8287 Hz`.

### Sound event codes (dispatcher `FUN_00016182`, hunk09)

| Code | Meaning |
|---|---|
| 0 / 2 | stop all / stop music |
| 1, 3 | set music volume |
| 8 | query "music playing" |
| 0x20–0x3F, 0x8022, 0x8023 | play `Col<n>.mod` (table in `SoundCatalog.MusicEvents`) |
| 0x40–0x5D | play effect `<n>.8` on channel 2 (0x41→64, 0x50/0x51→79; 0x46, 0x47, 0x59, 0x5A silent) |

The effect table reproduces exactly the set of `.8` files shipped, which independently confirms it.

## Text

ISO-8859-1. Script files (`Game*.txt`, `Pedia*.txt`, `Labels*`, `Menu*`, `Names*`, `WoodCut*`, …)
consist of sections starting with `@NAME`; leading `@key=value` lines are directives (`@width=300`);
bodies use `^` (centred line), `{…}` (highlight) and `%STRINGn`/`%NUMBERn` substitutions.
`.cat` files (RNC-packed) index them: repeated `{ u8 len; char name[len]; u32 BE offset }` where
`offset` points just past the `@NAME\n` header. Languages: ENG, FRE, GER.

## Data

| File | Format |
|---|---|
| `Amer2.mp` | Little-endian (PC heritage): `u16 width=58, u16 height=72, u16 4`, then 3 layers of 58×72 bytes (layer 0 = terrain) |
| `America.mov` | World-generation cache read/written by hunk35 (`FUN_00027C0E`/`FUN_00027C98`) as records of 270, 270 and 32 bytes (buffers `0x80DA2`, `0x80EB0`, `0x80752`); land/sea region route bits and per-area statistics, see *Map encoding* below |
| `Tribe.txt` | `@<n>` sections of `x,y` coordinate lists (inferred: per-tribe village sites; read by hunk91 "TRIBE") |
| `Colony.txt` | Colony names (+ founding year) per nation |
| `FileList.dat` | Text list `Colonization Disk N:Exe/<file>` used by the loader for disk swapping |
| `Debug.txt` | Developer MOTD text (founding-father balance notes) |

## Map encoding (World/, hunks 18, 28, 35, 47, 52, 72, 73)

The map is 58×72 tiles, stored row-major. The outer ring (x = 0, W−1 or y = 0, H−1) is never shown.
The playable range is 1..W−2 × 1..H−2. `Amer2.mp` holds layers 0–2. The save file holds all four layers
(see [SAVEFORMAT.md](SAVEFORMAT.md)). Loader FUN_0002b0ae (hunk72) requires header word 3 ≤ 4.

**Layer 0: terrain (0x77036)**

| Bits | Meaning |
|---|---|
| 0x1F | Type. Land 0–7 = tundra, desert, plains, prairie, grassland, savannah, marsh, swamp. 8–15 = the same with forest (boreal … tropical). 16–23 = a second forest tier, folded to 8–15 by the generator. 0x18 = arctic, 0x19 = ocean, 0x1A = sea lane / high seas. |
| 0x20 | Hills. Combined with 0x80 (`raw & 0xA0 == 0xA0`) it means mountains. The effective types are 0x1C (hills) and 0x1B (mountains), see FUN_0002513a. |
| 0x40 | Minor river. |
| 0x80 | Major river when 0x20 is clear. |

Forest on a hills tile is dropped at generation time. Water is type ≥ 0x19 (out of bounds reads as 0x19).

**Layer 1: flags (0x7703A)**

| Bit | Meaning |
|---|---|
| 0x01 | Unit present |
| 0x02 | Settlement (colony or native village) |
| 0x04 | Resource used up. Silver becomes a depleted mine; any other resource disappears. Also set on fish with no land within the 20-tile radius. |
| 0x08 | Road |
| 0x10 | Worked by a colony |
| 0x20 | Pacific water. Water reached scanning east from x = 1 up to W/2 (random maps) or W−16 (America). |
| 0x40 | Plowed |

Roads and colonies both satisfy `flags & 0x0A`, which gives movement cost 1.

**Layer 2: area and owner (0x7703E).** The low nibble is the connected area id 0–15 from the labeller (hunk53).
Area 1 is the main ocean. The high nibble is the owner nation, 0xF = none. Owners ≥ 4 with flag 2 are native tribes.

**Layer 3: visibility (0x77042).** Bit `0x10 << player` means explored by European player 0–3.

**Resources (FUN_000212c2).** They are derived, not stored. Inputs:
- h = (seed + 17·(x>>2) + 19·(y>>2) + 31·forest) & 15, where seed is 0x7706A and forest means `raw & 0x3F` is in 8..23.
- p = (x&3)·4 + (y&3).

A tile has a resource when p = h or p = h^10. It never has one on a settlement tile or when the seed is 0.
The kind comes from the effective type:

`[6,1,2,3,4,5,6,6, 9,1,8,9,10,10,6,6, 9,1,8,9,10,10,6,6, -,7,-,12,13]`

0 is mapped to 6 (minerals); indices are the @RESOURCE rows.

**Rumours (FUN_000213a6).** A rumour exists on unowned non-water, non-arctic tiles where p = (seed + 17·(x>>2) + 19·(y>>2) + 8) & 31.

**Display mode 0x77068 (FUN_00021430).** Mode 2 shows forest as `(t&7)|8`. Mode 3 hides forest (`t&7`).

**America.mov / route maps (hunk35, FUN_000279a8).**
- Records 1 and 2 (0x80DA2 land, 0x80EB0 sea) are 15×18 4×4-tile regions at byte rx·18+ry. Bit d (N, NE, E, … directions) is set when the neighbouring region's centre is reachable within 1..7 path steps.
- Record 3 (0x80752) is 16 big-endian words. Bytes 0–15 count the plains, prairie, grassland and savannah tiles in each area. 0x80D82 holds the land tiles per area.

**Renderer (hunk73, FUN_0003d08c)**

Sheets:
- `Terrain.ss`: frames are 0-based. The base is frame BaseFrame(t), and edge blends are 12 + 8·BaseFrame(t) + i.
- `Phys0.ss`: frame numbers are 1-based and always drawn at (cx−8, by−15).

Phys0 frames:

| Frames | Use |
|---|---|
| 1+m / 17+m | Major / minor river. m is the neighbour mask N=8, S=4, W=2, E=1; 0 is drawn as 15. |
| 33+m / 49+m | Mountains / hills joined to neighbours of the same relief |
| 65+m | Forest |
| 81 | Lone road |
| 82+d | Road towards direction d |
| 90+r | Resource r |
| 104 | Rumour |
| 109+q+4·c | Coast quarters (c = corner code) |
| 141+i / 145+i | River mouths |
| 149 | Unexplored |
| 150 | Plowed |
| 151+k | Special coasts |

Zoom levels are 0–3 (tile = 16 >> zoom). At higher zoom levels, detail layers are omitted in this order:
- edge blends and resources only at zoom 0
- roads up to zoom 1
- relief up to zoom 2
- forest and river masks up to zoom 3

Radius mode (0x77064) draws a 5×5 window and hides tiles outside the radius. Radius values:
- r1: |dx|+|dy| ≤ 1
- r2: both |dx| and |dy| < 2
- r3: the r2 square plus |dx|+|dy| ≤ 2
- r4: either |dx| or |dy| < 2

Minimap (FUN_000215f6): 2×2 pixels per tile at (240, 7), colour table 0x770CC indexed by the effective type. Unexplored tiles use colour 0.
