import assert from 'node:assert/strict';
import { chromium } from 'playwright-core';

const base = process.env.BASE || 'http://localhost:5080/amiga/populous/';
const browser = await chromium.launch({
  executablePath: process.env.CHROME,
  args: ['--enable-unsafe-swiftshader', '--use-angle=swiftshader']
});

async function checkFilter(page, shader, source = '#screen') {
  const result = await page.evaluate(async selector => {
    const { display } = await import('./play.js');
    await display.queue;
    const f = display.active;
    if (!f?.gl) return { error: display.status || display.activeName };
    const rect = c => {
      const { x, y, width, height } = c.getBoundingClientRect();
      return [x, y, width, height];
    };
    // Read in the same task as rendering: the WebGL drawing buffer isn't preserved.
    f.render();
    const sample = document.createElement('canvas').getContext('2d');
    sample.drawImage(f.canvas, 0, 0, 80, 50);
    return {
      error: f.gl.getError(), chain: f.stats.filter,
      colours: new Set(new Uint32Array(sample.getImageData(0, 0, 80, 50).data.buffer)).size,
      overlay: rect(f.canvas), input: rect(document.querySelector(selector)),
      size: [f.canvas.width, f.canvas.height], dpr: devicePixelRatio
    };
  }, source);
  assert.equal(result.error, 0);
  assert.match(result.chain, shader);
  assert.ok(result.colours > 8, `${result.chain} drew a blank frame`);
  assert.deepEqual(result.overlay, result.input);
  assert.deepEqual(result.size, result.input.slice(2).map(n => Math.round(n * result.dpr)));
}

