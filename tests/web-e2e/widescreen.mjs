// Headless-browser test of the widescreen layout (docs/WEB.md "Widescreen"). Start the server as for e2e.mjs
// (with an HD pack for the Enhanced shots, see enhanced.mjs), then: SAVE=colony.sav node widescreen.mjs
// Env: BASE, CHROME, OUT (as e2e.mjs); SAVE = a save game with a colony (see filters.mjs; Quebec).
// Checks, per window size × display mode: the logical width the client asks for and gets (320 in Original,
// clamp(round(200·aspect), 320, 480) in Filtered/Enhanced), that Fit leaves no side bars, that the frame and the
// render layer use the wide size, that a popup and the colony screen work (input offsets), and screenshots.
import { chromium } from 'playwright-core';
import { existsSync, mkdirSync, readFileSync } from 'node:fs';
import { resolve } from 'node:path';

const BASE = process.env.BASE ?? 'http://127.0.0.1:5080';
const OUT = resolve(process.env.OUT ?? '../../artifacts/web-screenshots/widescreen');
const CHROME = process.env.CHROME ?? ['/usr/local/bin/google-chrome', '/usr/bin/google-chrome', '/usr/bin/chromium'].find(existsSync);
const SAVE = process.env.SAVE && existsSync(process.env.SAVE) ? readFileSync(process.env.SAVE) : null;
const ONLY = process.env.ONLY; // e.g. "1920x960" to limit the sizes
mkdirSync(OUT, { recursive: true });

let failures = 0;
const check = (ok, what, detail = '') => { console.log(`${ok ? 'PASS' : 'FAIL'} ${what}${detail ? ' — ' + detail : ''}`); if (!ok) failures++; };
const sleep = ms => new Promise(r => setTimeout(r, ms));
const ignorable = e => /Failed to load resource.*404/.test(e);

const browser = await chromium.launch({
  executablePath: CHROME, headless: true,
  args: ['--no-sandbox', '--autoplay-policy=no-user-gesture-required', '--enable-unsafe-swiftshader', '--use-angle=swiftshader'],
});

const phone = { deviceScaleFactor: 3, isMobile: true, hasTouch: true };
const SIZES = [
  ['1920x960', { viewport: { width: 1920, height: 960 } }],
  ['2560x1300', { viewport: { width: 2560, height: 1300 } }],
  ['1366x650', { viewport: { width: 1366, height: 650 } }],
  ['3840x2160', { viewport: { width: 3840, height: 2160 } }],
  ['phone-landscape', { ...phone, viewport: { width: 844, height: 390 } }],
].filter(([n]) => !ONLY || ONLY.split(',').includes(n));
const MODES = (process.env.MODES ?? 'original,filtered,enhanced').split(',');
const expected = (w, h, mode) => (mode === 'original' ? 320 : Math.max(320, Math.min(480, Math.round(200 * w / h))));

async function serverState(session) {
  return (await (await fetch(`${BASE}/debug/sessions`)).json()).find(s => s.id === session);
}

