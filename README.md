# Amiga

The library offers three independent ways to play:

- **[Colonization](docs/PORTING.md)** — an unofficial C# port of the Amiga AGA release of *Sid Meier's Colonization*.
- **[Populous](#populous-net)** — a C# game engine with desktop and browser players.
- **[Amiga emulator](#amiga-emulator)** — play floppy, hard drive, CD32 and WHDLoad images in the browser.

The two native ports use .NET 11 on the desktop or server, not the emulator. The optional
emulator uses WebAssembly and does not need either game's asset pack.

The game data is copyrighted and **not included**. Keep the archive, `assets/` and save files out of
public repositories. The [filter shaders](src/Colonization.Web/wwwroot/js/filters/ATTRIBUTION.md)
have their own licenses.

## Quick start

For Docker, see [the single-volume setup](#docker-linux-amd64). From source, use the .NET 11
SDK and Python 3.9+ to stage the browser emulator and start the library:

```sh
python3 tools/amiga_runtime.py
BASE_URL=/amiga dotnet run --project src/Colonization.Web
```

Open [localhost:5080/amiga/](http://localhost:5080/amiga/). For just the native
Colonization port, put `Colonization_v1.1_AGA_0452.lha` in the repository root and run:

```sh
dotnet run --project src/Colonization.Web
```

Open [localhost:5080](http://localhost:5080). **Original** uses the Amiga graphics.
Choose **Settings → Display → Filtered** for real-time scaling, or **Enhanced (HD)** for
the [locally generated HD pack](docs/ENHANCED.md). To use the optional hybrid pack, set
`COLONIZATION_HDPACK` to its absolute directory before starting the server.

## Docker (Linux AMD64)

The [Web image workflow](https://github.com/long2know/amiga/actions/workflows/web.yml)
tests pull requests and publishes `ghcr.io/long2know/amiga:latest` on `main`.
The registry image contains **no game data**. Use [compose.yaml](compose.yaml) with `DOCKER_DATA`
set to your Docker storage directory. Create `${DOCKER_DATA}/games/amiga` writable by
`1000:1000` and put the ZIPs for the native games directly inside it, **without unzipping**:

- `colonization-amiga.zip` (for Colonization): Amiga graphics, fonts, music, sound effects and game data.
- `colonization-hybrid-hd.zip` (optional): the Enhanced pack with its manifest.
- `populous-amiga.zip` (for Populous): [make this pack from your disk](#populous-net).
  A `populous.zip` containing `populous.adf` at its root also works.

```sh
docker compose pull amiga
docker compose up -d amiga
```

Open the [Amiga library](http://localhost:8918/amiga/), [Colonization Original](http://localhost:8918/amiga/colonization/?display=original),
[Enhanced](http://localhost:8918/amiga/colonization/?display=enhanced&layout=wide&scaling=fit),
[Populous](http://localhost:8918/amiga/populous/) or the [emulator](http://localhost:8918/amiga/emulator/).

**Upgrading from the Colonization image:** change just `image:` to `ghcr.io/long2know/amiga:latest`
in your existing Compose service. Keep its service name and host volume path to reuse your
packs and saves. Do not start a second service on the same port. The default prefix is
`/amiga`; explicit `BASE_URL=/colonization` keeps the old landing page with Populous and the
emulator at `/colonization/populous/` and `/colonization/emulator/`.
Forward WebSocket upgrades if using a reverse proxy. On startup the container imports the
ZIPs on the same persistent volume, independently of `BASE_URL`:

| Input ZIP in `/app/data/` | Extracted assets |
| --- | --- |
| `colonization-amiga.zip` | `/app/data/amiga/colonization/` |
| `colonization-hybrid-hd.zip` | `/app/data/amiga/colonization/hybrid-hd/` |
| `populous-amiga.zip` or `populous.zip` | `/app/data/amiga/populous/` |

You can also put a ZIP in `/app/data/amiga/<game>/`. For the same filename the volume
root takes priority. ZIPs are not moved. Restart after adding a ZIP; unchanged packs
are reused and the ZIPs can be removed after import. Existing managed packs migrate
automatically, even without the ZIPs. Saves stay in `/app/data/saves/`.

To create private ZIPs from your own media (Python 3.9+, omit `--hd enhanced-pack-hybrid`
if you haven't [built the HD pack](docs/ENHANCED.md)):

```sh
dotnet run --project src/Colonization.Extract -- Colonization_v1.1_AGA_0452.lha assets --no-music-render
python3 tools/package_assets.py artifacts/packs --hd enhanced-pack-hybrid
```

For a private, offline image with the local Colonization inputs bundled, first run
`python3 tools/amiga_runtime.py`, then
`dotnet publish src/Colonization.Web -c Release -r linux-x64 --no-self-contained -p:PublishProfile=LocalImage -t:PublishContainer`.
Load it with `docker load -i artifacts/container/amiga-latest.tar`. Do not redistribute that archive.

## Amiga emulator

Open **Amiga emulator** in the library. Choose files directly, or open **Browse games
or scan a folder** to search a local collection. Scanning is recursive and case-insensitive.
Local files are never uploaded. Choose a machine and controls, then press **Play**.

| Media | Accepted input |
| --- | --- |
| Amiga floppies | `.adf`, gzip `.adz`, or a ZIP of these disks |
| Amiga hard drive | A bootable `.hdf` or gzip `.hdz`, directly or inside one ZIP |
| Amiga CD32 | Single-file CD-ROM `.chd` v5 (recommended) or data-only `.iso` |
| WHDLoad | ZIP of an **installed** game with its `.slave` and data, not just the installer |

ADZ, HDZ and CHD files don't need padding to a sector boundary. ADZ and HDZ are
gzip streams, not renamed ZIPs. The player also recognizes a disk ZIP inside a
single ADZ or HDZ, but for new conversions gzip the extracted disk image directly.
For CD32, use the CUE sheet with all tracks present, not just the first BIN file:

```sh
gzip -c Game.adf > Game.adz
gzip -c Game.hdf > Game.hdz
chdman createcd -i Game.cue -o Game.chd -c cdlz,cdzl,cdfl
```

CHD preserves CD audio tracks; ISO does not. CD images select CD32 and joystick mode.
For commercial discs use **Firmware** to select your own 1 MiB combined CD32 ROM or
both `kick40060.CD32` and `kick40060.CD32.ext` (512 KiB each). AROS is not a full
replacement for those ROMs. Selecting a hardfile mounts it as DH0, not a WHDLoad
archive. It must contain a bootable Amiga installation. Hard drives and CDs require
HTTPS or localhost with the [emulator isolation headers](docs/WEB.md).

**Changing disks:** select up to 20 ADFs or ADZs together or open a ZIP of disks. The
launcher orders them by filename and lets you choose the boot disk. When the game
asks for another disk, press **Esc** to release the mouse, then choose the disk
in the **DF0:** dropdown above the screen. If you started with just one disk,
choose **Insert disk…** to add another without rebooting. Click the screen to
resume input. **Reset** boots the first disk again and loses unsaved progress.
WHDLoad installs use a virtual hard drive instead of this floppy selector.

**Optional mounted media:** for a private deployment, set `AMIGA_ROM_DIRECTORY`
to a dedicated read-only directory. Example additions to the `amiga` service:

```yaml
environment:
  BASE_URL: /amiga
  AMIGA_ROM_DIRECTORY: /app/roms
volumes:
  - ${DOCKER_DATA}/games/amiga:/app/data
  - /mnt/emu/Emulation/roms/amiga:/app/roms/amiga:ro
  - /mnt/emu/Emulation/roms/cd32:/app/roms/cd32:ro
```

Use the actual directory names on your host. Only mount the collections you want to
share: **anyone who can reach this service can download indexed images**. Leave the
setting unset for a local-file-only player. The scanner lists names without extracting
files. Use **Rescan mounted library** after adding games. `A500`, `A600` and `A1200`
folder names suggest a machine; you can change it before booting.

The image includes the pinned EmulatorJS/PUAE browser runtime and its open AROS firmware.
Some titles require a specific machine or a compatible Kickstart ROM you provide. No
proprietary firmware is bundled. For source builds, `tools/amiga_runtime.py` verifies the
downloads and generates the ignored `wwwroot/emulator/runtime/` files. See the
[runtime notices and sources](tools/amiga_runtime.NOTICE.txt).

## Populous (.NET)

The desktop and web players share the C# engine in `src/Populous.Game`. No emulator, ROM or
Amiga executable is needed to play. With .NET 11 and your 880 KiB OFS disk:

```sh
dotnet run tools/PackagePopulous.cs -- populous.adf populous-amiga.zip
dotnet run --project src/Populous.App -- populous-amiga.zip
# Or run the web host directly:
BASE_URL=/amiga POPULOUS_ADF="$PWD/populous.adf" dotnet run --project src/Colonization.Web
```

Open **Display** in the browser for Original, the five shared WebGL2 filters and
Enhanced (3× sprites). The latter renders the board at 960×600 from enlarged
individual assets; no extra pack is required. On desktop, **F11** cycles filters
and **F10** toggles enhanced sprites.

For Docker put the ZIP in `/app/data` and restart. The native port does not use the emulator's disk picker. The web
host runs Populous independently of Colonization. Start at `GENESIS`, click terrain corners
to sculpt and use the upper-left map to travel. See [controls and fidelity notes](docs/POPULOUS.md).

## Requirements

- [.NET 11 SDK](https://dotnet.microsoft.com/download) (or newer).
- The original data: **`Colonization_v1.1_AGA_0452.lha`** (the WHDLoad package of the Amiga AGA v1.1
  release), or the `ColonizationAGA` folder extracted from it. Both hosts look for it in this order:
  1. a path given on the command line (`--data <path>` or a positional argument; desktop only) or
     `Colonization:DataPath` in the configuration (web only);
  2. the `COLONIZATION_DATA` environment variable;
  3. `Colonization_v1.1_AGA_0452.lha` or `ColonizationAGA/`, searched upwards from the current directory
     and from the program's directory. Putting the archive in the repository root is enough.
- Desktop: a graphics driver with OpenGL 3.3 (Raylib ships native libraries for win-x64/x86, linux-x64,
  osx-x64/arm64).
- Browser: any current browser (Chrome, Edge, Firefox, Safari).
- Optional, for the browser end-to-end tests: Node.js 22+ and Chrome or Chromium.

## Playing on the desktop

```
dotnet run --project src/Colonization.App
dotnet run --project src/Colonization.App -- --fullscreen
dotnet run --project src/Colonization.App -- /path/to/Colonization_v1.1_AGA_0452.lha
dotnet run --project src/Colonization.App -- --help          # all options
```

**Controls** (as on the Amiga):
- **Left mouse button**: select, click buttons, pick menu items and popup rows, drag goods and colonists.
- **Right mouse button**: open the menu bar (hold and release over an item, or click the bar), and help
  (Colonizopedia) on popups.
- **Keypad digits** or the **cursor keys**: move the active unit; **Enter**: open the colony under the unit,
  or end the turn when no unit is left to move.
- Unit orders use the letter shown in the ORDERS menu, for example **Space** No Orders, **W** Wait,
  **F** Fortify, **S** Sentry, **B** Build/Join Colony, **P** Plow/Clear Forest, **R** Road, **G** Go to,
  **L**/**U** Load/Unload. **Z**/**X** zoom in/out, **C** centre the view, **Alt+letter** menu shortcuts,
  **F1**/Help: help.
- Host keys: **Alt+Enter** fullscreen, **Ctrl+M** mute, **F12** screenshot (into the working directory).
- Mouse wheel: zooms the map and scrolls lists.

**Touch screens and no keyboard**: `--touch` treats the (emulated) mouse as a finger — tap = click,
long-press (0.5 s) = right click, drag = drag/pan; real multi-touch, including pinch-to-zoom, is used
automatically where Raylib reports it. `--touch` or `--no-keyboard` also shows an **on-screen action bar**
(the current screen's actions, e.g. OK/Cancel, the unit's orders, End of Turn, plus **Menu**) and a
**choice panel** with large rows for every popup list, menu drop-down and save slot.

**Scaling**: the authentic 320×200 picture is scaled to any window, portrait or landscape, HiDPI-aware,
letterboxed and never distorted.
- `--scaling auto` (default): whole-number scale when it fills ≥ 85 % of the window, else an aspect-correct
  fit with *sharp-bilinear* filtering (crisp pixels, blended edges only);
- `--scaling integer` (largest whole multiple) or `--scaling fit` (always fill);
- `--aspect square|4:3|stretch` (4:3 shows the Amiga's slightly tall pixels);
- `--scale n` / `--window-size WxH` set the initial window size; `--no-hidpi` ignores the monitor scale.

**Audio**: `--no-audio`, `--mute`, `--volume`, `--music-volume`, `--sfx-volume` (0–100).

**Saves** (Game → Save Game / Load Game): stored in `<application data>/Colonization/Saves`
(`%APPDATA%\Colonization\Saves` on Windows, `~/.config/Colonization/Saves` on Linux and macOS), or in the
folder given with `--saves DIR`. Files use the original names and binary format: `Colony00.sav`–`Colony07.sav`
(manual slots), `Colony08.sav`/`Colony09.sav` (autosaves, when the Autosave game option is on) and
`HallFame.dat`.

More: [docs/HOST.md](docs/HOST.md).

## Playing in a browser (desktop, phone, tablet)

```
dotnet run --project src/Colonization.Web                                     # http://0.0.0.0:5080
dotnet run --project src/Colonization.Web --urls http://0.0.0.0:8080           # another port
COLONIZATION_DATA=/path/Colonization_v1.1_AGA_0452.lha dotnet run --project src/Colonization.Web
```

Open `http://localhost:5080` on the same computer, or `http://<computer's LAN address>:5080` on a phone
in the same network. The server holds the game data; the browser only receives pictures and sound.
`GET /healthz` reports the server's state.

**With a mouse and keyboard** the controls are the desktop ones above (right click works, the context
menu is suppressed). The wheel scrolls, Ctrl+wheel or a trackpad pinch zooms, F11 toggles fullscreen.

**On a phone or tablet** (any coarse-pointer device; force with `?controls=1` / `?controls=0`):
- **Gestures** on the game picture: **tap** = left click; **long-press** (0.5 s) = right click (help, or the
  unit's orders popup on the map); **drag** = drag goods and colonists, pan the map; **two-finger pinch** =
  zoom the map.
- **On-screen controls**, arranged automatically beside or below the game so that the game stays as large
  as possible (every button ≥ 44 CSS px):
  - **D-pad**: the eight directions (keypad digits, repeat while held); the centre is Enter.
  - **Enter**, **Esc**, **Menu** (opens the menu bar) and **Help** (F1).
  - **Context buttons** from the current screen: on the map Menu, Orders, the active unit's orders and
    End of Turn; OK/Cancel in popups; Continue on woodcuts and reports; Close while the menu bar is open.
  - **Choice panel**: popup rows, menu drop-downs (with a pager to switch menus), colony/Europe lists, save slots
    and quick amounts for number fields appear as large, scrollable rows; tap one to pick it.
  - **Toolbar**: hide/show the controls, keyboard (opens the on-screen keyboard; it also opens by itself when
    the game asks for a name or number), 💾 saves, mute, fullscreen.
- Landscape gives the largest picture; in fullscreen the page tries to lock landscape.
- *Add to Home Screen* installs it as a full-screen app (needs HTTPS, see below).

**Scaling** in the browser follows the desktop rules (integer scale when it fills ≥ 85 % of the space, 97 %
on high-DPI phones, else sharp-bilinear fit; safe-area aware). Overrides: `?scaling=auto|integer|fit` and
`?aspect=square|4:3|stretch`.

**Widescreen.** In the Filtered and Enhanced displays the game widens to fill the window (up to 2.4:1): the map
shows more of the world, other screens stay centred over a backdrop. ⚙ → Layout switches between Classic 320×200
and Widescreen (`?layout=classic|wide`); on the desktop use `--widescreen` / `--classic`.

**Saves** are kept on the server **per browser**: the page creates a random id stored in `localStorage`, and
the game saves into `saves/clients/<hash of that id>/` under the server's application directory
(configurable with `Colonization:SaveDirectory`). They survive reconnects and server restarts; folders unused for 180 days are
removed. The 💾 dialog lists, downloads, deletes and uploads saves (to back them up or move them to another
browser or to the desktop version — the files are the same). Clearing the site data loses access to them.
A running game is not saved automatically unless the game's Autosave option is on.

**HTTPS**: browsers only allow the AudioWorklet, service worker and PWA installation on `localhost` or
HTTPS. Over plain HTTP on a LAN, audio still works through a fallback, but the page cannot be installed.
For a real deployment put Kestrel (`--urls https://...` with a certificate) or a WebSocket-capable reverse
proxy with TLS in front.

Configuration, wire protocol and internals: [docs/WEB.md](docs/WEB.md).

## Exporting the assets

The extractor converts every asset of the archive into ordinary files (for viewing or other projects; the
game itself does not need them):

```
dotnet run --project src/Colonization.Extract -- Colonization_v1.1_AGA_0452.lha assets [--no-music-render]
```
The input can also be an extracted `ColonizationAGA` folder; `--no-music-render` skips the WAV renders of
the songs.

| Folder | Contents |
|---|---|
| `graphics/screens` | 7 full screens (indexed PNG) |
| `graphics/sprites` | 72 sheets: one PNG per frame, an atlas, and JSON with offsets/hot-spots |
| `graphics/fonts`, `graphics/toolicons` | font strikes + glyph metrics; 36 tool icons |
| `palettes` | Viceroy, AGA, Ccbkgd, Customiz (original + resolved), remap table |
| `audio/music` | 23 songs: `.mod` (ProTracker), `.p41a` (original), `.wav` (rendered) |
| `audio/sfx` | 23 effects as 8287 Hz WAV; `audio/catalog.json` maps game sound events |
| `text` | all language files as UTF-8, parsed sections JSON, catalogs, manual/hints |
| `data` | America map, world-generation cache |
| `original`, `unpacked` | every file verbatim and RNC-decompressed |
| `executable` | relocated flat image + hunk table |

File formats: [docs/FORMATS.md](docs/FORMATS.md).

## Tests

```
dotnet test Amiga.sln                           # Formats, Game (incl. UI playtests) and Web tests
```
Tests that need the original archive are skipped automatically when it cannot be found. Longer
playtests: `PLAYTEST_TURNS=n` (human-like game) and `PLAYTEST_LONG=1` (250-turn AI games).

Browser end-to-end tests (headless Chrome via `playwright-core`; `CHROME=` selects the browser):
```
dotnet run --project src/Colonization.Web --urls http://127.0.0.1:5080   # in another terminal (Development)
cd tests/web-e2e && npm ci
npm test                                        # JS unit tests (jitter buffer, gestures, layout)
node e2e.mjs                                    # screenshots → artifacts/web-screenshots/
# Against the library with BASE_URL=/amiga and the staged runtime:
node amiga.mjs                                  # synthetic ADF, live disk swaps, ZIP sets, WHDLoad and reset
```

The desktop host also has a scriptable headless mode for automated UI tests
(`--headless --script run.txt --screenshot-dir shots`, see [docs/HOST.md](docs/HOST.md)).

## Project layout

```
src/Colonization.Formats   file formats: LHA, RNC ProPack, hunk loader, .pik/.ss/.pal/fonts/icons,
                           P41A→ProTracker, ProTracker player, WAV/PNG writers, text, map data
src/Colonization.Game      the port, platform independent: Engine (Surface, scenes, input, mixer,
                           viewport/touch), Rules, State (incl. original save format), World, Logic
                           (units, colonies, Europe, natives, combat, AI, politics, turn loop), Ui
src/Colonization.App       desktop host (Raylib): window, scaling, input, audio, headless test mode
src/Colonization.Web       browser host: ASP.NET Core sessions + WebSocket streaming, wwwroot client,
                           per-browser saves, PWA, optional browser-local Amiga emulator
src/Populous.Game          native simulation, graphics, disk and audio decoders
src/Populous.App           desktop player for Populous
src/Colonization.Extract   asset export CLI
src/Colonization.Enhance   local HD pack builder
tests/                     xUnit tests (Formats, Game, Web, Enhance) and browser tests
analysis/                  hunk index, analysis seeds and port coverage report; raw output stays local
tools/                     graphics pipelines, Ghidra scripts, coverage audit and publishing helpers
docs/                      documentation (below)
```

## Documentation

| Document | Contents |
|---|---|
| [docs/PORTING.md](docs/PORTING.md) | Port status, methodology, module→hunk map, deviations, coverage, verification, known limitations |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Code structure, conventions, host↔game contract, UI framework and game-flow glue |
| [docs/HOST.md](docs/HOST.md) | Desktop host: options, scaling, input, audio mixer, headless scripts |
| [docs/WEB.md](docs/WEB.md) | Browser host: running, configuration, saves, wire protocol, client, tests |
| [docs/ENHANCED.md](docs/ENHANCED.md) | Display modes, HD pack generation and optional Windows/DOS artwork |
| [docs/SAVEFORMAT.md](docs/SAVEFORMAT.md) | The original save file format (`ColonyNN.sav`) |
| [docs/GLOBALS.md](docs/GLOBALS.md) | Named globals of the original executable |
| [docs/FORMATS.md](docs/FORMATS.md) | Data file formats of the original game |
