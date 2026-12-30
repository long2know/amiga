# Web host (`src/Colonization.Web`)

The native games run **on the server**. The optional Amiga emulator runs **in the browser**.
For Colonization, each browser connection gets a game session that ticks at 50 Hz in .NET,
using the same `Colonization.Game` core and `SceneHost` contract as the desktop host. The browser is a thin
terminal:
- the server sends it 320×200 indexed frames and mixed audio;
- the browser sends back pointer, key, text and zoom events.

The original data stays on the server and is never served to the client: only `wwwroot/` is static.

How to play (gestures, buttons): [README](../README.md). Related: [ARCHITECTURE.md](ARCHITECTURE.md)
(host↔game contract, `ContextActions`, `ChoiceList`), [HOST.md](HOST.md) (desktop host; shared viewport and
touch code), [SAVEFORMAT.md](SAVEFORMAT.md) (save files), [PORTING.md](PORTING.md) (status and known
limitations, e.g. no testing on real phones yet).

## Running

```
dotnet run --project src/Colonization.Web                       # http://0.0.0.0:5080 (launchSettings, Development)
dotnet run --project src/Colonization.Web --urls http://0.0.0.0:8080
COLONIZATION_DATA=/path/Colonization_v1.1_AGA_0452.lha dotnet run --project src/Colonization.Web
```

Open the address in a desktop or phone browser. On a phone, use *Add to Home Screen* to install it as a
full-screen PWA.

