// Headless-browser smoke test for the web host. Start the server first (Development, debug endpoints on):
//   ASPNETCORE_ENVIRONMENT=Development dotnet run --project src/Colonization.Web --urls http://127.0.0.1:5080
// then: cd tests/web-e2e && npm install && node e2e.mjs
// Env: BASE (default http://127.0.0.1:5080), CHROME (browser executable), OUT (screenshot dir).
import { chromium } from 'playwright-core';
import { existsSync, mkdirSync } from 'node:fs';
import { resolve } from 'node:path';

const BASE = process.env.BASE ?? 'http://127.0.0.1:5080';
const OUT = resolve(process.env.OUT ?? '../../artifacts/web-screenshots');
const CHROME = process.env.CHROME ?? ['/usr/local/bin/google-chrome', '/usr/bin/google-chrome', '/usr/bin/chromium'].find(existsSync);
mkdirSync(OUT, { recursive: true });

let failures = 0;
const check = (ok, what, detail = '') => { console.log(`${ok ? 'PASS' : 'FAIL'} ${what}${detail ? ' — ' + detail : ''}`); if (!ok) failures++; };
const sleep = ms => new Promise(r => setTimeout(r, ms));
async function waitFor(fn, timeout = 8000, step = 50) {
  const end = Date.now() + timeout;
  for (;;) { const v = await fn(); if (v) return v; if (Date.now() > end) return v; await sleep(step); }
}
async function serverSession(id) {
  const all = await (await fetch(`${BASE}/debug/sessions`)).json();
  return all.find(s => s.id === id);
}
const inputSince = (s, n) => s.recentInput.slice(n);

const browser = await chromium.launch({
  executablePath: CHROME, headless: true,
  args: ['--autoplay-policy=no-user-gesture-required', '--use-fake-ui-for-media-stream', '--no-sandbox'],
});

async function open(name, contextOptions, query = '') {
  const ctx = await browser.newContext(contextOptions);
  const page = await ctx.newPage();
  const errors = [];
  page.on('pageerror', e => errors.push(String(e)));
  page.on('console', m => { if (m.type() === 'error') errors.push(m.text()); });
  await page.goto(`${BASE}/${query}`);
  const ok = await page.waitForFunction(() => window.colz?.stats.frames > 0, null, { timeout: 15000 }).then(() => true, () => false);
  check(ok, `${name}: first frame received`);
  await sleep(400);
  return { ctx, page, errors };
}

/**
 * Every on-screen control is fully inside the viewport, ≥ 44 CSS px, does not cover the game, and is visible
 * within its zone (no clipped/hidden buttons). Returns the game's share of the screen.
 */
