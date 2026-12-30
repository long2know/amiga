# Port architecture & team conventions

Goal: a **faithful, complete, playable .NET port** of Colonization (Amiga AGA), translated from the
original 68k program (`analysis/decompiled/*.c`, pseudo-C per hunk) and driven by the original data.
Not a "reimagining": rules, formulas, AI, events, text and screen layouts follow the original code.
The port is complete; status, deviations and coverage are in [PORTING.md](PORTING.md).

Related documents: [HOST.md](HOST.md) (desktop host), [WEB.md](WEB.md) (browser host),
[SAVEFORMAT.md](SAVEFORMAT.md) (save files), [GLOBALS.md](GLOBALS.md) (named globals),
[FORMATS.md](FORMATS.md) (data files), [README](../README.md) (how to play).

## Projects

| Project | Purpose |
|---|---|
| `src/Colonization.Formats` | File formats ([FORMATS.md](FORMATS.md)). Do not change public APIs without need. |
| `src/Colonization.Game` | The game: state, rules, logic, UI scenes, rendering to an indexed `Surface`. **No platform dependencies** (no windowing/audio libs) so everything runs headless in tests. |
| `src/Colonization.App` | Desktop host (window, scaling, input, audio output) — Raylib-cs. Thin. See [HOST.md](HOST.md). |
| `src/Colonization.Web` | Browser host: ASP.NET Core backend running game sessions (the same `Colonization.Game` core) and a browser client (canvas, WebSocket) — playable on desktop browsers and phones/tablets (touch). See [WEB.md](WEB.md); tests in `tests/Colonization.Web.Tests` and `tests/web-e2e`. |
| `src/Colonization.Extract` | Asset export CLI (see the README). |
| `tests/Colonization.Game.Tests` | xUnit tests; use `GameDataFact` pattern (skip if archive absent) like `tests/Colonization.Formats.Tests`. |

## Folder ownership inside `src/Colonization.Game`

| Folder | Content |
|---|---|
| `Engine/` | `Surface`, `BitmapFont`, `GameAssets` (shared contracts), scene/host abstractions, audio mixer, input model |
| `Rules/` | Typed rule tables parsed from `Names<LANG>.txt` (terrain yields, units, buildings, cargo, jobs, fathers, tribes...) and constants found in code |
| `State/` | Game state model mirroring the original globals/save file; save/load in the original binary format ([SAVEFORMAT.md](SAVEFORMAT.md)) |
| `World/` | Map/terrain encoding, tile queries, world generation, visibility |
| `Logic/` | Rules engine: units/orders/movement/pathfinding, colonies/production, Europe/market, natives, combat, AI, founding fathers, congress/revolution, turn loop, scoring |
| `Ui/` | Ported UI: popups/dialogs (text engine), menus, windows/panels, and the screens (map view, colony, Europe, reports, Colonizopedia, new-game flow, intro/woodcuts) |

## Platform requirements

* **Browser play with a .NET backend** (`Colonization.Web`) is a first-class target, alongside the desktop host.
* **Resolution independence:** the game renders its authentic 320×200 framebuffer. Hosts scale it intelligently to any
  display (integer scaling when it fits well, otherwise aspect-correct fit with crisp/sharp-bilinear filtering;
  portrait/landscape; HiDPI), letterboxing with no distortion.
* **Touch/mobile friendly:** every action must be doable with touch only. UI code must never depend on hover,
  right-click-only, or physical keys without a touch alternative. Input model carries pointer type (mouse/touch);
  hosts map tap → click, long-press → right-click/secondary, drag → drag/scroll, pinch → map zoom, and offer an
  on-screen action bar (unit orders, end turn, menu, d-pad for directional moves) when no keyboard is present.

## Conventions

* Port **from the decompiled code**. Every ported function carries a comment with the original
  address, e.g. `// FUN_00045BF0 (hunk83)`. Keep original constants, table values, random-number
  usage and rounding. If you deviate (e.g. original behaviour unclear), add `// DEVIATION:` with why (summarised in
  [PORTING.md](PORTING.md)).