**Container deployment.** See the [single-volume Compose setup](../README.md#docker-linux-amd64).
`ghcr.io/long2know/amiga:latest` sets `BASE_URL=/amiga` and `Colonization__AssetDirectory=/app/data`.
Startup checks for native game ZIPs at the
volume root and inside each game directory, regardless of `BASE_URL`. Colonization data goes
in `amiga/colonization/`, its optional HD pack in `amiga/colonization/hybrid-hd/`, and Populous
in `amiga/populous/`. Managed imports from the older layout migrate automatically. Keep custom
files outside the managed directories: a replacement ZIP replaces the corresponding pack.
With `BASE_URL=/amiga`, `/amiga/` serves the library, `/amiga/colonization/`
serves the .NET game, WebSocket, saves API and HD assets, and `/amiga/populous/` serves the
[Populous .NET game](POPULOUS.md). The proxy can preserve or strip `/amiga` but must pass
the game segment. `BASE_URL=/colonization` retains the original Colonization landing page,
with Populous at `/colonization/populous/`. With no prefix, Populous is at `/populous/`.

**Finding the game data.** The server checks the following in order:
1. `Colonization:DataPath` in the configuration;
2. `amiga/colonization/` under `Colonization:AssetDirectory` if configured;
3. the `COLONIZATION_DATA` environment variable;
4. When no asset directory is configured, `Colonization_v1.1_AGA_0452.lha` or an extracted `ColonizationAGA` folder, searched upwards from the working directory and the app directory.

If only Populous or the browser emulator is installed, startup shows the library even with
a legacy or empty prefix. Do not put game files in the web root.

**Browser emulator.** `/amiga/emulator/` runs independently of both native engines. Files
selected locally stay in the browser. The browser downloads EmulatorJS and the PUAE
WebAssembly core from the same host, not a third-party game service. The image workflow
stages these files with `python3 tools/amiga_runtime.py`; run that once before starting
a local development server or publishing a container. See [media and controls](../README.md#amiga-emulator).

The emulator page sends `Cross-Origin-Opener-Policy: same-origin` and
`Cross-Origin-Embedder-Policy: require-corp`. Preserve both headers through the proxy.
PUAE uses the threaded WebAssembly core for HDF/HDZ and CD32 I/O, requiring
`SharedArrayBuffer` in a secure context. Floppies and installed WHDLoad ZIPs still use
the single-threaded cores. ZIP input is limited to 128 MiB; hardfiles can expand to
512 MiB. CD images are opened directly, not through ZIP.

`AMIGA_ROM_DIRECTORY` is optional and **separate from the native game asset mount**.
When set to an absolute path, opening the emulator's library lists supported images
under that path and its subfolders. The server skips hidden files, symbolic links,
firmware extensions and native asset pack filenames. It streams a selected file by
opaque ID, returning 409 on a changed size or timestamp until the next scan. The
server never extracts or writes to that folder. The service has no built-in login;
protect the whole deployment or leave this option unset on a public site.

**HTTPS.** AudioWorklet and service workers need a secure context: either `localhost` or HTTPS.
- Over plain HTTP on a LAN, the client falls back to a `ScriptProcessorNode`. Audio still works, but the app is not installable as a PWA.
- For real deployments, terminate TLS in Kestrel (`--urls https://...` with a certificate) or in a reverse proxy. The proxy must forward WebSockets.

### Configuration (`appsettings.json`, section `Colonization`, or env `Colonization__Key`)

| Key | Default | Meaning |
|---|---|---|
| `DataPath` | null | `.lha` file or extracted folder (else env/search, see above) |
| `MaxSessions` | 16 | concurrent games; when full, the longest-disconnected session is evicted, otherwise `server_full` |
| `IdleTimeout` | 10 min | a disconnected session is discarded after this (reconnect within it resumes the game) |
| `InactivityTimeout` | 2 h | a connected session with no input is ended |
| `AudioSampleRate` | 22050 | stream rate (multiple of 50); the client resamples to its output rate |
| `AudioPacketTicks` | 2 | ticks per audio packet (2 = 40 ms) |
| `AudioQueuePackets` | 25 | per-client audio queue; the oldest packets are dropped when the client is slow |
| `MaxFramesInFlight` | 3 | unacknowledged frames before the server stops sending (see Backpressure) |
| `AllowedOrigins` | [] | WebSocket `Origin` allow-list (empty = any) |
| `EnableDebugEndpoints` | false (true in Development) | `/debug/sessions` JSON (frame hash, recent input, counters, `packCoverage` of the last draw list: `{hits, misses, raw, rawPixels, missed{key:reason}, rawImages{key:count}, generated{key:count}}` or null); `POST /debug/restart-sessions` simulates a server restart |
| `CleanupInterval` | 10 s | sweeper period |
| `SaveDirectory` | null (`<app>/saves`) | root of the server-side save folders (see Saves) |
| `MaxSaveFileBytes` | 1 MiB | upload limit per save file (`413` above it) |
| `SaveRetention` | 180 days | a browser's save folder is deleted after this long without use |
| `HdPackPath` | null | HD pack directory served at `/hdpack/` for the Enhanced display mode (else `COLONIZATION_HDPACK`, else `enhanced-pack/` next to the data; none → `/hdpack/*` is 404 and Enhanced uses upscaled original assets) |

`GET /healthz` returns `{status, sessions, connected, max}`.

## Architecture

```
Browser (wwwroot)                                Server (ASP.NET Core / Kestrel)
 main.js     WebSocket, reconnect, decode chain   GameSocketEndpoint  /ws handshake, welcome, receive loop
 renderer.js indexed→RGBA, scaling, HiDPI         SessionManager      token → GameSession, max, eviction, sweep
 input.js    mouse/pen/touch/keys/wheel → msgs    GameSession         50 Hz loop: input → SceneHost.Tick → audio
 gestures.js tap/long-press/drag/pinch            SessionConnection   per socket sender: frame diff, audio queue, acks
 controls.js d-pad, buttons, context actions      Protocol/*          FrameEncoder, Rle, ImaAdpcm, AudioEncoder, parser
 audio*.js   Web Audio + jitter buffer            SceneGameInstance   SceneHost + SoundBoardAudio(SoundBoard(Mixer))
```

**Game loop.** `GameSession` runs on its own task, with one Stopwatch-scheduled 20 ms tick at a time:
- Each tick: `InputState.BeginTick` → drain queued client input → `SceneHost.Tick` → render `rate/50` audio frames.
- After each batch of ticks it publishes the frame (copied under a lock and versioned only when it changed) and wakes the sender.
- If the loop falls more than 10 ticks behind, it drops the backlog instead of bursting.
- While no client is connected, the game is paused: nothing ticks, so the game does not run on unseen.

**Input fairness.** Several messages can arrive within one 20 ms tick, so the session spreads them out:
- A button released in the same tick it was pressed is deferred to the next tick, so a fast tap is still seen as a press followed by a release.
- At most 4 keys are taken per tick.
- Consecutive pointer moves are coalesced.
- The input queue is capped at 512 events.

**Backpressure: the game loop never blocks on the network.** The sender is a separate task per socket.
- It always encodes the *latest* frame against what that client last received. Intermediate frames are skipped, never queued.
- The client acknowledges each frame it has drawn (`ACK seq`). With `MaxFramesInFlight` frames unacknowledged, the sender waits, so a slow link gets fewer frames instead of a growing queue.
  - If no ack has come for over 1 s, it trickles 1 frame/s.
- Audio goes into a bounded queue that drops the oldest packets.

**Sessions.**
- `welcome.token` (192 random bits) is kept in `localStorage`. Reconnecting with `?token=` resumes the same game.
  - The new connection always starts with a keyframe and the current text-input and context-action state.
- A second connection with the same token takes over; the old one is closed with reason `replaced`.
- Sessions end on game quit (Exit to DOS, or quitting from the main menu), the idle or inactivity timeout, eviction, or a crash. The client gets `{"type":"ended"}` and can start a new game.

**Saves (per browser).**
- The client creates a persistent random id (`localStorage` `colz.client`, 24 random bytes, base64url) and sends it as `?client=` on `/ws` and as the `X-Colonization-Client` header on `/api/saves`. It is a header, not a cookie, so cross-site requests cannot use it (no CSRF).
- The game's save directory (`ColonyNN.sav`, `HallFame.dat`) is `SaveDirectory/clients/<sha256(id)[..32]>`, so saves survive the session, reconnects and server restarts. Without a valid id (`[A-Za-z0-9_-]{16,64}`) a session uses a temporary folder deleted with it (`welcome.saves` = `"temporary"`).
- Folders unused for `SaveRetention` are pruned hourly.
- The 💾 toolbar button opens a dialog to list, download, delete and upload saves (backups / moving between browsers):

  | Request | Result |
  |---|---|
  | `GET /api/saves` | `[{name, size, modified}]` |
  | `GET /api/saves/{name}` | file bytes |
  | `PUT /api/saves/{name}` | store body (atomic); 413 when > `MaxSaveFileBytes` |
  | `DELETE /api/saves/{name}` | 204 / 404 |

  Names are canonicalised case-insensitively to `Colony00.sav`–`Colony09.sav` or `HallFame.dat`; anything else is 400, as is a missing/invalid client header.
- The game autosaves (slot 9 each turn, slot 8 every ten years) only when its Autosave option is on; the host never serialises a running game itself (state is owned by the game's logic fiber), so unsaved progress is lost if a session ends.

**Server restart.** On shutdown (`ApplicationStopping`) every session receives `{"type":"ended","reason":"restart"}` and the socket closes with 1012. The client shows "Server restarting — reconnecting…" and retries (≤ 3 s backoff); after a hard crash it sees 1006 and reconnects normally. If the stored token is unknown to the new server, it gets a fresh session and a toast that the old game ended but saved games are kept.

**Thread safety.** Each session has its own `GameAssets`, `Mixer` and `SceneHost`, because the asset caches are not thread-safe. Only the read-only `GameDataSource` is shared.

## Wire protocol (version 1)

`GET /ws?token=&client=&enc=deflate|rle|raw&audio=adpcm|pcm|off&touch=1&width=`

- `touch=1` starts the session with `InputState.HasKeyboard = false`.
- `width=320–480` starts (or resizes a resumed) session with a widescreen logical screen (see *Widescreen* below); omitted = 320.
- Binary messages are little-endian. Server control messages are JSON text.

### Server → client

`welcome` comes first, then the other messages as needed:
```json
{"type":"welcome","protocol":1,"token":"…","session":"…","resumed":false,"saves":"persistent","width":320,"height":200,
 "tickRate":50,"frameEncoding":"deflate","audio":{"codec":"ima-adpcm","sampleRate":22050,"channels":2}}
{"type":"textInput","active":true,"numeric":false,"maxLength":24}   // open/close the on-screen keyboard
{"type":"actions","actions":[{"label":"Enter","key":13},{"label":"Esc","key":27}],   // scene ContextActions
 "choices":{"id":7,"title":"Select a European Power","selected":0,                     // scene ChoiceList, or null
            "items":[{"label":"England","enabled":true,"checked":null},…],"less":null,"more":{"label":"VIEW","key":54}}}
{"type":"ended","reason":"quit|idle|inactive|evicted|error|restart"}
{"type":"error","code":"server_full|unavailable","message":"…"}      // then the socket closes
{"type":"pong","t":123.4}
{"type":"screen","width":400,"height":200}   // logical screen size changed (widescreen); the next frame is a keyframe of that size
{"type":"backdrop","x":40,"width":320}       // centred 320-wide view whose sides get the smooth backdrop (width 0 = none, e.g. the wide map)
```
`actions` is sent when the actions or the choices change (and on attach, before `textInput`). `choices.id` changes whenever the entries change; a new selection alone re-sends the same id.

When another connection takes over the session, the socket is closed with status 1008 and reason `replaced`.

**FRAME** — sent only when the pixels or the palette changed.

| Bytes | Field |
|---|---|
| u8 | `0x01` |
| u8 flags | bit0 keyframe (full screen), bit1 palette present |
| u32 | sequence number (per connection, starts at 1) |
| 96 | palette: 32 × RGB8 (only if flag bit1) |
| u8 | encoding: 0 raw, 1 RLE, 2 zlib (RFC 1950; browsers: `DecompressionStream('deflate')`) |
| u16 n | rectangle count (0 = palette-only update) |
| n × 8 | rectangles `u16 x, y, w, h` |
| u32 len | payload length |
| len | the rectangles' rows, concatenated in order, one byte (colour index 0–31) per pixel, compressed as a whole |

- **Dirty rectangles.** Changed rows are grouped, allowing gaps of up to 3 rows, and each group spans the union of its changed columns. If more than 55 % of the screen changed, one full-screen rectangle is sent instead.
- **Compression.** The server falls back to raw when compression does not shrink the payload.
- **RLE.** A control byte `c < 0x80` is followed by `c+1` literal bytes. A control byte `c ≥ 0x80` repeats the next byte `c−0x80+3` times.
- **Size.** Measured on the boot screen with deflate: a cursor-move frame costs about 300 bytes, and a full keyframe is a few KB.

**AUDIO** — every `AudioPacketTicks` ticks (40 ms). It has a 16-byte header:

| Bytes | Field |
|---|---|
| u8 | `0x02` |
| u8 codec | 0 PCM s16, 1 IMA ADPCM, 2 silence (no payload) |
| u8 | channels (2) |
| u8 | reserved |
| u32 | sample rate |
| u32 | packet sequence |
| u16 | frames |
| u16 | reserved |

- **PCM payload.** Interleaved s16 samples.
- **IMA ADPCM payload.**
  - Per channel: `i16 predictor, u8 step index, u8 0`.
  - Then 4-bit codes, low nibble first, interleaved across channels; in stereo, one byte is one frame (low nibble = left).
  - Each packet decodes on its own (its state is in its header), so dropped packets do not corrupt later ones.
- **Bandwidth.** Measured about 25 KB/s for ADPCM stereo at 22.05 kHz, including headers, and 16 bytes per packet during silence.

**DRAWLIST** (`0x03`, Enhanced display mode, docs/ENHANCED.md B) — replaces FRAME after the client sent DISPLAY 1:
the frame as an ordered list of draw commands with asset identity, so the client can redraw it at HD. Sent when the
frame changed (same trigger, ACK and `MaxFramesInFlight` flow control as FRAME; ACK carries the DRAWLIST seq).
Encoder: `Protocol/DrawListEncoder.cs`; reference decoder: `tests/Colonization.Web.Tests/DrawListProtocolTests.cs`;
JS: `js/enhanced/protocol.js`.

| Bytes | Field |
|---|---|
| u8 | `0x03` |
| u8 flags | bit0 reset (drop all definitions; first list after DISPLAY/KEYFRAME), bit1 palette present |
| u32 | sequence number |
| rest | zlib (RFC 1950) body: |
| · 96 | palette (only if flag bit1) |
| · u16 w, u16 h | screen size (320×200) |
| · u16 n, defs | new definitions (kept by the client until reset/freed) |
| · u16 n, n × u16 | freed image ids (the server keeps ≤ 4 MB of raw images per connection) |
| · u16 n, records | the commands |

Definitions (`str` = u8 length + UTF-8):
- `1` IMAGE: u16 id, str key (`""` = untagged/dynamic bitmap, e.g. composited buffers, minimap; `"~smooth"` =
  untagged generated smooth image such as the widescreen backdrop, drawn de-dithered and interpolated), u8 baked-palette id
  (255 = none), u16 w, u16 h, w·h indexed bytes (0–31, 32 = transparent). Tagged images are sent once per
  connection; untagged ones are deduplicated by content hash.
- `2` PALETTE: u8 id, 96 bytes — the palette a tagged asset was baked with (for the HD colour transform).
- `3` FONT: u16 id, str key (`font:<name>/<size>`), u8 height, u8 baseline, u8 lo, u8 hi, then for each code
  lo…hi plus the missing glyph: i8 advance, i8 x0, u8 width, width·height bytes 0/1.

Records: `0xFF` REUSE u16 start, u16 count = commands `start…start+count−1` of the previous list (delta coding);
otherwise u8 op, i16 clip x, y, w, h, then:

| op | fields |
|---|---|
| 1 FILL | i16 x, y, w, h, u8 colour |
| 2 IMAGE | u16 img, i16 x, y, u8 div (reduction), [i16 w, h if div > 1], u8 hasRemap, [32-byte remap table] |
| 3 SOLID | u16 img, i16 x, y, u8 colour (silhouette) |
| 4 TEXT | u16 font, i16 x, y, u8 colour, u16 len, Latin-1 bytes |
| 5 LINE | i16 x, y, x2, y2, u8 colour |
| 6 PIXELS | i16 x, y, u16 n, n × i32 (`dx \| dy≪12 \| colour≪24`) |
| 7 TILED | u16 img, i16 x, y, w, h, i16 originX, originY |
| 8 XOR | i16 x, y, w, h, u8 mask |
| 9 COPY | u16 img, i16 x, y, w, h, i16 srcX, srcY (opaque) |
| 10 MAGNIFY | i16 x, y, w, h, u16 subW, subH, u16 n, n nested records (no REUSE) — sub-list scaled into the box |

Replaying the records at 1× reproduces the FRAME pixels exactly (`frameHash` of the replay = the server's
`/debug/sessions` `frameHash`; checked by `DrawListsRoundTripToTheExactFrame` and `tests/web-e2e/enhanced.mjs`).
Measured (12 scripted menu/new-game steps, deflate): FRAME ≈ 110 KB vs DRAWLIST ≈ 32 KB, both excluding audio.

**HD pack** — `GET /hdpack/manifest.json` (`no-cache`) and `GET /hdpack/<file>` (`max-age=86400`, ETag; clients
append `?h=<inputHash>` so a rebuilt entry gets a new URL). Only the manifest and the files its entries reference
(`file`, `remap`, `glyphs`, `svg`; png/webp/json/ttf/otf/svg — SVGs with `Content-Security-Policy: default-src
'none'; style-src 'unsafe-inline'; sandbox`) are served — never the original data files. 404 without a pack.
Draw lists themselves carry decoded indexed asset pixels (needed for the 1× fallback); the original archive is not
exposed.

### Client → server (binary, ≤ 1024 bytes)

| Type | Layout | Meaning |
|---|---|---|
| `0x10` POINTER | u8 action (0 move, 1 down, 2 up), u8 device (0 mouse, 1 touch, 2 pen), u8 button (0 L, 1 R, 2 M), i16 x, i16 y | game-space coordinates (0–W−1, 0–199; W = logical width, 320 unless widescreen) |
| `0x11` KEY | u8 down, u8 flags (bit0 repeat, bit1 virtual), u8 mods (1 shift, 2 ctrl, 4 alt, 8 meta/Amiga), u8 codeLen, DOM `code` UTF-8, DOM `key` UTF-8 | physical or on-screen key |
| `0x12` TEXT | UTF-8 (≤ 64 chars) | text typed on the on-screen keyboard (`InputState.PushText`) |
| `0x13` ZOOM | i8 steps | pinch / ctrl+wheel (`InputState.AddZoom`) |
| `0x16` SCROLL | i8 steps | wheel (`InputState.AddScroll`) |
| `0x17` ACTION | u16 game key | on-screen button: injects a `GameKeys` code (keypad digit, order letter, `GameKeys.Menu` 0x200, context action) |
| `0x18` CHOICE | u8 index, u32 list id | tap on choice row `index` of the list `id` from the last `actions` message; dropped unless that list is still shown and the row is enabled; then `GameKeys.Choice(index)` is pushed. ACTION never carries choice keys (≥ 0x300) |
| `0x14` ACK | u32 seq | frame drawn (flow control) |
| `0x15` KEYFRAME | — | client lost sync (decode error): next frame is a keyframe (draw lists: next list resets) |
| `0x19` DISPLAY | u8 mode (0 frames, 1 draw lists) | Enhanced display mode on/off; the stream restarts with a keyframe / reset list. Reset to 0 on every (re)connection |
| `0x1A` SCREEN | u16 width | requested logical width (clamped to 320–480). Applied on the next tick: the session's `SceneHost.Resize`, a `screen` message, then a keyframe (its single full rect carries the new size) / reset draw list with the new header size |

Text `{"type":"ping","t":…}` is answered with `pong`.

**Keys** (`Protocol/KeyMap`):
- Keys are mapped server-side to `GameKeys`. Numpad digits become `'0'`–`'9'`, which the game uses as directions.
- Named keys become the extended codes; F1–F10 are mapped, with Help → F1.
- Printable characters are delivered as the character itself (VANILLAKEY semantics), so physical keyboards send KEY messages only.
- A non-virtual KEY sets `HasKeyboard = true`.

## Client

**Scaling.** `js/viewport.js` mirrors `Engine/Presentation/Viewport.Compute`; keep the two in sync.
- It uses an integer scale when that covers at least 85 % of the best fit (97 % at `devicePixelRatio` ≥ 2, where fractional scaling is barely visible and phones need the area). Otherwise it fits the frame with the aspect ratio preserved, using *sharp-bilinear*: a nearest-neighbour prescale by `ceil(scale)` into an offscreen canvas, then a smooth downscale to the target. Pixels stay crisp, and only their edges are blended.
- The canvas backing store is sized in device pixels (`devicePixelRatio`) and snapped to device pixels.
- The frame is letterboxed and respects the safe-area insets (`viewport-fit=cover`).
- Layout is recomputed on resize, orientation and DPR changes (ResizeObserver, `visualViewport`).
- Overrides: `?aspect=square|4:3|stretch` and `?scaling=auto|integer|fit`.

**Widescreen** (DEVIATION, docs/ARCHITECTURE.md *Widescreen*). The logical screen stays 200 px high; its width
W = clamp(round(200 × game-area aspect), 320, 480) (`protocol.js wideWidth`, ≡ `Viewport.WideGameWidth`), so Fit
window has no bars for aspects between 16:10 and 2.4:1. Portrait windows and phone layouts whose touch controls
take the side space keep 320.
- `main.js layout()` computes W from the game cell (after the touch controls) and sends SCREEN when it changes
  (also `width=` on connect). The `screen` message is queued behind pending frames in the decode chain; the renderer
  (`renderer.js resize`) reallocates its buffers and the next keyframe has the new size.
- Frames handed to render layers carry `width`/`height`; `computeViewport`/`toGame` use the current width.
- On the map the viewport shows more tiles; every other screen stays 320 wide and centred over a backdrop
  generated from its own edge. In every display mode `js/backdrop.js` overlays the sides with a smooth version
  (`backdrop` message → `renderer.setBackdrop`): the displayed canvas's edge columns are mirrored, Gaussian-blurred
  on the GPU (canvas `filter: blur`), and darkened; an opaque `.backdrop-layer` canvas above the render layers.
- With Layout = Widescreen, Auto scaling fills the window (`computeViewport` option `fill`): no integer snapping and
  sub-pixel gaps stretched away, so there are no bars within the aspect range; explicit Integer still applies.

**Display settings.** The toolbar's ⚙ button opens `#settings` (`js/settings.js`), which works on desktop and on
phones (touch targets ≥ 44 px).
- **Display:** Original (the default 2D path above), Filtered or Enhanced. Filtered uses the WebGL2 shaders in
  `js/filters/`; see docs/ENHANCED.md §A. Enhanced is the step-B plug-in and is greyed out when unavailable.
- **Scaling:** Auto, Fit window or Integer.
- **Layout:** Classic 320×200 or Widescreen. Unset (`auto`) = Widescreen in Filtered/Enhanced, Classic in
  Original (which stays pixel-identical).
- **Filter:** xBRZ (Auto or 2–6×), ScaleFX, omniScale, CRT or Smooth, with an optional CRT overlay.

Choices persist in `localStorage['colz.display']`. URL parameters override them for that load: `?display=`,
`?scaling=`, `?filter=`, `?filterScale=`, `?crt=0|1` and `?layout=classic|wide`. If WebGL2 is missing or fails, the client returns to
Original and shows a toast.

The server serves `.glsl` as `text/plain`, so restart an older running server after updating.

**Input.**
- **Mouse and pen** pass straight through, including right and middle buttons. The browser cursor stays visible over the game. Clicking the canvas restores keyboard focus. Hold the right mouse button for the Amiga map menus and release over an item to choose it.
- **Touch** goes through `js/gestures.js`, a mirror of `Engine/Presentation/TouchGestureRecognizer`:
  - a tap is a left click;
  - a long press (0.5 s) is a right click, i.e. help or the Amiga menu;
  - the tap/long-press slop is 10 CSS px converted to game pixels at the current scale (`slopFor`, min 2), so finger jitter stays a tap however large the game is drawn (the desktop app's `TouchInput` scales `TouchGestureRecognizer.SlopFor` by DPI the same way);
  - a drag is a held left button plus moves;
  - a pinch sends ZOOM steps, one step per ±25 %.
- **Browser gestures** are suppressed on the canvas: `touch-action: none`, plus iOS `gesture*` and double-tap handling.
- **Wheel** sends SCROLL; ctrl+wheel (trackpad pinch) sends ZOOM.

**Touch devices** (coarse pointer; force with `?controls=1` or `?controls=0`) get collapsible on-screen controls:
- **Placement** (`js/layout.js`, a pure solver). For the current viewport, safe-area insets and button count it evaluates arrangements and picks the one that does not overflow and gives the game the largest scale:
  - *side*: a left column (toolbar, buttons, d-pad) and 0–3 right sub-columns of buttons; a variant moves the toolbar into a strip above the game, using height the 16:10 game cannot fill;
  - *bottom*: a dock under the game with the toolbar/d-pad column and a button grid.

  Every control is ≥ 44 CSS px; controls start at their minimum size and receive whatever space the game's aspect ratio leaves over. Long labels wrap to two lines with a smaller font. Only if nothing fits (very many actions on a tiny screen) does a zone scroll (`data-overflow=1`). The layout is recomputed on resize/orientation and whenever the `actions` change. With hysteresis: more buttons shrink the game at once, but fewer buttons only let it grow back after 1.5 s with no touch down, so the game does not jump under the finger while popups open and close (spare cells stay empty). A rotate hint shows briefly on portrait phones.
- **D-pad.** 8 directions sending keypad digits, repeating while held. The centre is Enter.
- **Buttons.** Enter, Esc, Menu (`GameKeys.Menu`, opens the menu bar) and Help (F1).
- **Context actions.** The scene's `ContextActions` become an extra row of buttons. On the map these are Menu, Orders, the active unit's enabled orders (labels from MenuENG.txt), and End of Turn; Close while the menu bar is open. Popups offer OK/Cancel, and woodcuts and reports offer Continue. Fixed buttons with the same key, and direction actions (already on the d-pad), are hidden.
- **Choice panel** (`#choices`). While the scene publishes `choices` (a popup's rows, an open menu-bar drop-down, the Orders popup, job/CHANGE/BUY/amount popups in the colony and Europe, the Colonizopedia index, save/load slots, quick amounts of a number field), the d-pad's cell shows them as a scrolling list of rows ≥ 44 CSS px (two-line labels, ☑/☐ for checkboxes, disabled rows greyed, the selection highlighted and scrolled into view), with a title when there is room and a pager for `less`/`more` (previous/next menu, next Colonizopedia page). Rows fire on click, so the list can be flicked; a tap sends CHOICE and the game acts as if the row were clicked. Enter, Menu and Help are hidden meanwhile (Esc stays). The game rect is the same with and without the panel.
- **Toolbar.** Controls toggle, keyboard, saves (💾), mute and fullscreen. F11 also toggles fullscreen; on mobile, entering fullscreen also tries to lock landscape.
- **On-screen keyboard.** When the server sends `textInput.active`, a hidden `<input>` is focused to bring up the keyboard (numeric when requested), and the keyboard button pulses.
  - iOS only opens the keyboard from a user gesture, so tapping the button is the fallback.
  - Typed characters go out as TEXT; Backspace, Enter and Escape go out as virtual KEY messages.

**Audio.**
- The AudioContext is created and unlocked on the first pointer or key gesture, with a silent buffer for iOS. A hint is shown until then.
- Packets are decoded on the main thread and linearly resampled to the context rate, continuously across packets.
- They feed an **AudioWorklet** with a jitter buffer (`js/audio-worklet.js`), or the ScriptProcessor fallback with the same buffer class:
  - Start-up target is 120 ms.
  - Each underrun adds 40 ms to the target, up to 400 ms; after 30 s without underruns the target decays back step by step.
  - Clock drift between server and sound card is absorbed by reading at a ratio of 1 ± ≤0.5 % (interpolated) steered by the smoothed fill level, so the buffer neither drains nor overflows over long sessions.
  - An underrun fades out the remaining samples and playback fades in on restart, so there are no clicks.
  - When the buffer falls too far behind real time (e.g. after the tab was backgrounded), it skips back to the target.

**Connection.**
- Frames are decoded strictly in order (a promise chain), drawn on the next animation frame, then acked.
- A decode error sends a KEYFRAME request.
- On disconnect the client reconnects with exponential backoff (0.5 s → 8 s) and also on `online` and `visibilitychange`, resuming via the stored token.
- `window.colz` exposes stats, `hash()` (FNV-1a of pixels + palette, equal to the server's `/debug/sessions` `frameHash`) and `dropConnection()` for tests.

**PWA.**
- `manifest.webmanifest` declares fullscreen display and any orientation.
- `sw.js` is a pass-through service worker: the game is streamed, so nothing is cached offline.
- The icons in `wwwroot/icons` were generated procedurally and contain no game art.

## Tests

- `tests/Colonization.Web.Tests` (xUnit):
  - protocol round-trips (RLE, ADPCM, frame diff → reconstruction), the parser and KeyMap;
  - session input fairness, and SessionManager resume, eviction, sweep and restart shutdown;
  - SaveStore (name canonicalisation, per-client folders, atomic write, prune) and the `/api/saves` endpoints;
  - `WebApplicationFactory` integration: welcome, frames and audio, resume by token, ack throttling, takeover, input reaching the game, no raw data served;
  - the real `MainMenuScene` in a session (popup, context actions, choices and CHOICE picks, music, the leader-name text input); it needs the original data and is skipped without it;
  - CHOICE parsing, and choice picks reaching the game only for the list currently shown.
- `tests/web-e2e` is a headless Chrome smoke test using `playwright-core` and the system Chrome (`CHROME=` to override). Start the server in Development, then:
  ```
  cd tests/web-e2e && npm install && node e2e.mjs      # screenshots → artifacts/web-screenshots/
  cd tests/web-e2e && npm test                          # node:test units: jitter buffer drift/underrun/decay, gesture slop, layout incl. choice panel, display settings
  BASE=http://127.0.0.1:5080 SAVE=colony.sav node filters.mjs   # display modes/filters (screenshots → artifacts/web-screenshots/filters/)
  BASE=http://127.0.0.1:5080 SAVE=colony.sav node enhanced.mjs  # Enhanced (HD) mode; server needs Colonization__HdPackPath (→ artifacts/web-screenshots/enhanced/)
  BASE=http://127.0.0.1:5080 SAVE=colony.sav node widescreen.mjs  # widescreen at 1920×960, 2560×1300, 1366×650, 3840×2160, phone landscape × Original/Filtered/Enhanced; checks zero bars and a smooth backdrop (→ artifacts/web-screenshots/widescreen/; ONLY=, MODES= to narrow)
  ```
  - `filters.mjs` launches Chrome with `--enable-unsafe-swiftshader --use-angle=swiftshader` for WebGL2. It checks:
    - Original is the default and stays pixel-identical, including after a Filtered round-trip;
    - every filter compiles and draws, and draws again after re-activation;
    - settings persist through the dialog and a reload, and the `?display=` override works;
    - with no WebGL2, the client falls back to Original and shows a toast;
    - it reports ms/frame for every filter on a 4K-sized canvas.
  - With `SAVE` (a save containing a colony), it also screenshots every filter on the map and colony screens at
    1280×800, 844×390 and 390×844.
  - To create such a save, run
    `PLAYTEST_TURNS=6 PLAYTEST_SAVE=$PWD/colony.sav dotnet test tests/Colonization.Game.Tests --filter FullyQualifiedName~PlaytestLongGame`.
  - `driver.mjs` is a manual QA helper (not part of the automated run): a small HTTP server on `PORT` that keeps a browser page open and accepts JSON commands (`open`, `tap`, `long`, `drag`, `pinch`, `click`, `rhold`, `key`, `type`, `btn`, `choice` (tap a choice row by `label` or `index`), `choices` (panel state), `shot`, `state`, …), e.g. `curl -s localhost:5199 -d '{"cmd":"tap","x":160,"y":100}'`.
  - It checks the following:
    - desktop integer scaling and sharp-bilinear fit;
    - the frame hash equals the server's;
    - mouse buttons, keyboard and audio flow (worklet);
    - reconnect resume and second-tab takeover;
    - in phone portrait (390×844) and landscape (844×390) with touch emulation:
      - tap → left click;
      - long-press → right click;
      - drag, and pinch → zoom;
      - d-pad and Menu buttons;
      - context-action buttons;
      - a jittery tap (6 CSS px) stays a tap;
    - a fresh phone session is played from the main menu through the on-screen buttons only:
      - language, main menu (America), difficulty and nation are picked by tapping choice-panel rows; each panel has rows ≥ 44 px, clear of the game (`*-choices-*.png`);
      - the leader-name request opens the on-screen keyboard, and typed text is forwarded;
      - the map offers the unit's orders as buttons (directions stay on the d-pad);
      - d-pad ← moves the ship;
      - Menu opens the menu bar, which offers only Close; its GAME drop-down fills the choice panel, the pager switches menus, Save Game… lists the slots; the game area does not move when the choices appear (screenshots `*-map.png`, `*-menu.png`, `*-choices-slots.png`);
    - the touch layout at 667×375, 844×390, 390×844, 360×640, 1024×768 and 768×1024 (plus a 15-extra-action stress case at 667×375 and 360×640): every control ≥ 44 px, inside the viewport, not over the game, not clipped, no overlaps (`layout-*.png`);
    - saves: upload through the dialog, simulated server restart (overlay → new session → toast), the save is still listed (`saves-dialog.png`, `restart-toast.png`).

## Wiring notes

- **First scene.** `OriginalDataGameFactory.Create` starts the real game through `Ui/GameFlow/GameLauncher` (main menu → map). `Engine/Hosting/BootTitleScene` is no longer used by either host.
- **Shared code.** Both hosts start the game through `Ui/GameFlow/GameLauncher`. `GameDataLocator` is host-agnostic.
- **Buttons.** The fixed buttons are the d-pad, Enter, Esc, Menu (`GameKeys.Menu`, opens the `MenuBar`) and Help. Everything else (unit orders, End of Turn, OK/Cancel, Close) comes from the top scene's `ContextActions`. Fixed buttons with the same key, and direction actions (which are on the d-pad), are hidden.
- **End-turn key.** There is no dedicated end-turn button; Enter is used, as in the original once no units are left to move.
- **Saving.** COLONIZATIONSAVES: is the browser's persistent folder `SaveDirectory/clients/<hash>` (see *Saves (per browser)*), so saves outlive sessions and server restarts; only sessions without a valid client id use a temporary folder that is deleted with the session. A server restart still ends every running game (unsaved progress is lost).
- **Cost per session.** One session is one game core plus a Mixer. With one client on the boot scene (music playing), the Debug-build server process used about 2 % of a core and 125 MB of RSS.
