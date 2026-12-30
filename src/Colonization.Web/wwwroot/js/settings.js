// Display settings: render mode (Original | Filtered | Enhanced), scaling policy and filter options, persisted in
// localStorage ('colz.display'); URL parameters override the stored values for the page load:
//   ?display=original|filtered|enhanced  ?scaling=auto|fit|integer  ?filter=xbrz|scalefx|omniscale|crt|smooth
//   ?filterScale=0|2..6 (xBRZ factor, 0 = auto)  ?crt=0|1 (CRT scanlines over an upscaling filter)
//   ?layout=auto|classic|wide (screen layout; auto = widescreen in Filtered/Enhanced, classic 320×200 in Original)
//
// Render modes other than 'original' are plug-ins registered with registerRenderMode(name, impl):
//   impl = {
//     label?: string,
//     isAvailable(): boolean,             // false → option greyed out in the dialog
//     activate(env): void|Promise,        // throw/reject → fall back to Original (+ toast)
//     deactivate(): void,
//     layout(view, box): void,            // view = computeViewport() result (device px), box = #screen CSS box
//     draw?(frame): void,                 // after each frame, in the renderer's rAF: {indexed, palette, rgba, dirty,
//                                         //   width, height} (rows are `width` long: 320, or wider in widescreen)
//     configure?(settings): void|Promise, // settings changed while active
//   }
//   env = { stage, screen, send, onSocketMessage(fn) → unsubscribe, getViewport(), params, dpr(), settings, fail(reason) }
// While a plug-in is active the 2D canvas (#screen) is not drawn but stays in place for input; the plug-in draws
// into its own canvas placed above it (pointer-events: none). Original mode is the untouched 2D path.

export const STORAGE_KEY = 'colz.display';
export const MODES = ['original', 'filtered', 'enhanced'];
export const SCALINGS = ['auto', 'fit', 'integer'];
export const FILTER_IDS = ['xbrz', 'scalefx', 'omniscale', 'crt', 'smooth'];
export const LAYOUTS = ['auto', 'classic', 'wide'];
export const DEFAULTS = Object.freeze({ mode: 'original', scaling: 'auto', filter: 'xbrz', scale: 0, crt: false, layout: 'auto' });

/**
 * Whether the screen uses the widescreen layout (a wider logical screen filling the window; docs/WEB.md): by
 * default in Filtered and Enhanced, never by default in Original (which stays the exact 320×200 screen).
 */
export function isWide(s) {
  return s.layout === 'wide' || (s.layout !== 'classic' && s.mode !== 'original');
}
const MODE_LABELS = { original: 'Original', filtered: 'Filtered', enhanced: 'Enhanced (HD)' };

// ---- render-mode registry ----
const registry = new Map();
const listeners = new Set();

/** Registers (or replaces) a render mode plug-in; see the interface above. */
export function registerRenderMode(name, impl) {
  if (!name || name === 'original') throw new Error('invalid render mode name');
  registry.set(name, impl);
  for (const fn of listeners) fn(name);
}
export const getRenderMode = name => registry.get(name) ?? null;
export const onRenderModesChanged = fn => { listeners.add(fn); return () => listeners.delete(fn); };
/** Whether `name` can be selected now ('original' always can). */
export function isModeAvailable(name) {
  if (name === 'original') return true;
  const m = registry.get(name);
  try { return !!m && m.isAvailable() !== false; } catch { return false; }
}

// ---- settings model (pure) ----
export function normalize(s = {}) {
  const pick = (v, all, d) => all.includes(v) ? v : d;
  const scale = Number(s.scale);
  return {
    mode: pick(s.mode, MODES, DEFAULTS.mode),
    scaling: pick(s.scaling === 'smooth' ? 'fit' : s.scaling, SCALINGS, DEFAULTS.scaling),
    filter: pick(s.filter, FILTER_IDS, DEFAULTS.filter),
    scale: Number.isInteger(scale) && scale >= 2 && scale <= 6 ? scale : 0,
    crt: s.crt === true || s.crt === 1 || s.crt === '1' || s.crt === 'true',
    layout: pick(s.layout, LAYOUTS, DEFAULTS.layout),
  };
}

/** URL parameters → partial settings (only the keys present). */
export function fromParams(params) {
  const o = {};
  const get = k => params?.get?.(k);
  if (get('display') != null) o.mode = get('display');
  if (get('scaling') != null) o.scaling = get('scaling');
  if (get('filter') != null) o.filter = get('filter');
  if (get('filterScale') != null) o.scale = get('filterScale');
  if (get('crt') != null) o.crt = get('crt');
  if (get('layout') != null) o.layout = get('layout');
  // ?filter=… alone implies the filtered mode
  if (o.filter != null && o.mode == null) o.mode = 'filtered';
  return o;
}