async function checkLayout(page, label) {
  const r = await page.evaluate(() => {
    const vw = innerWidth, vh = innerHeight;
    const game = document.querySelector('#screen').getBoundingClientRect();
    const problems = [];
    // Choice rows scroll inside their list; checkChoices() covers them.
    const btns = [...document.querySelectorAll('#controls button, #toolbar button')].filter(b => b.offsetParent !== null && !b.closest('#choices .list'));
    for (const b of btns) {
      const q = b.getBoundingClientRect();
      const name = b.title || b.textContent;
      if (q.width < 43.5 || q.height < 43.5) problems.push(`${name} too small ${q.width.toFixed(0)}×${q.height.toFixed(0)}`);
      if (q.left < -0.5 || q.top < -0.5 || q.right > vw + 0.5 || q.bottom > vh + 0.5) problems.push(`${name} outside the viewport`);
      const ix = Math.min(q.right, game.right) - Math.max(q.left, game.left), iy = Math.min(q.bottom, game.bottom) - Math.max(q.top, game.top);
      if (ix > 0.5 && iy > 0.5) problems.push(`${name} covers the game`);
      const zone = b.closest('.zone');
      if (zone && !zone.classList.contains('scroll')) {
        const z = zone.getBoundingClientRect();
        if (q.bottom > z.bottom + 0.5 || q.right > z.right + 0.5) problems.push(`${name} clipped by its zone`);
      }
      const span = b.querySelector('span');
      if (span && span.scrollWidth > span.clientWidth + 1) problems.push(`${name} label cut horizontally`);
    }
    for (let i = 0; i < btns.length; i++) for (let j = i + 1; j < btns.length; j++) {
      const a = btns[i].getBoundingClientRect(), b = btns[j].getBoundingClientRect();
      if (Math.min(a.right, b.right) - Math.max(a.left, b.left) > 0.5 && Math.min(a.bottom, b.bottom) - Math.max(a.top, b.top) > 0.5)
        problems.push(`${btns[i].title} overlaps ${btns[j].title}`);
    }
    return { problems, buttons: btns.length, share: game.width * game.height / (vw * vh), game: `${Math.round(game.width)}×${Math.round(game.height)}`,
      layout: document.querySelector('#controls').dataset.layout, overflow: document.querySelector('#controls').dataset.overflow };
  });
  check(r.problems.length === 0 && r.overflow === '0', `${label}: ${r.buttons} controls fit (${r.layout}, game ${r.game} = ${(r.share * 100).toFixed(0)}% of screen)`, r.problems.slice(0, 4).join('; '));
  return r;
}

/**
 * The choice panel is shown with the expected entries: rows ≥ 44 CSS px tall, inside the panel and the viewport,
 * clear of the game. Returns the row labels.
 */
async function checkChoices(page, label, expect = []) {
  const r = await page.evaluate(() => {
    const p = document.querySelector('#choices');
    if (p.hidden || p.offsetParent === null) return null;
    const game = document.querySelector('#screen').getBoundingClientRect(), panel = p.getBoundingClientRect();
    const problems = [];
    const ix = Math.min(panel.right, game.right) - Math.max(panel.left, game.left), iy = Math.min(panel.bottom, game.bottom) - Math.max(panel.top, game.top);
    if (ix > 0.5 && iy > 0.5) problems.push('panel covers the game');
    if (panel.left < -0.5 || panel.top < -0.5 || panel.right > innerWidth + 0.5 || panel.bottom > innerHeight + 0.5) problems.push('panel outside the viewport');
    const rows = [...p.querySelectorAll('.list button')];
    for (const b of rows) {
      const q = b.getBoundingClientRect();
      if (q.height < 43.5 || q.width < 100) problems.push(`${b.textContent} too small ${q.width.toFixed(0)}×${q.height.toFixed(0)}`);
    }
    const list = p.querySelector('.list').getBoundingClientRect();
    if (rows.length && list.height < 43.5) problems.push(`list only ${list.height.toFixed(0)} px tall`);
    for (const b of p.querySelectorAll('.pager button')) {
      const q = b.getBoundingClientRect();
      if (q.height < 43.5) problems.push(`${b.textContent} too small`);
    }
    return { problems, labels: rows.map(b => b.textContent), visible: Math.floor(list.height / 50) };
  });
  const missing = r ? expect.filter(e => !r.labels.some(l => l.includes(e))) : expect;
  check(!!r && r.problems.length === 0 && missing.length === 0,
    `${label}: choice panel shows ${r?.labels.length ?? 0} tappable rows (≈${r?.visible ?? 0} in view)`,
    r ? [...r.problems.slice(0, 4), ...missing.map(m => `missing ${m}`)].join('; ') : 'panel hidden');
  return r?.labels ?? [];
}

/** Client point (CSS px) of a game coordinate. */
async function gameToClient(page, gx, gy) {
  return page.evaluate(([x, y]) => {
    const r = document.querySelector('#screen').getBoundingClientRect();
    return { x: r.left + (x + 0.5) * r.width / 320, y: r.top + (y + 0.5) * r.height / 200 };
  }, [gx, gy]);
}

