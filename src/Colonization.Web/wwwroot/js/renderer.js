import { WIDTH, HEIGHT, frameHash } from './protocol.js';
import { computeViewport } from './viewport.js';
import { Backdrop } from './backdrop.js';

const MAX_PRESCALE = 8;

/**
 * Keeps the indexed framebuffer + palette, converts to RGBA and scales it onto the canvas. The frame is
 * `width`×200: 320 wide, or wider in the widescreen layout (set by the server's 'screen' message / a keyframe).
 */
export class Renderer {
  constructor(canvas) {
    this.canvas = canvas;
    this.ctx = canvas.getContext('2d', { alpha: false });
    this.palette = new Uint8Array(96);
    this.lut = new Uint32Array(32);
    this.src = document.createElement('canvas');
    this.srcCtx = this.src.getContext('2d', { alpha: false });
    this.width = 0;
    this.height = HEIGHT;
    this.allocate(WIDTH);
    this.pre = document.createElement('canvas');
    this.preCtx = this.pre.getContext('2d', { alpha: false });
    this.options = { aspect: 'square', scaling: 'auto' };
    this.view = null;
    this.dirty = null; // {x0,y0,x1,y1} region of src to refresh
    this.framesApplied = 0;
    this.pending = false;
    this.layer = null; // active render-mode plug-in (settings.js); null = original 2D drawing
    this.area = null;
    this.backdrop = new Backdrop(canvas.parentElement); // widescreen side areas (backdrop.js)
  }

  /** Switches between the original 2D drawing (null) and a render-mode plug-in that draws its own canvas. */
  setLayer(impl, name = 'original') {
    this.layer = impl;
    this.canvas.dataset.renderMode = name;
    if (impl) { this.ctx.fillStyle = '#000'; this.ctx.fillRect(0, 0, this.canvas.width, this.canvas.height); }
    this.markDirty(0, 0, this.width, HEIGHT);
    this.relayout();
  }

  relayout() { if (this.area) this.layout(this.area); }

  allocate(width) {
    this.width = width;
    this.indexed = new Uint8Array(width * HEIGHT);
    this.src.width = width; this.src.height = HEIGHT;
    this.image = this.srcCtx.createImageData(width, HEIGHT);
    this.rgba = new Uint32Array(this.image.data.buffer);
  }

  /** Widescreen: the logical frame width changed (pixels are cleared until the next keyframe). */
  resize(width) {
    if (width === this.width || !(width >= WIDTH)) return;
    this.allocate(width);
    this.relayout();
  }

  applyFrame(f) {
    if (f.palette) {
      this.palette.set(f.palette);
      const le = new Uint8Array(new Uint32Array([1]).buffer)[0] === 1;
      for (let i = 0; i < 32; i++) {
        const r = f.palette[i * 3], g = f.palette[i * 3 + 1], b = f.palette[i * 3 + 2];
        this.lut[i] = le ? (0xff000000 | (b << 16) | (g << 8) | r) >>> 0 : ((r << 24) | (g << 16) | (b << 8) | 0xff) >>> 0;
      }
    }
    // A keyframe is one full-screen rectangle: it carries the frame size.
    const k = f.keyframe && f.rects.length === 1 ? f.rects[0] : null;
    if (k && k.x === 0 && k.y === 0 && k.h === HEIGHT && k.w !== this.width) this.resize(k.w);
    const W = this.width;
    let o = 0;
    for (const r of f.rects) {
      if (r.x + r.w > W) throw new Error('rect outside the frame');
      for (let y = r.y; y < r.y + r.h; y++, o += r.w) this.indexed.set(f.pixels.subarray(o, o + r.w), y * W + r.x);
      this.markDirty(r.x, r.y, r.x + r.w, r.y + r.h);
    }
    if (f.palette) this.markDirty(0, 0, W, HEIGHT);
    this.framesApplied++;
    this.schedule();
  }

  markDirty(x0, y0, x1, y1) {
    const d = this.dirty;
    this.dirty = d ? { x0: Math.min(d.x0, x0), y0: Math.min(d.y0, y0), x1: Math.max(d.x1, x1), y1: Math.max(d.y1, y1) } : { x0, y0, x1, y1 };
  }

  schedule() {
    if (this.pending) return;
    this.pending = true;
    requestAnimationFrame(() => { this.pending = false; this.draw(); });
  }

