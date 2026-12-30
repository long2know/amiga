# Desktop host (`src/Colonization.App`) and audio mixer

The desktop host runs the game in a Raylib window (Windows, Linux x64, macOS). How to play: [README](../README.md).
Related: [ARCHITECTURE.md](ARCHITECTURE.md) (host↔game contract), [WEB.md](WEB.md) (the browser host, which
shares the viewport, touch and audio code), [PORTING.md](PORTING.md) (status and limitations).

## Running

```
dotnet run --project src/Colonization.App -- [options] [path/to/Colonization_v1.1_AGA_0452.lha]
```
Data: argument / `--data`, else `$COLONIZATION_DATA`, else `Colonization_v1.1_AGA_0452.lha` (or an
extracted `ColonizationAGA` folder) searched upwards from the executable and the current directory.
`--help` lists all options.

Window: titled "Sid Meier's Colonization", resizable, HiDPI-aware (`--no-hidpi` to opt out); the
320×200 indexed screen is converted with the active palette to an RGBA texture every frame.
Placement is computed by the host-agnostic `Colonization.Game.Engine.Presentation.Viewport` (shared
with the web host) in physical framebuffer pixels, centred with letterbox bars, never distorted
(except `--aspect stretch`), for any window shape including portrait:

* `--scaling auto` (default): whole-number scale (nearest-neighbour) when it reaches ≥85 % of the
  best fit, otherwise **sharp-bilinear** fit — nearest-neighbour prescale by ⌈scale⌉ into a render
  texture, then bilinear down to the window, so pixels stay crisp and only their edges blend.
  E.g. 1920×1080 → 5× (1600×1000); 1366×768 → 1229×768; 800×1280 → 800×500.
* `--scaling integer`: largest whole-number scale (fit if the window is smaller than 1×);
  `--scaling fit` / `smooth` / `--no-integer-scaling`: always fill as far as aspect allows.
* `--filter none|xbrz[:2-6]|scalefx|omniscale|crt|smooth`, with an optional `+crt` (e.g. `xbrz+crt`): real-time
  pixel-art filter. The libretro GLSL shaders are shared with the web client and embedded from
  `Colonization.Web/wwwroot/js/filters/shaders`.
  - `Rendering/FilterPipeline` runs them as Raylib shader passes into render textures (RGBA16F where ScaleFX needs
    it).
  - The final pass draws into the viewport's destination rectangle, so letterboxing, HiDPI and input mapping are
    unchanged.
* `--enhanced` / `--hdpack <dir|off>` / `--hd-scale <n>`: Enhanced (HD) mode (ENHANCED.md B). The screen records
  its draw list each tick; `Rendering/EnhancedFrameRenderer` redraws it with the reference `HdRenderer` at the
  viewport's native resolution (fractional scale = viewport width / logical width; `--hd-scale <s>` caps it, 0.25–64)
  when the frame changed, and `EnhancedPresenter` draws it 1:1 into the viewport (overrides `--filter`; Auto scaling
  becomes Fit). Headless, `--hd-scale` is the screenshot scale (default: the pack scale). Headless, every screenshot also gets an HD twin `<name>-hd.png` and a pack coverage dump `<name>-hd.txt`; pack misses are logged to stderr once per key.
  `--make-test-pack <dir>` writes the test pack and exits.
  - The default `none` keeps the presenter above (the original pixels).
  - If a shader fails, the host prints a message to stderr and keeps the presenter.
  - See docs/ENHANCED.md §A.
* `--aspect square|4:3|stretch` (4:3 = 1.2× tall pixels, 320×240 per 1×); `--scale n` and
  `--window-size WxH` set the initial window size.
* `--widescreen` / `--classic` (`--no-widescreen`): widescreen layout (docs/ARCHITECTURE.md *Widescreen*). Default:
  on with `--enhanced` or a `--filter`, off otherwise (the original look stays pixel-identical). The logical width
  follows the window (`Viewport.WideGameWidth`, minus the touch action bar): W = clamp(round(200 × aspect), 320, 480);
  `--screen-width 320-480` fixes it. The map shows more tiles; other screens stay centred over a backdrop
  (windowed: GPU-blurred mirrored edges, `Windowed/BackdropPresenter`). Auto scaling then fills the window (no bars).