/** { stored, effective, overridden } from storage + URL. */
export function loadSettings(storage, params) {
  let stored = {};
  try { stored = JSON.parse(storage?.getItem(STORAGE_KEY) ?? '{}') ?? {}; } catch { stored = {}; }
  stored = normalize(stored);
  const url = fromParams(params);
  const effective = normalize({ ...stored, ...url });
  return { stored, effective, overridden: new Set(Object.keys(url)) };
}

export function saveSettings(storage, settings) {
  try { storage?.setItem(STORAGE_KEY, JSON.stringify(normalize(settings))); } catch { /* private mode / quota */ }
}

/**
 * Applies settings to the renderer: scaling policy and the active render mode, switching plug-ins in order and
 * falling back to Original when a mode is unavailable or fails. `renderer` needs options.scaling,
 * setLayer(impl|null) and relayout(); `env` is passed to activate().
 */
export class DisplayController {
  constructor({ renderer, storage, params, env = {}, onFallback = () => {}, onChange = () => {} }) {
    Object.assign(this, { renderer, storage, env, onFallback, onChange });
    const l = loadSettings(storage, params);
    this.stored = l.stored;
    this.settings = l.effective;
    this.overridden = l.overridden;
    this.activeName = 'original';
    this.active = null;
    this.status = '';
    this.queue = Promise.resolve();
    renderer.options.scaling = this.settings.scaling;
  }

  /** Applies the current settings (e.g. at start-up). */
  start() { return this.enqueue(); }

  /** Changes some settings (from the dialog): applied, and persisted. */
  update(patch) {
    this.stored = normalize({ ...this.stored, ...patch });
    this.settings = normalize({ ...this.settings, ...patch });
    saveSettings(this.storage, this.stored);
    return this.enqueue();
  }

  /** Re-applies after a plug-in was registered (e.g. Enhanced loaded after start-up). */
  refresh() { return this.enqueue(); }

  enqueue() {
    this.queue = this.queue.then(() => this.apply(this.settings)).catch(e => console.warn('display settings', e));
    return this.queue;
  }

  async apply(s) {
    this.renderer.options.scaling = s.scaling;
    let want = s.mode;
    if (want !== 'original' && !isModeAvailable(want)) {
      // Unavailable at start-up (no WebGL2, Enhanced not loaded yet) → Original; selecting it again retries.
      if (registry.has(want) || want === 'filtered') this.fail(`${MODE_LABELS[want] ?? want} is not available in this browser`);
      else this.status = `${MODE_LABELS[want] ?? want} is not available`;
      want = 'original';
    }
    if (want !== this.activeName) {
      this.deactivate();
      if (want !== 'original') {
        const impl = registry.get(want);
        try {
          this.activating = impl;
          await impl.activate({ ...this.env, settings: s, fail: reason => this.lost(impl, reason) });
          if (this.activating !== impl) return;
          this.active = impl; this.activeName = want; this.status = '';
          this.renderer.setLayer(impl, want);
        } catch (e) {
          try { impl.deactivate(); } catch { /* ignore */ }
          this.fail(`${MODE_LABELS[want] ?? want} failed: ${e?.message ?? e}`);
        } finally { this.activating = null; }
      } else if (s.mode === 'original') this.status = '';
    } else if (this.active?.configure) {
      try { await this.active.configure(s); } catch (e) { this.deactivate(); this.fail(`${MODE_LABELS[this.activeName] ?? ''} failed: ${e?.message ?? e}`); }
    }
    this.renderer.relayout();
    this.onChange(this);
  }

  deactivate() {
    if (!this.active) return;
    const impl = this.active;
    this.active = null; this.activeName = 'original';
    this.renderer.setLayer(null, 'original');
    try { impl.deactivate(); } catch (e) { console.warn('deactivate', e); }
  }

  /** A plug-in reports it can no longer draw (e.g. lost WebGL context). */
  lost(impl, reason) {
    if (this.active !== impl) return;
    this.deactivate();
    this.fail(reason);
    this.renderer.relayout();
    this.onChange(this);
  }

  fail(reason) {
    this.status = `${reason} — showing the original graphics.`;
    this.onFallback(this.status);
  }
}

// ---- dialog (DOM) ----
const el = (tag, props = {}, ...children) => {
  const e = Object.assign(document.createElement(tag), props);
  e.append(...children);
  return e;
};

