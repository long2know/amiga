// HD pack access (docs/ENHANCED.md): manifest + lazily fetched entry files from the server's /hdpack/.
// Keys are case-insensitive. Every load is best effort: a missing or broken file just leaves the fallback in place.

export class HdPack {
  constructor(base, manifest) {
    this.base = base;
    this.scale = manifest.scale | 0;
    this.generator = manifest.generator ?? '';
    this.entries = new Map();
    for (const [k, e] of Object.entries(manifest.entries ?? {})) if (e && e.file) this.entries.set(k.toLowerCase(), e);
    this.loads = new Map();
  }

  /** Fetches the manifest; resolves to null when the server has no pack (404) or it is unusable. */
  static async load(base = '/hdpack/') {
    try {
      const r = await fetch(base + 'manifest.json', { cache: 'no-cache' });
      if (!r.ok) return null;
      const m = await r.json();
      if (m.format !== 1 || !(m.scale >= 1 && m.scale <= 16)) return null;
      return new HdPack(base, m);
    } catch { return null; }
  }

  entry(key) { return key ? this.entries.get(key.toLowerCase()) ?? null : null; }

  url(e, file) { return this.base + file.split('/').map(encodeURIComponent).join('/') + (e.inputHash ? `?h=${encodeURIComponent(e.inputHash)}` : ''); }

  async bitmap(url) {
    const r = await fetch(url);
    if (!r.ok) throw new Error(`${url}: ${r.status}`);
    return createImageBitmap(await r.blob(), { premultiplyAlpha: 'none', colorSpaceConversion: 'none' });
  }

  /** Image entry → {image: ImageBitmap, remap: ImageBitmap|null}, or null. Cached per key. */
  image(key) {
    const e = this.entry(key);
    if (!e || e.kind === 'ttf' || e.kind === 'otf' || e.kind === 'atlas') return Promise.resolve(null);
    const k = 'img:' + key.toLowerCase();
    if (!this.loads.has(k)) {
      this.loads.set(k, (async () => {
        try {
          const [image, remap] = await Promise.all([this.bitmap(this.url(e, e.file)), e.remap ? this.bitmap(this.url(e, e.remap)).catch(() => null) : null]);
          return { image, remap: remap && remap.width === image.width && remap.height === image.height ? remap : null };
        } catch (err) { console.warn('hd pack entry', key, err); return null; }
      })());
    }
    return this.loads.get(k);
  }

  /** SVG source of a vector image entry (`svg`) → HTMLImageElement (rasterized by the renderer at the output size), or null. */
  vector(key) {
    const e = this.entry(key);
    if (!e?.svg) return Promise.resolve(null);
    const k = 'svg:' + key.toLowerCase();
    if (!this.loads.has(k)) {
      this.loads.set(k, (async () => {
        try {
          const img = new Image();
          img.decoding = 'async';
          img.src = this.url(e, e.svg);
          await img.decode();
          return img.naturalWidth > 0 ? img : null;
        } catch (err) { console.warn('hd pack svg', key, err); return null; }
      })());
    }
    return this.loads.get(k);
  }

  /** Font entry → {kind:'ttf', family, em, baseline} (FontFace loaded) | {kind:'atlas', image, glyphs:{code:[x,y,w,h]}} | null. */
  font(key) {
    const e = this.entry(key);
    if (!e) return Promise.resolve(null);
    const k = 'font:' + key.toLowerCase();
    if (!this.loads.has(k)) {
      this.loads.set(k, (async () => {
        try {
          if (e.kind === 'ttf' || e.kind === 'otf' || /\.(ttf|otf)$/i.test(e.file)) {
            const family = 'colz-' + key.replace(/[^a-z0-9]/gi, '-');
            const face = new FontFace(family, `url(${this.url(e, e.file)})`);
            await face.load();
            document.fonts.add(face);
            return { kind: 'ttf', family, em: e.em, baseline: e.baseline };
          }
          if (e.kind === 'atlas' && e.glyphs) {
            const [image, table] = await Promise.all([this.bitmap(this.url(e, e.file)), fetch(this.url(e, e.glyphs)).then(r => r.json())]);
            return { kind: 'atlas', image, glyphs: table.glyphs ?? {} };
          }
        } catch (err) { console.warn('hd pack font', key, err); }
        return null;
      })());
    }
    return this.loads.get(k);
  }
}
