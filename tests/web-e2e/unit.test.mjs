// Unit tests for the pure client modules (no browser): node --test
import test from 'node:test';
import assert from 'node:assert/strict';
import { JitterBuffer } from '../../src/Colonization.Web/wwwroot/js/audio-worklet.js';
import { TouchGestureRecognizer, slopFor } from '../../src/Colonization.Web/wwwroot/js/gestures.js';
import {
  STORAGE_KEY, DEFAULTS, normalize, fromParams, loadSettings, saveSettings, DisplayController, registerRenderMode, isWide,
} from '../../src/Colonization.Web/wwwroot/js/settings.js';
import { buildPasses, passSizes, parseParameters } from '../../src/Colonization.Web/wwwroot/js/filters/presets.js';
import { wideWidth, screenMessage } from '../../src/Colonization.Web/wwwroot/js/protocol.js';

const RATE = 48000, QUANTUM = 128;

/** Feeds `seconds` of a sine at a producer clock `skew` times faster than the consumer; returns the buffer. */
function run(skew, seconds) {
  const b = new JitterBuffer(RATE);
  const packet = Math.round(RATE * 0.04 * skew);
  let produced = 0, consumed = 0, phase = 0;
  const outL = new Float32Array(QUANTUM), outR = new Float32Array(QUANTUM);
  for (let t = 0; t < seconds * RATE; t += QUANTUM) {
    while (produced * 0.04 * RATE / packet <= consumed + RATE * 0.04) {
      const l = new Float32Array(packet);
      for (let i = 0; i < packet; i++) l[i] = Math.sin(phase += 0.05);
      b.push(l, l.slice());
      produced += packet;
    }
    b.pull(outL, outR);
    consumed += QUANTUM;
  }
  return b;
}

for (const skew of [1.003, 0.997]) {
  test(`clock drift ${skew} is absorbed without drops or underruns`, () => {
    const b = run(skew, 600);
    assert.equal(b.stats.dropped, 0);
    assert.equal(b.stats.underruns, 0);
    assert.ok(Math.abs(b.size - b.target) < b.target * 0.5, `buffered ${b.size} vs target ${b.target}`);
  });
}

test('an underrun fades out instead of cutting to silence', () => {
  const b = new JitterBuffer(RATE, { targetMs: 10 });
  b.push(new Float32Array(600).fill(1), new Float32Array(600).fill(1));
  const l = new Float32Array(QUANTUM), r = new Float32Array(QUANTUM);
  while (b.pull(l, r));
  assert.equal(b.stats.underruns, 1);
  const last = l.findLastIndex(v => v !== 0);
  assert.ok(last >= 0 && l[last] < 0.2, `tail ${l[last]}`);
});

test('the latency target grown by underruns shrinks back after a quiet period', () => {
  const b = new JitterBuffer(RATE, { shrinkAfterS: 1 });
  const base = b.target;
  b.target += 2 * b.grow;
  const l = new Float32Array(QUANTUM), r = new Float32Array(QUANTUM), packet = new Float32Array(RATE * 0.04);
  for (let i = 0; i < 6 * RATE / QUANTUM; i++) {
    if (b.size < b.target + QUANTUM * 2) b.push(packet, packet);
    b.pull(l, r);
  }
  assert.equal(b.target, base);
});

test('finger jitter of a few CSS px stays a tap on a small phone canvas', () => {
  const g = new TouchGestureRecognizer({ slop: slopFor(320 / 390) });
  g.update(0, [{ id: 1, x: 100, y: 100 }]);
  assert.deepEqual(g.update(0.05, [{ id: 1, x: 106, y: 104 }]), []);
  const ev = g.update(0.1, []);
  assert.deepEqual(ev.map(e => e.type + (e.pressed ?? '')), ['move', 'buttontrue', 'buttonfalse']);
});

import { solveLayout, TARGET } from '../../src/Colonization.Web/wwwroot/js/layout.js';

const overlaps = (a, b) => a.x < b.x + b.width && b.x < a.x + a.width && a.y < b.y + b.height && b.y < a.y + a.height;
for (const [w, h] of [[390, 844], [844, 390], [412, 915], [915, 412], [820, 1180], [1180, 820], [320, 568], [568, 320]]) {
  for (const buttons of [3, 6, 9]) {
    test(`choice panel ${w}x${h} with ${buttons} buttons: same game rect, room for rows, no overlap`, () => {
      const base = solveLayout({ width: w, height: h, buttons, tools: 5 });
      const c = solveLayout({ width: w, height: h, buttons, tools: 5, choices: true });
      assert.deepEqual(c.game, base.game);
      assert.equal(c.mode, base.mode);
      assert.ok(c.choices.width >= 3 * TARGET && c.choices.height >= 3 * TARGET, JSON.stringify(c.choices));
      assert.ok(!overlaps(c.choices, c.game));
      for (const z of c.zones) if (z.count) assert.ok(!overlaps(c.choices, z), `${JSON.stringify(z)} ${JSON.stringify(c.choices)}`);
      assert.ok(c.choices.x >= 0 && c.choices.y >= 0 && c.choices.x + c.choices.width <= w && c.choices.y + c.choices.height <= h);
      assert.equal(base.choices, null);
    });
  }
}

