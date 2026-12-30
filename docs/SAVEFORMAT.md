# Save file format (COLONYnn.SAV)

Reversed from the Amiga AGA v1.1 executable. Code: `FUN_00031d30` (save), `FUN_00032b02` (load),
`FUN_00032966` (header-only read for the slot list), all in hunk54; UI wrapper in hunk33. C# model and
serializer: `src/Colonization.Game/State/` (`SaveGame`, `GameState`). Semantics marked **(PC)** come
from the PC format documentation (nawagers/Colonization-SAV-files). The Amiga file has the same layout,
so those labels are cross-references and were not confirmed in Amiga code. Everything else cites the
Amiga function that reads or writes the field. Fields with unknown meaning keep their address as the
name (e.g. `Word46C`). They are still preserved exactly.

Both hosts write these files unchanged: the desktop host to its saves folder ([HOST.md](HOST.md)), the web host
to a per-browser folder on the server ([WEB.md](WEB.md), *Saves*), so files can be moved between them. The
globals behind each block are listed in [GLOBALS.md](GLOBALS.md); see also [ARCHITECTURE.md](ARCHITECTURE.md)
and [PORTING.md](PORTING.md).

No original save file was available, so the layout is checked by round-trip tests on synthesized states
(`tests/Colonization.Game.Tests/StateTests.cs`). The tests also check that the record counts land at
file offsets 0x2A/0x2C/0x2E, which agrees with the PC documentation.

## How the file is written

The save is a series of raw memory dumps of globals, written with `FUN_000121b4` (fwrite) or
`FUN_00015cae` (in 32000-byte chunks).

* Before writing, the code byte-swaps each field listed below with `FUN_000138f6` (n words) or
  `FUN_00013930` (n longs), and swaps it back afterwards. The file is therefore **little-endian**,
  matching the PC version.
* Multi-byte data that is *not* listed stays in 68000 order. Examples: bitsets accessed bytewise, and
  the native-unit turn word at unit +0x12.
* On load, if the raw version bytes are `49 00`, swapping is enabled. Otherwise the loader assumes an
  unswapped (big-endian) file. `SaveGame.Read` accepts both; `SaveGame.Write` emits little-endian by
  default.

Load result codes (`SaveLoadResult`), held in d7 in FUN_00032b02:

| Code | Meaning |
|---|---|
| 0 | OK |
| 1 | I/O error |
| 2 | Bad magic, or version newer than DAT_00076c64 |
| 3 | Version older than DAT_00076c64 |
| 4 | width×height ≠ the allocated map size DAT_0007705a |

After loading, the game sets:
* DAT_00077dc6/77dc4/77dc8 = OptionFlags & 2/4/8 (sound options; calls FUN_00016182(1) if any is 0).
* Reseeds the RNG from the timer (FUN_00040402).
* Calls FUN_0003a532 or FUN_0003a544 depending on 0x7A45F bit 0.

## Sequence