// ---------- desktop ----------
{
  const { ctx, page, errors } = await open('desktop 1280×800', { viewport: { width: 1280, height: 800 } });
  const info = await page.evaluate(() => ({ session: colz.session, vp: colz.viewport, hash: colz.hash(), controls: !document.querySelector('#controls').hidden }));
  check(info.vp.mode === 'integer' && info.vp.dest.width === 1280, 'desktop: integer 4× scaling', JSON.stringify(info.vp.dest));
  check(!info.controls, 'desktop: touch controls hidden');
  let s = await serverSession(info.session);
  check(s && s.frameHash === info.hash, 'desktop: client frame hash matches server', `${info.hash} vs ${s?.frameHash}`);
  await page.screenshot({ path: `${OUT}/desktop-1280x800.png` });

  // mouse click → pointer press reaches the game
  const n0 = s.recentInput.length;
  const p = await gameToClient(page, 100, 50);
  await page.mouse.click(p.x, p.y);
  await page.mouse.click(p.x, p.y, { button: 'right' });
  await sleep(300);
  s = await serverSession(info.session);
  const log = inputSince(s, n0).join('\n');
  check(/Action = Down, Kind = Mouse, Button = Left/.test(log) && /Action = Down, Kind = Mouse, Button = Right/.test(log), 'desktop: left + right mouse clicks forwarded', log.split('\n').slice(0, 4).join(' | '));

  // audio flows and plays (click above unlocked it)
  const a = await waitFor(() => page.evaluate(() => colz.audio.samples > 0 && colz.audio), 4000);
  const aud = await page.evaluate(() => ({ ...colz.audio, packets: colz.stats.audioPackets, bytes: colz.stats.audioBytes }));
  check(aud.packets > 10, 'desktop: audio packets arriving', `${aud.packets} packets, ${aud.bytes} bytes`);
  check(!!a, 'desktop: audio decoded into Web Audio', `mode=${aud.mode} samples=${aud.samples} underruns=${aud.underruns}`);

  // keyboard
  await page.keyboard.press('KeyQ');
  await sleep(200);
  s = await serverSession(info.session);
  check(s.hasKeyboard === true, 'desktop: physical key marks HasKeyboard');

  // reconnect / resume
  const seqBefore = await page.evaluate(() => colz.stats.connects);
  await page.evaluate(() => colz.dropConnection());
  const resumed = await waitFor(() => page.evaluate(() => colz.stats.resumed >= 1 && colz.welcome?.resumed && colz.session), 8000);
  check(resumed === info.session, 'desktop: reconnect resumes the same session', `${seqBefore}→${await page.evaluate(() => colz.stats.connects)} connects`);
  await waitFor(async () => (await serverSession(info.session))?.frameHash === await page.evaluate(() => colz.hash()), 3000);
  s = await serverSession(info.session);
  check(s.frameHash === await page.evaluate(() => colz.hash()), 'desktop: frame consistent after resume');

  // second tab with the same token replaces the first
  const page2 = await ctx.newPage();
  await page2.goto(`${BASE}/`);
  await page2.waitForFunction(() => window.colz?.stats.frames > 0, null, { timeout: 10000 });
  const p2 = await page2.evaluate(() => colz.session);
  const kicked = await waitFor(() => page.evaluate(() => !document.querySelector('#overlay').hidden && document.querySelector('#overlay-text').textContent), 4000);
  check(p2 === info.session && /another tab/.test(kicked || ''), 'desktop: second tab takes over the session', kicked || '');
  await page2.close();
  check(errors.length === 0, 'desktop: no page errors', errors.join('; '));

  // fractional window → sharp-bilinear
  await page.setViewportSize({ width: 1250, height: 780 });
  await sleep(300);
  const vp = await page.evaluate(() => colz.viewport);
  check(vp.mode === 'sharp-bilinear' && vp.dest.width === 1248, 'desktop: 1250×780 uses sharp-bilinear fit', JSON.stringify(vp.dest));
  await page.evaluate(() => document.querySelector('#overlay').hidden = true);
  await page.screenshot({ path: `${OUT}/desktop-1250x780-sharp-bilinear.png` });
  await ctx.close();
}

