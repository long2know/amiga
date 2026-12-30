// Headless-browser test of the Enhanced (HD) display mode (docs/ENHANCED.md, section B). Start the server as for
// e2e.mjs with an HD pack (Colonization__HdPackPath=<pack dir>; e.g. the test pack from
// `Colonization.App --make-test-pack <dir>`), then: node enhanced.mjs
// Env: BASE, CHROME, OUT (as e2e.mjs); SAVE = a save game with a colony (see filters.mjs; map/colony shots skipped
// without one); STEPS = number of scripted menu steps for the bandwidth comparison (default 12).
// Checks: draw lists arrive and replay exactly (client 1× replay hash = server frame hash) across screens; the HD
// canvas is drawn; Enhanced → Original is pixel-identical again; ?hdpack=off and a server without a pack fall back;
// every asset draw hits the pack (/debug/sessions packCoverage; NOPACK=1 skips); screenshots at desktop and phone sizes; bytes per scripted session, Original vs Enhanced.
import { chromium } from 'playwright-core';
import { existsSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';

const BASE = process.env.BASE ?? 'http://127.0.0.1:5080';
const OUT = resolve(process.env.OUT ?? '../../artifacts/web-screenshots/enhanced');
const CHROME = process.env.CHROME ?? ['/usr/local/bin/google-chrome', '/usr/bin/google-chrome', '/usr/bin/chromium'].find(existsSync);
const SAVE = process.env.SAVE && existsSync(process.env.SAVE) ? readFileSync(process.env.SAVE) : null;
const STEPS = Number(process.env.STEPS ?? 12);
const NOPACK = process.env.NOPACK === '1'; // server runs without a pack: skip the pack coverage checks
mkdirSync(OUT, { recursive: true });

let failures = 0;
const check = (ok, what, detail = '') => { console.log(`${ok ? 'PASS' : 'FAIL'} ${what}${detail ? ' — ' + detail : ''}`); if (!ok) failures++; };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const report = {};

const browser = await chromium.launch({
  executablePath: CHROME, headless: true,
  args: ['--no-sandbox', '--autoplay-policy=no-user-gesture-required', '--enable-unsafe-swiftshader', '--use-angle=swiftshader'],
});

async function open(contextOptions, query = '') {
  const ctx = await browser.newContext(contextOptions);
  const page = await ctx.newPage();
  const errors = [];
  page.on('pageerror', e => errors.push(String(e)));
  page.on('console', m => { if (m.type() === 'error') errors.push(m.text()); });
  page.on('response', r => { if (r.status() >= 400) console.log('HTTP', r.status(), r.url()); });
  await page.goto(`${BASE}/${query}`);
  await page.waitForFunction(() => window.colz?.stats.frames > 0 || window.colz?.enhanced?.stats.lists > 0, null, { timeout: 20000 });
  await sleep(500);
  return { ctx, page, errors };
}

const server = async session => (await (await fetch(`${BASE}/debug/sessions`)).json()).find(s => s.id === session);

/** Waits until the client's draw list replays to the server's current frame hash (frames settle). */
async function replayMatches(page, session, timeout = 6000) {
  const end = Date.now() + timeout;
  let last = '';
  for (;;) {
    const s = await server(session);
    const h = await page.evaluate(() => colz.enhanced?.replayHash());
    if (h && h === s.frameHash) return '';
    last = `client ${h} server ${s.frameHash}`;
    if (Date.now() > end) return last;
    await sleep(150);
  }
}

/** Pack coverage of the session's latest draw list (/debug/sessions packCoverage): asset draws must hit the pack. */
async function covered(session, name) {
  const c = (await server(session)).packCoverage;
  if (!c) return check(false, `${name}: pack coverage reported`);
  report.coverage = report.coverage ?? {};
  report.coverage[name] = c;
  check(c.misses === 0 && c.raw === 0, `${name}: pack hits ${c.hits}, misses ${c.misses}, raw ${c.raw}`,
    JSON.stringify({ missed: c.missed, rawImages: c.rawImages }));
}

/** Distinct colours in a sample of the HD canvas (1 = blank). */
const hdColours = page => page.evaluate(() => {
  const src = document.querySelector('.render-layer[data-layer=enhanced]');
  if (!src) return 0;
  const c = document.createElement('canvas');
  c.width = 128; c.height = 80;
  const x = c.getContext('2d');
  x.drawImage(src, 0, 0, 128, 80);
  return new Set(new Uint32Array(x.getImageData(0, 0, 128, 80).data.buffer)).size;
});

const key = async (page, k, n = 1) => { for (let i = 0; i < n; i++) { await page.keyboard.press(k); await sleep(120); } await sleep(700); };

// ---------- exact replay across the menu flow; HD drawn; back to Original ----------
{
  const { ctx, page, errors } = await open({ viewport: { width: 1280, height: 800 } }, '?display=enhanced&scaling=integer');
  const session = await page.evaluate(() => colz.session);
  await page.waitForFunction(() => colz.enhanced?.stats.lists > 0, null, { timeout: 10000 }).catch(() => {});
  const st = await page.evaluate(() => ({ mode: colz.display.activeName, status: colz.display.status, e: colz.enhanced?.stats }));
  check(st.mode === 'enhanced' && st.e?.lists > 0, 'enhanced: activates and receives draw lists', JSON.stringify({ mode: st.mode, status: st.status, lists: st.e?.lists, pack: st.e?.pack }));
  check(!!st.e?.pack, 'enhanced: HD pack manifest loaded from /hdpack/', JSON.stringify(st.e?.pack));
  const s0 = await server(session);
  check(s0.drawLists === true, 'server publishes draw lists for this session');
  let m = await replayMatches(page, session);
  check(m === '', 'language screen: 1× replay of the draw list = server frame', m);
  await page.focus('#screen');
  const screens = [['language', null], ['menu', ['Enter']], ['difficulty', ['2', 'Enter']], ['nation', ['Enter']], ['leader', ['Enter']]];
  for (const [name, keys] of screens) {
    if (keys) for (const k of keys) await key(page, k);
    m = await replayMatches(page, session);
    check(m === '', `${name}: exact replay`, m);
    if (!NOPACK) await covered(session, name);
    await sleep(600); // let HD assets stream in
    const colours = await hdColours(page);
    check(colours > 8, `${name}: HD canvas drawn`, `${colours} colours`);
    await page.screenshot({ path: `${OUT}/desktop-${name}.png` });
  }
  const stats = await page.evaluate(() => colz.enhanced.stats);
  console.log(`renderer: ${JSON.stringify(stats.renderer)} scale ${stats.scale} errors ${stats.errors}`);
  check(stats.errors === 0, 'no draw-list decode errors', stats.lastError ?? '');

  await page.evaluate(async () => { await colz.display.update({ mode: 'original' }); });
  await sleep(800);
  const back = await page.evaluate(() => {
    const c = document.querySelector('#screen'), v = colz.viewport, f = colz.renderer.rgba;
    const img = c.getContext('2d').getImageData(0, 0, c.width, c.height).data;
    const sx = v.dest.width / 320, sy = v.dest.height / 200;
    let bad = 0;
    for (let y = 0; y < 200; y++) for (let x = 0; x < 320; x++) {
      const o = (Math.floor((y + 0.5) * sy) * c.width + Math.floor((x + 0.5) * sx)) * 4, p = f[y * 320 + x];
      if (img[o] !== (p & 255) || img[o + 1] !== ((p >> 8) & 255) || img[o + 2] !== ((p >> 16) & 255)) bad++;
    }
    return { bad, layers: document.querySelectorAll('.render-layer').length, mode: v.mode };
  });
  const s1 = await server(session);
  check(back.bad === 0 && back.layers === 0 && s1.drawLists === false, 'Enhanced → Original: pixel frames again, canvas = frame', JSON.stringify(back));
  check(errors.length === 0, 'menu flow: no page errors', errors.join('; '));
  await ctx.close();
}

// ---------- fallback without pack (?hdpack=off → upscaled original assets) ----------
{
  const { ctx, page, errors } = await open({ viewport: { width: 1280, height: 800 } }, '?display=enhanced&hdpack=off');
  const session = await page.evaluate(() => colz.session);
  await page.focus('#screen');
  await key(page, 'Enter');
  const m = await replayMatches(page, session);
  await sleep(1500);
  const st = await page.evaluate(() => colz.enhanced.stats);
  const colours = await hdColours(page);
  check(m === '' && !st.pack && colours > 8, 'no pack: draws upscaled original assets', `${m} ${colours} colours, upscaled ${st.renderer?.upscaled}`);
  await page.screenshot({ path: `${OUT}/desktop-menu-nopack.png` });
  check(errors.length === 0, 'no pack: no page errors', errors.join('; '));
  await ctx.close();
}

// ---------- bandwidth: the same scripted steps in Original and Enhanced ----------
async function measure(mode) {
  const { ctx, page } = await open({ viewport: { width: 1280, height: 800 } }, `?display=${mode}`);
  const session = await page.evaluate(() => colz.session);
  await page.focus('#screen');
  await sleep(500);
  const a = await server(session);
  const seq = ['Enter', '2', 'Enter', 'Enter', 'Enter', 'Enter', 'Enter', 'Enter', 'ArrowLeft', 'ArrowLeft', 'ArrowRight', 'ArrowUp'];
  for (let i = 0; i < STEPS; i++) await key(page, seq[i % seq.length]);
  await sleep(1500);
  const b = await server(session);
  await ctx.close();
  return { bytes: b.bytesSent - a.bytesSent, frames: b.framesSent - a.framesSent, lists: (b.drawListsSent ?? 0) - (a.drawListsSent ?? 0), listBytes: (b.drawListBytes ?? 0) - (a.drawListBytes ?? 0), audio: b.audioPacketsSent - a.audioPacketsSent };
}
{
  const o = await measure('original'), e = await measure('enhanced');
  report.bandwidth = { original: o, enhanced: e };
  console.log(`bandwidth over ${STEPS} steps: original ${o.bytes} B total (${o.frames} frames); enhanced ${e.bytes} B total (${e.lists} draw lists, ${e.listBytes} B of lists, ${e.frames} frames)`);
  check(e.lists > 0, 'bandwidth run used draw lists');
}

// ---------- screenshots: map / colony at desktop and phone sizes ----------
const phone = { deviceScaleFactor: 3, isMobile: true, hasTouch: true };
const SIZES = [['desktop', { viewport: { width: 1280, height: 800 } }], ['phone-landscape', { ...phone, viewport: { width: 844, height: 390 } }],
  ['phone-portrait', { ...phone, viewport: { width: 390, height: 844 } }],
  // Large windows: rendered at the canvas's native resolution (fractional scale), not a stretched pack-scale frame.
  ['hd-1920x960', { viewport: { width: 1920, height: 960 } }], ['hd-2560x1300', { viewport: { width: 2560, height: 1300 } }],
  ['hd-3840x2160', { viewport: { width: 3840, height: 2160 } }]];
if (!SAVE) console.log('SKIP map/colony screenshots (set SAVE to a save game with a colony)');
else for (const [tag, opts] of SIZES) {
  const { ctx, page, errors } = await open(opts, '?display=enhanced');
  const id = await page.evaluate(() => colz.clientId());
  const put = await fetch(`${BASE}/api/saves/Colony00.sav`, { method: 'PUT', headers: { 'X-Colonization-Client': id }, body: SAVE });
  check(put.ok, `${tag}: save uploaded`);
  const session = await page.evaluate(() => colz.session);
  await page.focus('#screen');
  await key(page, 'Enter');
  await key(page, 'ArrowDown', 3); await key(page, 'Enter');
  await key(page, 'Enter'); await sleep(1500);
  await key(page, 'Enter'); await sleep(1500);
  const onMap = (await server(session)).contextActions.includes('Orders');
  check(onMap, `${tag}: saved game loaded onto the map`);
  let m = await replayMatches(page, session);
  check(m === '', `${tag} map: exact replay`, m);
  if (!NOPACK) await covered(session, `${tag} map`);
  await sleep(1500);
  await page.screenshot({ path: `${OUT}/${tag}-map.png` });
  // Zoom levels of the map view.
  for (const z of ['zoom-out', 'zoom-out2']) {
    await key(page, 'Minus');
    m = await replayMatches(page, session);
    check(m === '', `${tag} map ${z}: exact replay`, m);
    if (!NOPACK) await covered(session, `${tag} map ${z}`);
    await sleep(1000);
    await page.screenshot({ path: `${OUT}/${tag}-map-${z}.png` });
  }
  await key(page, 'Equal'); await key(page, 'Equal');
  // Quebec is at (41, 96) on the classic map; a wider map window (W − 80 px of 16 px tiles) stays centred on it (see widescreen.mjs).
  const at = await page.evaluate(() => { const r = document.querySelector('#screen').getBoundingClientRect(), w = colz.screenWidth ?? 320;
    const x = 41 + 16 * (Math.floor(Math.ceil((w - 80) / 16) / 2) - 7);
    return { x: r.left + (x + 0.5) * r.width / w, y: r.top + 96.5 * r.height / 200 }; });
  await page.mouse.click(at.x, at.y);
  await sleep(2500);
  const inColony = (await server(session)).contextActions.includes('Exit');
  check(inColony, `${tag}: colony screen opened`);
  if (inColony) {
    m = await replayMatches(page, session);
    check(m === '', `${tag} colony: exact replay`, m);
    if (!NOPACK) await covered(session, `${tag} colony`);
    await sleep(1500);
    await page.screenshot({ path: `${OUT}/${tag}-colony.png` });
  }
  await fetch(`${BASE}/api/saves/Colony00.sav`, { method: 'DELETE', headers: { 'X-Colonization-Client': id } });
  const st = await page.evaluate(() => colz.enhanced.stats);
  const canvas = await page.evaluate(() => { const c = document.querySelector('canvas.render-layer'); return c ? [c.width, c.height] : null; });
  console.log(`${tag}: canvas ${canvas}, scale ${st.scale?.toFixed(3)}, render ${st.renderMs?.toFixed(1)} ms, ${JSON.stringify(st.renderer)}`);
  const [rw, rh] = (st.renderer?.size ?? '0x0').split('x').map(Number);
  check(canvas && rw === canvas[0] && Math.abs(rh - canvas[1]) <= 1, `${tag}: rendered at the canvas's device resolution`, `${st.renderer?.size} vs ${canvas}`);
  check(errors.length === 0, `${tag}: no page errors`, errors.join('; '));
  await ctx.close();
}

writeFileSync(`${OUT}/report.json`, JSON.stringify(report, null, 2));
await browser.close();
console.log(failures ? `${failures} FAILED` : 'ALL PASSED');
process.exit(failures ? 1 : 0);