| File offset | Size | Source (address) | Swapped | Content |
|---|---|---|---|---|
| 0x000 | 10 | DAT_00077950 | – | `"COLONIZE\0"` plus 0x1A (FUN_00015c7a writes string+NUL+0x1A; FUN_00015c42 reads to NUL then skips 1 byte) |
| 0x00A | 2 | DAT_00076c64 | w | version = 0x0049 |
| 0x00C | 4 | 0x80D4C, 0x80D4E | 2w | map width (58), height (72), including the 1-tile border |
| 0x010 | 0x8E | 0x7A45C | see below | game globals (`GameHeader`) |
| 0x09E | 0xD0 | 0x7A4EA | 4×(w +0x32) | 4 player records × 0x34 (`Player`) |
| 0x16E | 0x18 | 0x7A5BA | 12w | 4 saved map views × 6 (`PlayerView`) |
| 0x186 | C×0xCA | 0x7A8FE | per record | colonies, C = 0x7A47A |
| … | U×0x1C | 0x7CEDE | per record | units, U = 0x7A478 |
| … | 0x4F0 | 0x7EFCA | per record | 4 European nation records × 0x13C |
| … | D×0x12 | 0x7F870 | per record | native dwellings, D = 0x7A476 |
| … | 0x270 | 0x7FE58 | per record | 8 tribe records × 0x4E |
| … | 727 | various | see below | "reports" block (`ReportState`) |
| … | 4×W×H | *(0x77036), *(0x7703A), *(0x7703E), *(0x77042) | – | map layers, size DAT_0007705a |
| … | 0x10E | 0x80EB0 | – | sea-route chunk map |
| … | 0x10E | 0x80DA2 | – | land-route chunk map |
| … | 0x20 | 0x80752 | 16w | |
| … | 0x20 | 0x80D82 | 16w | |
| … | 4 | stack local | l | uninitialised garbage, discarded on load (`TailState.Padding`) |
| … | 4 | 0x826C2 | l | |
| … | 2 | 0x7706A | w | |
| … | 0x378 | 0x7F4DA | 4w per route | 12 trade routes × 0x4A |
| … | 8 + 4 + n | — | port only | optional `"PORTEXT1"` + length (l) + `GameState.Extension` |

**Port extension.** The original keeps some session state only in RAM: the random seed (0x79268), the AI
planning globals (goal tables 0x81EAC/0x822AC, needs 0x8251E, …, `AiState`) and the rumour counters
(0x777F4/5). After loading, FUN_00032b02 reseeds from the timer (FUN_00040402), so a reload never replays the
same game. Saves written by the port append these as a trailing block (`Logic/Game/SessionRuntime`) that the
original loader never reads, because it stops after the trade routes. A loaded game with the block continues
exactly like the saved session. Original saves without the block get the timer reseed, as in the original.

The four map layers are 58×72 = 4176 bytes each (DAT_0007705a = 0x1050, set by new-game init
FUN_00034768). On load, if no map is allocated yet, FUN_0003c3f2 allocates one of the file's size.

## Game globals 0x7A45C..0x7A4E9

Swapped: 19 words 0x7A45C..0x7A481 and 36 words 0x7A49E..0x7A4E5. New-game values are from
FUN_00034768.

| Address | Size | C# | Meaning / evidence |
|---|---|---|---|
| 0x7A45C | w | HintFlags | Bits 1 and 2 are set once by advisor code while turn < 20 |
| 0x7A45E | w | GameFlags | 0xC280 at new game. Bit 0x20 = whole map visible (tested against 0x7A472). 0x7A45F bit 0 selects FUN_0003a532/544 after load |
| 0x7A460 | w | Flags460 | Masked with 0xFC00, then bits 1/2/0x80 set |
| 0x7A462 | w | OptionFlags | 0xE at new game; bits 2/4/8 are sound options (see above) |
| 0x7A464 | w | StartParameter | Parameter 1 of FUN_00034768 |
| 0x7A466 | w | Year | 1492 at new game |
| 0x7A468 | w | Season | 0 spring, 1 autumn (@SEASONS) |
| 0x7A46A | w | Turn | |
| 0x7A46C | w | Word46C | Boolean |
| 0x7A46E | w | ActiveUnit | Selected unit index, compared with 0x7A478 |
| 0x7A470 | w | CurrentPlayer | Indexes 0x7A502+n×0x34 and the nation records |
| 0x7A472 | w | ViewNation | Visibility mask `0x10 << n` |
| 0x7A474 | w | HumanNation | |
| 0x7A476 | w | DwellingCount | Max 0x54 (FUN_0005609e) |
| 0x7A478 | w | UnitCount | Max 300 (FUN_00024036; a human player is limited to 0x124) |
| 0x7A47A | w | ColonyCount | Max 0x30 (FUN_00060f62) |
| 0x7A47C | w | TradeRouteCount | Trade-route code (hunk39) |
| 0x7A47E | w | Word47E | Tested together with 0x7A480 by end-of-turn code |
| 0x7A480 | w | Word480 | −1 at new game |
| 0x7A482 | b | Difficulty | @DIFFICULTY |
| 0x7A483 | b | Byte483 | 0 at new game; elsewhere year/100 |
| 0x7A484 | b | Byte484 | random(0..8) at new game; elsewhere year%100 |
| 0x7A485 | 25 b | FatherOwners | One byte per founding father; 0xFF = not yet joined |
| 0x7A49E | 3 w | Words49E | |
| 0x7A4A4 | 4 w | Words4A4 | −1 at new game |
| 0x7A4AC | w | Word4AC | 0 at new game |
| 0x7A4AE | 3 w | Words4AE | −1 at new game |
| 0x7A4B4 | w | Word4B4 | 0 at new game |
| 0x7A4B6 | 8 w | RoyalForce | From difficulty d: 8d+15, 5d+5, 3d+2, 6d+2, 0,0,0,0. Inferred to be regulars, dragoons, artillery and men-o-war |
| 0x7A4C6 | 16 w | GoodsSeeds | random(600..1000) for each goods (FUN_00040406) |
| 0x7A4E6 | 4 b | EventFlags | Bitset; flag n is at byte (n−1)>>3, bit (n−1)&7 |

