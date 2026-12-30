# Populous for .NET 11

`Populous.Game` implements the simulation, isometric rendering and audio decoding in C#.
`GameData.FromAdf` reads the OFS volume and validates the headers, block checksums and file
chains. The [packaging command](../README.md#populous-net) writes a private asset ZIP,
excluding the original executables. No CPU interpreter, emulator, firmware or runtime
downloads are involved. Other disk variants and expansions have not been verified.

## Playing

- **Desktop:** run `dotnet run --project src/Populous.App -- populous-amiga.zip`. An ADF or
  extracted pack directory also works. Enter opens world selection. Type a world name or
  number, or browse with Left/Right. F2 toggles sound. F5 saves to `Populous/save.json`
  under local application data; F9 restores. Space/Esc pauses, Home/End locates factions,
  1 through 0 select powers in toolbar order, and A/B/C/D issue settle/gather/join/fight.
- **Browser:** use `/amiga/populous/` with `BASE_URL=/amiga`, or `/colonization/populous/`
  with the legacy `BASE_URL=/colonization`. Startup imports `populous-amiga.zip` from
  `/app/data/` or `/app/data/amiga/populous/` into `/app/data/amiga/populous/`.
  If the pack ZIP is absent, `populous.zip` containing `populous.adf` also works; only
  game resources are extracted. A loose `/app/data/populous.adf` still works without
  a pack. A browser identity selects the server save slot. Old emulator
  snapshots aren't compatible. Save before closing the page; a socket disconnect ends play.
- **Both:** click a corner to use the selected tool, right-click to lower land. Click
  the small map or use arrows to move. Flat land lets followers settle. Larger settlements
  generate more mana. Knight, flood and Armageddon take effect immediately.
- **Web setup:** choose Conquest, Custom, Paint, computer vs computer or host/join.
  For two players, share the host's room code. Each player controls one side with an
  independent camera. The host must remain connected. A multiplayer save loads as a
  single-player game against the computer. Paint mode suspends time until Play game.

## Desktop display

Press **F11** to cycle the shared Colonization filters (including xBRZ with CRT)
and return to Original. **F10** switches between enhanced 3× board sprites and
Original. These options do not change the game state or toolbar hit targets.
For example, `dotnet run --project src/Populous.App -- populous-amiga.zip --enhanced`
starts in sprite mode. Alternatively use `--filter xbrz:4+crt`, `--filter scalefx`,
`--filter omniscale`, `--filter crt` or `--filter smooth`.

## Browser display

Open **Display** at world selection or during play, including while paused. Each player
can change the presentation independently. The browser remembers it in `populous.display`,
separate from Colonization's preferences and from saved games.

- **Original** (default) shows the native 320×200 pixels.
- **Filtered** runs the [shared WebGL2 shaders](../src/Colonization.Web/wwwroot/js/filters/ATTRIBUTION.md)
  on the title, game and portrait. Choose xBRZ (Auto or 2×–6×), ScaleFX (3×),
  omniScale, flat CRT or Smooth (bilinear). The upscalers also offer a CRT overlay.
  If WebGL2 is unavailable, a shader fails or the context is lost, the original
  picture stays playable.
- **Enhanced (3× sprites)** needs no WebGL or extra art pack. The C# renderer applies
  Scale3x to individual Populous tiles, masked sprites and the background from your
  disk, then composites the world at 960×600. Ground masks stay aligned at tile seams.
  This is generated sprite detail, not redrawn HD art or a filter on the finished
  frame. Title and portrait stay original. The larger frames use more bandwidth.

**Fit window** uses the available space without stretching the 8:5 picture. **Integer**
uses whole device-pixel multiples of the 320×200 playfield when they fit. **Auto** picks
integer scaling when it wastes little space, otherwise Fit. Clicks and taps always use
the same 320×200 coordinates; the crosshair is drawn outside the filter.

For a one-page override, append e.g. `?filter=xbrz&filterScale=3&crt=1&scaling=fit`,
`?display=enhanced` or `?display=original&scaling=integer` to `/amiga/populous/`.
The other filter IDs are `scalefx`, `omniscale`, `crt` and `smooth`.

## Disk and program observations

The tested ADF has SHA-256 `55f74cacf20baca2ff23d7543617d90739c3fb277d670ef9725424b7843a07da`.
It matches the single ADF in the supplied ZIP (REA archive evidence
`ev_2d168c6dd38dc43b8b529ddd65a37b9d58e6148616ab603065bfd148ec7aae1d`).

- `s/startup-sequence` starts two introductory programs and then `populous.prg`.
  The .NET players do not use the startup sequence.
- The `DAD` payload after the first four bytes begins with an absolute jump to `$70f38`.
  The inferred load address `$5e7c8` places the startup routine there (REA/Ghidra evidence
  `ev_09e399815d1463c9ef0f12306d217b87c6fecaa50c4e1a8dce136b1eda6c743b`).
  The running machine's chip RAM also contained that jump at `$5e7c8`.
- The conquest lookup translates the seed step at `$6c25e`, syllable selection at `$6961a`
  and world increments at `$698f4`. It reads the three pointer tables from the supplied disk.
  World zero is special. All 495 generated names matched the WHDLoad `WorldsOverview` guide.
  Initial follower counts and power masks also match. The disk takes precedence over the
  guide's grass terrain for 325–329 (snow and ice) and 335–339 (desert).

- The entry at `$676ac` reads ten bytes per five playable worlds from `level.dat`
  (REA/Ghidra `ev_4d46de284326737f3b9402ad5a26614a0c15d57eade530d9a30dd344d7d664f9`).
  `$5ebb6` seeds the landscape. `$691f8` advances by score and rounds to the next
  multiple of five internally. `$69440` and `$694de` select the victory samples.

## Coverage and differences

The Ghidra pass with `tools/ghidra/PopulousSetup.java` identified 220 candidate functions;
212 produced pseudocode. These are **analysis counts, not port coverage**. The C# routines
reference the original addresses. The game uses the four landscape sets, 65×65 heights,
64×64 tiles, terrain propagation, followers, farm and town growth, combat, computer players,
powers, scores and world progression. `Graphics` decodes planar screens, masked tiles,
sprites, font and portrait patches. `Audio` decodes the pattern score, effects and speech.

AI target choice and timing, movement ties, settlement overlap, battle recovery, animations,
sound timing and the 8 Hz game clock are reconstructions, not verified frame-for-frame.
The original opening sequences, serial protocol and disk save format are not reproduced.
Menus and input are adapted to each host; desktop currently focuses on conquest.
All 495 worlds have been initialized, not played through to completion.

Run `POPULOUS_ADF=/path/to/populous.adf dotnet test tests/Colonization.Web.Tests` for
disk-backed checks. With the server running and Playwright Core installed in `tests/web-e2e`,
run `CHROME=/path/to/chrome node tests/web-e2e/populous.mjs` against a disposable data
directory for filters, sprite rendering, pointer alignment, fallback, save/reload, paint
and multiplayer checks. Set `BASE` to the full Populous page URL, including its trailing
slash, if not using `http://localhost:5080/amiga/populous/`.