  /** Places the canvas in the area (CSS px, relative to the stage) and sizes it in device pixels. */
  layout(area) {
    this.area = area;
    const dpr = window.devicePixelRatio || 1;
    // On HiDPI screens a game pixel spans several device pixels, so sharp-bilinear is visually as crisp as an
    // integer scale: only snap to an integer factor when it gives up almost no area (phones need every pixel).
    // A plug-in drawing at native resolution (Enhanced) may turn 'auto' into its own policy (autoScaling: 'fit').
    const options = this.options.scaling === 'auto' && this.layer?.autoScaling ? { ...this.options, scaling: this.layer.autoScaling } : this.options;
    const v = computeViewport(area.width * dpr, area.height * dpr, { minIntegerFill: dpr >= 2 ? 0.97 : 0.85, ...options },
      this.width, HEIGHT);
    this.view = v;
    const c = this.canvas;
    if (c.width !== v.dest.width || c.height !== v.dest.height) { c.width = Math.max(1, v.dest.width); c.height = Math.max(1, v.dest.height); }
    c.style.width = `${v.dest.width / dpr}px`;
    c.style.height = `${v.dest.height / dpr}px`;
    // Snap the top-left corner to a device pixel so integer scaling stays exact.
    c.style.left = `${Math.round((area.x * dpr + v.dest.x)) / dpr}px`;
    c.style.top = `${Math.round((area.y * dpr + v.dest.y)) / dpr}px`;
    c.dataset.mode = v.mode;
    if (v.mode !== 'integer') {
      const px = Math.min(MAX_PRESCALE, v.prescaleX), py = Math.min(MAX_PRESCALE, v.prescaleY);
      if (this.pre.width !== this.width * px || this.pre.height !== HEIGHT * py) { this.pre.width = this.width * px; this.pre.height = HEIGHT * py; }
    }
    const box = { left: parseFloat(c.style.left), top: parseFloat(c.style.top), width: v.dest.width / dpr, height: v.dest.height / dpr };
    this.layer?.layout(v, box);
    this.backdrop.layout(v, box);
    this.markDirty(0, 0, this.width, HEIGHT);
    this.draw();
  }

  draw() {
    const v = this.view;
    if (!v || v.dest.width === 0) return;
    const d = this.dirty;
    if (d) {
      const lut = this.lut, px = this.indexed, out = this.rgba, W = this.width;
      d.x1 = Math.min(d.x1, W);
      for (let y = d.y0; y < d.y1; y++)
        for (let i = y * W + d.x0, e = y * W + d.x1; i < e; i++) out[i] = lut[px[i] & 31];
      this.dirty = null;
      if (this.layer) { this.layer.draw?.(this.frame(d)); this.drawBackdrop(); return; }
      this.srcCtx.putImageData(this.image, 0, 0, d.x0, d.y0, d.x1 - d.x0, d.y1 - d.y0);
    } else if (this.layer) { this.layer.draw?.(this.frame(null)); this.drawBackdrop(); return; }
    const ctx = this.ctx, w = this.canvas.width, h = this.canvas.height;
    if (v.mode === 'integer') {
      ctx.imageSmoothingEnabled = false;
      ctx.drawImage(this.src, 0, 0, w, h);
    } else {
      const p = this.preCtx;
      p.imageSmoothingEnabled = false;
      p.drawImage(this.src, 0, 0, this.pre.width, this.pre.height);
      ctx.imageSmoothingEnabled = true;
      ctx.imageSmoothingQuality = 'high';
      ctx.drawImage(this.pre, 0, 0, w, h);
    }
    this.drawBackdrop();
  }

  /** Widescreen: the centred view (game px) beside which the server drew a backdrop; width 0 = none. */
  setBackdrop(x, width) {
    this.backdrop.set(x, width);
    // Redraw so the backdrop reads a fresh frame (a WebGL canvas may have dropped its drawing buffer).
    this.markDirty(0, 0, this.width, HEIGHT);
    this.schedule();
  }

  /** Repaints the smooth backdrop from the canvas just drawn (a plug-in's own canvas when one is active). Called
   * right after drawing, while a WebGL canvas without preserveDrawingBuffer still holds the frame. */
  drawBackdrop() {
    if (!this.backdrop.view) return;
    const layerCanvas = this.layer?.canvas;
    const poll = !!this.layer?.gl?.getContextAttributes?.()?.preserveDrawingBuffer;
    this.backdrop.render(layerCanvas ?? this.canvas, this.width, poll);
  }

  /** The frame handed to a render-mode plug-in's draw(): indexed/rgba rows are `width` long. */
  frame(dirty) {
    return { indexed: this.indexed, palette: this.palette, rgba: this.rgba, dirty, width: this.width, height: HEIGHT };
  }

  /** Client (CSS px) → game pixel, clamped to the frame. */
  toGame(clientX, clientY) {
    const r = this.canvas.getBoundingClientRect();
    if (r.width === 0 || r.height === 0) return { x: 0, y: 0 };
    const W = this.width;
    const x = Math.floor((clientX - r.left) / r.width * W), y = Math.floor((clientY - r.top) / r.height * HEIGHT);
    return { x: Math.max(0, Math.min(W - 1, x)), y: Math.max(0, Math.min(HEIGHT - 1, y)) };
  }

  /** Game pixels per CSS pixel (for gesture thresholds). */
  gamePerCss() {
    const r = this.canvas.getBoundingClientRect();
    return r.width ? this.width / r.width : 1;
  }

  hash() { return frameHash(this.indexed, this.palette); }
}
