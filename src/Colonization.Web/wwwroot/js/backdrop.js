// Widescreen backdrop (docs/WEB.md "Widescreen"): smooth side areas beside a centred 320-wide screen. The server
// marks the centred view ('backdrop' message); this overlay takes the edges of what the active renderer drew
// (Original, Filtered or Enhanced canvas), mirrors them outwards, blurs them on the GPU (canvas filter, at reduced
// resolution) and darkens them towards the window edge. It covers the 1× dithered backdrop in the frame itself.
const BLUR = 9;          // blur radius in game pixels
const WORK_ROWS = 320;   // working resolution (rows) of the blur

export class Backdrop {
  constructor(parent) {
    const c = this.canvas = document.createElement('canvas');
    c.className = 'backdrop-layer';
    c.setAttribute('aria-hidden', 'true');
    c.hidden = true;
    parent.appendChild(c);
    this.ctx = c.getContext('2d');
    this.a = document.createElement('canvas');
    this.b = document.createElement('canvas');
    this.view = null;          // {x, width} in game pixels, or null
    this.source = null;        // canvas to read from (polled when it keeps its drawing buffer)
    this.raf = 0;
    this.filterBlur = 'filter' in this.b.getContext('2d');
    this.stats = { renders: 0 };
  }

  /** The centred view (game px) beside which the side areas get the backdrop; width 0 = none. */
  set(x, width) {
    this.view = width > 0 ? { x, width } : null;
    if (!this.view) this.hide();
  }

  /** Places the overlay over the game box (CSS px) at the canvas size of the view (device px). */
  layout(view, box) {
    const c = this.canvas, w = Math.max(1, view.dest.width), h = Math.max(1, view.dest.height);
    if (c.width !== w || c.height !== h) { c.width = w; c.height = h; }
    Object.assign(c.style, { left: `${box.left}px`, top: `${box.top}px`, width: `${box.width}px`, height: `${box.height}px` });
  }

  hide() {
    this.canvas.hidden = true;
    cancelAnimationFrame(this.raf); this.raf = 0;
  }

  /**
   * Draws from `source` (the canvas just drawn, `gameWidth` game pixels wide). `poll`: the source keeps its
   * drawing buffer and redraws on its own (Enhanced), so the backdrop follows it every animation frame.
   */
  render(source, gameWidth, poll = false) {
    const v = this.view;
    if (!v || !source || gameWidth <= v.width || v.x * 2 + v.width !== gameWidth || source.width < 2) { this.hide(); return; }
    this.source = source; this.gameWidth = gameWidth;
    this.draw(source, gameWidth);
    this.poll = poll;
    if (poll && !this.raf) {
      const tick = () => {
        this.raf = 0;
        if (!this.view || this.canvas.hidden || !this.poll) return;
        this.draw(this.source, this.gameWidth);
        this.raf = requestAnimationFrame(tick);
      };
      this.raf = requestAnimationFrame(tick);
    }
  }

  draw(source, gameWidth) {
    const v = this.view, out = this.canvas, ctx = this.ctx;
    if (out.width !== source.width || out.height !== source.height) { out.width = source.width; out.height = source.height; }
    const cw = out.width, ch = out.height, perGame = cw / gameWidth;
    const left = Math.round(v.x * perGame), right = Math.round((v.x + v.width) * perGame);
    const centre = right - left;
    // Working canvas: WORK_ROWS rows (fewer on small canvases), blur margins so no edge fringes show.
    const s = Math.min(1, WORK_ROWS / ch), sh = Math.max(2, Math.round(ch * s));
    const radius = BLUR * sh / 200, m = Math.ceil(radius * 3.5); // CSS blur(r): σ = r
    ctx.clearRect(0, 0, cw, ch);
    const sides = [{ x: 0, w: left, outer: 0 }, { x: right, w: cw - right, outer: cw }];
    for (const side of sides) {
      if (side.w <= 0) continue;
      const sw = Math.max(1, Math.round(side.w * s));
      const a = this.a, b = this.b;
      const aw = sw + 2 * m, ah = sh + 2 * m;
      if (a.width !== aw || a.height !== ah) { a.width = b.width = aw; a.height = b.height = ah; }
      const ac = a.getContext('2d');
      ac.imageSmoothingEnabled = true; ac.imageSmoothingQuality = 'medium';
      // The centre columns next to the seam, mirrored outwards.
      const span = Math.min(side.w, centre);
      const sx = side.x === 0 ? left : right - span;
      ac.save();
      ac.translate(a.width, 0); ac.scale(-1, 1); // mirror: the seam column lands on the inner edge
      ac.drawImage(source, sx, 0, span, ch, m, m, sw, sh);
      ac.restore();
      // Margins repeat the edge rows/columns (clamp-to-edge), so the blur has no dark fringe.
      ac.drawImage(a, m, m, sw, 1, m, 0, sw, m);
      ac.drawImage(a, m, m + sh - 1, sw, 1, m, m + sh, sw, m);
      ac.drawImage(a, m, 0, 1, ah, 0, 0, m, ah);
      ac.drawImage(a, m + sw - 1, 0, 1, ah, m + sw, 0, m, ah);
      const bc = b.getContext('2d');
      bc.clearRect(0, 0, b.width, b.height);
      if (this.filterBlur) {
        bc.filter = `blur(${radius.toFixed(1)}px)`;
        bc.drawImage(a, 0, 0);
        bc.filter = 'none';
      } else boxBlur(a, b, radius);
      ctx.imageSmoothingEnabled = true; ctx.imageSmoothingQuality = 'high';
      ctx.fillStyle = '#000';
      ctx.fillRect(side.x, 0, side.w, ch);
      ctx.drawImage(b, m, m, sw, sh, side.x, 0, side.w, ch);
      // Darken, more towards the window edge (vignette).
      const g = ctx.createLinearGradient(side.outer === 0 ? side.w : side.x, 0, side.outer, 0);
      g.addColorStop(0, 'rgba(0,0,0,0.42)');
      g.addColorStop(1, 'rgba(0,0,0,0.72)');
      ctx.fillStyle = g;
      ctx.fillRect(side.x, 0, side.w, ch);
    }
    out.hidden = false;
    this.stats.renders++;
  }
}

/** Fallback blur without canvas filters: down- and up-sampling with bilinear filtering. */
function boxBlur(a, b, radius) {
  const t = document.createElement('canvas');
  const f = Math.max(2, Math.round(radius / 2));
  t.width = Math.max(1, Math.round(a.width / f)); t.height = Math.max(1, Math.round(a.height / f));
  const tc = t.getContext('2d');
  tc.imageSmoothingEnabled = true; tc.imageSmoothingQuality = 'high';
  tc.drawImage(a, 0, 0, t.width, t.height);
  const bc = b.getContext('2d');
  bc.imageSmoothingEnabled = true; bc.imageSmoothingQuality = 'high';
  bc.drawImage(t, 0, 0, b.width, b.height);
}
