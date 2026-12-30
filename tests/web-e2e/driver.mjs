// Interactive QA driver: keeps one emulated browser open and executes commands sent over HTTP, so a game can be
// played step by step (touch or mouse) while looking at screenshots. Not part of the automated e2e.
//   BASE=http://127.0.0.1:5080 PORT=5199 node driver.mjs
//   curl -s localhost:5199 -d '{"cmd":"open","device":"iPhone 13 landscape"}'
//   curl -s localhost:5199 -d '{"cmd":"tap","x":160,"y":100}'          (game coordinates)
//   curl -s localhost:5199 -d '{"cmd":"btn","title":"OK"}'              (on-screen button by title)
//   curl -s localhost:5199 -d '{"cmd":"shot","name":"step1"}'           (page + native 320×200 canvas)
// Commands: open, choice, choices, tap, long, drag, pinch, btn, key, type, click (mouse), shot, state, eval, viewport, close.
import { chromium, devices } from 'playwright-core';
import { createServer } from 'node:http';
import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import { resolve } from 'node:path';

const BASE = process.env.BASE ?? 'http://127.0.0.1:5080';
const OUT = resolve(process.env.OUT ?? '../../artifacts/web-screenshots/play');
const CHROME = process.env.CHROME ?? ['/usr/local/bin/google-chrome', '/usr/bin/google-chrome', '/usr/bin/chromium'].find(existsSync);
mkdirSync(OUT, { recursive: true });
const sleep = ms => new Promise(r => setTimeout(r, ms));

const browser = await chromium.launch({ executablePath: CHROME, headless: true, args: ['--autoplay-policy=no-user-gesture-required', '--no-sandbox'] });
let ctx = null, page = null, cdp = null, errors = [];

async function g2c(x, y) {
  return page.evaluate(([x, y]) => {
    const r = document.querySelector('#screen').getBoundingClientRect();
    return { x: r.left + (x + 0.5) * r.width / 320, y: r.top + (y + 0.5) * r.height / 200 };
  }, [x, y]);
}
const touch = (type, pts) => cdp.send('Input.dispatchTouchEvent', { type, touchPoints: pts.map((p, i) => ({ x: p.x, y: p.y, id: i })) });
async function server() {
  const id = await page.evaluate(() => colz.session);
  return (await (await fetch(`${BASE}/debug/sessions`)).json()).find(s => s.id === id);
}