* The original RNG matters for faithfulness: use `Logic/Random` (ported from the C runtime's rand in
  hunk00) everywhere instead of `System.Random`.
* Game state is plain C# classes in `State/`; logic is in services operating on state; UI never
  mutates state directly except via logic calls. This keeps logic headless-testable.
* Global variables in pseudo-C appear as `DAT_000xxxxx`; A4-relative small data lives at
  `0x732D8..0x82870` (DATA hunk 97, A4=`0x7B2D8`). Name them in [GLOBALS.md](GLOBALS.md) when you identify
  them (one line each: address, size, name, meaning, owner).
* Local analysis outputs (not distributed): `analysis/decompiled/hunkNN_CODE.c` (AmigaOS calls annotated), `analysis/functions.csv`
  (address, hunk, size, callers/callees, strings), `analysis/strings.tsv`, `analysis/HUNKS.md`.
  The flat image `analysis/Colonization.flat.bin` is the relocated program at base 0x10000 (file
  offset = address − 0x10000), useful for reading data tables. For optional disassembly use Python +
  `capstone` (`Cs(CS_ARCH_M68K, CS_MODE_BIG_ENDIAN|CS_MODE_M68K_020)`). Set `GHIDRA_HOME` and `JAVA_HOME`
  for `tools/run_ghidra_analysis.sh` to recreate `analysis/ghidra-project` from a local export.
* Assets: `GameAssets` (Engine) wraps the original data; exported copies are in `assets/` for viewing.
  The original archive is `Colonization_v1.1_AGA_0452.lha` at the repo root.
* Screen: 320×200, 32 colours. Render into `Surface`; verify visually by writing PNG screenshots
  (`PngWriter.WriteIndexed`) and looking at them.
* Build must stay warning-free and `dotnet test` green. After porting or removing code, regenerate the
  coverage audit with `python3 tools/port_coverage.py` (`analysis/PORT_COVERAGE.md`).

## Host↔game contract (`Engine/Scene*.cs`, `Engine/Input.cs`)

Pure C#, no platform libraries. Both hosts ([HOST.md](HOST.md), [WEB.md](WEB.md)) use only this contract.

**Frame loop (host side).** The host owns a `SceneHost(stack, defaultPalette)` and calls `SceneHost.Tick(input)` at `Clock.TicksPerSecond` (50 Hz, the Amiga PAL vblank). `Tick` advances the `Clock`, updates the top scene, then renders the visible scenes (stopping at the first `IsOpaque` one) into `SceneHost.Screen`. That screen is a 320×200 indexed `Surface` (wider in the widescreen layout, see below), displayed with `SceneHost.Palette`. The host then:
- converts `Screen` and `Palette` to pixels;
- shows the on-screen keyboard while `TextInput` is non-null (`Numeric` selects a numeric keypad, `MaxLength` limits the length);
- shows `ContextActions` as buttons when there is no physical keyboard; each button injects its `Key`;
- shows `Choices` (a `ChoiceList`, see below) as large tappable rows when there is no physical keyboard;
- exits when `QuitRequested` is set.

**Scenes.**
- `IScene`/`Scene`: `Update(InputState, TimeSpan dt)`, `Render(Surface)`, `IsOpaque`, `IsFinished`, an optional `Palette`, `TextInput`, `ContextActions` and `Choices`.
- `SceneStack`:
  - `Push`, `Pop`, `Replace`, `Show(scene, onFinished)`, `Clear`.
  - It removes finished scenes and runs their callbacks. Modal dialogs are just scenes pushed on top.
  - It carries the shared `Audio` and `Clock`.

**Input (`InputState`).** All coordinates are in game space (320×200, or W×200 in widescreen). Hosts map:
- **Mouse:** move to `MoveMouse(x, y, PointerKind.Mouse)`, buttons to `SetPointer(..., button, down, kind)`.
- **Touch and pen:** a tap is a Left press and release; a long-press is the `Right` button, which the original used for help and the Amiga menu.
- **Pinch and wheel:** `AddZoom` / `AddScroll`.
- **Keys:** `PushKey(GameKeys.*)`, and typed characters via `PushText`.

