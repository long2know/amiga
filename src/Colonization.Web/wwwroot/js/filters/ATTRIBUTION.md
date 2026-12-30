# Filter shaders: sources and licences

These shaders are copied unchanged from the libretro shader collection,
https://github.com/libretro/glsl-shaders (master branch). Each file keeps its original header with the
copyright and licence notice. `pipeline.js` (web) and `src/Colonization.App/Rendering/FilterPipeline.cs`
(desktop) compile them by adding a version/define prelude; the files themselves are not edited.

| File | Upstream path | Author(s) | Licence |
|---|---|---|---|
| `shaders/xbrz-freescale.glsl` | `xbrz/shaders/xbrz-freescale.glsl` | Zenju (xBRZ), Hyllian (xBR vertex code / texel mapping), libretro port | **GPL-3.0** (xBRZ), and MIT for Hyllian's parts. The whole file is GPL-3.0. |
| `shaders/scalefx-pass0.glsl` … `scalefx-pass4.glsl` | `scalefx/shaders/scalefx-pass*.glsl` (preset `scalefx/scalefx.glslp`) | Sp00kyFox | MIT |
| `shaders/omniscale.glsl` | `omniscale/shaders/omniscale.glsl` | Lior Halphon (port by hunterk) | MIT |
| `shaders/crt-lottes.glsl` | `crt/shaders/crt-lottes.glsl` | Timothy Lottes (libretro port) | Public domain |

These shaders were written for this project, in the same libretro format:

| File | Purpose |
|---|---|
| `shaders/stock.glsl` | Pass-through. The final pass of an upscaler (nearest or bilinear) and the "Smooth" filter. |
| `shaders/crt-overlay.glsl` | The crt-lottes scanline profile and shadow mask applied over an already upscaled image ("CRT scanlines on top"). Derived from the public-domain crt-lottes. |
| `shaders/alpha-merge.glsl` | Takes colour from an upscaled pass and alpha from the original. Used by `upscaleImage()`. |

These shaders were evaluated and **not** included: crt-geom (GPL-2.0) and hqx (LGPL-2.1, plus lookup-table textures).
omniScale stands in as the HQx-like filter.

xBRZ is [GPL-3.0](COPYING-GPL-3.0.txt). Any distribution that ships `xbrz-freescale.glsl` (the web client and the desktop build,
which embeds the file) must follow the GPL-3.0 for that file, i.e. its source must be available, which it is
as a plain-text shader. To ship without GPL code, delete the file and the `xbrz` entry in `presets.js` /
`FilterPresets.cs`.