const commands = {
  async open({ device, width, height, query = '', touch: t }) {
    if (ctx) await ctx.close();
    errors = [];
    const opts = device ? { ...devices[device] } : { viewport: { width: width ?? 1280, height: height ?? 800 } };
    if (t !== undefined) Object.assign(opts, { hasTouch: t, isMobile: t });
    ctx = await browser.newContext(opts);
    page = await ctx.newPage();
    page.on('pageerror', e => errors.push(String(e)));
    page.on('console', m => { if (m.type() === 'error' || m.type() === 'warning') errors.push(m.text()); });
    await page.goto(`${BASE}/${query}`);
    await page.waitForFunction(() => window.colz?.stats.frames > 0, null, { timeout: 15000 });
    cdp = opts.hasTouch ? await ctx.newCDPSession(page) : null;
    return { viewport: page.viewportSize(), session: await page.evaluate(() => colz.session) };
  },
  async tap({ x, y, ms = 60, jitter = 0 }) {
    const p = await g2c(x, y);
    await touch('touchStart', [p]); await sleep(ms);
    if (jitter) { await touch('touchMove', [{ x: p.x + jitter, y: p.y + jitter }]); await sleep(20); }
    await touch('touchEnd', []);
    await sleep(300);
  },
  async long({ x, y }) { const p = await g2c(x, y); await touch('touchStart', [p]); await sleep(700); await touch('touchEnd', []); await sleep(300); },
  async drag({ x1, y1, x2, y2, steps = 10, hold = 0 }) {
    const a = await g2c(x1, y1), b = await g2c(x2, y2);
    await touch('touchStart', [a]); if (hold) await sleep(hold);
    for (let i = 1; i <= steps; i++) { await touch('touchMove', [{ x: a.x + (b.x - a.x) * i / steps, y: a.y + (b.y - a.y) * i / steps }]); await sleep(25); }
    await sleep(100); await touch('touchEnd', []); await sleep(300);
  },
  async pinch({ x = 160, y = 100, out = false }) {
    const c = await g2c(x, y), s = out ? -1 : 1;
    await touch('touchStart', [{ x: c.x - 40, y: c.y }, { x: c.x + 40, y: c.y }]);
    for (let i = 1; i <= 8; i++) { const d = 40 + s * i * 5; await touch('touchMove', [{ x: c.x - d, y: c.y }, { x: c.x + d, y: c.y }]); await sleep(25); }
    await touch('touchEnd', []); await sleep(300);
  },
  async click({ x, y, button = 'left', double }) { const p = await g2c(x, y); await page.mouse.click(p.x, p.y, { button, clickCount: double ? 2 : 1 }); await sleep(250); },
  async rhold({ x1, y1, path = [], shot }) {
    const a = await g2c(x1, y1);
    await page.mouse.move(a.x, a.y); await page.mouse.down({ button: 'right' }); await sleep(300);
    for (const [x, y] of path) { const b = await g2c(x, y); await page.mouse.move(b.x, b.y, { steps: 8 }); await sleep(300); }
    if (shot) await page.screenshot({ path: `${OUT}/${shot}-page.png` });
    await page.mouse.up({ button: 'right' }); await sleep(400);
  },
  async mdrag({ x1, y1, x2, y2 }) {
    const a = await g2c(x1, y1), b = await g2c(x2, y2);
    await page.mouse.move(a.x, a.y); await page.mouse.down(); await page.mouse.move(b.x, b.y, { steps: 10 }); await page.mouse.up(); await sleep(300);
  },
  async btn({ title, sel, times = 1 }) {
    sel ??= `#controls button[title="${title}"], #toolbar button[title="${title}"]`;
    for (let i = 0; i < times; i++) { await page.tap(sel, { timeout: 3000 }); await sleep(350); }
  },
  // Taps a choice-panel row by label (substring) or index with a real touch; returns the panel state.
  async choice({ label, index }) {
    const r = await page.evaluate(([label, index]) => {
      const rows = [...document.querySelectorAll('#choices .list button')];
      const b = label != null ? rows.find(b => b.textContent.includes(label)) : rows[index];
      if (!b) return null;
      b.scrollIntoView({ block: 'nearest' });
      const q = b.getBoundingClientRect();
      return { x: q.left + q.width / 2, y: q.top + q.height / 2 };
    }, [label, index]);
    if (!r) throw new Error(`no choice ${label ?? index}`);
    await touch('touchStart', [r]); await sleep(60); await touch('touchEnd', []); await sleep(500);
    return commands.choices();
  },
  async choices() {
    return page.evaluate(() => {
      const p = document.querySelector('#choices');
      return { shown: !p.hidden, title: p.querySelector('.title').textContent,
        rows: [...p.querySelectorAll('.list button')].map(b => (b.disabled ? '-' : '') + (b.classList.contains('selected') ? '*' : '') + b.textContent),
        pager: [...p.querySelectorAll('.pager button')].map(b => b.textContent) };
    });
  },
  async key({ key, times = 1 }) { for (let i = 0; i < times; i++) { await page.keyboard.press(key); await sleep(150); } },
  async type({ text }) { await page.keyboard.insertText(text); await sleep(300); },
  async wait({ ms }) { await sleep(ms); },
  async shot({ name }) {
    await page.screenshot({ path: `${OUT}/${name}.png` });
    // Game area at exactly 3× (pixel (x, y) of this image = game coordinate (x/3, y/3)).
    const data = await page.evaluate(() => {
      const c = document.createElement('canvas'); c.width = 960; c.height = 600;
      const g = c.getContext('2d'); g.imageSmoothingEnabled = false;
      g.drawImage(document.querySelector('#screen'), 0, 0, 960, 600);
      return c.toDataURL('image/png');
    });
    writeFileSync(`${OUT}/${name}-game.png`, Buffer.from(data.split(',')[1], 'base64'));
    return { files: [`${OUT}/${name}.png`, `${OUT}/${name}-game.png`] };
  },
  async state() {
    const s = await server();
    const c = await page.evaluate(() => ({ buttons: [...document.querySelectorAll('#controls button, #toolbar button')].filter(b => b.offsetParent).map(b => b.title), stats: colz.stats, audio: colz.audio, input: colz.input, vp: colz.viewport }));
    return { ...c, actions: s?.contextActions, textInput: s?.textInput, ticks: s?.ticks, recent: s?.recentInput.slice(-8), framesSent: s?.framesSent, bytesSent: s?.bytesSent, errors };
  },
  async eval({ js }) { return page.evaluate(js); },
  async viewport({ width, height }) { await page.setViewportSize({ width, height }); await sleep(400); return page.evaluate(() => ({ layout: document.querySelector('#controls').dataset.layout, vp: colz.viewport })); },
  async close() { await ctx?.close(); ctx = null; },
};

createServer(async (req, res) => {
  let body = '';
  for await (const c of req) body += c;
  const steps = body.trim().startsWith('[') ? JSON.parse(body) : [JSON.parse(body || '{}')];
  const results = [];
  try {
    for (const s of steps) results.push(await commands[s.cmd](s) ?? 'ok');
    res.end(JSON.stringify(results.length === 1 ? results[0] : results, null, 1));
  } catch (e) { res.statusCode = 500; res.end(String(e.stack ?? e)); }
}).listen(Number(process.env.PORT ?? 5199), () => console.log('driver ready'));