Per-tick state:
- `Pressed`/`Released` edges;
- drag tracking (`DragStartX/Y`, `IsDragging` beyond `DragThreshold`, `DeltaX/Y`);
- `Zoom`, `Scroll`;
- `HasKeyboard` (false on phones).

`GameKeys` contains the Amiga keys (Del, F1–F10 with Help mapped to F1, and keypad digits used as directions 1–9) plus `GameKeys.Menu` (0x200), a virtual key that opens the top menu bar on devices without a right mouse button, and the choice keys `GameKeys.Choice(i)` (0x300 + i, `i < MaxChoices` = 256; `ChoiceIndex` decodes them).

**Choices (`ChoiceList`).** Rows of 11–15 px in the 320×200 game are too small for fingers, so the top scene publishes what it lists and hosts draw it again at touch size; the game's own visuals don't change.
- `ChoiceList(Title, Items, Selected, Less, More)`: `Items` are `Choice(Label, Enabled, Checked)` in screen order (separators left out, markup stripped with `ChoiceList.Plain`); `Checked` is null for plain rows, true/false for checkbox rows. `Less`/`More` are optional `ContextAction`s that page the list.
- Picking item `i` pushes `GameKeys.Choice(i)`. The scene acts exactly as if that row had been clicked: select and close, or toggle a checkbox. Hosts compare lists with `ChoiceList.Same` to send only changes.
- Published by: every `PopupScene` with rows (dialogs, colony job menu, CHANGE production, BUY, Europe lists, save/load slots, checkboxes); the menu bar's open drop-down (`MenuBar`, forwarded by the map scene; Less/More switch to the neighbouring menu); the Orders popup; the Colonizopedia index (More = next page).
- Number fields (`Dialogs.NumberInput`, e.g. colony/Europe amounts) publish **quick amounts** — the default, then 100, 50, 25, 10 and 1 up to that default and the field's maximum. Picking one enters it and closes the popup like Enter; other values still use the keyboard (`TextInput`).
- Not lists, so no choices: the world customisation screen and the trade-route editor (they work by tap on the game screen).

**Audio (`IAudio`).**
- `PlayMusic(code)`, `PlaySfx(code)`, `StopMusic()`. Codes are the sound-event codes of `Formats/Audio/SoundCatalog`.
- `SoundBoardAudio` dispatches them to `Engine/Audio/SoundBoard`. `NullAudio` is used in tests.

**Tap rule for all UI.** No interaction may depend on hovering or on a keyboard:
- Every popup choice, checkbox, menu, list, scroll and number/text field works by tap.
- Every keyboard-only action (OK, Cancel, Up/Down, Help) is also published as a `ContextAction`.
- Every list of choices is also published as a `ChoiceList`.

### Widescreen (`Engine/WideScreen.cs`, DEVIATION)

The Amiga screen is 320×200. With the widescreen layout on, the host calls `SceneHost.Resize(W)` (W = 320–480, the
height stays 200; `Screen` is replaced, `SceneStack.ScreenWidth` follows) from the window aspect
(`WideScreen.WidthFor`, `Viewport.WideGameWidth`). At W = 320 nothing changes, so the classic layout is pixel-identical.
- Scenes marked `IWideScene` (`MapScene`, `OrdersPopupScene`) lay out for the whole width: the map viewport shows
  `W − panel` pixels of tiles, the info panel and minimap stay anchored right, the menu bar spans the width.
  Map logic, AI and saves are unaffected.
- Every other scene renders into the centred view `SceneStack.View` (x = (W−320)/2): `Surface.BeginView` offsets
  and clips drawing, `InputState.BeginView` makes pointer coordinates view-relative, so scenes keep their 320×200
  coordinates. Presses outside the view are ignored. Popups over the wide map are centred the same way.
