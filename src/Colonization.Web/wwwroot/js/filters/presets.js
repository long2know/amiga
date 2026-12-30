// Filter presets: which libretro-format shader passes make up each filter (pure data, no DOM/WebGL; unit-tested).
// The desktop host mirrors this table in src/Colonization.App/Rendering/FilterPresets.cs — keep the two in sync.
//
// A pass is { shader, scale, linear, float, params }:
//   shader  file name in js/filters/shaders/ (without .glsl)
//   scale   number = output size relative to the pass input (libretro scale_type "source"),
//           'viewport' = the final on-screen size in device pixels
//   linear  sample the pass input bilinear (libretro filter_linearN) instead of nearest
//   float   render into a 16-bit float target (libretro float_framebufferN; RGBA8 when unsupported)
//   params  values for the shader's #pragma parameter uniforms (others keep their defaults)

export const FILTERS = [
  { id: 'xbrz', label: 'xBRZ', scalable: true, crt: true },
  { id: 'scalefx', label: 'ScaleFX (3×)', crt: true },
  { id: 'omniscale', label: 'omniScale (HQx-like)', crt: true },
  { id: 'crt', label: 'CRT (scanlines + mask)', crt: false },
  { id: 'smooth', label: 'Smooth (bilinear)', crt: true },
];

/** xBRZ factors offered besides 0 = "Auto" (render directly at the window size). */
export const XBRZ_SCALES = [2, 3, 4, 5, 6];

export const filterInfo = id => FILTERS.find(f => f.id === id) ?? null;

const pass = (shader, scale, extra = {}) => ({ shader, scale, linear: false, float: false, params: {}, ...extra });

/**
 * The passes for a filter; the last one always renders at 'viewport'. `scale` is the xBRZ factor (0 = auto),
 * `crt` adds the CRT scanline/mask pass on top of an upscaler. Unknown filters give null.
 */
export function buildPasses({ filter, scale = 0, crt = false }) {
  let passes;
  switch (filter) {
    case 'xbrz': passes = [pass('xbrz-freescale', XBRZ_SCALES.includes(scale) ? scale : 'viewport')]; break;
    case 'scalefx':
      // scalefx.glslp
      passes = [
        pass('scalefx-pass0', 1, { float: true }),
        pass('scalefx-pass1', 1, { float: true }),
        pass('scalefx-pass2', 1),
        pass('scalefx-pass3', 1),
        pass('scalefx-pass4', 3),
      ];
      break;
    case 'omniscale': passes = [pass('omniscale', 'viewport')]; break;
    // Flat screen (no barrel warp) so the picture stays aligned with the pointer.
    case 'crt': return [pass('crt-lottes', 'viewport', { params: { warpX: 0, warpY: 0 } })];
    case 'smooth': passes = []; break;
    default: return null;
  }
  const last = passes[passes.length - 1];
  if (crt) passes.push(pass('crt-overlay', 'viewport', { linear: true }));
  else if (!last || last.scale !== 'viewport') passes.push(pass('stock', 'viewport', { linear: true }));
  return passes;
}

/** Every shader file a filter needs. */
export const shadersFor = passes => [...new Set(passes.map(p => p.shader))];

/**
 * Output size of each pass for a source of w×h drawn into a viewport of vw×vh.
 * @returns {{width:number,height:number}[]}
 */
export function passSizes(passes, w, h, vw, vh) {
  const out = [];
  for (const p of passes) {
    if (p.scale === 'viewport') { w = vw; h = vh; } else { w = Math.round(w * p.scale); h = Math.round(h * p.scale); }
    out.push({ width: w, height: h });
  }
  return out;
}

/** `#pragma parameter NAME "label" default min max step` lines of a libretro shader → { NAME: default }. */
export function parseParameters(source) {
  const params = {};
  for (const m of source.matchAll(/^\s*#pragma\s+parameter\s+(\w+)\s+"[^"]*"\s+(-?[\d.]+)/gm)) params[m[1]] = parseFloat(m[2]);
  return params;
}