// ---------- phones ----------
const phone = { isMobile: true, hasTouch: true, deviceScaleFactor: 3,
  userAgent: 'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1' };

for (const [name, w, h] of [['phone portrait', 390, 844], ['phone landscape', 844, 390]]) {
  const { ctx, page, errors } = await open(`${name} ${w}×${h}`, { ...phone, viewport: { width: w, height: h } });
  const info = await page.evaluate(() => ({ session: colz.session, vp: colz.viewport, layout: document.querySelector('#controls').dataset.layout, controls: !document.querySelector('#controls').hidden }));
  check(info.controls && info.layout === (h > w ? 'bottom' : 'side'), `${name}: on-screen controls in ${info.layout} layout`);
  await checkLayout(page, `${name} ${w}×${h}`);
  await page.screenshot({ path: `${OUT}/${h > w ? 'phone-portrait' : 'phone-landscape'}-${w}x${h}.png` });
  const cdp = await ctx.newCDPSession(page);
  const touch = async (type, pts) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: pts.map((p, i) => ({ x: p.x, y: p.y, id: i })) });

  let s = await serverSession(info.session);
  let n0 = s.recentInput.length;
  const p = await gameToClient(page, 60, 40);
  await touch('touchStart', [p]); await sleep(60); await touch('touchEnd', []);
  await sleep(250);
  s = await serverSession(info.session);
  let log = inputSince(s, n0).join('\n');
  check(/Action = Down, Kind = Touch, Button = Left/.test(log) && /Action = Up, Kind = Touch, Button = Left/.test(log) && !/Button = Right/.test(log), `${name}: tap → left click (touch)`, log.split('\n').slice(0, 3).join(' | '));

  // A finger wobbling by ~8 CSS px is still a tap (the slop is in CSS px, not game px).
  n0 = s.recentInput.length;
  await touch('touchStart', [p]); await sleep(30); await touch('touchMove', [{ x: p.x + 6, y: p.y + 5 }]); await sleep(30); await touch('touchEnd', []);
  await sleep(250);
  s = await serverSession(info.session);
  log = inputSince(s, n0).join('\n');
  check(/Action = Up, Kind = Touch, Button = Left/.test(log) && log.split('\n').filter(l => /Action = Move/.test(l)).length === 1, `${name}: jittery tap stays a tap`, log.split('\n').slice(0, 4).join(' | '));

  n0 = s.recentInput.length;
  await touch('touchStart', [p]); await sleep(750); await touch('touchEnd', []);
  await sleep(250);
  s = await serverSession(info.session);
  log = inputSince(s, n0).join('\n');
  check(/Action = Down, Kind = Touch, Button = Right/.test(log) && /Action = Up, Kind = Touch, Button = Right/.test(log) && !/Action = Down, Kind = Touch, Button = Left/.test(log), `${name}: long-press → right click`, log.split('\n').slice(0, 3).join(' | '));

  n0 = s.recentInput.length;
  const q = await gameToClient(page, 140, 90);
  await touch('touchStart', [p]);
  for (let i = 1; i <= 6; i++) { await touch('touchMove', [{ x: p.x + (q.x - p.x) * i / 6, y: p.y + (q.y - p.y) * i / 6 }]); await sleep(20); }
  await touch('touchEnd', []);
  await sleep(250);
  s = await serverSession(info.session);
  log = inputSince(s, n0).join('\n');
  check(/Action = Down, Kind = Touch, Button = Left/.test(log) && /Action = Move.*X = 1[34]\d/.test(log) && /Action = Up, Kind = Touch, Button = Left/.test(log), `${name}: drag → press, moves, release`);

  n0 = s.recentInput.length;
  const c = await gameToClient(page, 160, 100);
  await touch('touchStart', [{ x: c.x - 20, y: c.y }, { x: c.x + 20, y: c.y }]);
  for (let i = 1; i <= 8; i++) { await touch('touchMove', [{ x: c.x - 20 - i * 12, y: c.y }, { x: c.x + 20 + i * 12, y: c.y }]); await sleep(20); }
  await touch('touchEnd', []);
  await sleep(250);
  s = await serverSession(info.session);
  log = inputSince(s, n0).join('\n');
  check(/ZoomInput \{ Steps = [1-9]/.test(log) && !/Action = Down/.test(log), `${name}: pinch → zoom steps`, log.split('\n').filter(l => /Zoom/.test(l)).join(' | '));

  // on-screen d-pad / buttons (the language list's choice panel replaces the d-pad and Menu; hide it for this
  // check — ↑ moves the popup's selection, which re-sends the choices, so Menu goes first)
  await page.evaluate(() => { colz.controls.setChoices(null); colz.layout(); });
  await sleep(100);
  n0 = s.recentInput.length;
  await page.tap('#controls button.fixed[title="Open the menu bar"]');
  await page.tap('#dpad button[data-key="8"]');
  await sleep(250);
  s = await serverSession(info.session);
  log = inputSince(s, n0).join('\n');
  check(/Action.*Key = 56/.test(log) && /Action.*Key = 512/.test(log), `${name}: d-pad ↑ (keypad 8) and Menu button`, log.replace(/\n/g, ' | '));
  check(s.hasKeyboard === false, `${name}: no physical keyboard reported`);

  check(errors.length === 0, `${name}: no page errors`, errors.join('; '));
  await ctx.close();
}

