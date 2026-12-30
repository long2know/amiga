// DRAWLIST decoding (docs/WEB.md "Enhanced display mode"); mirrors Colonization.Web/Protocol/DrawListEncoder.cs.
// Stateful: asset definitions persist across messages (until a reset), REUSE records refer to the previous list.

export const MSG_DRAWLIST = 0x03, MSG_DISPLAY = 0x19;
export const OP = { FILL: 1, IMAGE: 2, SOLID: 3, TEXT: 4, LINE: 5, PIXELS: 6, TILED: 7, XOR: 8, COPY: 9, MAGNIFY: 10 };
const DEF_IMAGE = 1, DEF_PALETTE = 2, DEF_FONT = 3, REUSE = 0xff;
const FLAG_RESET = 1, FLAG_PALETTE = 2;

export function displayMessage(drawLists) { return new Uint8Array([MSG_DISPLAY, drawLists ? 1 : 0]).buffer; }

async function inflate(bytes) {
  const stream = new Blob([bytes]).stream().pipeThrough(new DecompressionStream('deflate'));
  return new Uint8Array(await new Response(stream).arrayBuffer());
}

class Reader {
  constructor(bytes) { this.b = bytes; this.v = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength); this.p = 0; }
  u8() { return this.b[this.p++]; }
  i8() { return this.v.getInt8(this.p++); }
  u16() { const x = this.v.getUint16(this.p, true); this.p += 2; return x; }
  i16() { const x = this.v.getInt16(this.p, true); this.p += 2; return x; }
  i32() { const x = this.v.getInt32(this.p, true); this.p += 4; return x; }
  bytes(n) { const x = this.b.subarray(this.p, this.p + n); this.p += n; if (x.length !== n) throw new Error('truncated draw list'); return x; }
  str() { return new TextDecoder().decode(this.bytes(this.u8())); }
  latin1(n) { let s = ''; for (const c of this.bytes(n)) s += String.fromCharCode(c); return s; }
}

/**
 * Client-side state of the draw-list stream. images: id → {id, key, palette (Uint8Array(96)|null), w, h, pixels,
 * used (bool[33])}; fonts: id → {id, key, height, baseline, lo, hi, glyphs[{adv, x0, w, rows}]}.
 * decode() resolves to {seq, list:{width, height, commands}, palette, defs:[new image/font defs], freed:[ids]}.
 */
export class DrawListStream {
  constructor() { this.reset(); }

  reset() {
    this.images = new Map(); this.fonts = new Map(); this.palettes = new Map();
    this.previous = []; this.palette = new Uint8Array(96);
  }

  async decode(buf) {
    const head = new Uint8Array(buf, 0, 6);
    if (head[0] !== MSG_DRAWLIST) throw new Error('not a draw list');
    const flags = head[1];
    const seq = new DataView(buf).getUint32(2, true);
    const body = await inflate(new Uint8Array(buf, 6));
    if (flags & FLAG_RESET) this.reset();
    const r = new Reader(body);
    let paletteChanged = false;
    if (flags & FLAG_PALETTE) { this.palette = r.bytes(96).slice(); paletteChanged = true; }
    const width = r.u16(), height = r.u16();
    const defs = [];
    for (let n = r.u16(); n > 0; n--) {
      const kind = r.u8();
      if (kind === DEF_IMAGE) {
        const id = r.u16(), key = r.str(), pal = r.u8(), w = r.u16(), h = r.u16();
        const pixels = r.bytes(w * h).slice();
        const used = new Array(33).fill(false);
        for (const p of pixels) used[Math.min(p, 32)] = true;
        const img = { id, key, palette: pal === 255 ? null : this.palettes.get(pal) ?? null, w, h, pixels, used, version: Math.random() };
        this.images.set(id, img); defs.push(img);
      } else if (kind === DEF_PALETTE) {
        const id = r.u8(); this.palettes.set(id, r.bytes(96).slice());
      } else if (kind === DEF_FONT) {
        const id = r.u16(), key = r.str(), height = r.u8(), baseline = r.u8(), lo = r.u8(), hi = r.u8();
        const glyphs = [];
        for (let c = lo; c <= hi + 1; c++) {
          const adv = r.i8(), x0 = r.i8(), w = r.u8();
          glyphs.push({ adv, x0, w, rows: r.bytes(w * height).slice() });
        }
        const font = { id, key, height, baseline, lo, hi, glyphs, version: Math.random() };
        font.glyph = c => (c >= lo && c <= hi ? glyphs[c - lo] : glyphs[glyphs.length - 1]);
        this.fonts.set(id, font); defs.push(font);
      } else throw new Error('unknown definition ' + kind);
    }
    const freed = [];
    for (let n = r.u16(); n > 0; n--) { const id = r.u16(); this.images.delete(id); freed.push(id); }
    const commands = [];
    for (let n = r.u16(); n > 0; n--) {
      const op = r.u8();
      if (op === REUSE) {
        const start = r.u16(), count = r.u16();
        if (start + count > this.previous.length) throw new Error('bad reuse');
        for (let i = 0; i < count; i++) commands.push(this.previous[start + i]);
      } else commands.push(this.command(r, op));
    }
    if (r.p !== body.length) throw new Error('draw list length mismatch');
    this.previous = commands;
    return { seq, reset: !!(flags & FLAG_RESET), paletteChanged, palette: this.palette, list: { width, height, commands }, defs, freed };
  }