try {
  const page = await browser.newPage({ viewport: { width: 1200, height: 800 }, deviceScaleFactor: 1.25 });
  page.setDefaultTimeout(12000);
  const errors = [], states = [], commands = [];
  let socket;
  page.on('pageerror', e => errors.push(e.message));
  page.on('request', req => {
    if (/runtime\/|\.wasm|\.adf|\/hdpack\/|\/js\/enhanced\//.test(req.url())) errors.push(req.url());
  });
  page.on('websocket', ws => {
    socket = ws;
    ws.on('framesent', ({ payload }) => commands.push(JSON.parse(payload)));
    ws.on('framereceived', ({ payload }) => {
      if (typeof payload === 'string') states.push(JSON.parse(payload));
    });
  });
  await page.goto(base);
  await page.waitForSelector('#title:visible');
  assert.equal(await page.locator('#title').getAttribute('data-render-mode'), 'original');
  assert.equal(await page.locator('.render-layer').count(), 0);
  await page.fill('#world', '494');
  assert.equal(await page.inputValue('#code'), 'WEAVUSPERT');
  await page.fill('#code', 'GENESIS');
  assert.equal(await page.inputValue('#world'), '0');
  await page.click('#play');
  await page.waitForSelector('#game:visible');
  await page.waitForFunction(() => document.querySelector('#screen').getContext('2d').getImageData(0,0,1,1).data[3]);
  await page.click('#pause');
  await page.waitForFunction(() => document.querySelector('#pause').textContent === 'Resume');
  const canvas = page.locator('#screen');
  if (process.env.SHOT) await canvas.screenshot({ path: process.env.SHOT });
  const ticks = states.at(-1).ticks;
  const original = await canvas.evaluateHandle(c => new Uint32Array(c.getContext('2d').getImageData(0, 0, 320, 200).data.buffer));
  const compare = () => canvas.evaluate((c, source) => {
    const pixels = new Uint32Array(c.getContext('2d').getImageData(0, 0, c.width, c.height).data.buffer);
    const k = c.width / 320, center = Math.floor(k / 2) * (c.width + 1);
    let changed = 0, detail = 0;
    for (let y = 0; y < 200; y++) for (let x = 0; x < 320; x++) {
      const p = k * (y * c.width + x), colour = source[y * 320 + x];
      if (pixels[p + center] !== colour) changed++;
      if (x > 135 && x < 245 && y > 90 && y < 160 && pixels[p] !== colour) detail++;
    }
    return { changed, detail };
  }, original);
  const mode = value => page.check(`input[name=display-mode][value=${value}]`);
  await page.click('#btn-settings');
  await mode('filtered');
  await checkFilter(page, /^xbrz-freescale$/);
  await page.check('input[value=integer]');
  await page.selectOption('#settings-scale', '2');
  await page.check('#settings-crt');
  await checkFilter(page, /^xbrz-freescale\+crt-overlay$/);
  assert.equal(await canvas.evaluate(c => Math.round(c.getBoundingClientRect().width * devicePixelRatio) % 320), 0);
  await page.uncheck('#settings-crt');
  for (const [filter, shader] of [['scalefx', /scalefx-pass4/], ['omniscale', /^omniscale$/],
    ['crt', /^crt-lottes$/], ['smooth', /^stock$/]]) {
    await page.selectOption('#settings-filter', filter);
    await checkFilter(page, shader);
  }
  await mode('original');
  await page.waitForSelector('.render-layer', { state: 'detached' });
  assert.deepEqual(await compare(), { changed: 0, detail: 0 });
  await mode('enhanced');
  await page.waitForSelector('#screen[width="960"][height="600"]');
  assert.equal(states.at(-1).frameScale, 3);
  assert.equal(states.at(-1).ticks, ticks);
  const sprites = await compare();
  assert.equal(sprites.changed, 0, 'original pixel centres must stay aligned');
  assert.ok(sprites.detail > 50, 'terrain should contain new subpixel detail, not 3× pixel blocks');
  await original.dispose();
  await page.click('#settings-close');

  async function click(x, y, button = 'left') {
    await canvas.scrollIntoViewIfNeeded();
    const box = await canvas.boundingBox();
    const px = box.x + (x + .5) * box.width / 320, py = box.y + (y + .5) * box.height / 200;
    const response = socket.waitForEvent('framereceived', ({ payload }) => typeof payload === 'string');
    await page.mouse.click(px, py, { button });
    const state = JSON.parse((await response).payload);
    const cursor = await page.locator('#pointer').boundingBox();
    assert.ok(Math.abs(cursor.x + cursor.width / 2 - px) < 1 && Math.abs(cursor.y + cursor.height / 2 - py) < 1);
    assert.deepEqual(commands.at(-1), { action: button === 'left' ? 'click' : 'right', x, y });
    return state;
  }
  const travel = await click(64, 32);
  assert.equal(travel.left, 28);
  await page.click('#btn-settings');
  await mode('filtered');
  await page.selectOption('#settings-filter', 'xbrz');
  await page.check('#settings-crt');
  await page.check('input[value=fit]');
  await page.click('#settings-close');
  await page.waitForSelector('#screen[width="320"] + .render-layer:visible');
  await page.setViewportSize({ width: 1311, height: 659 });
  await checkFilter(page, /^xbrz-freescale\+crt-overlay$/);
  const raised = await click(192, 136);
  assert.ok(raised.mana[0] < travel.mana[0]);
  await click(192, 136, 'right');
  await page.click('#save');
  await page.waitForFunction(() => document.querySelector('#status').textContent === 'Saved');
  const saved = states.at(-1);
  await page.reload();
  await page.waitForSelector('#title:visible');
  await checkFilter(page, /^xbrz-freescale\+crt-overlay$/, '#title');
  const preferences = await page.evaluate(() => JSON.parse(localStorage.getItem('populous.display')));
  assert.equal(preferences.scaling, 'fit');
  assert.equal(preferences.scale, 2);
  assert.equal(await page.evaluate(() => localStorage.getItem('colz.display')), null);
  await page.goto(`${base}?display=original`);
  await page.waitForSelector('#title[data-render-mode=original]:visible');
  assert.deepEqual(await page.evaluate(() => JSON.parse(localStorage.getItem('populous.display'))), preferences);
  await page.goto(base);
  await page.click('#resume');
  await page.waitForFunction(() => document.querySelector('#status').textContent === 'Loaded');
  assert.deepEqual(states.at(-1).mana, saved.mana);
  assert.equal(states.at(-1).ticks, saved.ticks);
  await checkFilter(page, /^xbrz-freescale\+crt-overlay$/);
  await page.evaluate(() => document.querySelector('.render-layer').getContext('webgl2').getExtension('WEBGL_lose_context').loseContext());
  await page.waitForSelector('#display-alert:visible');
  assert.equal(await canvas.getAttribute('data-render-mode'), 'original');
  assert.equal(await page.locator('.render-layer').count(), 0);
  await page.click('#back');
  await page.click('#btn-settings');
  await mode('enhanced');
  await page.click('#settings-close');
  await page.selectOption('#mode', 'paint');
  await page.selectOption('#theme', { index: 2 });
  await page.click('#play');
  await page.waitForSelector('#screen[width="960"]');
  await page.click('#tree');
  await page.waitForFunction(() => document.querySelector('#tree').ariaPressed === 'true');
  assert.equal(states.at(-1).ticks, 0);
  await page.click('#paint');
  await page.waitForSelector('#brushes', { state: 'hidden' });
  await page.click('#back');
  await page.selectOption('#mode', 'host');
  await page.click('#play');
  await page.waitForSelector('#roomInfo:visible');
  const room = states.at(-1).code;
  assert.ok(states.at(-1).waiting);
  const other = await browser.newPage();
  other.setDefaultTimeout(7000);
  other.on('pageerror', e => errors.push(e.message));
  await other.goto(`${base}?filter=smooth`);
  await other.selectOption('#mode', 'join');
  await other.fill('#room', room);
  await other.click('#play');
  await other.waitForSelector('#game:visible');
  await checkFilter(other, /^stock$/);
  assert.equal(await other.locator('#screen').getAttribute('width'), '320');
  assert.equal(states.at(-1).frameScale, 3);
  await other.fill('#chat', 'Ready');
  await other.press('#chat', 'Enter');
  await page.waitForFunction(() => document.querySelector('#status').textContent === 'Opponent: Ready');
  assert.ok(!states.at(-1).waiting);
  const left = states.at(-1).left;
  await other.click('#enemy');
  await other.click('#fight');
  await other.waitForFunction(() => document.querySelector('#fight').ariaPressed === 'true');
  assert.equal(states.at(-1).order, 'settle');
  assert.equal(states.at(-1).left, left);
  other.once('dialog', d => d.accept());
  await other.click('#surrender');
  await page.waitForSelector('#result[open]');
  await other.waitForSelector('#result[open] .render-layer:visible');
  assert.equal(states.at(-1).winner, 0);
  const software = await chromium.launch({ executablePath: process.env.CHROME, args: ['--disable-webgl'] });
  try {
    const fallback = await software.newPage();
    fallback.on('pageerror', e => errors.push(e.message));
    await fallback.goto(`${base}?display=filtered`);
    await fallback.waitForSelector('#title[data-render-mode=original]:visible');
    assert.match(await fallback.textContent('#display-alert'), /original graphics/i);
    await fallback.click('#btn-settings');
    assert.ok(await fallback.isDisabled('input[value=filtered]'));
    assert.ok(await fallback.isEnabled('input[value=enhanced]'));
  } finally { await software.close(); }
  assert.deepEqual(errors, []);
  console.log('Populous filters, 3× sprites, scaling, fallback, sculpting, saves, paint and two-player game passed.');
} finally { await browser.close(); }