- An opaque centred scene gets side areas from `WideBackdrop` (its own edge columns mirrored, blurred, darkened and
  dithered; cached) unless it implements `IWideBackdrop`. That 1× backdrop is what Original and headless PNGs show;
  `SceneStack.BackdropView` / `SceneHost.Backdrop` report the centred view it surrounds (null on the wide map), so
  GPU hosts paint a smooth backdrop over the sides instead (web `js/backdrop.js`, desktop `BackdropPresenter`).
- With widescreen on, `ViewportOptions.FillWindow` (JS `fill`) makes Auto scaling fill: never integer, and an axis
  less than one game pixel short of the window is stretched to it, so W = round(200 × aspect) leaves no bars.
  Explicit Integer is still honoured; bars only remain where W is clamped (aspect < 1.6 or > 2.4).
- Frames and draw lists carry W; hosts size textures from `Screen.Width`.

### UI framework (`Ui/Framework/`)
- **`Dialogs`** (`Dialogs.Load(assets)`) runs the GameENG.txt popup engine (hunk14):
  - `Show(stack, section, done)`, `Checkbox(...)`, `TextInput(...)` (FUN_0001d172), `NumberInput(...)` (FUN_0001d1c0).
  - `Variables` holds `%STRINGn`/`%NUMBERn`.
  - Built from `PopupParser` (FUN_0001cca8), `Popup` (layout FUN_0001b19a, wrap FUN_0001af76), `PopupRenderer` (frame FUN_0001bda4, markup FUN_0001a686, choices FUN_0001b768) and `PopupScene` (event loop FUN_0001c1a0).
- **Popup windows** (FUN_0001c00a): every popup that is not click-to-close (flag 0x08) sits in its own Intuition window. `Intuition.cs` holds this chrome:
  - `IntuitionWindow.Outer` ports FUN_00017a80. The window is titled "Colonization" and has close and depth gadgets.
  - Popups without choices also get the **Continue** gadget (0x7410a: "Continue", "Continuer" or "Weiter").
  - The close gadget and Continue both return choice 0 with the selection cleared.
  - Pens follow the 0x13f06 rule (`IntuitionPens.FromPalette`).
  - Approximation: Kickstart draws the chrome itself, so border sizes and gadget images use Kickstart 3 lores defaults in the V39 style.
- **Pictures**:
  - `Dialogs.ShowIndian(stack, section, tribe, alarm)` ports FUN_0001d0c0, using sheet `Ind{t}a{0|3}`. The mood comes from `PopupPicture.IndianMood`.
  - `ShowMss` (FUN_0001d106) and `ShowMyr` (FUN_0001d138) show the first frame of `Mss{n}` / `Myr{n}`; −1 means no picture.
  - Layout follows FUN_0001b19a:
    - Indian: the leader stands beside the popup. Tribes 0/3/5/7/8 are on the left.
    - MSS/MYR: the picture is centred above the popup. Flag 0x40 is set when the two together are too tall.
  - The picture window follows FUN_00018588. Its stacking order is the one FUN_0001c00a uses.
- **Help hook**:
  - With `PopupRequest.HelpAvailable`, F1 or the secondary button (hosts map long-press to it) closes the popup with `PopupResult.Help`.
  - `Dialogs.HelpRequested(request, result)` fires so the caller can open the Colonizopedia, as FUN_0002f674 → FUN_000424b8 does.
  - `PopupRenderer.HelpLabel` is the corner label of FUN_0001b68a. Its string comes from a run-time table (DAT_00080ce6), so it is left null until the owner of that table supplies it.
