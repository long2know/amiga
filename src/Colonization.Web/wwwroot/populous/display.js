import { FilterMode, FILTERS, XBRZ_SCALES } from '../js/filters/index.js';
import { DisplayController, registerRenderMode } from '../js/settings.js';
import { computeViewport } from '../js/viewport.js';

const $ = id => document.getElementById(id);
const storageKey = 'populous.display';

// Keep the RGBA canvases live underneath a single, movable WebGL layer. A paused
// game can then change filter, lose its context or resize without another tick.
class Renderer {
  constructor() {
    this.options = {};
    this.frames = new Map();
    this.mode = 'original';
    this.surfaces = [...document.querySelectorAll('.stage > canvas')];
    const resize = () => this.relayout();
    const observer = new ResizeObserver(resize);
    for (const canvas of this.surfaces) observer.observe(canvas.parentElement);
    window.addEventListener('resize', resize);
    window.visualViewport?.addEventListener('resize', resize);
    document.addEventListener('fullscreenchange', resize);
  }

  setLayer(layer, mode) {
    this.layer = layer;
    this.mode = mode;
  }

  draw(canvas, bytes, scale = 1) {
    const width = 320 * scale, height = 200 * scale;
    const rgba = new Uint8ClampedArray(bytes);
    const first = !this.frames.has(canvas);
    const resize = canvas.width !== width || canvas.height !== height;
    if (resize) { canvas.width = width; canvas.height = height; }
    canvas.getContext('2d').putImageData(new ImageData(rgba, width, height), 0, 0);
    canvas.hidden = false;
    const frame = { rgba, width, height, dirty: { x0: 0, y0: 0, x1: width, y1: height } };
    this.frames.set(canvas, frame);
    if (first || resize || this.current !== canvas) this.relayout();
    else if (this.layer?.canvas && width === 320) this.layer.draw(frame);
  }

  relayout() {
    this.current = $('result').open ? $('result').querySelector('canvas') : $('game').hidden ? $('title') : $('screen');
    const activeFrame = this.frames.get(this.current);
    const dpr = window.devicePixelRatio || 1;
    for (const canvas of this.surfaces) {
      const r = canvas.parentElement.getBoundingClientRect();
      if (!r.width || !r.height) continue;
      const view = computeViewport(r.width * dpr, r.height * dpr, {
        scaling: this.options.scaling, minIntegerFill: dpr >= 2 ? .97 : .85
      });
      const { x, y, width, height } = view.dest;
      const box = {
        left: (Math.round(r.left * dpr) + x) / dpr - r.left,
        top: (Math.round(r.top * dpr) + y) / dpr - r.top,
        width: width / dpr, height: height / dpr
      };
      for (const [key, value] of Object.entries(box)) canvas.style[key] = `${value}px`;
      canvas.style.imageRendering = width < canvas.width ? 'auto' : 'pixelated';
      canvas.dataset.renderMode = this.mode === 'enhanced' && canvas.width === 320 ? 'original' : this.mode;
      const overlay = this.layer?.canvas;
      if (!overlay || canvas !== this.current) continue;
      // While leaving sprite mode the server can still have a 3× frame in flight.
      overlay.style.visibility = 'hidden';
      if (activeFrame?.width !== 320) continue;
      if (overlay.previousElementSibling !== canvas) canvas.after(overlay);
      this.layer.layout(view, box);
      this.layer.draw(activeFrame);
      overlay.style.visibility = 'visible';
    }
  }
}

export function createDisplay(setFrameScale) {
  const filtered = new FilterMode();
  registerRenderMode('filtered', filtered);
  registerRenderMode('enhanced', {
    isAvailable: () => true,
    activate: () => setFrameScale(3),
    deactivate: () => setFrameScale(1)
  });
  const dialog = $('settings'), filter = $('settings-filter'), scale = $('settings-scale'), crt = $('settings-crt');
  for (const f of FILTERS) filter.add(new Option(f.label, f.id));
  for (const n of XBRZ_SCALES) scale.add(new Option(`${n}×`, n));
  const display = new DisplayController({
    renderer: new Renderer(),
    storage: {
      getItem: () => localStorage.getItem(storageKey),
      setItem: (_, json) => localStorage.setItem(storageKey, json)
    },
    params: new URLSearchParams(location.search),
    env: { screen: $('screen') },
    onChange: sync
  });

  function sync() {
    const s = display.settings;
    const available = filtered.isAvailable();
    const mode = display.activeName;
    for (const input of dialog.querySelectorAll('[name=display-mode]')) {
      input.checked = input.value === mode;
      input.disabled = input.value === 'filtered' && !available;
    }
    for (const input of dialog.querySelectorAll('[name=display-scaling]')) input.checked = input.value === s.scaling;
    filter.value = s.filter;
    scale.value = s.scale;
    crt.checked = s.crt;
    const info = FILTERS.find(f => f.id === s.filter);
    $('filter-settings').hidden = mode !== 'filtered';
    scale.parentElement.hidden = !info.scalable;
    crt.parentElement.hidden = !info.crt;
    $('sprite-info').hidden = mode !== 'enhanced';
    const warning = s.mode === mode ? '' : display.status;
    $('display-alert').hidden = !warning;
    $('display-alert').textContent = warning;
    dialog.querySelector('.status').textContent = available ? warning : 'WebGL2 is unavailable. Original and 3× sprites still work.';
  }
  dialog.onchange = ({ target }) => {
    if (target.name === 'display-mode') display.update({ mode: target.value });
    else if (target.name === 'display-scaling') display.update({ scaling: target.value });
    else if (target === filter) display.update({ mode: 'filtered', filter: filter.value });
    else if (target === scale) display.update({ scale: +scale.value });
    else if (target === crt) display.update({ crt: crt.checked });
  };
  $('btn-settings').onclick = () => { sync(); dialog.showModal(); };
  $('settings-close').onclick = () => dialog.close();
  dialog.onclose = () => { if (!$('game').hidden) $('screen').focus(); };
  display.start();
  return display;
}