  image(id) { const i = this.images.get(id); if (!i) throw new Error('unknown image ' + id); return i; }

  command(r, op) {
    const c = { op, clip: { x: r.i16(), y: r.i16(), w: r.i16(), h: r.i16() } };
    switch (op) {
      case OP.FILL: c.x = r.i16(); c.y = r.i16(); c.w = r.i16(); c.h = r.i16(); c.color = r.u8(); break;
      case OP.IMAGE:
        c.image = this.image(r.u16()); c.x = r.i16(); c.y = r.i16(); c.div = r.u8();
        if (c.div > 1) { c.w = r.i16(); c.h = r.i16(); }
        c.remap = r.u8() ? r.bytes(32).slice() : null;
        break;
      case OP.SOLID: c.image = this.image(r.u16()); c.x = r.i16(); c.y = r.i16(); c.color = r.u8(); break;
      case OP.TEXT: {
        const f = this.fonts.get(r.u16());
        if (!f) throw new Error('unknown font');
        c.font = f; c.x = r.i16(); c.y = r.i16(); c.color = r.u8(); c.text = r.latin1(r.u16());
        break;
      }
      case OP.LINE: c.x = r.i16(); c.y = r.i16(); c.x2 = r.i16(); c.y2 = r.i16(); c.color = r.u8(); break;
      case OP.PIXELS: {
        c.x = r.i16(); c.y = r.i16();
        const n = r.u16();
        c.points = new Int32Array(n);
        for (let i = 0; i < n; i++) c.points[i] = r.i32();
        break;
      }
      case OP.TILED: case OP.COPY:
        c.image = this.image(r.u16()); c.x = r.i16(); c.y = r.i16(); c.w = r.i16(); c.h = r.i16(); c.x2 = r.i16(); c.y2 = r.i16();
        break;
      case OP.XOR: c.x = r.i16(); c.y = r.i16(); c.w = r.i16(); c.h = r.i16(); c.color = r.u8(); break;
      case OP.MAGNIFY: {
        c.x = r.i16(); c.y = r.i16(); c.w = r.i16(); c.h = r.i16();
        const sw = r.u16(), sh = r.u16(), n = r.u16();
        const sub = [];
        for (let i = 0; i < n; i++) sub.push(this.command(r, r.u8()));
        c.sub = { width: sw, height: sh, commands: sub };
        break;
      }
      default: throw new Error('unknown draw op ' + op);
    }
    return c;
  }
}

// ---- 1× indexed replay (exactness check against the server's frame hash; mirrors DrawListReplayer) ----
const isect = (a, b) => {
  const x = Math.max(a.x, b.x), y = Math.max(a.y, b.y);
  const r = Math.min(a.x + a.w, b.x + b.w), bt = Math.min(a.y + a.h, b.y + b.h);
  return { x, y, w: Math.max(0, r - x), h: Math.max(0, bt - y) };
};

export function replayIndexed(list) {
  const W = list.width, H = list.height, px = new Uint8Array(W * H);
  for (const c of list.commands) applyIndexed(px, W, H, c);
  return px;
}

