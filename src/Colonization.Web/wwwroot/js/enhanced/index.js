// Enhanced (HD) render mode (docs/ENHANCED.md B, docs/WEB.md "Enhanced display mode"): asks the server for draw
// lists instead of pixel frames and renders them with WebGL2 at HD scale using the server's HD pack, falling back to
// upscaled original assets. Registered with settings.js; any failure falls back to Original.
import { registerRenderMode } from '../settings.js';
import { ackMessage, keyframeRequest, frameHash } from '../protocol.js';
import { MSG_DRAWLIST, DrawListStream, displayMessage, replayIndexed } from './protocol.js';
import { HdPack } from './pack.js';
import { GlRenderer } from './gl.js';

let webgl2 = null;
function webgl2Available() {
  if (webgl2 === null) {
    try {
      const gl = document.createElement('canvas').getContext('webgl2');
      webgl2 = !!gl && typeof DecompressionStream === 'function';
      gl?.getExtension('WEBGL_lose_context')?.loseContext();
    } catch { webgl2 = false; }
  }
  return webgl2;
}

class EnhancedMode {
  constructor() {
    this.label = 'Enhanced (HD)';
    this.autoScaling = 'fit'; // native-resolution rendering: 'auto' scaling fills the window (renderer.js)
    this.canvas = null; this.gl = null; this.r = null;
    this.stats = { lists: 0, bytes: 0, rawBytes: 0, errors: 0, lastError: null, fallbackFrames: 0, pack: null, scale: 0, renderMs: 0 };
  }

  isAvailable() { return webgl2Available(); }

  async activate(env) {
    this.env = env;
    const c = this.canvas = document.createElement('canvas');
    c.className = 'render-layer';
    c.dataset.layer = 'enhanced';
    c.setAttribute('aria-hidden', 'true');
    // preserveDrawingBuffer: js/backdrop.js reads this canvas each frame for the widescreen side areas.
    const gl = this.gl = c.getContext('webgl2', { alpha: false, antialias: false, depth: false, stencil: false, preserveDrawingBuffer: true, powerPreference: 'high-performance' });
    if (!gl) throw new Error('WebGL2 is not available');
    this.lost = false;
    c.addEventListener('webglcontextlost', e => { if (this.canvas !== c) return; e.preventDefault(); this.lost = true; env.fail?.('The graphics context was lost'); });
    const params = env.params ?? new URLSearchParams();
    // ?hdpack=off tests the pure fallback path (upscaled original assets).
    this.pack = params.get('hdpack') === 'off' ? null : await HdPack.load(params.get('hdpack') || '/hdpack/');
    if (!this.canvas) return; // deactivated meanwhile
    this.stats.pack = this.pack ? { scale: this.pack.scale, entries: this.pack.entries.size, generator: this.pack.generator } : null;
    const filter = params.get('hdfilter') ?? 'xbrz';
    let upscale = null;
    if (filter !== 'nearest') {
      upscale = async (image, f) => {
        try { return await (await import('../filters/index.js')).upscaleImage(image, f, { filter }); } catch { return null; }
      };
    }
    this.r = new GlRenderer(gl, { pack: this.pack, upscale, onAsset: () => this.schedule() });
    this.stream = new DrawListStream();
    this.current = null;
    this.chain = Promise.resolve();
    this.unsubscribe = env.onSocketMessage(data => this.onMessage(data));
    env.screen.after(c);
    env.send(displayMessage(true));
    this.layout(env.getViewport?.(), null);
    publish(this);
  }

  deactivate() {
    this.unsubscribe?.(); this.unsubscribe = null;
    this.env?.send(displayMessage(false));
    cancelAnimationFrame(this.raf); this.raf = 0;
    if (this.gl && !this.lost) { this.r?.dispose(); this.gl.getExtension('WEBGL_lose_context')?.loseContext(); }
    this.canvas?.remove();
    this.canvas = this.gl = this.r = null;
    this.current = null; this.stream = null;
  }

  onMessage(data) {
    if (typeof data === 'string') {
      // A (re)connection starts with pixel frames: ask for draw lists again.
      if (data.includes('"welcome"')) { this.stream?.reset(); this.current = null; queueMicrotask(() => this.env?.send(displayMessage(true))); }
      return false;
    }
    if (new Uint8Array(data, 0, 1)[0] !== MSG_DRAWLIST) return false;
    this.stats.bytes += data.byteLength;
    const stream = this.stream;
    this.chain = this.chain.then(async () => {
      if (!this.r || stream !== this.stream) return;
      if (new Uint8Array(data, 1, 1)[0] & 1) for (const img of stream.images.values()) this.r.release(img);
      const freedBefore = new Map(stream.images);
      const m = await stream.decode(data);
      for (const id of m.freed) { const img = freedBefore.get(id); if (img) this.r.release(img); }
      this.current = m;
      this.stats.lists++;
      this.env.send(ackMessage(m.seq));
      this.schedule();
    }).catch(err => {
      this.stats.errors++; this.stats.lastError = String(err);
      console.warn('draw list decode failed; requesting keyframe', err);
      this.stream?.reset();
      this.env?.send(keyframeRequest());
    });
    return true;
  }

  layout(view, box) {
    const c = this.canvas;
    if (!c || !view) return;
    const w = Math.max(1, view.dest.width), h = Math.max(1, view.dest.height);
    if (c.width !== w || c.height !== h) { c.width = w; c.height = h; }
    if (box) Object.assign(c.style, { left: `${box.left}px`, top: `${box.top}px`, width: `${box.width}px`, height: `${box.height}px` });
    this.schedule();
  }

  /** Pixel frames (before the first draw list, or a server without draw lists): shown upscaled. */
  draw(frame) {
    if (this.current || !this.r || this.lost) return;
    this.stats.fallbackFrames++;
    this.lastFrame = frame;
    this.r.renderFrame(frame.rgba, this.canvas, frame.width ?? 320, frame.height ?? 200);
  }

  /** Output scale: the canvas's device pixels per logical pixel (fractional; ?hdscale=<s> caps it). */
  hdScale(list) {
    const w = this.canvas?.width ?? 320, max = Number(this.env?.params?.get('hdscale')) || 64;
    return Math.max(0.25, Math.min(w / (list?.width || 320), max));
  }

  schedule() {
    if (this.raf || !this.r) return;
    this.raf = requestAnimationFrame(() => { this.raf = 0; this.render(); });
  }

  render() {
    if (!this.r || this.lost) return;
    if (!this.current) { if (this.lastFrame) this.r.renderFrame(this.lastFrame.rgba, this.canvas, this.lastFrame.width ?? 320, this.lastFrame.height ?? 200); return; }
    const s = this.stats.scale = this.hdScale(this.current.list);
    this.r.render(this.current.list, this.current.palette, s, this.canvas);
    this.stats.renderMs = this.r.stats.ms;
  }

  /** Test hook: hash of the current draw list replayed at 1× (must equal the server's frame hash). */
  replayHash() { return this.current ? frameHash(replayIndexed(this.current.list), this.current.palette) : null; }
}

function publish(mode) {
  const colz = (window.colz ??= {});
  colz.enhanced = {
    get stats() { return { ...mode.stats, renderer: mode.r ? { ...mode.r.stats } : null, seq: mode.current?.seq ?? null }; },
    replayHash: () => mode.replayHash(),
    get active() { return !!mode.r; },
  };
}

registerRenderMode('enhanced', new EnhancedMode());
