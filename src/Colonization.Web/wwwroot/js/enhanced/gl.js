// WebGL2 HD renderer of draw lists (docs/ENHANCED.md B). Mirrors the C# reference HdRenderer:
// pack entries with remap layers / palette transform, upscaled fallbacks, HD text, crisp fills & lines.
// Renders at the output canvas's device resolution (fractional scale = canvas width / list width): pack textures
// are mipmapped (trilinear when shrinking) and sampled Catmull-Rom when enlarging, SVG entries are rasterized at
// the exact size, fonts at em·scale px, and unmatched original pixels are drawn "sharp" (area-weighted nearest).
import { OP } from './protocol.js';

const VS = `#version 300 es
in vec2 a_pos; in vec2 a_uv; in vec4 a_col;
uniform vec2 u_res;
out vec2 v_uv; out vec4 v_col;
void main() {
  v_uv = a_uv; v_col = a_col;
  gl_Position = vec4(a_pos.x / u_res.x * 2.0 - 1.0, a_pos.y / u_res.y * 2.0 - 1.0, 0.0, 1.0);
}`;

const FS = `#version 300 es
precision highp float;
precision highp int;
in vec2 v_uv; in vec4 v_col;
uniform int u_mode;          // 0 solid, 1 indexed, 2 HD rgba, 3 glyph alpha, 4 plain texture, 5 outline (dilated alpha)
uniform sampler2D u_tex, u_remap;
uniform bool u_hasRemap, u_identity, u_opaque, u_solid, u_tile;
uniform vec3 u_T[32], u_S[32];
uniform uint u_used;
uniform vec4 u_color;
uniform vec2 u_rad;          // mode 5: outline radius in uv units
uniform bool u_cubic;        // mode 2: Catmull-Rom when the texture is enlarged
out vec4 o;
ivec2 wrapTap(ivec2 p, ivec2 sz) { return u_tile ? ((p % sz) + sz) % sz : clamp(p, ivec2(0), sz - 1); }
vec4 cr(float t) { float t2 = t * t, t3 = t2 * t; return vec4(-0.5 * t3 + t2 - 0.5 * t, 1.5 * t3 - 2.5 * t2 + 1.0, -1.5 * t3 + 2.0 * t2 + 0.5 * t, 0.5 * t3 - 0.5 * t2); }
// Premultiplied HD texel: trilinear (mipmaps) when shrinking, Catmull-Rom when enlarging.
vec4 sampleHd(vec2 uv) {
  ivec2 sz = textureSize(u_tex, 0);
  vec2 size = vec2(sz), fw = fwidth(v_uv * size);
  if (!u_cubic || max(fw.x, fw.y) >= 0.999) return texture(u_tex, uv);
  vec2 tp = uv * size - 0.5, i = floor(tp), f = tp - i;
  vec4 wx = cr(f.x), wy = cr(f.y), acc = vec4(0);
  for (int y = 0; y < 4; y++) {
    vec4 row = vec4(0);
    for (int x = 0; x < 4; x++) row += wx[x] * texelFetch(u_tex, wrapTap(ivec2(i) + ivec2(x - 1, y - 1), sz), 0);
    acc += wy[y] * row;
  }
  acc.a = clamp(acc.a, 0.0, 1.0);
  acc.rgb = clamp(acc.rgb, vec3(0), vec3(acc.a));
  return acc;
}
// Original indexed pixel → premultiplied colour (transparent = 0).
vec4 indexed(ivec2 p, ivec2 sz) {
  int idx = int(texelFetch(u_tex, wrapTap(p, sz), 0).r * 255.0 + 0.5);
  if (idx >= 32) { if (!u_opaque) return vec4(0); idx = 0; }
  return vec4(u_solid ? u_color.rgb : u_T[idx], 1.0);
}
float lum(vec3 c) { return dot(c, vec3(0.30078125, 0.5859375, 0.11328125)); }
vec3 transform(vec3 c, int r) {
  if (r < 32) {
    vec3 t = u_T[r], s = u_S[r];
    float ls = lum(s), lc = lum(c);
    return ls >= 16.0 / 255.0 ? clamp(t * (lc / ls), 0.0, 1.0) : clamp(t + (lc - ls), 0.0, 1.0);
  }
  if (u_identity) return c;
  vec3 acc = vec3(0); float sw = 0.0;
  for (int i = 0; i < 32; i++) {
    if ((u_used & (1u << uint(i))) == 0u) continue;
    vec3 d = (c - u_S[i]) * 255.0;
    float d2 = dot(d, d) + 1.0, w = 1.0 / (d2 * d2);
    sw += w; acc += w * (u_T[i] - u_S[i]);
  }
  return sw > 0.0 ? clamp(c + acc / sw, 0.0, 1.0) : c;
}
void main() {
  vec2 uv = u_tile ? fract(v_uv) : v_uv;
  if (u_mode == 0) { o = v_col; return; }
  if (u_mode == 1) {
    // Sharp scaling: nearest neighbour, with output pixels that straddle two original pixels area-weighted.
    ivec2 sz = textureSize(u_tex, 0);
    vec2 size = vec2(sz), tp = uv * size - 0.5, i = floor(tp), f = tp - i;
    vec2 fw = max(fwidth(v_uv * size), vec2(1e-4)), w = clamp((f - 0.5) / fw + 0.5, 0.0, 1.0);
    ivec2 b = ivec2(i);
    vec4 c = mix(mix(indexed(b, sz), indexed(b + ivec2(1, 0), sz), w.x), mix(indexed(b + ivec2(0, 1), sz), indexed(b + ivec2(1, 1), sz), w.x), w.y);
    if (c.a <= 0.0) discard;
    o = vec4(c.rgb / c.a, c.a);
    return;
  }
  if (u_mode == 2) {
    vec4 c = sampleHd(uv);
    float a = u_opaque ? 1.0 : c.a;
    if (a <= 0.0) discard;
    if (u_solid) { o = vec4(u_color.rgb, a); return; }
    vec3 rgb = c.a > 0.0 ? c.rgb / c.a : vec3(0);
    int r = u_hasRemap ? int(texture(u_remap, uv).r * 255.0 + 0.5) : 255;
    o = vec4(transform(rgb, r), a);
    return;
  }
  if (u_mode == 5) {
    // Unit outline idiom (four ±1 px silhouettes) drawn as a smooth disk dilation of the HD alpha.
    float a = 0.0;
    for (int k = 0; k < 24; k++) {
      vec2 d = vec2(cos(float(k) * 0.2617994), sin(float(k) * 0.2617994));
      for (int j = 1; j <= 4; j++) {
        vec2 q = uv + d * u_rad * (float(j) / 4.0);
        if (q.x >= 0.0 && q.y >= 0.0 && q.x <= 1.0 && q.y <= 1.0) a = max(a, texture(u_tex, q).a);
      }
    }
    if (uv.x >= 0.0 && uv.y >= 0.0 && uv.x <= 1.0 && uv.y <= 1.0) a = max(a, texture(u_tex, uv).a);
    if (a <= 0.0) discard;
    o = vec4(u_color.rgb, a);
    return;
  }
  if (u_mode == 3) { float a = texture(u_tex, uv).a; if (a <= 0.0) discard; o = vec4(u_color.rgb, a); return; }
  o = texture(u_tex, uv);
}`;

