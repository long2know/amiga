// Headless-browser test of the display settings and WebGL2 filters (docs/ENHANCED.md, section A). Start the server
// as for e2e.mjs, then: node filters.mjs
// Env: BASE, CHROME, OUT (as e2e.mjs); SAVE = a save game with a colony (default: none → map/colony shots are
// skipped). One is made by: PLAYTEST_TURNS=6 PLAYTEST_SAVE=$PWD/colony.sav dotnet test tests/Colonization.Game.Tests
//   --filter FullyQualifiedName~PlaytestLongGame   (Quebec, game pixel 41,96 on the map)
// Checks: Original stays pixel-identical (also after a Filtered → Original round trip), each filter compiles and
// draws, settings persist, fallback without WebGL2; screenshots of each filter on the map and the colony screen
// at desktop and phone sizes; ms per frame of each filter on a 3840×2160 canvas.
import { chromium } from 'playwright-core';
import { existsSync, mkdirSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';

const BASE = process.env.BASE ?? 'http://127.0.0.1:5080';
const OUT = resolve(process.env.OUT ?? '../../artifacts/web-screenshots/filters');
const CHROME = process.env.CHROME ?? ['/usr/local/bin/google-chrome', '/usr/bin/google-chrome', '/usr/bin/chromium'].find(existsSync);
const SAVE = process.env.SAVE && existsSync(process.env.SAVE) ? readFileSync(process.env.SAVE) : null;
mkdirSync(OUT, { recursive: true });

let failures = 0;
const check = (ok, what, detail = '') => { console.log(`${ok ? 'PASS' : 'FAIL'} ${what}${detail ? ' — ' + detail : ''}`); if (!ok) failures++; };
const sleep = ms => new Promise(r => setTimeout(r, ms));

// SwiftShader gives headless Chrome WebGL2 without a GPU.
const browser = await chromium.launch({
  executablePath: CHROME, headless: true,
  args: ['--no-sandbox', '--autoplay-policy=no-user-gesture-required', '--enable-unsafe-swiftshader', '--use-angle=swiftshader'],
});

const FILTERS = [
  ['xbrz', { filter: 'xbrz', scale: 0, crt: false }],
  ['xbrz2', { filter: 'xbrz', scale: 2, crt: false }],
  ['scalefx', { filter: 'scalefx', scale: 0, crt: false }],
  ['omniscale', { filter: 'omniscale', scale: 0, crt: false }],
  ['crt', { filter: 'crt', scale: 0, crt: false }],
  ['smooth', { filter: 'smooth', scale: 0, crt: false }],
  ['xbrz+crt', { filter: 'xbrz', scale: 0, crt: true }],
];
// Missing optional modules (the Enhanced renderer while it is not deployed) are not errors here.
const ignorable = e => /Failed to load resource.*404/.test(e);

async function open(contextOptions, query = '', b = browser) {
  const ctx = await b.newContext(contextOptions);
  const page = await ctx.newPage();
  const errors = [];
  page.on('pageerror', e => errors.push(String(e)));
  page.on('console', m => { if (m.type() === 'error' && !ignorable(m.text())) errors.push(m.text()); });
  await page.goto(`${BASE}/${query}`);
  await page.waitForFunction(() => window.colz?.stats.frames > 0, null, { timeout: 15000 });
  await sleep(400);
  return { ctx, page, errors };
}

/** Distinct colours in a sample of the filter canvas (rendered and read in the same task; 1 = blank). */
const filterColours = page => page.evaluate(() => {
  const f = colz.filterMode;
  if (!f.canvas) return 0;
  f.render();
  const c = document.createElement('canvas');
  c.width = 64; c.height = 40;
  const x = c.getContext('2d');
  x.drawImage(f.canvas, 0, 0, 64, 40);
  const d = new Uint32Array(x.getImageData(0, 0, 64, 40).data.buffer);
  return new Set(d).size;
});

const setDisplay = (page, patch) => page.evaluate(async p => { await colz.display.update(p); await new Promise(r => setTimeout(r, 300)); }, patch);

/** Every game pixel shown by the 2D canvas equals the renderer's RGBA frame (integer scaling, nearest). */
const originalMismatches = page => page.evaluate(() => {
  const c = document.querySelector('#screen'), v = colz.viewport, f = colz.renderer.rgba;
  if (v.mode !== 'integer') return `scaling mode ${v.mode}`;
  const img = c.getContext('2d').getImageData(0, 0, c.width, c.height).data;
  const sx = v.dest.width / 320, sy = v.dest.height / 200, bad = [];
  for (let y = 0; y < 200; y++)
    for (let x = 0; x < 320; x++) {
      const o = (Math.floor((y + 0.5) * sy) * c.width + Math.floor((x + 0.5) * sx)) * 4;
      const p = f[y * 320 + x];
      if (img[o] !== (p & 255) || img[o + 1] !== ((p >> 8) & 255) || img[o + 2] !== ((p >> 16) & 255)) bad.push(`${x},${y}`);
    }
  return bad.length ? `${bad.length} px differ (${bad.slice(0, 3).join(' ')})` : '';
});

// ---------- Original is the default and pixel-identical; filters switch and persist ----------
{
  const { ctx, page, errors } = await open({ viewport: { width: 1280, height: 800 } }, '?scaling=integer');
  const st = await page.evaluate(() => ({ mode: colz.display.activeName, layers: document.querySelectorAll('.render-layer').length, ds: document.querySelector('#screen').dataset.renderMode }));
  check(st.mode === 'original' && st.layers === 0 && st.ds !== 'filtered', 'default display mode is Original (no overlay canvas)', JSON.stringify(st));
  let m = await originalMismatches(page);
  check(m === '', 'original: canvas pixels equal the frame (integer 4×)', m);
  check(await page.evaluate(() => colz.filterMode.isAvailable()), 'WebGL2 available (SwiftShader)');

  for (const [name, opts] of FILTERS) {
    await setDisplay(page, { mode: 'filtered', ...opts });
    const r = await page.evaluate(() => ({ mode: colz.display.activeName, status: colz.display.status, stats: { ...colz.filterMode.stats }, layer: !!document.querySelector('.render-layer[data-layer=filtered]') }));
    check(r.mode === 'filtered' && r.layer && r.stats.frames > 0 && !r.status, `filter ${name} compiles and draws`, `${r.stats.filter} ${r.status}`);
  }
  await setDisplay(page, { mode: 'original' });
  await sleep(300);
  m = await originalMismatches(page);
  const layers = await page.evaluate(() => document.querySelectorAll('.render-layer').length);
  check(m === '' && layers === 0, 'original: pixel-identical again after Filtered → Original', m || `${layers} layers`);
  // Activating again (new WebGL context) still draws the current, unchanged frame.
  await setDisplay(page, { mode: 'filtered', filter: 'xbrz', scale: 0, crt: false });
  await sleep(500);
  const again = await page.evaluate(() => ({ mode: colz.display.activeName, status: colz.display.status }));
  const colours = await filterColours(page);
  check(again.mode === 'filtered' && colours > 4, 'filtered: re-activation draws the frame', `${JSON.stringify(again)} ${colours} colours`);
  await setDisplay(page, { mode: 'original' });

  // The dialog drives the same settings and they survive a reload; ?display overrides for one load only.
  await page.goto(`${BASE}/`);
  await page.waitForFunction(() => window.colz?.stats.frames > 0, null, { timeout: 15000 });
  await page.click('#btn-settings');
  await page.check('#settings input[value=filtered]', { force: true });
  await page.selectOption('#settings-filter', 'scalefx');
  await page.check('#settings input[value=fit]', { force: true });
  await sleep(600);
  await page.screenshot({ path: `${OUT}/dialog-desktop.png` });
  await page.keyboard.press('Escape');
  await page.reload();
  await page.waitForFunction(() => window.colz?.stats.frames > 0 && colz.display.activeName === 'filtered', null, { timeout: 15000 }).catch(() => {});
  const after = await page.evaluate(() => ({ mode: colz.display.activeName, s: colz.display.settings, scaling: colz.renderer.options.scaling }));
  check(after.mode === 'filtered' && after.s.filter === 'scalefx' && after.scaling === 'fit', 'settings persist across a reload', JSON.stringify(after));
  await page.goto(`${BASE}/?display=original`);
  await page.waitForFunction(() => window.colz?.stats.frames > 0, null, { timeout: 15000 });
  await sleep(300);
  const ov = await page.evaluate(() => ({ mode: colz.display.activeName, stored: JSON.parse(localStorage.getItem('colz.display')).mode }));
  check(ov.mode === 'original' && ov.stored === 'filtered', '?display=original overrides without changing the stored choice', JSON.stringify(ov));
  await page.evaluate(() => localStorage.removeItem('colz.display'));
  check(errors.length === 0, 'settings: no page errors', errors.join('; '));
  await ctx.close();
}

// ---------- no WebGL2 → Original with a message ----------
{
  const b = await chromium.launch({ executablePath: CHROME, headless: true, args: ['--no-sandbox', '--disable-gpu', '--disable-webgl', '--disable-webgl2'] });
  const { ctx, page, errors } = await open({ viewport: { width: 1000, height: 700 } }, '?display=filtered', b);
  await sleep(500);
  const r = await page.evaluate(() => ({ mode: colz.display.activeName, status: colz.display.status, toast: document.querySelector('#toast')?.textContent ?? '' }));
  check(r.mode === 'original' && /not available/.test(r.status) && /not available/.test(r.toast), 'no WebGL2: falls back to Original with a message', JSON.stringify(r));
  await page.click('#btn-settings');
  check(await page.locator('input[name="display-mode"]:checked').inputValue() === 'original'
    && await page.locator('input[name="display-mode"]:disabled').count() === 2
    && (await page.locator('#settings .status').innerText()).includes('WebGL2'),
    'no WebGL2: dialog selects Original and explains why both GPU modes are disabled');
  check(errors.length === 0, 'no WebGL2: no page errors', errors.join('; '));
  await ctx.close();
  await b.close();
}

// ---------- screenshots: every filter on the map and the colony screen, desktop and phones ----------
const phone = { deviceScaleFactor: 3, isMobile: true, hasTouch: true };
const SIZES = [['desktop', { viewport: { width: 1280, height: 800 } }], ['phone-landscape', { ...phone, viewport: { width: 844, height: 390 } }],
  ['phone-portrait', { ...phone, viewport: { width: 390, height: 844 } }]];
if (!SAVE) console.log('SKIP map/colony screenshots (set SAVE to a save game with a colony)');
else for (const [tag, opts] of SIZES) {
  const { ctx, page, errors } = await open(opts);
  const id = await page.evaluate(() => colz.clientId());
  const put = await fetch(`${BASE}/api/saves/Colony00.sav`, { method: 'PUT', headers: { 'X-Colonization-Client': id }, body: SAVE });
  check(put.ok, `${tag}: save uploaded`);
  const session = await page.evaluate(() => colz.session);
  const state = async () => (await (await fetch(`${BASE}/debug/sessions`)).json()).find(s => s.id === session);
  const key = async (k, n = 1) => { for (let i = 0; i < n; i++) { await page.keyboard.press(k); await sleep(150); } await sleep(800); };
  await page.focus('#screen');
  await key('Enter'); // English
  await key('ArrowDown', 3); await key('Enter'); // LOAD Game
  await key('Enter'); await sleep(1500); // slot 1
  await key('Enter'); await sleep(1500); // "Loaded … successfully"
  const onMap = (await state()).contextActions.includes('Orders');
  check(onMap, `${tag}: saved game loaded onto the map`);
  const shots = async screen => {
    for (const [name, o] of FILTERS) {
      await setDisplay(page, { mode: 'filtered', ...o });
      await sleep(200);
      const colours = await filterColours(page);
      if (colours <= 4) check(false, `${tag} ${screen} ${name}: filter canvas drawn`, `${colours} colours`);
      await page.screenshot({ path: `${OUT}/${tag}-${screen}-${name}.png` });
    }
    await setDisplay(page, { mode: 'original' });
    await page.screenshot({ path: `${OUT}/${tag}-${screen}-original.png` });
  };
  await shots('map');
  // Quebec, on the map at game pixel (41, 96)
  const at = await page.evaluate(() => { const r = document.querySelector('#screen').getBoundingClientRect(); return { x: r.left + 41.5 * r.width / 320, y: r.top + 96.5 * r.height / 200 }; });
  await page.mouse.click(at.x, at.y);
  await sleep(2500);
  const inColony = (await state()).contextActions.includes('Exit');
  check(inColony, `${tag}: colony screen opened`);
  if (inColony) await shots('colony');
  await fetch(`${BASE}/api/saves/Colony00.sav`, { method: 'DELETE', headers: { 'X-Colonization-Client': id } });
  check(errors.length === 0, `${tag}: no page errors`, errors.join('; '));
  await ctx.close();
}

// ---------- performance: ms per frame at 3840×2160 ----------
{
  const { ctx, page } = await open({ viewport: { width: 3840, height: 2160 } }, '?scaling=fit');
  const rows = [];
  for (const [name, opts] of FILTERS) {
    await setDisplay(page, { mode: 'filtered', ...opts });
    const ms = await page.evaluate(() => colz.filterMode.benchmark(10));
    rows.push(`${name} ${ms?.toFixed(1)} ms`);
    check(ms != null, `4K benchmark ${name}`, `${ms?.toFixed(1)} ms/frame (SwiftShader, CPU)`);
  }
  const size = await page.evaluate(() => `${colz.filterMode.canvas.width}×${colz.filterMode.canvas.height}`);
  console.log(`4K canvas ${size}: ${rows.join(', ')}`);
  await ctx.close();
}

await browser.close();
console.log(failures ? `${failures} FAILED` : 'ALL PASSED');
process.exit(failures ? 1 : 0);