// ---- display settings (settings.js) and filter presets (filters/presets.js) ----
class MemoryStorage {
  constructor(init = {}) { this.map = new Map(Object.entries(init)); }
  getItem(k) { return this.map.has(k) ? this.map.get(k) : null; }
  setItem(k, v) { this.map.set(k, String(v)); }
}
const qs = s => new URLSearchParams(s);

test('display settings: defaults to Original, junk normalized, legacy smooth scaling → fit', () => {
  assert.deepEqual(loadSettings(new MemoryStorage(), qs('')).effective, DEFAULTS);
  assert.deepEqual(loadSettings(new MemoryStorage({ [STORAGE_KEY]: '{not json' }), qs('')).effective, DEFAULTS);
  assert.deepEqual(normalize({ mode: 'x', scaling: 'smooth', filter: 'y', scale: 9, crt: '1' }),
    { mode: 'original', scaling: 'fit', filter: 'xbrz', scale: 0, crt: true, layout: 'auto' });
  assert.equal(normalize({ scale: '4' }).scale, 4);
});

test('display settings: persisted, URL parameters override for the page load only', () => {
  const storage = new MemoryStorage();
  saveSettings(storage, { mode: 'filtered', scaling: 'integer', filter: 'scalefx', scale: 3, crt: true });
  const l = loadSettings(storage, qs('scaling=fit&filter=crt'));
  assert.deepEqual(l.stored, { mode: 'filtered', scaling: 'integer', filter: 'scalefx', scale: 3, crt: true, layout: 'auto' });
  assert.deepEqual(l.effective, { mode: 'filtered', scaling: 'fit', filter: 'crt', scale: 3, crt: true, layout: 'auto' });
  assert.deepEqual([...l.overridden].sort(), ['filter', 'mode', 'scaling']);
  assert.deepEqual(fromParams(qs('filter=xbrz')), { filter: 'xbrz', mode: 'filtered' }); // ?filter implies Filtered
  assert.equal(loadSettings(storage, qs('display=original&filter=xbrz')).effective.mode, 'original');
});

test('widescreen layout: automatic in Filtered/Enhanced, never by default in Original; explicit choice wins', () => {
  assert.equal(isWide(normalize({ mode: 'original' })), false);
  assert.equal(isWide(normalize({ mode: 'filtered' })), true);
  assert.equal(isWide(normalize({ mode: 'enhanced' })), true);
  assert.equal(isWide(normalize({ mode: 'enhanced', layout: 'classic' })), false);
  assert.equal(isWide(normalize({ mode: 'original', layout: 'wide' })), true);
  assert.equal(loadSettings(new MemoryStorage(), qs('layout=wide')).effective.layout, 'wide');
});

test('widescreen width follows the game area aspect within 320–480; the screen message carries it', () => {
  assert.equal(wideWidth(1920, 960), 400);
  assert.equal(wideWidth(2560, 1300), 394);
  assert.equal(wideWidth(1366, 650), 420);
  assert.equal(wideWidth(3440, 1000), 480);
  assert.equal(wideWidth(800, 1200), 320); // portrait keeps the classic width
  assert.equal(wideWidth(1600, 960, 240), 400); // 4:3 display aspect
  const v = new DataView(screenMessage(432));
  assert.deepEqual([v.getUint8(0), v.getUint16(1, true)], [0x1a, 432]);
});

test('touch layout: the widescreen game takes the width the columns would otherwise get', () => {
  const classic = solveLayout({ width: 844, height: 390, buttons: 4, tools: 5 });
  const wide = solveLayout({ width: 844, height: 390, buttons: 4, tools: 5, maxGameWidth: 480 });
  assert.ok(wide.game.width >= classic.game.width);
  assert.ok(Math.abs(wide.scale - classic.scale) < 1e-9);
});

function fakeRenderer() {
  return { options: {}, layers: [], relayouts: 0, setLayer(impl, name) { this.layers.push(name); }, relayout() { this.relayouts++; } };
}
function fakeMode({ available = true, failActivate = false } = {}) {
  const calls = [];
  return {
    calls, isAvailable: () => available,
    async activate(env) { calls.push(['activate', env.settings.filter]); if (failActivate) throw new Error('boom'); },
    deactivate() { calls.push(['deactivate']); },
    configure(s) { calls.push(['configure', s.filter]); },
    layout() {},
  };
}

