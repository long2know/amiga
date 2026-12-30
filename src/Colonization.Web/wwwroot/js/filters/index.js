// Step A of the enhanced graphics (docs/ENHANCED.md): real-time pixel-art scaling filters on the final frame
// (320×200, or wider in the widescreen layout), drawn with WebGL2 into a canvas overlaid on #screen. Implements the render-mode interface of
// settings.js (registered as 'filtered'); also offers upscaleImage() for one-off upscaling of RGBA images.
import { buildPasses, shadersFor } from './presets.js';
import { FilterPipeline, ShaderProgram, loadShaderSource } from './pipeline.js';

export { FILTERS, XBRZ_SCALES, buildPasses } from './presets.js';

let webgl2 = null;
/** Whether this browser can create a WebGL2 context (cached). */
export function webgl2Available() {
  if (webgl2 === null) {
    try {
      const c = document.createElement('canvas');
      const gl = c.getContext('webgl2');
      webgl2 = !!gl;
      gl?.getExtension('WEBGL_lose_context')?.loseContext();
    } catch { webgl2 = false; }
  }
  return webgl2;
}

async function loadPrograms(gl, programs, passes) {
  const names = shadersFor(passes).filter(n => !programs.has(n));
  const sources = await Promise.all(names.map(n => loadShaderSource(n)));
  names.forEach((n, i) => programs.set(n, new ShaderProgram(gl, n, sources[i])));
}

/**
 * The 'filtered' render mode. `options` = { filter, scale, crt } (see presets.js); configure() switches the
 * filter while active. Errors (no WebGL2, shader compile failure, lost context) are reported through
 * env.fail(reason), which falls back to the original renderer.
 */
export class FilterMode {
  constructor(options = { filter: 'xbrz', scale: 0, crt: false }) {
    this.label = 'Filtered';
    this.options = { ...options };
    this.canvas = null; this.gl = null; this.pipeline = null;
    this.programs = new Map();
    this.stats = { frames: 0, lastMs: 0, avgMs: 0, filter: null };
  }

  isAvailable() { return webgl2Available(); }

  async activate(env) {
    this.env = env;
    const c = this.canvas = document.createElement('canvas');
    c.className = 'render-layer';
    c.dataset.layer = 'filtered';
    c.setAttribute('aria-hidden', 'true');
    const gl = this.gl = c.getContext('webgl2', { alpha: false, antialias: false, depth: false, stencil: false, preserveDrawingBuffer: false, powerPreference: 'high-performance' });
    if (!gl) throw new Error('WebGL2 is not available');
    this.lost = false;
    // deactivate() releases the context on purpose; only a loss of the current canvas is a failure.
    c.addEventListener('webglcontextlost', e => { if (this.canvas !== c) return; e.preventDefault(); this.lost = true; env.fail?.('The graphics context was lost'); });
    this.source = null;
    this.ensureSource(320, 200);
    env.screen.after(c);
    await this.configure(env.settings ?? this.options);
  }

  /** Switches filter / factor / CRT overlay; resolves when the shaders are compiled. */
  async configure(options) {
    const { filter = this.options.filter, scale = this.options.scale, crt = this.options.crt } = options ?? {};
    this.options = { filter, scale, crt };
    if (!this.gl) return;
    const passes = buildPasses(this.options);
    if (!passes) throw new Error(`unknown filter ${this.options.filter}`);
    const token = this.configToken = {};
    await loadPrograms(this.gl, this.programs, passes);
    if (token !== this.configToken || !this.gl) return;
    this.pipeline?.dispose();
    this.pipeline = new FilterPipeline(this.gl, passes, this.programs);
    this.stats.filter = passes.map(p => p.shader).join('+');
    this.render();
  }