/** The ⚙ dialog: display mode, scaling, filter (+ xBRZ factor, CRT overlay). */
export class SettingsDialog {
  constructor(root, controller, { filters, scales }) {
    this.root = root; this.controller = controller;
    root.dataset.noGameKeys = '1';
    const radios = (name, options) => {
      const box = el('div', { className: 'choices', role: 'radiogroup' });
      for (const [value, label] of options) {
        const input = el('input', { type: 'radio', name, value });
        box.append(el('label', { className: 'opt' }, input, el('span', { textContent: label })));
      }
      return box;
    };
    this.mode = radios('display-mode', MODES.map(m => [m, MODE_LABELS[m]]));
    this.scaling = radios('display-scaling', [['auto', 'Auto'], ['fit', 'Fit window'], ['integer', 'Integer']]);
    this.layout = radios('display-layout', [['classic', 'Classic 320×200'], ['wide', 'Widescreen']]);
    this.filter = el('select', { id: 'settings-filter' });
    for (const f of filters) this.filter.append(new Option(f.label, f.id));
    this.scale = el('select', { id: 'settings-scale' });
    this.scale.append(new Option('Auto (window size)', '0'));
    for (const n of scales) this.scale.append(new Option(`${n}×`, String(n)));
    this.crt = el('input', { type: 'checkbox', id: 'settings-crt' });
    this.status = el('p', { className: 'status', role: 'status' });
    this.filters = filters;
    const close = el('button', { type: 'button', textContent: 'Close', className: 'close' });
    this.filterRows = el('div', { className: 'filter-rows' },
      el('label', { className: 'row' }, el('span', { textContent: 'Filter' }), this.filter),
      this.scaleRow = el('label', { className: 'row' }, el('span', { textContent: 'xBRZ scale' }), this.scale),
      this.crtRow = el('label', { className: 'row check' }, this.crt, el('span', { textContent: 'CRT scanlines on top' })));
    root.replaceChildren(el('div', { className: 'dialog' },
      el('h2', { textContent: 'Display' }),
      el('fieldset', {}, el('legend', { textContent: 'Graphics' }), this.mode),
      this.filterRows,
      el('fieldset', {}, el('legend', { textContent: 'Layout' }), this.layout),
      el('fieldset', {}, el('legend', { textContent: 'Scaling' }), this.scaling),
      this.status,
      el('div', { className: 'buttons' }, close)));
    root.addEventListener('change', e => this.onInput(e));
    close.addEventListener('click', () => this.close());
    root.addEventListener('pointerdown', e => { if (e.target === root) this.close(); });
    root.addEventListener('keydown', e => { if (e.key === 'Escape') { e.preventDefault(); this.close(); } });
    onRenderModesChanged(() => this.sync());
  }

  get isOpen() { return !this.root.hidden; }
  toggle() { return this.isOpen ? this.close() : this.open(); }
  open() { this.root.hidden = false; this.sync(); this.root.querySelector('input:checked')?.focus(); }
  close() { this.root.hidden = true; document.querySelector('#screen')?.focus(); }

  onInput(e) {
    const t = e.target;
    if (t.name === 'display-mode') this.controller.update({ mode: t.value });
    else if (t.name === 'display-scaling') this.controller.update({ scaling: t.value });
    else if (t.name === 'display-layout') this.controller.update({ layout: t.value });
    else if (t === this.filter) this.controller.update({ filter: t.value, mode: 'filtered' });
    else if (t === this.scale) this.controller.update({ scale: Number(t.value) });
    else if (t === this.crt) this.controller.update({ crt: t.checked });
    else return;
    this.sync();
  }

  /** Reflects the controller state (selected values, availability, status). */
  sync() {
    const c = this.controller, s = c.settings;
    const filtered = isModeAvailable('filtered'), enhanced = isModeAvailable('enhanced');
    const selected = isModeAvailable(s.mode) ? s.mode : c.activeName;
    const webglHint = 'WebGL2 is unavailable. Enable graphics acceleration and restart your browser, or try another browser.';
    const hdHint = !getRenderMode('enhanced') ? 'The HD renderer has not loaded. Try reloading the page.'
      : typeof DecompressionStream !== 'function' ? 'Enhanced needs DecompressionStream. Update your browser.' : webglHint;
    for (const r of this.mode.querySelectorAll('input')) {
      const ok = isModeAvailable(r.value);
      r.disabled = !ok;
      r.checked = r.value === selected;
      r.closest('label').title = ok ? '' : r.value === 'enhanced' ? hdHint : webglHint;
    }
    for (const r of this.scaling.querySelectorAll('input')) r.checked = r.value === s.scaling;
    const wide = isWide(s);
    for (const r of this.layout.querySelectorAll('input')) r.checked = (r.value === 'wide') === wide;
    this.filter.value = s.filter;
    this.scale.value = String(s.scale);
    this.crt.checked = s.crt;
    const info = this.filters.find(f => f.id === s.filter);
    this.filterRows.hidden = selected !== 'filtered';
    this.filter.disabled = !filtered;
    this.scaleRow.hidden = !info?.scalable;
    this.crtRow.hidden = !info?.crt;
    this.status.textContent = !filtered ? webglHint : !enhanced ? hdHint : c.status;
  }
}