for (const [tag, opts] of SIZES) for (const mode of MODES) {
  const name = `${tag}-${mode}`;
  const ctx = await browser.newContext(opts);
  const page = await ctx.newPage();
  const errors = [];
  page.on('pageerror', e => errors.push(String(e)));
  page.on('console', m => { if (m.type() === 'error' && !ignorable(m.text())) errors.push(m.text()); });
  await page.goto(`${BASE}/?display=${mode}`); // default Auto scaling: widescreen must fill without bars
  await page.waitForFunction(() => window.colz?.stats.frames > 0, null, { timeout: 15000 });
  await page.waitForFunction(m => colz.display.activeName === m, mode, { timeout: 20000 }).catch(() => {});
  await sleep(800);
  const session = await page.evaluate(() => colz.session);
  const state = () => serverState(session);
  const key = async (k, n = 1) => { for (let i = 0; i < n; i++) { await page.keyboard.press(k); await sleep(150); } await sleep(800); };

  // The game area excludes the touch controls on phones: the expected width follows that area.
  const info = await page.evaluate(() => ({ w: colz.screenWidth, want: colz.wantedWidth, active: colz.display.activeName,
    rect: document.querySelector('#screen').getBoundingClientRect().toJSON(), vw: innerWidth, vh: innerHeight, view: colz.viewport }));
  let exp = opts.hasTouch ? info.want : expected(info.vw, info.vh, mode);
  check(info.active === mode, `${name}: display mode active`, info.active);
  if (!opts.hasTouch) {
    const target = await page.evaluate(() => {
      const el = document.elementFromPoint(innerWidth / 2, innerHeight / 2);
      return { id: el.id, cursor: getComputedStyle(el).cursor };
    });
    check(target.id === 'screen' && target.cursor !== 'none', `${name}: visible pointer over game`, JSON.stringify(target));
  }
  check(info.w === exp && info.want === exp, `${name}: logical width`, `${info.w} (wanted ${info.want}, expected ${exp})`);
  check(mode !== 'original' || info.w === 320, `${name}: Original stays 320×200`);
  if (!opts.hasTouch && mode !== 'original' && exp < 480) {
    const bx = info.vw - info.rect.width, by = info.vh - info.rect.height;
    check(Math.abs(bx) < 1 && Math.abs(by) < 1, `${name}: Auto scaling fills the window (no bars)`,
      `${info.rect.width}×${info.rect.height} in ${info.vw}×${info.vh}`);
  }

  if (!SAVE) {
    await page.screenshot({ path: `${OUT}/${name}-menu.png` });
  } else {
    const id = await page.evaluate(() => colz.clientId());
    await fetch(`${BASE}/api/saves/Colony00.sav`, { method: 'PUT', headers: { 'X-Colonization-Client': id }, body: SAVE });
    await page.focus('#screen');
    await page.screenshot({ path: `${OUT}/${name}-menu.png` });
    await key('Enter'); // English
    await key('ArrowDown', 3); await key('Enter'); // LOAD Game
    await key('Enter'); await sleep(1500);
    await key('Enter'); await sleep(1500);
    const onMap = (await state())?.contextActions.includes('Orders');
    check(onMap, `${name}: saved game loaded onto the map`);
    await page.screenshot({ path: `${OUT}/${name}-map.png` });
    // On phones the touch controls change with the screen's actions, and the game area (so the width) with them.
    const frame = await page.evaluate(() => ({ w: colz.renderer.width, want: colz.wantedWidth, rgba: colz.renderer.rgba.length }));
    if (opts.hasTouch) exp = frame.want;
    check(frame.w === exp && frame.rgba === exp * 200, `${name}: frame buffer is ${exp}×200`, JSON.stringify(frame));
    if (mode !== 'original') {
      const lw = await page.evaluate(() => { const c = document.querySelector('canvas.render-layer'); return c ? `${c.width}×${c.height}` : 'none'; });
      check(lw !== 'none', `${name}: render layer drawn`, lw);
    }
    // A popup over the map (Escape → "quit?"), centred on the wide screen; No closes it.
    await key('Escape');
    await page.screenshot({ path: `${OUT}/${name}-popup.png` });
    await key('Escape'); await sleep(400);
    // Quebec is at (41, 96) on the classic map; the wider map window (W − 80 px of 16 px tiles) stays centred on the
    // same tile, so it starts floor(tiles / 2) − 7 tiles further left (this save is not near the map edge).
    const at = { x: 41 + 16 * (Math.floor(Math.ceil((exp - 80) / 16) / 2) - 7), y: 96 };
    const p = await page.evaluate(([x, y]) => { const r = document.querySelector('#screen').getBoundingClientRect();
      return { x: r.left + (x + 0.5) * r.width / colz.screenWidth, y: r.top + (y + 0.5) * r.height / 200 }; }, [at.x, at.y]);
    if (!opts.hasTouch) await page.focus('#btn-saves');
    await page.mouse.click(p.x, p.y);
    if (!opts.hasTouch) check(await page.evaluate(() => document.activeElement.id === 'screen'),
      `${name}: mouse click returns keyboard focus to game`);
    await sleep(2500);
    const inColony = (await state())?.contextActions.includes('Exit');
    check(inColony, `${name}: colony screen opened by clicking Quebec at (${at.x}, ${at.y})`);
    if (inColony) {
      await sleep(500);
      await page.screenshot({ path: `${OUT}/${name}-colony.png` });
      if (exp > 320) {
        // The side areas get the smooth backdrop overlay (backdrop.js): no dither, so neighbouring pixels differ little.
        const bd = await page.evaluate(() => {
          const c = document.querySelector('.backdrop-layer');
          if (!c || c.hidden) return null;
          const r = colz.renderer, side = Math.floor(c.width * (r.width - 320) / 2 / r.width) - 2;
          const d = c.getContext('2d').getImageData(0, 0, side, c.height).data;
          let sum = 0, n = 0;
          for (let y = 0; y < c.height; y += 3) for (let x = 1; x < side; x++) {
            const i = (y * side + x) * 4;
            sum += Math.abs(d[i] - d[i - 4]) + Math.abs(d[i + 1] - d[i - 3]) + Math.abs(d[i + 2] - d[i - 2]); n++;
          }
          return { side, roughness: sum / n / 3, alpha: d[3] };
        });
        check(bd && bd.roughness < 1.5 && bd.alpha === 255, `${name}: smooth backdrop beside the colony`, JSON.stringify(bd));
      }
      // The colony layout is classic 320 wide, centred: its exit button must work through the side margin offset.
      await key('Escape'); await sleep(1500);
      check((await state())?.contextActions.includes('Orders'), `${name}: back on the map`);
      await sleep(300);
      check(await page.evaluate(() => document.querySelector('.backdrop-layer').hidden), `${name}: no backdrop over the wide map`);
    }
    await fetch(`${BASE}/api/saves/Colony00.sav`, { method: 'DELETE', headers: { 'X-Colonization-Client': id } });
  }
  check(errors.length === 0, `${name}: no page errors`, errors.join('; '));
  await ctx.close();
}

await browser.close();
console.log(failures ? `${failures} FAILED` : 'all passed');
process.exit(failures ? 1 : 0);