  /** (Re)creates the source texture for a frame of w×h (the widescreen layout changes the width). */
  ensureSource(w, h) {
    const gl = this.gl;
    if (this.source?.width === w && this.source?.height === h) return;
    if (this.source) gl.deleteTexture(this.source.tex);
    this.source = { tex: gl.createTexture(), width: w, height: h };
    gl.bindTexture(gl.TEXTURE_2D, this.source.tex);
    gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, w, h);
    this.fullUpload = true; // nothing drawn until the first complete frame is uploaded
  }

  deactivate() {
    this.configToken = null;
    this.pipeline?.dispose(); this.pipeline = null;
    for (const p of this.programs.values()) p.dispose();
    this.programs.clear();
    if (this.gl && !this.lost) { this.gl.deleteTexture(this.source.tex); this.gl.getExtension('WEBGL_lose_context')?.loseContext(); }
    this.canvas?.remove();
    this.canvas = this.gl = null;
  }

  layout(view, box) {
    const c = this.canvas;
    if (!c) return;
    const w = Math.max(1, view.dest.width), h = Math.max(1, view.dest.height);
    if (c.width !== w || c.height !== h) { c.width = w; c.height = h; }
    Object.assign(c.style, { left: `${box.left}px`, top: `${box.top}px`, width: `${box.width}px`, height: `${box.height}px` });
    this.render();
  }

  draw(frame) {
    const gl = this.gl;
    if (!gl || this.lost) return;
    const fw = frame.width ?? 320, fh = frame.height ?? 200;
    this.ensureSource(fw, fh);
    const d = this.fullUpload ? { x0: 0, y0: 0, x1: fw, y1: fh } : frame.dirty;
    if (d && d.x1 > d.x0 && d.y1 > d.y0) {
      gl.bindTexture(gl.TEXTURE_2D, this.source.tex);
      gl.pixelStorei(gl.UNPACK_ROW_LENGTH, fw);
      gl.pixelStorei(gl.UNPACK_SKIP_PIXELS, d.x0);
      gl.pixelStorei(gl.UNPACK_SKIP_ROWS, d.y0);
      gl.texSubImage2D(gl.TEXTURE_2D, 0, d.x0, d.y0, d.x1 - d.x0, d.y1 - d.y0, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(frame.rgba.buffer));
      gl.pixelStorei(gl.UNPACK_ROW_LENGTH, 0);
      gl.pixelStorei(gl.UNPACK_SKIP_PIXELS, 0);
      gl.pixelStorei(gl.UNPACK_SKIP_ROWS, 0);
      this.fullUpload = false;
    }
    this.lastFrame = frame;
    this.render();
  }

  render() {
    const gl = this.gl, p = this.pipeline;
    if (!gl || !p || this.lost || this.fullUpload) return;
    const t0 = performance.now();
    p.run(this.source, { fbo: null, width: this.canvas.width, height: this.canvas.height, flip: true });
    const ms = performance.now() - t0;
    this.stats.frames++;
    this.stats.lastMs = ms;
    this.stats.avgMs = this.stats.avgMs ? this.stats.avgMs * 0.9 + ms * 0.1 : ms;
  }

  /** Test/benchmark hook: renders `n` times and waits for the GPU; returns ms per frame. */
  benchmark(n = 20) {
    const gl = this.gl;
    if (!gl || !this.pipeline) return null;
    const px = new Uint8Array(4);
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, px);
    const t0 = performance.now();
    for (let i = 0; i < n; i++) this.pipeline.run(this.source, { fbo: null, width: this.canvas.width, height: this.canvas.height, flip: true });
    gl.readPixels(0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, px);
    return (performance.now() - t0) / n;
  }
}

// ---- one-off upscaling (e.g. fallback assets of the HD renderer) ----
let shared = null;
async function sharedContext() {
  if (shared) return shared;
  const canvas = document.createElement('canvas');
  const gl = canvas.getContext('webgl2', { alpha: true, premultipliedAlpha: false, antialias: false, preserveDrawingBuffer: true });
  if (!gl) return null;
  shared = { canvas, gl, programs: new Map() };
  canvas.addEventListener('webglcontextlost', () => { shared = null; });
  return shared;
}

/**
 * Upscales an RGBA image by an integer factor (2–6) with xBRZ (default), ScaleFX or omniScale and returns a new
 * 2D canvas, or null when WebGL2 or the shaders are unavailable (callers fall back to nearest neighbour).
 * Alpha is taken from the source (nearest), colour from the upscaler.
 */
export async function upscaleImage(source, factor, { filter = 'xbrz' } = {}) {
  try {
    if (!webgl2Available()) return null;
    const ctx = await sharedContext();
    if (!ctx) return null;
    const { gl, canvas, programs } = ctx;
    const f = Math.max(1, Math.min(8, Math.round(factor)));
    const w = source.width, h = source.height, W = w * f, H = h * f;
    const passes = (filter === 'scalefx'
      ? buildPasses({ filter: 'scalefx' }).slice(0, 5)
      : [{ shader: filter === 'omniscale' ? 'omniscale' : 'xbrz-freescale', scale: f, linear: false, float: false, params: {} }]);
    // ScaleFX is fixed at 3×; scale the rest to the requested size.
    if (filter === 'scalefx' && f !== 3) passes.push({ shader: 'stock', scale: 'viewport', linear: true, float: false, params: {} });
    passes.push({ shader: 'alpha-merge', scale: 'viewport', linear: false, float: false, params: {} });
    await loadPrograms(gl, programs, passes);
    const tex = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, tex);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, w, h, 0, gl.RGBA, gl.UNSIGNED_BYTE, source);
    canvas.width = W; canvas.height = H;
    const pipeline = new FilterPipeline(gl, passes, programs);
    pipeline.run({ tex, width: w, height: h }, { fbo: null, width: W, height: H, flip: true });
    const out = document.createElement('canvas');
    out.width = W; out.height = H;
    out.getContext('2d').drawImage(canvas, 0, 0);
    pipeline.dispose();
    gl.deleteTexture(tex);
    return out;
  } catch (e) {
    console.warn('upscaleImage failed', e);
    return null;
  }
}