test('display controller: switches modes, configures the active one, persists, applies scaling', async () => {
  const mode = fakeMode();
  registerRenderMode('enhanced', mode);
  const storage = new MemoryStorage(), renderer = fakeRenderer();
  const c = new DisplayController({ renderer, storage, params: qs('') });
  await c.start();
  assert.equal(c.activeName, 'original');
  assert.equal(renderer.options.scaling, 'auto');
  await c.update({ mode: 'enhanced', filter: 'crt', scaling: 'integer' });
  assert.equal(c.activeName, 'enhanced');
  assert.deepEqual(renderer.layers, ['enhanced']);
  assert.equal(renderer.options.scaling, 'integer');
  await c.update({ filter: 'scalefx' });
  await c.update({ mode: 'original' });
  assert.deepEqual(mode.calls, [['activate', 'crt'], ['configure', 'scalefx'], ['deactivate']]);
  assert.deepEqual(renderer.layers, ['enhanced', 'original']);
  assert.equal(JSON.parse(storage.getItem(STORAGE_KEY)).scaling, 'integer');
  assert.ok(renderer.relayouts >= 4);
});

test('display controller: unavailable or failing modes fall back to Original with a message', async () => {
  registerRenderMode('enhanced', fakeMode({ available: false }));
  const failing = fakeMode({ failActivate: true });
  registerRenderMode('filtered', failing);
  const messages = [];
  const c = new DisplayController({ renderer: fakeRenderer(), storage: new MemoryStorage(), params: qs('display=enhanced'), onFallback: m => messages.push(m) });
  await c.start();
  assert.equal(c.activeName, 'original');
  await c.update({ mode: 'filtered' });
  assert.equal(c.activeName, 'original');
  assert.deepEqual(failing.calls, [['activate', 'xbrz'], ['deactivate']]);
  assert.equal(messages.length, 2);
  assert.match(c.status, /failed: boom/);
  // a plug-in that loses its context mid-game
  const lossy = fakeMode();
  registerRenderMode('enhanced', lossy);
  await c.update({ mode: 'enhanced' });
  c.lost(lossy, 'context lost');
  assert.equal(c.activeName, 'original');
  assert.match(messages.at(-1), /context lost/);
});

test('filter presets: pass chains end at the viewport; CRT overlay; sizes; parameters', () => {
  assert.deepEqual(buildPasses({ filter: 'xbrz', scale: 3 }).map(p => [p.shader, p.scale]), [['xbrz-freescale', 3], ['stock', 'viewport']]);
  assert.deepEqual(buildPasses({ filter: 'xbrz' }).map(p => p.scale), ['viewport']);
  assert.deepEqual(buildPasses({ filter: 'scalefx', crt: true }).map(p => p.shader),
    ['scalefx-pass0', 'scalefx-pass1', 'scalefx-pass2', 'scalefx-pass3', 'scalefx-pass4', 'crt-overlay']);
  assert.deepEqual(buildPasses({ filter: 'smooth' }).map(p => [p.shader, p.linear]), [['stock', true]]);
  assert.equal(buildPasses({ filter: 'nope' }), null);
  const scalefx = buildPasses({ filter: 'scalefx' });
  assert.deepEqual(passSizes(scalefx, 320, 200, 1920, 1080).map(s => `${s.width}x${s.height}`),
    ['320x200', '320x200', '320x200', '320x200', '960x600', '1920x1080']);
  assert.deepEqual(parseParameters('#pragma parameter hardScan "Scanline" -8.0 -20.0 0.0 1.0\n#pragma parameter maskDark "Dark" 0.5 0 2 0.1'),
    { hardScan: -8, maskDark: 0.5 });
});

import { computeViewport } from '../../src/Colonization.Web/wwwroot/js/viewport.js';
test('widescreen fill: Auto fills the window exactly, explicit Integer still applies', () => {
  for (const [w, h] of [[2560, 1300], [1366, 650], [3840, 2160]]) {
    const gw = wideWidth(w, h);
    const v = computeViewport(w, h, { fill: true }, gw, 200);
    assert.deepEqual(v.dest, { x: 0, y: 0, width: w, height: h });
    assert.equal(computeViewport(w, h, { fill: true, scaling: 'integer' }, gw, 200).mode, 'integer');
  }
  assert.notDeepEqual(computeViewport(2560, 1300, {}, wideWidth(2560, 1300), 200).dest, { x: 0, y: 0, width: 2560, height: 1300 });
});