// ---------- phone play: a fresh session from the main menu to a running game, driven by the on-screen buttons ----------
for (const [name, w, h] of [['phone portrait play', 390, 844], ['phone landscape play', 844, 390]]) {
  const tag = h > w ? 'phone-portrait' : 'phone-landscape';
  const { ctx, page, errors } = await open(`${name} ${w}×${h}`, { ...phone, viewport: { width: w, height: h } });
  const session = await page.evaluate(() => colz.session);
  const state = () => serverSession(session);
  const tapButton = async sel => { await page.waitForSelector(sel, { state: 'visible', timeout: 5000 }); await page.tap(sel); await sleep(500); };
  let n0;
  const ctxButtons = () => page.evaluate(() => [...document.querySelectorAll('#controls button.ctx')].map(b => b.title));

  // Every list is picked from the choice panel by tapping its row: language, main menu, difficulty, nation.
  const pick = async text => {
    const row = page.locator('#choices .list button', { hasText: text }).first();
    await row.scrollIntoViewIfNeeded();
    await row.tap();
    await sleep(600);
  };
  const rect = () => page.evaluate(() => JSON.stringify(document.querySelector('#screen').getBoundingClientRect()));
  await checkChoices(page, `${name} language`, ['English', 'Deutsch']);
  await page.screenshot({ path: `${OUT}/${tag}-${w}x${h}-choices-language.png` });
  await pick('English');
  await waitFor(async () => (await state()).choices?.some(c => /AMERICA/i.test(c)), 5000);
  await checkChoices(page, `${name} main menu`, ['AMERICA']);
  await pick('AMERICA');
  await waitFor(async () => (await state()).choices?.includes('Viceroy'), 5000);
  await checkChoices(page, `${name} difficulty`, ['Discoverer', 'Viceroy']);
  await pick('Discoverer');
  await waitFor(async () => (await state()).choices?.includes('Netherlands'), 5000);
  await checkChoices(page, `${name} nation`, ['England', 'Netherlands']);
  await page.screenshot({ path: `${OUT}/${tag}-${w}x${h}-choices-nation.png` });
  n0 = (await state()).recentInput.length;
  await pick('Netherlands');
  let s = await waitFor(async () => { const x = await state(); return x.textInput ? x : null; }, 8000);
  check(!!s, `${name}: leader-name prompt requests text input`, (await state()).contextActions.join(','));
  const focused = await waitFor(() => page.evaluate(() => document.body.classList.contains('text-input') && document.activeElement?.id === 'osk'), 3000);
  check(!!focused, `${name}: text request opens the on-screen keyboard`);
  n0 = (await state()).recentInput.length;
  await page.keyboard.insertText('Jamestown');
  await sleep(300);
  s = await state();
  check(/Text.*Jamestown/.test(inputSince(s, n0).join('\n')), `${name}: typed text forwarded`);
  await page.screenshot({ path: `${OUT}/${tag}-${w}x${h}-typing.png` });
  await page.keyboard.press('Enter');

  // Continue through the opening popups until the map offers unit orders.
  s = await waitFor(async () => {
    const x = await state();
    if (x.contextActions.includes('Orders')) return x;
    if (x.textInput) return null;
    const sel = x.contextActions.includes('OK') ? '#controls button.ctx[title="OK"]' : '#controls button.fixed[title="Enter / end turn"]';
    await page.tap(sel, { timeout: 1000 }).catch(() => {});
    return null;
  }, 30000, 700);
  check(!!s, `${name}: game reaches the map with unit orders`, (await state()).contextActions.join(','));
  await sleep(400);
  const labels = await ctxButtons();
  check(labels.length > 0 && labels.every(l => s.contextActions.includes(l)) && labels.includes('Orders') && !labels.includes('\u2191'),
    `${name}: map context actions rendered as buttons (directions on the d-pad)`, labels.join(','));
  await page.screenshot({ path: `${OUT}/${tag}-${w}x${h}-map.png` });

  // The Menu context button opens the menu bar, whose drop-down items fill the choice panel (pager to the next
  // menu); then the d-pad moves the active unit. The game must not move or resize when the menu's choices
  // replace the unit orders.
  const mapRect = await rect();
  await tapButton('#controls button.ctx[title="Menu"]');
  check(await rect() === mapRect, `${name}: game area stays put when the menu's choices appear`, `${mapRect} → ${await rect()}`);
  await checkChoices(page, `${name} GAME menu`, ['Save Game', 'Load Game']);
  await page.screenshot({ path: `${OUT}/${tag}-${w}x${h}-menu.png` });
  s = await state();
  check(s.contextActions.join() === 'Close', `${name}: Menu opens the menu bar (only Close offered)`, s.contextActions.join(','));
  await tapButton('#choices .pager button:last-child');
  await checkChoices(page, `${name} next menu via the pager`, []);
  check((await state()).choices?.length > 0 && !(await state()).choices.includes('Save Game'), `${name}: pager switches to the next menu`);
  await tapButton('#choices .pager button:first-child');
  await pick('Save Game');
  await waitFor(async () => (await state()).choices?.filter(c => /EMPTY/.test(c)).length >= 1, 5000);
  await checkChoices(page, `${name} save slots`, ['(EMPTY)']);
  await page.screenshot({ path: `${OUT}/${tag}-${w}x${h}-choices-slots.png` });
  await tapButton('#controls button[title="Cancel"], #controls button[title="Esc"]');
  await waitFor(async () => !(await state()).choices, 5000);
  if ((await state()).contextActions.join() === 'Close') await tapButton('#controls button.ctx[title="Close"]');
  check((await state()).contextActions.includes('Orders'), `${name}: Close shuts the menu bar`);
  n0 = (await state()).recentInput.length;
  const before = (await state()).frameHash;
  await tapButton('#dpad button[data-key="4"]');
  await sleep(1500);
  check((await state()).frameHash !== before, `${name}: d-pad ← moves the ship (map changes)`);

  if (h < w) {
    // Same game at the other phone/tablet sizes; then a stress case with many context actions.
    for (const [vw, vh] of [[667, 375], [844, 390], [390, 844], [360, 640], [1024, 768], [768, 1024]]) {
      await page.setViewportSize({ width: vw, height: vh });
      await sleep(400);
      await checkLayout(page, `map ${vw}×${vh}`);
      await page.screenshot({ path: `${OUT}/layout-${vw}x${vh}-map.png` });
    }
    const many = ['Orders', 'Build colony', 'Plow', 'Road', 'Clear forest', 'Fortify', 'Sentry', 'Wait for next unit', 'Go to Port…',
      'Begin Trade Route…', 'Disband', 'Activate', 'Center view', 'Menu', 'Done'].map((label, i) => ({ label, key: label === 'Menu' ? 0x200 : 0x61 + i }));
    for (const [vw, vh] of [[667, 375], [360, 640]]) {
      await page.setViewportSize({ width: vw, height: vh });
      await page.evaluate(m => { colz.controls.setContextActions(m); colz.layout(); }, many);
      await sleep(300);
      await checkLayout(page, `stress ${many.length} actions ${vw}×${vh}`);
      await page.screenshot({ path: `${OUT}/layout-${vw}x${vh}-stress.png` });
    }
    await page.setViewportSize({ width: w, height: h });
  }
  check(errors.length === 0, `${name}: no page errors`, errors.join('; '));
  await ctx.close();
}

