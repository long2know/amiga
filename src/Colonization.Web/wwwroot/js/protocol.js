// Wire protocol (docs/WEB.md): binary, little-endian.
export const MSG = {
  FRAME: 0x01, AUDIO: 0x02,
  POINTER: 0x10, KEY: 0x11, TEXT: 0x12, ZOOM: 0x13, ACK: 0x14, KEYFRAME: 0x15, SCROLL: 0x16, ACTION: 0x17, CHOICE: 0x18,
  SCREEN: 0x1a,
};
/** Classic screen size. The logical width grows up to MAX_WIDTH in the widescreen layout; the height stays 200. */
export const WIDTH = 320, HEIGHT = 200, MAX_WIDTH = 480;

/**
 * Widescreen: logical width for a game area of w×h (CSS or device px; `displayHeight` = rows the 200 game rows
 * span on screen per 200, i.e. 240 for the 4:3 aspect). Mirrors WideScreen.WidthFor: clamp(round(200·aspect), 320, 480).
 */
export function wideWidth(w, h, displayHeight = HEIGHT) {
  if (!(w > 0) || !(h > 0)) return WIDTH;
  return Math.max(WIDTH, Math.min(MAX_WIDTH, Math.round(displayHeight * w / h)));
}
export const POINTER_ACTION = { move: 0, down: 1, up: 2 };
export const POINTER_DEVICE = { mouse: 0, touch: 1, pen: 2 };
const ENC_RAW = 0, ENC_RLE = 1, ENC_DEFLATE = 2;
const CODEC_PCM16 = 0, CODEC_ADPCM = 1, CODEC_SILENCE = 2;

export function supportsDeflate() {
  try { new DecompressionStream('deflate'); return true; } catch { return false; }
}

export function rleDecode(src, length) {
  const dst = new Uint8Array(length);
  let i = 0, o = 0;
  while (i < src.length) {
    const c = src[i++];
    if (c < 0x80) { dst.set(src.subarray(i, i + c + 1), o); i += c + 1; o += c + 1; }
    else { const n = c - 0x80 + 3; dst.fill(src[i++], o, o + n); o += n; }
  }
  if (o !== length) throw new Error(`RLE size ${o} != ${length}`);
  return dst;
}

async function inflate(data) {
  const stream = new Blob([data]).stream().pipeThrough(new DecompressionStream('deflate'));
  return new Uint8Array(await new Response(stream).arrayBuffer());
}

/** Parses a FRAME message; resolves to {seq, keyframe, palette|null, rects:[{x,y,w,h}], pixels}. */
export async function decodeFrame(buf) {
  const v = new DataView(buf);
  let p = 1;
  const flags = v.getUint8(p++);
  const seq = v.getUint32(p, true); p += 4;
  let palette = null;
  if (flags & 2) { palette = new Uint8Array(buf, p, 96).slice(); p += 96; }
  const enc = v.getUint8(p++);
  const count = v.getUint16(p, true); p += 2;
  const rects = [];
  let area = 0;
  for (let i = 0; i < count; i++, p += 8) {
    const r = { x: v.getUint16(p, true), y: v.getUint16(p + 2, true), w: v.getUint16(p + 4, true), h: v.getUint16(p + 6, true) };
    if (r.x + r.w > MAX_WIDTH || r.y + r.h > HEIGHT) throw new Error('rect out of range');
    area += r.w * r.h; rects.push(r);
  }
  const len = v.getUint32(p, true); p += 4;
  const payload = new Uint8Array(buf, p, len);
  let pixels;
  if (enc === ENC_RAW) pixels = payload;
  else if (enc === ENC_RLE) pixels = rleDecode(payload, area);
  else if (enc === ENC_DEFLATE) pixels = await inflate(payload);
  else throw new Error('unknown frame encoding ' + enc);
  if (pixels.length !== area) throw new Error('frame payload size mismatch');
  return { seq, keyframe: !!(flags & 1), palette, rects, pixels };
}

const STEP = [7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45, 50, 55, 60, 66, 73, 80, 88, 97,
  107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307, 337, 371, 408, 449, 494, 544, 598, 658, 724, 796,
  876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066, 2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428,
  4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899, 15289, 16818, 18500, 20350,
  22385, 24623, 27086, 29794, 32767];
const INDEX = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8];