- **`MenuBar`** (MenuENG.txt): the Intuition strip at 0x76a94.
  - Layout ports FUN_0001984c / FUN_0001974a / hunk13_start.
  - Colours: items in the darker of colours 1/2 on the lighter one, the command letter in colour 3, disabled items in colour 0. Highlighting is HIGHCOMP (XOR 31). There are no checkmarks.
  - A plain key equal to an item's letter picks it (FUN_00019da4).
  - `Attach()` / `Detach()` port FUN_00019bec / FUN_00019b7c: attach only on the map.
  - `SetDisabled` / `SetHidden` / `ResetDisabled` / `ResetHidden` port FUN_00019e16 / 19ea4 / 19d3e / 19cda. Hiding drops a doubled separator.
  - `MenuContexts.ViewMode` (FUN_0001dcbe) and `MenuContexts.UnitOrders(bar, UnitMenuFacts)` (FUN_0001df04) set the per-screen states.
  - Opening: right-drag (Amiga), a tap on the bar, or `GameKeys.Menu`. Everything is tappable.
- **`ToolPad`**: the 3×3 direction pad in the tool window (FUN_00017d4c), using `UiTheme.PadIcons`.
  - Its codes travel through the key ring buffer (FUN_00019474) to the map loop FUN_000202d0 (directions) and the colony screens.
  - The centre cell sends 'W'.
- **Deviations** (each marked `DEVIATION` in code):
  1. A tap inside a windowed message popup also dismisses it. The original accepts only a key, Continue or the close gadget.
  2. Menus taller than the screen continue in further columns. Intuition simply clips them; the full Orders menu is 216 px.
  3. FUN_00018588 reads a not-yet-opened window when it shifts a picture left. The port uses the popup window instead.
- **`ScrollList`**, **`NumberSpinner`**, **`TextField`**: generic tap-friendly widgets.
- Screenshot tests (`UiFrameworkTests.ScreenshotsRender`) write PNGs to `$COLONIZATION_SCREENSHOTS` or `artifacts/screenshots/`.

### Colonizopedia (`Ui/Screens/Pedia/`)
- The code is hunk81 (0x40438–0x42ca2). Hunk13 holds menus only.
- **`PediaScene`** (main loop FUN_00042a60):
  - `new PediaScene(content|assets, PediaCategory, nation)` shows the sorted list: three columns of 16 entries, with "(More)" at the left of the top strip and exit at the right.
  - `PediaScene.ForTopic(content|assets, PediaTopic, nation)` shows one entry page and finishes when it is dismissed. Use it for right-click help.
- **`PediaPages.Draw(surface, topic, nation)`** renders the entry pages:

  | Page | Function |
  |---|---|
  | Cargo | FUN_00040a74 |
  | Unit | FUN_00040cd0 |
  | Terrain | FUN_00041404 |
  | Skill | FUN_00041d4e |
  | Building | FUN_00042112 |
  | Father | FUN_000424b8 |
  | Concept | FUN_000425f6 |

  The entry text comes from Pedia{LANG}.txt in the small font.
- **`PediaList`** holds the list logic:
  - filter FUN_00042912, with a 144-entry cap;
  - sort FUN_00040554 / FUN_00010894;
  - hit test FUN_0004066a.
- **`UnitFigure`** draws the unit icon with its nation box (FUN_00025a02).
- Deviations:
  - Arrow keys and PageDown navigate the list.
  - Context actions offer More/Exit/Index.

### Woodcuts (`Ui/Screens/Woodcuts/`)
- **`WoodcutKind`** (0-14): woodcut number = event flag (0x7A4E6), sheet `WdCut<nn>.ss` (1-14 exist) and @WOODCUT
  line of `WoodCut<LANG>.txt`. Each value documents its trigger and call site.
- **`WoodcutEvents.Trigger(stack, assets, theme, header, kind, music?, closed?, alreadyClaimed)`** = FUN_0003f4fe:
  once-guard on the event flag (`Claim`), music cue (`Music(kind)`, jump table 0x3f53a), then the picture.
  `ForNativeContact(tribe)` picks 5/4/3 (0x6180a). `DeclareIndependence(...)` = FUN_0003b68a's mood 3 +
  woodcut 14 without guard (show it before INDEPENDENCE).