const FLOATS = 8; // per vertex: x, y, u, v, r, g, b, a

const isect = (a, b) => {
  const x = Math.max(a.x, b.x), y = Math.max(a.y, b.y);
  const r = Math.min(a.x + a.w, b.x + b.w), bt = Math.min(a.y + a.h, b.y + b.h);
  return { x, y, w: Math.max(0, r - x), h: Math.max(0, bt - y) };
};

const sameClip = (a, b) => a.x === b.x && a.y === b.y && a.w === b.w && a.h === b.h;

/** Four silhouettes of one image at (±1,0),(0,±1) around the image drawn next (HdRenderer.OutlineAt). */
export function outlineAt(cmds, i, count) {
  if (i + 4 >= count) return false;
  const im = cmds[i + 4];
  if (im.op !== OP.IMAGE || im.div > 1) return false;
  let mask = 0;
  for (let k = 0; k < 4; k++) {
    const c = cmds[i + k];
    if (c.op !== OP.SOLID || c.image !== im.image || c.color !== cmds[i].color || !sameClip(c.clip, im.clip)) return false;
    const dx = c.x - im.x, dy = c.y - im.y;
    mask |= dx === -1 && dy === 0 ? 1 : dx === 1 && dy === 0 ? 2 : dx === 0 && dy === -1 ? 4 : dx === 0 && dy === 1 ? 8 : 16;
  }
  return mask === 15;
}