Touch (`Presentation.TouchGestureRecognizer`, host-agnostic): tap = left click, long-press (0.5 s) =
right click, drag = left button held while moving, two-finger pinch = zoom (`ZoomEvent`, factor and
centre in game pixels). The mouse wheel also produces `ZoomEvent`s (1.25× per notch). Events carry a
`PointerKind` (Mouse/Touch). Raylib on desktop GLFW has no multi-touch — touchscreens arrive as an
emulated mouse — so `--touch` treats the left mouse button as a finger (tap/long-press/drag; pinch
needs a platform where Raylib reports touch points, which are used automatically when present). Keys: **Alt+Enter** fullscreen
(borderless), **Ctrl+M** mute, **F11** cycle filters (none → xbrz → scalefx → omniscale → crt → smooth → xbrz+crt), **F12** screenshot into the working directory. The mouse is mapped to
320×200 coordinates (OS cursor hidden over the picture — the game draws its own pointer). Game logic
ticks at a fixed 50 Hz (PAL vertical blank); rendering follows vsync.

Audio: `Colonization.Game.Engine.Audio.Mixer` renders 44.1 kHz 16-bit stereo, pulled into a Raylib
`AudioStream` from the main loop. `--no-audio`, `--mute`, `--volume`, `--music-volume`,
`--sfx-volume` (0-100).

## Mixer (`src/Colonization.Game/Engine/Audio`)

* `Mixer` — music through `ModPlayer` (incremental `Render`; songs loop on order wrap / `Bxx` and end on
  `F00` via `ModPlayer.HonourStopCommand`), effects as one-shot signed 8-bit PCM at period 428
  (8287 Hz), volume 64, on Paula channel 2 (right side, LRRL panning). While an effect plays it owns
  channel 2: the music voice there is silenced (`ModPlayer.MutedChannels`) but keeps advancing; a new
  effect cuts off the previous one. Master/music/effects volume and mute. Thread-safe, headless.
* `SoundBoard` — executes the game's sound event codes (hunk09 `FUN_00016182`): 0 stop all,
  2 stop music, 8 "music playing?", 0x20-0x3F/0x8022/0x8023 music (not restarted if the same song is
  playing), 0x40-0x5D effects. The music-volume codes 1/3 are not handled (argument scale of the
  replayer routine not identified; see [PORTING.md](PORTING.md), known limitations).

## Headless mode (automated tests)

```
dotnet run --project src/Colonization.App -- --headless --script run.txt --screenshot-dir shots [--audio-out out.wav]
dotnet run --project src/Colonization.App -- --headless --frames 100 --screenshot-dir shots   # writes shots/final.png
```
No window or audio device; deterministic 50 Hz ticks, the mixer still renders 882 frames per tick.
Script format (one command per line, `#` comments):

| Command | Effect |
|---|---|
| `wait 50` / `wait 500ms` / `wait 2s` | advance ticks |
| `move X Y` | pointer to (X,Y) in game coordinates (320×200, or W×200 in widescreen; centred screens start at x = (W−320)/2) |
| `click X Y [left\|right\|middle]` | press, one tick, release |
| `down X Y [button]`, `up X Y [button]` | press / release |
| `key NAME[+NAME…]` | e.g. `key Enter`, `key Kp8`, `key Shift+A` — press, one tick, release (printable keys also type their character) |
| `keydown NAME`, `keyup NAME` | hold / release (names: `Key` enum in `Input/InputModel.cs`, aliases Esc, Return, Shift, Ctrl, Alt, 0-9) |
| `text Some words` | typed characters, one tick |
| `touch down\|move ID X Y`, `touch up ID` | raw touch contacts through the gesture recognizer |
| `tap X Y`, `longpress X Y` | touch tap (left click) / long-press (right click) |
| `drag X1 Y1 X2 Y2 [TICKS]` | one-finger drag over TICKS ticks (default 10) |
| `pinch X Y FROM TO [TICKS]` | two fingers centred on (X,Y), FROM→TO pixels apart (zoom TO/FROM) |
| `action LABEL` | press the action-bar button LABEL (scene context action or `Menu`) |
| `choice LABEL` | pick the published choice LABEL (exact, else prefix; `#N` = entry N) |
| `screenshot [NAME]` | write `NAME.png` (default `shot-0001.png`, …) |
| `quit` | stop |

Headless runs are classic 320×200 unless `--screen-width W`, or `--window-size WxH` with widescreen on
(`--widescreen`, `--enhanced` or a `--filter`), is given; screenshots then are W×200.

## Windowed smoke test (Xvfb)