/** Parses an AUDIO message into planar Float32 channels: {seq, sampleRate, channels:[Float32Array...]}. */
export function decodeAudio(buf) {
  const v = new DataView(buf);
  const codec = v.getUint8(1), nch = v.getUint8(2);
  const sampleRate = v.getUint32(4, true), seq = v.getUint32(8, true), frames = v.getUint16(12, true);
  const out = [];
  for (let c = 0; c < nch; c++) out.push(new Float32Array(frames));
  if (codec === CODEC_PCM16) {
    for (let i = 0; i < frames; i++)
      for (let c = 0; c < nch; c++) out[c][i] = v.getInt16(16 + (i * nch + c) * 2, true) / 32768;
  } else if (codec === CODEC_ADPCM) {
    const pred = [], idx = [];
    let o = 16;
    for (let c = 0; c < nch; c++, o += 4) { pred.push(v.getInt16(o, true)); idx.push(Math.min(88, v.getUint8(o + 2))); }
    const bytes = new Uint8Array(buf, o);
    const total = frames * nch;
    for (let i = 0; i < total; i++) {
      const b = bytes[i >> 1];
      const n = (i & 1) ? b >> 4 : b & 15;
      const c = i % nch;
      const step = STEP[idx[c]];
      let d = step >> 3;
      if (n & 4) d += step;
      if (n & 2) d += step >> 1;
      if (n & 1) d += step >> 2;
      let s = pred[c] + ((n & 8) ? -d : d);
      s = s < -32768 ? -32768 : s > 32767 ? 32767 : s;
      pred[c] = s;
      let k = idx[c] + INDEX[n];
      idx[c] = k < 0 ? 0 : k > 88 ? 88 : k;
      out[c][(i / nch) | 0] = s / 32768;
    }
  } else if (codec !== CODEC_SILENCE) throw new Error('unknown audio codec ' + codec);
  return { seq, sampleRate, channels: out };
}

const enc = new TextEncoder();

export function pointerMessage(action, device, button, x, y) {
  const b = new ArrayBuffer(8), v = new DataView(b);
  v.setUint8(0, MSG.POINTER); v.setUint8(1, action); v.setUint8(2, device); v.setUint8(3, button);
  v.setInt16(4, x, true); v.setInt16(6, y, true);
  return b;
}

/** mods: 1 shift, 2 ctrl, 4 alt, 8 meta. */
export function keyMessage(down, code, key, mods, repeat = false, virtual = false) {
  const c = enc.encode(code.slice(0, 32)), k = enc.encode(key.slice(0, 32));
  const b = new Uint8Array(5 + c.length + k.length);
  b[0] = MSG.KEY; b[1] = down ? 1 : 0; b[2] = (repeat ? 1 : 0) | (virtual ? 2 : 0); b[3] = mods; b[4] = c.length;
  b.set(c, 5); b.set(k, 5 + c.length);
  return b.buffer;
}

export function textMessage(text) {
  const t = enc.encode(text.slice(0, 64));
  const b = new Uint8Array(1 + t.length); b[0] = MSG.TEXT; b.set(t, 1);
  return b.buffer;
}

export function stepMessage(type, steps) {
  const b = new Uint8Array(2); b[0] = type; new Int8Array(b.buffer)[1] = Math.max(-8, Math.min(8, steps));
  return b.buffer;
}

/** On-screen button: injects a GameKeys code directly. */
export function actionMessage(key) {
  const b = new ArrayBuffer(3), v = new DataView(b);
  v.setUint8(0, MSG.ACTION); v.setUint16(1, key, true);
  return b;
}

/** Picks item `index` of the choice list the server published with `id` (dropped there when stale). */
export function choiceMessage(index, id) {
  const v = new DataView(new ArrayBuffer(6));
  v.setUint8(0, MSG.CHOICE); v.setUint8(1, index); v.setUint32(2, id >>> 0, true);
  return v.buffer;
}

export function ackMessage(seq) {
  const b = new ArrayBuffer(5), v = new DataView(b);
  v.setUint8(0, MSG.ACK); v.setUint32(1, seq, true);
  return b;
}

export function keyframeRequest() { return new Uint8Array([MSG.KEYFRAME]).buffer; }

/** Widescreen: asks for a logical screen `width` (320 = classic); the server answers with a 'screen' message. */
export function screenMessage(width) {
  const v = new DataView(new ArrayBuffer(3));
  v.setUint8(0, MSG.SCREEN); v.setUint16(1, width, true);
  return v.buffer;
}

/** FNV-1a over indexed pixels + palette RGB; matches GameSession.FrameHash on the server. */
export function frameHash(indexed, palette) {
  let h = 2166136261 >>> 0;
  for (let i = 0; i < indexed.length; i++) h = Math.imul(h ^ indexed[i], 16777619) >>> 0;
  for (let i = 0; i < 96; i++) h = Math.imul(h ^ palette[i], 16777619) >>> 0;
  return h.toString(16).padStart(8, '0');
}