- **`WoodcutScene`** = FUN_00035d06: titled window FUN_0001891e(0x3f, 0x28, 0xc0, 0x71) with Continue, drawn over
  the scene below (the map), frame 0 of the sheet in Viceroy colours 16-31; closes on a key ≤ 0xff, Continue or
  the close gadget. `WoodcutScene.Show(...)` returns null when there is no picture.
- **`MusicDirector`**: hunk65 music manager (`PlayTrack` FUN_000394b6, `SetMood` FUN_000394fa, `SetMoodQuiet`
  FUN_0003952e, `Tick` FUN_000392de, `SongCode` hunk65_start); the host calls `Tick(playerBusy, ticks)`.
- The victory picture is `Reports.VictoryScene` (Win.pik), not a woodcut.

### Game flow glue (`Ui/GameFlow/`)
Connects the hosts, the ported screens and the `GameSession` façade; both hosts call
`GameLauncher.Start(stack, assets, savesDir)`.
- **`GameLauncher`** pushes `MainMenuScene` (instead of a title screen). `OnStartGame` / a loaded save creates the
  `GameSession` (the combat and AI implementations are looked up by reflection), a `GameController` and the
  `MapScene` in session mode. Retire / end of game returns to the main menu (the original exits to DOS).
- **`LogicFiber`** runs the logic (`Run()` until the next `TurnPhase`, commands) on a worker thread. It hands
  control back and forth with semaphores, so only one side runs at a time. A question from the logic
  (`IGameDecisions`) suspends the fiber. The scene loop keeps ticking until the popup is answered. Headless
  hosts can run it inline.
- **Message timing.** Like the original, the logic waits on every modal message at the moment it is posted.
  - Modal means `GameMessage.IsModal`: Info, Native, Screen, Move, keyed Colony messages, and Sound messages that
    carry a combat cue.
  - `GameSession.Post` calls `IGameDecisions.Show` for these.
  - `PopupDecisions.Show` suspends the fiber (`ShowRequest`). `GameController.Pump` then presents the drained
    queue (popup, woodcut, report, combat cue or unit slide) and resumes the fiber once it is acknowledged.
  - `AutoDecisions.Show` is a no-op, so headless/AI runs stay fast.
  - Colony and native module messages are moved into the session queue as soon as they are raised
    (`ColonyContext.Raised`, `NativeContext.Posted`), so they are shown before the logic continues.
  - Unit moves post `GameMessageKind.Move` (`SessionServices.AnimateMove`). `MapScene.PlayMove` slides the unit
    and hides it from its tile meanwhile (`MapViewModel.HiddenUnit`). The map therefore shows exactly the state
    at the time of each message.
  - A human colony's turn (FUN_0005f834) shows its notices (SoL, Rebel/Tory, training, shortages, tools,
    spoilage, cargo, building; filtered by the Colony Report Options, `Flags460`) centred on the colony. Until the
    player zooms, each notice is asked with `GameMessage.ZoomChoice` ("Continue turn." / "Zoom to colony.").
    Zooming posts a Screen message with the `GameSession.ZoomToColony` payload at the end of that colony's turn,
    which opens the colony screen.
- **`PopupDecisions`** implements `IGameDecisions` with the original GameENG popups (`Dialogs`), including
  number/text input and native/European/King leader pictures.
- **`GameController`** (`IMapViewActions`) does the following:
  - executes every menu command and hotkey of the map (`.Commands.cs`), with enable/hide states per command;
  - drains `GameMessage`s in order and presents them (`.Messages.cs`):
    - popups;
    - woodcuts (`WoodcutEvents`, `alreadyClaimed` for flags 1/2/6);
    - reports (`ReportScenes.ShowEvent`), father elections and price changes;
    - opening Europe on arrival (`arrivingUnit`) and the colony screen.
  - owns the `MusicDirector`, ticked every frame through `GameAudio`.
- **`TradeRouteEditor` / `TradeRouteScene`**: the trade-route list and editor (TRADE menu).
- `MapScene` publishes touch `ContextActions`: Menu, Orders, the directions, the active unit's main orders, and
  End of Turn. While the menu bar is open it publishes only Close. Space = No Orders.