## Player record (0x7A4EA + n×0x34)

| Off | Size | Meaning |
|---|---|---|
| +0x00 | 24 | Leader name (the slot list copies it) |
| +0x18 | 24 | Country name |
| +0x30 | b | – |
| +0x31 | b | Control: 0 = human (FUN_00024036, FUN_00026fd6); 2 = no starting units (FUN_00034768) |
| +0x32 | w (swapped) | 0 at new game |

`PlayerView` (0x7A5BA + n×6): FUN_00023844 saves DAT_00077056, DAT_00077058 and DAT_0007705e into it;
FUN_0002386a restores them.

## Colony (0x7A8FE + i×0xCA)

Founded by FUN_00060f62 (hunk93) and removed by FUN_000612ae. Swapped fields: words +0x90 and +0x92,
17 words +0x98..+0xB9, and longs +0xC2 and +0xC6.

| Off | Size | Meaning |
|---|---|---|
| +0x00/+0x01 | b,b | x, y |
| +0x02 | 24 | Name |
| +0x1A | b | Owner nation; 0x806A8[owner] is incremented and decremented with it |
| +0x1B, +0x1D | b | 0 at founding |
| +0x1C | b | Flags. Bit 0x40 is set when the site test FUN_00020fba == 1; in that case production starts at 6 (Docks) instead of 0xF |
| +0x1E | b | – |
| +0x1F | b | Population (number of colonists inside) |
| +0x20 | 32 b | Occupation per colonist (@JOB) **(PC)** |
| +0x40 | 32 b | Specialty per colonist (@JOB) **(PC)** |
| +0x60 | 16 b | 4-bit per-colonist counters **(PC: time)** |
| +0x70 | 20 b | Tile assignment; all 0xFF at founding |
| +0x84 | 6 b | Buildings bitset: bit n = byte n/8, bit n%8 (@BUILDING); cleared, then filled by FUN_0004e186 |
| +0x8A | 2 b | Custom-house goods bitset **(PC)** |
| +0x8C..+0x8F | 4 b | 0, 0xFF, 0, 0 at founding |
| +0x90 | w | 0 at founding |
| +0x92 | w | Hammers |
| +0x94 | b | Current production |
| +0x95..+0x97 | 3 b | 0 |
| +0x98 | w | 0 |
| +0x9A | 16 w | Stock per goods |
| +0xBA | 4 b | Per European nation; 1 at founding |
| +0xBE | 4 b | Per European nation; FUN_0004d50a |
| +0xC2 | l | 0 at founding **(PC: bells)** |
| +0xC6 | l | 100 at founding |

## Unit (0x7CEDE + i×0x1C)

Created by FUN_00024036 (hunk27). Swapped fields: words +0x18 and +0x1A.

