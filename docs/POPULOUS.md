# Populous browser build

`wwwroot/populous/disk.js` reads the original Amiga Old File System (OFS) disk in the
browser. It checks the volume, file headers, block checksums and data chains for the files
it consumes. It targets the version with `POP`, `populous`, `populous.prg`, `DAD` and
990-byte `level.dat`. Other Amiga releases and expansion disks have not been verified.

## Disk and program observations

The tested ADF has SHA-256 `55f74cacf20baca2ff23d7543617d90739c3fb277d670ef9725424b7843a07da`.
It matches the single ADF in the supplied ZIP (REA archive evidence
`ev_2d168c6dd38dc43b8b529ddd65a37b9d58e6148616ab603065bfd148ec7aae1d`).

- `s/startup-sequence` starts two introductory programs and then `populous.prg`. The browser
  blanks the intro commands on an in-memory copy and updates the OFS checksum. The original
  file and game code are unchanged.
- The `DAD` payload after the first four bytes begins with an absolute jump to `$70f38`.
  The inferred load address `$5e7c8` places the startup routine there (REA/Ghidra evidence
  `ev_09e399815d1463c9ef0f12306d217b87c6fecaa50c4e1a8dce136b1eda6c743b`).
  The running machine's chip RAM also contained that jump at `$5e7c8`.
- The conquest lookup translates the seed step at `$6c25e`, syllable selection at `$6961a`
  and world increments at `$698f4`. It reads the three pointer tables from the supplied disk.
  World zero is special. All 495 generated names matched the WHDLoad `WorldsOverview` guide.

## Runtime

The tested configuration uses the single-threaded PUAE WebAssembly core, A1200, AROS,
mouse input and direct keyboard input. The default A500 configuration did not boot reliably.
Chrome reached the game map and a minimap click changed the terrain view. This does not
establish timing or audio parity, completion of all worlds, multiplayer or touch support.
The program still executes under emulation: the 68k simulation, rendering and audio routines
have not been rewritten as native .NET code.

`tools/populous_runtime.py` verifies SHA-256 hashes of the EmulatorJS and core-puae 4.2.3
npm distributions, bundles the browser scripts in loader order and disables the localhost
update check. The generated runtime stays outside Git. EmulatorJS's GPL license is included in
`runtime/LICENSE.txt`; each PUAE `.data` archive includes its own `license.txt`. Upstream:
[frontend](https://github.com/EmulatorJS/EmulatorJS), [core](https://github.com/EmulatorJS/libretro-uae),
[core builds](https://github.com/EmulatorJS/build).

For the optional disk-backed checks, run `POPULOUS_ADF=/path/to/populous.adf npm test`
from `tests/web-e2e`. No disk is required for the standard CI suite.