function applyIndexed(px, W, H, c) {
  const clip = isect(c.clip, { x: 0, y: 0, w: W, h: H });
  const set = (x, y, v) => { if (v !== 32 && x >= clip.x && y >= clip.y && x < clip.x + clip.w && y < clip.y + clip.h) px[y * W + x] = v; };
  const box = (x, y, w, h) => isect(clip, { x, y, w, h });
  switch (c.op) {
    case OP.FILL: { const r = box(c.x, c.y, c.w, c.h); for (let y = r.y; y < r.y + r.h; y++) px.fill(c.color, y * W + r.x, y * W + r.x + r.w); break; }
    case OP.IMAGE: {
      const img = c.image;
      if (c.div > 1) {
        const w = Math.min(c.w, Math.ceil(img.w / c.div)), h = Math.min(c.h, Math.ceil(img.h / c.div));
        const r = box(c.x, c.y, w, h);
        for (let y = r.y; y < r.y + r.h; y++) for (let x = r.x; x < r.x + r.w; x++) {
          const p = img.pixels[(y - c.y) * c.div * img.w + (x - c.x) * c.div];
          if (p !== 32) px[y * W + x] = p;
        }
        break;
      }
      const r = box(c.x, c.y, img.w, img.h);
      for (let y = r.y; y < r.y + r.h; y++) for (let x = r.x; x < r.x + r.w; x++) {
        const p = img.pixels[(y - c.y) * img.w + x - c.x];
        if (p !== 32) px[y * W + x] = c.remap ? c.remap[p] : p;
      }
      break;
    }
    case OP.SOLID: {
      const img = c.image, r = box(c.x, c.y, img.w, img.h);
      for (let y = r.y; y < r.y + r.h; y++) for (let x = r.x; x < r.x + r.w; x++) if (img.pixels[(y - c.y) * img.w + x - c.x] !== 32) px[y * W + x] = c.color;
      break;
    }
    case OP.TEXT: {
      let pen = c.x;
      const f = c.font;
      for (let i = 0; i < c.text.length; i++) {
        const g = f.glyph(c.text.charCodeAt(i));
        for (let y = 0; y < f.height; y++) for (let x = 0; x < g.w; x++) if (g.rows[y * g.w + x]) set(pen + g.x0 + x, c.y + y, c.color);
        pen += g.adv;
      }
      break;
    }
    case OP.LINE: {
      let x0 = c.x, y0 = c.y;
      const x1 = c.x2, y1 = c.y2, dx = Math.abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
      let err = dx + dy;
      for (;;) {
        set(x0, y0, c.color);
        if (x0 === x1 && y0 === y1) break;
        const e2 = 2 * err;
        if (e2 >= dy) { err += dy; x0 += sx; }
        if (e2 <= dx) { err += dx; y0 += sy; }
      }
      break;
    }
    case OP.PIXELS: for (const p of c.points) set(c.x + (p & 0xfff), c.y + ((p >> 12) & 0xfff), (p >>> 24) & 0xff); break;
    case OP.TILED: {
      const t = c.image, r = box(c.x, c.y, c.w, c.h);
      for (let y = r.y; y < r.y + r.h; y++) {
        const row = (((y - c.y2) % t.h) + t.h) % t.h * t.w;
        for (let x = r.x; x < r.x + r.w; x++) { const p = t.pixels[row + ((((x - c.x2) % t.w) + t.w) % t.w)]; if (p !== 32) px[y * W + x] = p; }
      }
      break;
    }
    case OP.XOR: {
      const r = box(c.x, c.y, c.w, c.h);
      for (let y = r.y; y < r.y + r.h; y++) for (let x = r.x; x < r.x + r.w; x++) { const v = px[y * W + x] ^ c.color; if (v !== 32) px[y * W + x] = v; }
      break;
    }
    case OP.COPY: {
      const img = c.image, r = isect(c.clip, { x: c.x, y: c.y, w: c.w, h: c.h });
      for (let y = r.y; y < r.y + r.h; y++)
        px.set(img.pixels.subarray((c.y2 + y - c.y) * img.w + c.x2 + r.x - c.x, (c.y2 + y - c.y) * img.w + c.x2 + r.x - c.x + r.w), y * W + r.x);
      break;
    }
    case OP.MAGNIFY: {
      const s = c.sub, sp = replayIndexed(s), r = box(c.x, c.y, c.w, c.h);
      for (let y = r.y; y < r.y + r.h; y++) for (let x = r.x; x < r.x + r.w; x++) {
        const p = sp[Math.floor((y - c.y) * s.height / c.h) * s.width + Math.floor((x - c.x) * s.width / c.w)];
        if (p !== 32) px[y * W + x] = p;
      }
      break;
    }
  }
}