export class GlRenderer {
  /**
   * @param gl WebGL2 context of the output canvas
   * @param opts { pack: HdPack|null, upscale: (ImageData, factor) => Promise<canvas|null> | null, onAsset: () => void }
   */
  constructor(gl, opts) {
    this.gl = gl;
    this.pack = opts.pack ?? null;
    this.upscale = opts.upscale ?? null;
    this.onAsset = opts.onAsset ?? (() => {});
    this.scale = 4;
    this.stats = { draws: 0, commands: 0, packHits: 0, fallbacks: 0, upscaled: 0, ms: 0 };
    this.upscaleQueue = []; this.upscaling = 0;
    const p = this.program = link(gl, VS, FS);
    this.u = {};
    for (const n of ['u_res', 'u_mode', 'u_tex', 'u_remap', 'u_hasRemap', 'u_identity', 'u_opaque', 'u_solid', 'u_tile', 'u_T', 'u_S', 'u_used', 'u_color', 'u_rad', 'u_cubic'])
      this.u[n] = gl.getUniformLocation(p, n);
    this.vao = gl.createVertexArray();
    gl.bindVertexArray(this.vao);
    this.vbo = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, this.vbo);
    const attr = (name, size, off) => {
      const loc = gl.getAttribLocation(p, name);
      gl.enableVertexAttribArray(loc);
      gl.vertexAttribPointer(loc, size, gl.FLOAT, false, FLOATS * 4, off * 4);
    };
    attr('a_pos', 2, 0); attr('a_uv', 2, 2); attr('a_col', 4, 4);
    this.verts = new Float32Array(FLOATS * 6 * 4096);
    this.n = 0;
    this.white = this.texture(1, 1, gl.R8, gl.RED, new Uint8Array([0]), gl.NEAREST);
    this.target = null;
    this.fboPool = new Map();
    this.fontAtlases = new Map();
  }

  dispose() {
    const gl = this.gl;
    for (const t of this.fboPool.values()) { gl.deleteFramebuffer(t.fbo); gl.deleteTexture(t.tex); }
    this.fboPool.clear();
    gl.deleteProgram(this.program); gl.deleteBuffer(this.vbo); gl.deleteVertexArray(this.vao);
  }

  texture(w, h, internal, format, data, filter, wrap) {
    const gl = this.gl, t = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 1);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    gl.texImage2D(gl.TEXTURE_2D, 0, internal, w, h, 0, format, gl.UNSIGNED_BYTE, data);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, filter);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, filter);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, wrap ?? gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, wrap ?? gl.CLAMP_TO_EDGE);
    return t;
  }

  /** Texture from an image/canvas; `mipmap` = trilinear minification (premultiplied sources only). */
  sourceTexture(src, filter, premultiply, mipmap) {
    const gl = this.gl, t = gl.createTexture();
    gl.bindTexture(gl.TEXTURE_2D, t);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, !!premultiply);
    gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL, gl.NONE);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, gl.RGBA, gl.UNSIGNED_BYTE, src);
    gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
    if (mipmap) gl.generateMipmap(gl.TEXTURE_2D);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, mipmap ? gl.LINEAR_MIPMAP_LINEAR : filter);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, filter);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    return t;
  }

  /** Releases GPU resources of image definitions the server freed. */
  release(img) {
    const gl = this.gl;
    if (img.gl) {
      gl.deleteTexture(img.gl.index);
      if (img.gl.hd) { gl.deleteTexture(img.gl.hd.tex); if (img.gl.hd.remap) gl.deleteTexture(img.gl.hd.remap); if (img.gl.hd.vecTex) gl.deleteTexture(img.gl.hd.vecTex); }
      img.gl = null;
    }
  }

  // ---- asset textures ----
  imageState(img) {
    if (img.gl) return img.gl;
    const gl = this.gl;
    const st = img.gl = { index: this.texture(img.w, img.h, gl.R8, gl.RED, img.pixels, gl.NEAREST), hd: null, pending: false };
    if (img.key === '~smooth') this.smoothTexture(img, st);
    else if (img.key) this.requestHd(img, st);
    return st;
  }

  /**
   * Generated smooth image (server AssetTags.MarkSmooth, e.g. the widescreen backdrop): the ordered dither is removed by a
   * [1 2 2 2 1]/8 filter (zero response at periods 2 and 4) in its palette, then sampled bicubic like a pack entry.
   */
  smoothTexture(img, st) {
    const pal = (img.palette ?? this.palette).slice(), w = img.w, h = img.h, n = w * h;
    let f = new Float32Array(n * 4);
    for (let i = 0; i < n; i++) {
      const p = img.pixels[i];
      if (p >= 32) continue;
      f[i * 4] = pal[p * 3]; f[i * 4 + 1] = pal[p * 3 + 1]; f[i * 4 + 2] = pal[p * 3 + 2]; f[i * 4 + 3] = 255;
    }
    const K = [1 / 8, 2 / 8, 2 / 8, 2 / 8, 1 / 8];
    for (const horizontal of [true, false]) {
      const d = new Float32Array(n * 4);
      for (let y = 0; y < h; y++) for (let x = 0; x < w; x++) {
        let r = 0, g = 0, b = 0, a = 0;
        for (let j = 0; j < 5; j++) {
          const u = horizontal ? Math.min(w - 1, Math.max(0, x + j - 2)) : x, v = horizontal ? y : Math.min(h - 1, Math.max(0, y + j - 2));
          const o = (v * w + u) * 4, q = K[j] * f[o + 3] / 255;
          r += f[o] * q; g += f[o + 1] * q; b += f[o + 2] * q; a += K[j] * f[o + 3];
        }
        const o = (y * w + x) * 4, inv = a > 0 ? 255 / a : 0;
        d[o] = r * inv; d[o + 1] = g * inv; d[o + 2] = b * inv; d[o + 3] = a;
      }
      f = d;
    }
    const c = document.createElement('canvas');
    c.width = w; c.height = h;
    c.getContext('2d').putImageData(new ImageData(Uint8ClampedArray.from(f), w, h), 0, 0);
    st.hd = { tex: this.sourceTexture(c, this.gl.LINEAR, true, true), remap: null, pack: false, palette: pal };
  }

  requestHd(img, st) {
    const entry = this.pack?.entry(img.key);
    st.pending = true;
    if (entry) {
      this.pack.image(img.key).then(r => {
        if (img.gl !== st) return;
        if (!r || r.image.width * img.h !== r.image.height * img.w) { st.pending = false; this.queueUpscale(img, st); return; }
        const gl = this.gl;
        st.hd = { tex: this.sourceTexture(r.image, gl.LINEAR, true, true), remap: r.remap ? this.sourceTexture(r.remap, gl.NEAREST, false) : null, pack: true,
          raster: null, vector: null, vecTex: null, vecSize: '' };
        st.pending = false;
        this.onAsset();
        // Vector entries: the SVG is rasterized at the exact output size (vectorTexture), the PNG is the stand-in.
        if (entry.svg) this.pack.vector(img.key).then(v => { if (v && img.gl === st) { st.hd.vector = v; this.onAsset(); } });
      });
    } else { st.pending = false; this.queueUpscale(img, st); }
  }

  /** HD texture of `st` for an image drawn w×h original px: the SVG rasterized at that size × scale when the entry has one. */
  hdTexture(st, w, h) {
    const hd = st.hd;
    if (!hd.vector) return hd.tex;
    const W = Math.max(1, Math.round(w * this.scale)), H = Math.max(1, Math.round(h * this.scale)), key = W + 'x' + H;
    if (hd.vecSize !== key) {
      const c = document.createElement('canvas');
      c.width = W; c.height = H;
      c.getContext('2d').drawImage(hd.vector, 0, 0, W, H);
      if (hd.vecTex) this.gl.deleteTexture(hd.vecTex);
      hd.vecTex = this.sourceTexture(c, this.gl.LINEAR, true, true);
      hd.vecSize = key;
    }
    return hd.vecTex;
  }

  queueUpscale(img, st) {
    if (!this.upscale || img.w * img.h > 320 * 200 || img.w < 2 || img.h < 2) return;
    this.upscaleQueue.push([img, st]);
    this.pumpUpscale();
  }

  pumpUpscale() {
    while (this.upscaling < 2 && this.upscaleQueue.length) {
      const [img, st] = this.upscaleQueue.shift();
      if (img.gl !== st) continue;
      this.upscaling++;
      const f = Math.max(2, Math.min(6, Math.ceil(this.scale)));
      const pal = img.palette ?? this.palette;
      const rgba = new Uint8ClampedArray(img.w * img.h * 4);
      for (let i = 0; i < img.pixels.length; i++) {
        const p = img.pixels[i];
        if (p >= 32) continue;
        rgba[i * 4] = pal[p * 3]; rgba[i * 4 + 1] = pal[p * 3 + 1]; rgba[i * 4 + 2] = pal[p * 3 + 2]; rgba[i * 4 + 3] = 255;
      }
      Promise.resolve(this.upscale(new ImageData(rgba, img.w, img.h), f)).then(canvas => {
        if (!canvas || img.gl !== st || st.hd) return;
        const gl = this.gl, W = img.w * f, H = img.h * f;
        // Remap layer = the original index under each HD pixel: recolouring stays exact for any palette/remap.
        const idx = new Uint8Array(W * H);
        for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) { const p = img.pixels[((y / f) | 0) * img.w + ((x / f) | 0)]; idx[y * W + x] = p < 32 ? p : 255; }
        st.hd = { tex: this.sourceTexture(canvas, gl.LINEAR, true, true), remap: this.texture(W, H, gl.R8, gl.RED, idx, gl.NEAREST), pack: false, palette: pal };
        this.stats.upscaled++;
        this.onAsset();
      }).catch(() => {}).finally(() => { this.upscaling--; this.pumpUpscale(); });
    }
  }

  /**
   * Glyph source of a font: {scale, tex, W, H, glyphs[i] = {sx,sy,sw,sh (texels), dx,dy,dw,dh (original px rel. to pen,y)} | null,
   * fallback} — null glyphs (absent from the HD font) are drawn from `fallback`, the original bitmap glyphs.
   */
  fontAtlas(font) {
    let a = this.fontAtlases.get(font);
    if (a && a.scale === this.scale) return a;
    if (a) this.releaseAtlas(a);
    const bitmap = this.buildBitmapAtlas(font);
    a = { ...bitmap, glyphs: bitmap.glyphs.map(() => null), fallback: bitmap };
    this.fontAtlases.set(font, a);
    if (this.pack?.entry(font.key)) {
      this.pack.font(font.key).then(f => {
        if (!f || this.fontAtlases.get(font) !== a) return;
        const hd = f.kind === 'ttf' ? this.buildTtfAtlas(font, f, bitmap) : this.buildPackAtlas(font, f, bitmap);
        if (!hd) return;
        this.fontAtlases.set(font, hd);
        this.onAsset();
      });
    }
    return a;
  }

  releaseAtlas(a) {
    if (a.tex !== a.fallback?.tex) this.gl.deleteTexture(a.tex);
    if (a.fallback) this.gl.deleteTexture(a.fallback.tex);
  }

  // Original glyphs as 1× white bitmaps (sampled NEAREST: crisp blocks at HD).
  buildBitmapAtlas(font) {
    const n = font.glyphs.length, cw = Math.max(1, ...font.glyphs.map(g => g.w)), h = font.height;
    const cols = 16, rows = Math.ceil(n / cols), W = cols * cw, H = rows * h;
    const px = new Uint8Array(W * H * 4);
    const glyphs = font.glyphs.map((g, i) => {
      const gx = (i % cols) * cw, gy = ((i / cols) | 0) * h;
      for (let y = 0; y < h; y++) for (let x = 0; x < g.w; x++) if (g.rows[y * g.w + x]) px.fill(255, ((gy + y) * W + gx + x) * 4, ((gy + y) * W + gx + x) * 4 + 4);
      return { sx: gx, sy: gy, sw: g.w, sh: h, dx: g.x0, dy: 0, dw: g.w, dh: h };
    });
    const gl = this.gl;
    return { scale: this.scale, tex: this.texture(W, H, gl.RGBA8, gl.RGBA, px, gl.NEAREST), W, H, glyphs, kind: 'bitmap' };
  }

  // TTF (contract: em = YSize·scale px, baseline at y + Baseline + 1, glyph origin = pen x before kerning).
  buildTtfAtlas(font, f, bitmap) {
    const S = this.scale, h = font.height, pad = 2, n = font.glyphs.length - 1, cols = 16, rows = Math.ceil(n / cols);
    const cw = Math.ceil((Math.max(...font.glyphs.map(g => Math.max(g.adv, g.x0 + g.w))) + 2 * pad) * S), ch = Math.ceil((h + 2 * pad) * S);
    const c = document.createElement('canvas');
    c.width = cols * cw; c.height = rows * ch;
    const ctx = c.getContext('2d');
    ctx.font = `${(f.em || h) * S}px "${f.family}"`;
    ctx.fillStyle = '#fff';
    ctx.textBaseline = 'alphabetic';
    const glyphs = [];
    for (let i = 0; i < n; i++) {
      const gx = (i % cols) * cw, gy = ((i / cols) | 0) * ch;
      ctx.fillText(String.fromCharCode(font.lo + i), gx + pad * S, gy + (pad + (f.baseline ?? font.baseline) + 1) * S);
      glyphs.push({ sx: gx, sy: gy, sw: cw, sh: ch, dx: -pad, dy: -pad, dw: cw / S, dh: ch / S });
    }
    glyphs.push(null); // missing glyph: the original one (never a system font fallback)
    return { scale: S, tex: this.sourceTexture(c, this.gl.LINEAR, true, true), W: c.width, H: c.height, glyphs, kind: 'ttf', fallback: bitmap };
  }

  // Pack glyph atlas: rects in pack pixels, origin at (pen, y) — the same origin as the original glyph cell.
  buildPackAtlas(font, f, bitmap) {
    const P = this.pack.scale, n = font.glyphs.length - 1;
    const rect = g => (g ? { sx: g[0], sy: g[1], sw: g[2], sh: g[3], dx: 0, dy: 0, dw: g[2] / P, dh: g[3] / P } : null);
    const glyphs = [];
    for (let i = 0; i < n; i++) glyphs.push(rect(f.glyphs[String(font.lo + i)]));
    glyphs.push(rect(f.glyphs['-1']));
    return { scale: this.scale, tex: this.sourceTexture(f.image, this.gl.LINEAR, true, true), W: f.image.width, H: f.image.height, glyphs, kind: 'atlas', fallback: bitmap };
  }

  // ---- frame ----
  /** Renders `list` with frame palette `palette` (Uint8Array(96)) into the canvas at (fractional) HD scale `scale`. */
  render(list, palette, scale, out) {
    const gl = this.gl, t0 = performance.now();
    this.palette = palette;
    if (scale !== this.scale) { this.scale = scale; }
    this.stats.draws = 0; this.stats.packHits = 0; this.stats.fallbacks = 0; this.stats.commands = list.commands.length;
    const W = Math.max(1, Math.round(list.width * scale)), H = Math.max(1, Math.round(list.height * scale));
    // A canvas stretched to the window (viewport `fill`) may differ from W×H by a few px: draw at the canvas size,
    // mapping the W×H layout space onto it in the vertex shader (u_res), so presenting stays 1:1.
    const near = (a, b) => Math.abs(a - b) <= Math.max(2, b * 0.01);
    const FW = near(out.width, W) ? out.width : W, FH = near(out.height, H) ? out.height : H;
    this.stats.size = FW + 'x' + FH;
    const main = this.fbo('main', FW, FH);
    main.vw = W; main.vh = H;
    gl.useProgram(this.program);
    gl.bindVertexArray(this.vao);
    gl.enable(gl.BLEND);
    gl.blendFuncSeparate(gl.SRC_ALPHA, gl.ONE_MINUS_SRC_ALPHA, gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
    this.bindTarget(main);
    gl.clearColor(palette[0] / 255, palette[1] / 255, palette[2] / 255, 1);
    gl.clear(gl.COLOR_BUFFER_BIT);
    this.drawCommands(list.commands, list.commands.length, { x: 0, y: 0, w: W, h: H }, null);
    this.flush();
    this.present(main, out);
    this.stats.ms = performance.now() - t0;
  }

  /** Draws a plain w×h RGBA frame (fallback while no draw list is available). */
  renderFrame(rgba, out, w = 320, h = 200) {
    const gl = this.gl;
    if (!this.frameTex || this.frameW !== w || this.frameH !== h) {
      if (this.frameTex) gl.deleteTexture(this.frameTex);
      this.frameTex = this.texture(w, h, gl.RGBA8, gl.RGBA, null, gl.NEAREST);
      this.frameW = w; this.frameH = h;
    }
    gl.bindTexture(gl.TEXTURE_2D, this.frameTex);
    gl.pixelStorei(gl.UNPACK_ALIGNMENT, 4);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, w, h, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(rgba.buffer, rgba.byteOffset, w * h * 4));
    gl.useProgram(this.program);
    gl.bindVertexArray(this.vao);
    gl.disable(gl.BLEND);
    this.present({ tex: this.frameTex, w, h }, out);
  }

  present(src, out) {
    const gl = this.gl;
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    gl.viewport(0, 0, out.width, out.height);
    gl.disable(gl.BLEND);
    gl.uniform2f(this.u.u_res, out.width, out.height);
    this.setMode(4, src.tex);
    if (src.tex !== this.frameTex) {
      gl.bindTexture(gl.TEXTURE_2D, src.tex);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
      gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
    }
    // Texture row 0 is the top row of our y-down pixel space; the default framebuffer's y=0 is the bottom.
    this.quad(0, 0, out.width, out.height, 0, 1, 1, 0, null, true);
    this.flush();
    gl.enable(gl.BLEND);
  }

  fbo(name, w, h) {
    const gl = this.gl;
    let t = this.fboPool.get(name);
    if (t && t.w === w && t.h === h) return t;
    if (t) { gl.deleteFramebuffer(t.fbo); gl.deleteTexture(t.tex); }
    const tex = this.texture(w, h, gl.RGBA8, gl.RGBA, null, gl.LINEAR);
    const fbo = gl.createFramebuffer();
    gl.bindFramebuffer(gl.FRAMEBUFFER, fbo);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tex, 0);
    t = { fbo, tex, w, h };
    this.fboPool.set(name, t);
    return t;
  }

  bindTarget(t) {
    const gl = this.gl;
    this.flush();
    this.target = t;
    gl.bindFramebuffer(gl.FRAMEBUFFER, t.fbo);
    gl.viewport(0, 0, t.w, t.h);
    gl.uniform2f(this.u.u_res, t.vw ?? t.w, t.vh ?? t.h);
  }

  /** Scissor to rect `r` given in layout px of the current target. */
  scissor(r) {
    const t = this.target, kx = t?.vw ? t.w / t.vw : 1, ky = t?.vh ? t.h / t.vh : 1;
    const sx = Math.round(r.x * kx), sy = Math.round(r.y * ky);
    this.gl.scissor(sx, sy, Math.round((r.x + r.w) * kx) - sx, Math.round((r.y + r.h) * ky) - sy);
  }

  // ---- colours ----
  col(i, post) {
    const p = this.palette, k = (post ? post[i & 31] : i) & 31;
    return [p[k * 3] / 255, p[k * 3 + 1] / 255, p[k * 3 + 2] / 255, 1];
  }

  setMode(mode, tex, extra = {}) {
    const gl = this.gl, u = this.u;
    this.flush();
    gl.uniform1i(u.u_mode, mode);
    gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, tex ?? this.white); gl.uniform1i(u.u_tex, 0);
    gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, extra.remap ?? this.white); gl.uniform1i(u.u_remap, 1);
    gl.activeTexture(gl.TEXTURE0);
    gl.uniform1i(u.u_hasRemap, extra.remap ? 1 : 0);
    gl.uniform1i(u.u_opaque, extra.opaque ? 1 : 0);
    gl.uniform1i(u.u_solid, extra.solid ? 1 : 0);
    gl.uniform1i(u.u_tile, extra.tile ? 1 : 0);
    if (extra.color) gl.uniform4fv(u.u_color, extra.color);
    if (extra.rad) gl.uniform2fv(u.u_rad, extra.rad);
    if (extra.T) gl.uniform3fv(u.u_T, extra.T);
    if (extra.S) gl.uniform3fv(u.u_S, extra.S);
    gl.uniform1ui(u.u_used, extra.used ?? 0);
    gl.uniform1i(u.u_identity, extra.identity ? 1 : 0);
    gl.uniform1i(u.u_cubic, extra.cubic ? 1 : 0);
    this.mode = mode;
  }

  /** Queues a rectangle (HD target pixels) clipped to `clip`, uv mapped linearly. */
  quad(x, y, w, h, u0, v0, u1, v1, color, noClip, clip) {
    let x0 = x, y0 = y, x1 = x + w, y1 = y + h;
    if (!noClip && clip) {
      const cx0 = Math.max(x0, clip.x), cy0 = Math.max(y0, clip.y), cx1 = Math.min(x1, clip.x + clip.w), cy1 = Math.min(y1, clip.y + clip.h);
      if (cx0 >= cx1 || cy0 >= cy1) return;
      const du = (u1 - u0) / (x1 - x0), dv = (v1 - v0) / (y1 - y0);
      const nu0 = u0 + (cx0 - x0) * du, nu1 = u0 + (cx1 - x0) * du, nv0 = v0 + (cy0 - y0) * dv, nv1 = v0 + (cy1 - y0) * dv;
      x0 = cx0; y0 = cy0; x1 = cx1; y1 = cy1; u0 = nu0; u1 = nu1; v0 = nv0; v1 = nv1;
    }
    if (this.n + 6 * FLOATS > this.verts.length) this.flush();
    const c = color ?? [1, 1, 1, 1], a = this.verts;
    let i = this.n;
    const v = (px, py, pu, pv) => { a[i++] = px; a[i++] = py; a[i++] = pu; a[i++] = pv; a[i++] = c[0]; a[i++] = c[1]; a[i++] = c[2]; a[i++] = c[3]; };
    v(x0, y0, u0, v0); v(x1, y0, u1, v0); v(x0, y1, u0, v1);
    v(x1, y0, u1, v0); v(x1, y1, u1, v1); v(x0, y1, u0, v1);
    this.n = i;
  }

  tri(points, color) {
    if (this.n + points.length / 2 * FLOATS > this.verts.length) this.flush();
    const a = this.verts;
    let i = this.n;
    for (let k = 0; k < points.length; k += 2) { a[i++] = points[k]; a[i++] = points[k + 1]; a[i++] = 0; a[i++] = 0; a[i++] = color[0]; a[i++] = color[1]; a[i++] = color[2]; a[i++] = color[3]; }
    this.n = i;
  }

  flush() {
    if (!this.n) return;
    const gl = this.gl;
    gl.bindBuffer(gl.ARRAY_BUFFER, this.vbo);
    gl.bufferData(gl.ARRAY_BUFFER, this.verts.subarray(0, this.n), gl.STREAM_DRAW);
    gl.drawArrays(gl.TRIANGLES, 0, this.n / FLOATS);
    this.n = 0;
    this.stats.draws++;
  }

  solid() { if (this.mode !== 0) this.setMode(0, null); }

  // ---- commands ----
  drawCommands(cmds, count, clip, post) {
    const S = this.scale;
    for (let i = 0; i < count; i++) {
      const c = cmds[i];
      const cl = isect({ x: c.clip.x * S, y: c.clip.y * S, w: c.clip.w * S, h: c.clip.h * S }, clip);
      if (cl.w <= 0 || cl.h <= 0) continue;
      switch (c.op) {
        case OP.FILL: this.solid(); this.quad(c.x * S, c.y * S, c.w * S, c.h * S, 0, 0, 0, 0, this.col(c.color, post), false, cl); break;
        case OP.PIXELS: {
          this.solid();
          for (const p of c.points) this.quad((c.x + (p & 0xfff)) * S, (c.y + ((p >> 12) & 0xfff)) * S, S, S, 0, 0, 0, 0, this.col((p >>> 24) & 0xff, post), false, cl);
          break;
        }
        case OP.LINE: this.line(c, cl, this.col(c.color, post)); break;
        case OP.SOLID:
          if (outlineAt(cmds, i, count) && this.outline(cmds[i + 4], cl, this.col(c.color, post))) { i += 3; break; }
          this.image(c, cl, post);
          break;
        case OP.IMAGE: case OP.TILED: case OP.COPY: this.image(c, cl, post); break;
        case OP.TEXT: this.text(c, cl, this.col(c.color, post)); break;
        case OP.XOR: {
          const r = isect({ x: c.x * S, y: c.y * S, w: c.w * S, h: c.h * S }, cl);
          if (r.w <= 0 || r.h <= 0) break;
          const map = new Uint8Array(32);
          for (let k = 0; k < 32; k++) map[k] = (post ? post[k] : k) ^ c.color;
          // Complement = everything below again, with each final index XOR mask.
          this.drawBackground(r, map);
          this.drawCommands(cmds, i, r, map);
          break;
        }
        case OP.MAGNIFY: this.magnify(c, cl, post); break;
      }
    }
  }

  drawBackground(r, post) { this.solid(); this.quad(r.x, r.y, r.w, r.h, 0, 0, 0, 0, this.col(0, post), true); }

  line(c, cl, color) {
    const S = this.scale;
    if (c.x === c.x2 || c.y === c.y2) {
      this.solid();
      this.quad(Math.min(c.x, c.x2) * S, Math.min(c.y, c.y2) * S, (Math.abs(c.x2 - c.x) + 1) * S, (Math.abs(c.y2 - c.y) + 1) * S, 0, 0, 0, 0, color, false, cl);
      return;
    }
    const gl = this.gl;
    this.solid(); this.flush();
    gl.enable(gl.SCISSOR_TEST);
    this.scissor(cl);
    const ax = (c.x + 0.5) * S, ay = (c.y + 0.5) * S, bx = (c.x2 + 0.5) * S, by = (c.y2 + 0.5) * S;
    const len = Math.hypot(bx - ax, by - ay), ux = (bx - ax) / len, uy = (by - ay) / len, h = S / 2;
    const nx = -uy * h, ny = ux * h, ex = ux * h, ey = uy * h;
    const p0 = [ax - ex + nx, ay - ey + ny], p1 = [bx + ex + nx, by + ey + ny], p2 = [bx + ex - nx, by + ey - ny], p3 = [ax - ex - nx, ay - ey - ny];
    this.tri([...p0, ...p1, ...p2, ...p0, ...p2, ...p3], color);
    this.flush();
    gl.disable(gl.SCISSOR_TEST);
  }

  transformUniforms(img, remap, post, bakedOverride) {
    const T = new Float32Array(96), Sv = new Float32Array(96), baked = bakedOverride ?? img.palette;
    let identity = true, used = 0;
    for (let i = 0; i < 32; i++) {
      const t = this.col(remap ? remap[i] : i, post);
      T[i * 3] = t[0]; T[i * 3 + 1] = t[1]; T[i * 3 + 2] = t[2];
      if (baked) { Sv[i * 3] = baked[i * 3] / 255; Sv[i * 3 + 1] = baked[i * 3 + 1] / 255; Sv[i * 3 + 2] = baked[i * 3 + 2] / 255; }
      else { Sv[i * 3] = t[0]; Sv[i * 3 + 1] = t[1]; Sv[i * 3 + 2] = t[2]; }
      if (!img.used[i]) continue;
      used |= 1 << i;
      if (Math.abs(T[i * 3] - Sv[i * 3]) > 1e-3 || Math.abs(T[i * 3 + 1] - Sv[i * 3 + 1]) > 1e-3 || Math.abs(T[i * 3 + 2] - Sv[i * 3 + 2]) > 1e-3) identity = false;
    }
    return { T, S: Sv, identity, used: used >>> 0 };
  }

  image(c, cl, post) {
    const S = this.scale, img = c.image, st = this.imageState(img);
    if (img.key === '~smooth' && st.hd.palette !== this.palette && !st.hd.palette.every((v, i) => v === this.palette[i])) {
      this.gl.deleteTexture(st.hd.tex);
      this.smoothTexture(img, st);
    }
    const hd = st.hd;
    if (hd?.pack) this.stats.packHits++; else this.stats.fallbacks++;
    const extra = { opaque: c.op === OP.COPY, solid: c.op === OP.SOLID, tile: c.op === OP.TILED, remap: hd?.remap ?? null, cubic: true };
    if (c.op === OP.SOLID) extra.color = this.col(c.color, post);
    else Object.assign(extra, this.transformUniforms(img, c.remap, post, hd && !hd.pack ? hd.palette : null));
    if (!hd) extra.remap = null;
    const reduced = c.op === OP.IMAGE && c.div > 1;
    this.setMode(hd ? 2 : 1, hd ? this.hdTexture(st, reduced ? img.w / c.div : img.w, reduced ? img.h / c.div : img.h) : st.index, extra);
    if (c.op === OP.TILED) {
      // uv in tile units from the tiling origin; the shader wraps with fract().
      const u0 = (c.x - c.x2) / img.w, v0 = (c.y - c.y2) / img.h;
      this.quad(c.x * S, c.y * S, c.w * S, c.h * S, u0, v0, u0 + c.w / img.w, v0 + c.h / img.h, null, false, cl);
    } else if (c.op === OP.COPY) {
      const r = isect(cl, { x: c.x * S, y: c.y * S, w: c.w * S, h: c.h * S });
      this.quad(c.x * S, c.y * S, c.w * S, c.h * S, c.x2 / img.w, c.y2 / img.h, (c.x2 + c.w) / img.w, (c.y2 + c.h) / img.h, null, false, r);
    } else if (c.op === OP.IMAGE && c.div > 1) {
      const w = Math.min(c.w, Math.ceil(img.w / c.div)), h = Math.min(c.h, Math.ceil(img.h / c.div));
      this.quad(c.x * S, c.y * S, w * S, h * S, 0, 0, w * c.div / img.w, h * c.div / img.h, null, false, cl);
    } else this.quad(c.x * S, c.y * S, img.w * S, img.h * S, 0, 0, 1, 1, null, false, cl);
    this.flush();
  }

  /** Outline around image command `c` from its HD alpha (HdRenderer.Outline); false = no HD texture yet. */
  outline(c, cl, color) {
    const S = this.scale, img = c.image, st = this.imageState(img);
    if (!st.hd) return false;
    this.setMode(5, this.hdTexture(st, img.w, img.h), { color, rad: [1 / img.w, 1 / img.h] });
    this.quad((c.x - 1) * S, (c.y - 1) * S, (img.w + 2) * S, (img.h + 2) * S, -1 / img.w, -1 / img.h, 1 + 1 / img.w, 1 + 1 / img.h, null, false, cl);
    this.flush();
    return true;
  }

  text(c, cl, color) {
    const S = this.scale, f = c.font, atlas = this.fontAtlas(f);
    let pen = c.x;
    const bitmapRuns = [];
    this.setMode(3, atlas.tex, { color });
    for (let i = 0; i < c.text.length; i++) {
      const code = c.text.charCodeAt(i);
      const g0 = f.glyph(code), k = code >= f.lo && code <= f.hi ? code - f.lo : f.glyphs.length - 1;
      const g = atlas.glyphs[k];
      if (g) this.quad((pen + g.dx) * S, (c.y + g.dy) * S, g.dw * S, g.dh * S, g.sx / atlas.W, g.sy / atlas.H, (g.sx + g.sw) / atlas.W, (g.sy + g.sh) / atlas.H, null, false, cl);
      else bitmapRuns.push([pen, k]);
      pen += g0.adv;
    }
    this.flush();
    if (bitmapRuns.length && atlas.fallback) {
      const b = atlas.fallback;
      this.setMode(3, b.tex, { color });
      for (const [p, k] of bitmapRuns) {
        const g = b.glyphs[k];
        this.quad((p + g.dx) * S, (c.y + g.dy) * S, g.dw * S, g.dh * S, g.sx / b.W, g.sy / b.H, (g.sx + g.sw) / b.W, (g.sy + g.sh) / b.H, null, false, cl);
      }
      this.flush();
    }
  }

  magnify(c, cl, post) {
    const S = this.scale, sub = c.sub, prev = this.target;
    const t = this.fbo('magnify:' + sub.width + 'x' + sub.height + ':' + (this.depth = (this.depth ?? 0) + 1), Math.max(1, Math.round(sub.width * S)), Math.max(1, Math.round(sub.height * S)));
    this.bindTarget(t);
    const bg = this.col(0, post);
    this.gl.clearColor(bg[0], bg[1], bg[2], 1);
    this.gl.clear(this.gl.COLOR_BUFFER_BIT);
    this.drawCommands(sub.commands, sub.commands.length, { x: 0, y: 0, w: t.w, h: t.h }, post);
    this.bindTarget(prev);
    this.depth--;
    this.setMode(4, t.tex);
    // The sub-target is y-down like the main one; sample it with matching v.
    this.quad(c.x * S, c.y * S, c.w * S, c.h * S, 0, 0, 1, 1, null, false, cl);
    this.flush();
  }
}

function link(gl, vs, fs) {
  const sh = (type, src) => {
    const s = gl.createShader(type);
    gl.shaderSource(s, src); gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) throw new Error('shader: ' + gl.getShaderInfoLog(s));
    return s;
  };
  const p = gl.createProgram();
  gl.attachShader(p, sh(gl.VERTEX_SHADER, vs)); gl.attachShader(p, sh(gl.FRAGMENT_SHADER, fs));
  gl.linkProgram(p);
  if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error('link: ' + gl.getProgramInfoLog(p));
  return p;
}