```
xvfb-run -a -s "-screen 0 1280x800x24" dotnet src/Colonization.App/bin/Debug/net11.0/Colonization.App.dll \
    --exit-after 120 --window-screenshot window.png
```
`--window-screenshot` uses Raylib `TakeScreenshot` (which writes into the working directory) and moves
the file to the requested path. Input can be injected with `xdotool` (window name "Sid Meier's Colonization"). Check scaling with
`--window-size` matching the Xvfb screen (e.g. 1920x1080, 800x1280, 1366x768) and `xdotool
windowsize` for live resizes.

## Game contract wiring

`Program.cs` builds a `SceneStack` with `SoundBoardAudio` (on the host's `Mixer`) and calls
`Ui/GameFlow/GameLauncher.Start`. That pushes the ported `MainMenuScene`; a new or loaded game then runs on the
map (see [ARCHITECTURE.md](ARCHITECTURE.md), "Game flow glue"). The stack is wrapped in a `SceneHost` (default palette
Viceroy.pal), and `Hosting/GameSession` drives it at 50 Hz for both the windowed and the headless runner.
In headless mode the logic runs inline, so runs are deterministic. `--saves DIR` sets COLONIZATIONSAVES:
(default `<ApplicationData>/Colonization/Saves`, i.e. `%APPDATA%\Colonization\Saves` on Windows and
`~/.config/Colonization/Saves` on Linux/macOS). It holds `Colony00.sav`–`Colony07.sav` (Save Game slots),
`Colony08.sav`/`Colony09.sav` (autosaves when the Autosave option is on), `Colony10.sav` (written before the
final scoring) and `HallFame.dat`, in the original format ([SAVEFORMAT.md](SAVEFORMAT.md)); they can be
uploaded to the web host's save dialog and vice versa. `--popup` / `--text-popup` / `--number-popup SECTION` open a
GameENG.txt popup (`Ui/Framework/Dialogs`) over it for UI testing; the result is printed.

How to play (keyboard):
- Keypad digits / arrows: move the active unit.
- Space: no orders; W: wait; F: fortify; S: sentry; B: build colony; G: go to port; L / U: load / unload.
- Enter: open the colony under the unit, or end the turn.
- Alt + letter: menu shortcuts. The right mouse button or a click on the bar opens the menu bar.
- Touch: tap, drag and long-press (right click); the action bar offers Menu, the orders and Close.

Input: Raylib / the script produce host events (`Input/InputModel.cs`), and `Input/GameInputAdapter` folds
each tick's events into `InputState`:
* pointer moves and buttons keep their `PointerKind`; touch gestures arrive as Left (tap, drag) / Right
  (long-press);
* the wheel gives `AddScroll(+1 = down)` and `AddZoom(−1)` per notch; pinch factors become whole
  zoom steps (1.25× per step);
* printable characters come from the OS text input (VANILLAKEY). Keypad digits always come from their
  key, so NumLock doesn't matter, and the duplicate character is dropped. With Ctrl/Alt held, a letter
  or digit comes from its key (for shortcuts). Esc, Enter, Backspace, Tab, Del, Ins, F1–F10, Help (F1),
  and the cursor and navigation keys map to `GameKeys`. Alt sets `InputModifiers.Amiga` (menu shortcuts).
* `InputState.HasKeyboard` is false with `--touch` or `--no-keyboard`.

Text input (`TextInputRequest`): on desktop, typed keys go straight to the game's key queue; no
on-screen keyboard is shown.

Action bar: when there is no keyboard, the bottom of the window shows the top scene's `ContextActions`
plus a **Menu** button (`GameKeys.Menu`). Pressing a button injects its key. Presses that start on the
bar never reach the game. The layout comes from `Engine/Presentation/ActionBarLayout`, which is
host-agnostic and unit-tested. The bar uses the letterbox space when there is enough; otherwise the
game is fitted above it. In headless scripts, `action LABEL` activates a button by its label.

Choice panel: while the top scene publishes a `ChoiceList` (popup rows, menu-bar drop-down, Orders, colony
and Europe popups, Colonizopedia index, save/load slots, quick amounts), the action bar also shows a panel of
rows as tall as the bar — in the right letterbox when it is wide enough (the game stays put), else below the
game (portrait), else in a column right of the game, which moves left (and narrows if it must). Rows that
don't fit scroll with up/down buttons (host-side); the list's own Less/More (neighbouring menu, next page) sit in
the same pager row. Tapping a row pushes `GameKeys.Choice(i)`. Layout: `ActionBarLayout.Compute(..., choices,
scroll)` / `ChoicePanelLayout`. In headless scripts, `choice LABEL` (or `choice #N`) picks an entry.