// ---------- saves per browser + server restart ----------
{
  const { ctx, page, errors } = await open('saves/restart', { viewport: { width: 1000, height: 700 } });
  const id = await page.evaluate(() => colz.clientId());
  const session = await page.evaluate(() => colz.session);
  check((await serverSession(session))?.persistentSaves === true && /^[A-Za-z0-9_-]{16,64}$/.test(id), 'saves: session uses the browser\'s persistent save folder');
  await page.click('#btn-saves');
  await page.waitForSelector('#saves:not([hidden])');
  await page.setInputFiles('#saves-file', { name: 'mygame.sav', mimeType: 'application/octet-stream', buffer: Buffer.from([1, 2, 3, 4]) });
  const listed = await waitFor(() => page.evaluate(() => [...document.querySelectorAll('#saves-list li span')].map(e => e.title).join()), 4000);
  check(listed === 'Colony00.sav', 'saves: upload via the dialog lands in slot 1', listed);
  await page.screenshot({ path: `${OUT}/saves-dialog.png` });
  await page.click('#saves-close');

  // The server going away (debug hook = what shutdown does): the client shows it, reconnects, gets a new session.
  await fetch(`${BASE}/debug/restart-sessions`, { method: 'POST' });
  const shown = await waitFor(() => page.evaluate(() => !document.querySelector('#overlay').hidden && document.querySelector('#overlay-text').textContent), 3000);
  check(/restarting/i.test(shown || ''), 'restart: client shows "Server restarting"', shown || '');
  const next = await waitFor(() => page.evaluate(s => colz.session && colz.session !== s && document.querySelector('#overlay').hidden && colz.session, session), 10000);
  const toastText = await page.evaluate(() => !document.querySelector('#toast').hidden && document.querySelector('#toast').textContent);
  check(!!next && /saved games are kept/.test(toastText || ''), 'restart: reconnects into a new session and says saves are kept', toastText || '');
  await page.screenshot({ path: `${OUT}/restart-toast.png` });
  const r = await fetch(`${BASE}/api/saves/Colony00.sav`, { headers: { 'X-Colonization-Client': id } });
  check(r.ok && Buffer.from(await r.arrayBuffer()).equals(Buffer.from([1, 2, 3, 4])), 'saves: still there for the new session');
  await fetch(`${BASE}/api/saves/Colony00.sav`, { method: 'DELETE', headers: { 'X-Colonization-Client': id } });
  check(errors.length === 0, 'saves/restart: no page errors', errors.join('; '));
  await ctx.close();
}

await browser.close();
console.log(failures ? `${failures} check(s) failed` : 'all checks passed');
console.log(`screenshots: ${OUT}`);
process.exit(failures ? 1 : 0);