| Off | Size | Meaning |
|---|---|---|
| +0 / +1 | b,b | x, y; 0xFF = unplaced. **(PC)** Off-map Europe codes: 243 = sailing to Europe, 239 = in Europe, 235 = leaving Europe |
| +2 | b | Unit type (@UNIT) |
| +3 | b | Low nibble = owner nation; high nibble kept as-is |
| +4, +5 | b | 0 |
| +6 | b | Home index from FUN_0004dbe0 (0xFF = none). For natives this is the home dwelling; FUN_00056156 deletes or renumbers units when a dwelling is destroyed |
| +7 | b | 0x58 at creation |
| +8 | b | Orders (@ORDERS) |
| +9/+0xA | b,b | Destination x, y (set to the nation's Europe entry point) |
| +0xB | b | – |
| +0xC | b | Holds in use |
| +0xD..+0xF | 3 b | 6 cargo-type nibbles **(PC)** |
| +0x10..+0x15 | 6 b | Cargo amounts. Natives keep the creation turn in +0x12 (big-endian word); +0x14 = 0 for wagons; +0x15 = tools (pioneer = 100) |
| +0x16 | b | 0 |
| +0x17 | b | Specialty (@JOB). Non-person units get 0x1C; Cont. cavalry/army get 0x15 |
| +0x18 / +0x1A | w,w | Linked-list indices (−1 = none) |

## European nation (0x7EFCA + n×0x13C)

Swapped fields: 4 words +0x0C, word +0x16, 2 words +0x1E, 3 longs +0x22, 2 words +0x2E, word +0x46,
word +0x4A, 16 words +0x5C, 48 longs +0x7C.

| Off | Size | Meaning / evidence |
|---|---|---|
| +0x00 | b | Flags; bit 4 is tested in hunk47_start, FUN_0003b68a (INDEPENDENCE) and hunk96 |
| +0x01 | b | Tax rate (FUN_00039932 trade, FUN_0005104a) |
| +0x07 | 4 b | Founding-father bitset: set by hunk49_start, tested by hunk75_start (colony founding tests father 6 = Coronado) |
| +0x0C | 4 w | – |
| +0x14 | b | Number of fathers (< 25; FUN_0002f028) |
| +0x16 | w | Cleared on independence (FUN_0003b68a) |
| +0x19 | b | Rebel % (FUN_0003c178 REBELUP/REBELDOWN) |
| +0x1E | 2 w | – |
| +0x22, +0x26 | l | Accumulated by the treasure/loot code (FUN_00038b1c, FUN_000528de) |
| +0x2A | l | Gold **(PC)** |
| +0x2E | w | Production statistic (FUN_0005f834) |
| +0x32/+0x33 | b,b | Europe arrival x, y; copied into new units' destination and into 0x77056/77058/80B7A/80B7C |
| +0x34 | 12 b | Relation to each nation; cleared at new game (hunk47_start, FUN_0001e5ac HAVETREATY) |
| +0x40 | 6 b | Counters (FUN_00062a6e treaty code) |
| +0x46 | w | Turn stamp (FUN_000376a2) |
| +0x48 | b | Incremented when a wagon train is built (FUN_0005f1b8) |
| +0x49, +0x4A | b, w | Production statistics (FUN_0005f834) |
| +0x4C | 16 b | Market byte per goods **(PC: price trend)** |
| +0x5C | 16 w | Per goods (FUN_0006e79e) |
| +0x7C | 48 l | Three tables of 16 per-goods totals **(PC)** |

Any byte not listed (+0x02..+0x06, +0x0B, +0x15, +0x18, +0x1A..+0x1D, +0x30) has no confirmed use; the
serializer keeps it unchanged.

## Native dwelling (0x7F870 + i×0x12)

Created by FUN_0005609e (hunk89). Swapped: 4 words at +0x0A.

| Off | Meaning |
|---|---|
| +0/+1 | x, y |
| +2 | Nation (tribe + 4) |
| +3 | Flags; bit 4 = capital (hunk89_start) |
| +4 | Population, from tribe level (hunk89_start) |
| +5 | 0xFF at creation; low nibble is compared with a nation (hunk90_start) |
| +6 | 0 |
| +7..+9 | 0xFF. **(PC)** +8 = last goods bought, +9 = last goods sold |
| +0xA | 4 w, one per European nation **(PC: alarm)** |

## Tribe (0x7FE58 + t×0x4E)

Swapped: 22 words at +0x0A and 4 words at +0x46.
* +2 = tribe level (hunk89_start, FUN_00050c72).
* +0x46 = 4 per-European words, accumulated by FUN_0005b4ae **(PC: tension)**.
* All other bytes are preserved.

## Reports block (727 bytes)

Written in this order:

| Address | Size | Notes |
|---|---|---|
| 0x7A8F2 | 12 b | |
| 0x806A4 | 4 b | Units per European nation; FUN_00024036 refuses at ≥ 0xC9 |
| 0x806A8 | 4 b | Colonies per nation |
| 0x806AC, 0x806B0, 0x806B4, 0x806B8, 0x806BC, 0x806C0 | 4 b each | |
| 0x806C4 | 4 w (swapped) | |
| 0x806CC, 0x806D0, 0x806D4 | 4 b each | |
| 0x806D8 | 0x4C | |
| 0x80772 | 0x10 | |
| 0x80902 | 0x10 | |
| 0x80782, 0x807C2, 0x808C2, 0x80802, 0x80842, 0x80882 | 0x40 each | In that order |
| 0x80742 | 4 w (swapped) | |
| 0x78388 | 1 b | |
| 0x80912, 0x8091A, 0x80922 | 8 b each | |
| 0x8092A | 0x80 | |
| 0x80B7A, 0x80B7C | w each (swapped) | Europe entry of the current player |
| 0x7705E, 0x77056, 0x77058 | w each (swapped) | Current map view |

## Map layers (PC semantics, owned by World/)

| Layer | Contents |
|---|---|
| 0 (0x77036) | Terrain: bits 0-2 base, 3 forest, 4 special, 5 hills, 6 river, 7 prominent |
| 1 (0x7703A) | Mask: 0x01 unit, 0x02 colony/dwelling (set through FUN_00020f38 by both founders), 0x08 road, 0x40 plowed, others |
| 2 (0x7703E) | Low nibble = path region; high nibble = last visitor (0xF = none) |
| 3 (0x77042) | Low nibble = site score; bits 4-7 = visible to nations 0-3 (0x10<<n) |

Route maps: 4×4-tile chunks, stored transposed, one bit per neighbour **(PC)**.

## Trade route (0x7F4DA + i×0x4A, 12 slots)

* +0x00 = name (32 bytes).
* +0x20 = land/sea **(PC)**.
* +0x21 = stops used.
* +0x22 = 4 stops of 10 bytes each. The first word of each stop is swapped (colony index); the other
  8 bytes are raw (load/unload nibbles, **(PC)**).

## Save slots (hunk33)

* **File name** (hunk33_start): `"COLONIZATIONSAVES:Colony"` (DAT_000771a8), or `"Colony"`
  (DAT_000771a0) when DAT_00073340 ≠ 0. DAT_00073340 is set at startup by hunk02 from FUN_00015b96,
  i.e. whether the assign exists. The prefix is followed by the slot number as two digits
  (hunk19_start, d1 = 2) and `".sav"` (DAT_000771c2). Example: `COLONIZATIONSAVES:Colony03.sav`.
* **Slot counts:** SAVEGAME (FUN_00027262) offers 8 slots. LOADGAME (FUN_00027444) offers 10; slots 8
  and 9 are the autosaves.
* **Slot list** (FUN_00026fd6):
  * Calls FUN_00032966 for each slot and records validity in DAT_000810d0[slot].
  * Shows the leader name of the first player with control 0 (or player 0), truncated to < 101 pixels.
  * Adds the year (header +0x0A).
* The chosen name is copied to DAT_0007a2f2.
