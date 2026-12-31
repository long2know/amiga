// Run against the staged web host. No game, Kickstart ROM or native asset pack is required.
import assert from 'node:assert/strict';
import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { setTimeout as wait } from 'node:timers/promises';
import { gzipSync } from 'node:zlib';
import { chromium } from 'playwright-core';
import { blankCd, hardDisk, whdInstall, zip } from './amiga-fixtures.mjs';

const base = process.env.BASE ?? 'http://127.0.0.1:5080/amiga';
const executablePath = process.env.CHROME ?? ['/usr/local/bin/google-chrome', '/usr/bin/google-chrome', '/usr/bin/chromium'].find(existsSync);

function bootDisk() {
  const disk = Buffer.alloc(880 * 1024);
  disk.write('DOS');
  disk.writeUInt32BE(880, 8);
  // This original bootblock selects DF0 and polls CIAA /CHNG. A disk change
  // turns the screen purple without a reboot or a command from the browser.
  Buffer.from([
    '33fc7fff00dff09a',                 // Stop OS interrupts from polling the drive.
    '33fc03ff00dff09633fc000000dff100', // Stop display DMA and clear the bitplanes.
    // Repeat one 320-pixel scanline: 64 white stripes on each side of a clear center.
    '207c00010000', '20fcaaaaaaaa'.repeat(4), '42984298', '20fcaaaaaaaa'.repeat(4),
    '33fc000000dff1fc33fc000000dff102', // Normal fetch mode, no horizontal scroll.
    '33fc2c8100dff08e33fc2cc100dff090', // PAL display window.
    '33fc003800dff09233fc00d000dff094', // Fetch 40 bytes per line.
    '23fc0001000000dff0e033fcffd800dff108', // BPL1 at $10000, modulo -40.
    '33fc0fff00dff18233fc120000dff10033fc830000dff096',
    '13fc00f700bfd100',                 // Select DF0.
    '0839000200bfe001670a',             // Test bit 2 of CIAA PRA.
    '33fc02bd00dff18060ec',             // Teal.
    '33fc0b4d00dff18060f6',             // Latch purple after the first change.
  ].join(''), 'hex').copy(disk, 12);
  let sum = 0;
  for (let i = 0; i < 1024; i += 4) {
    sum += disk.readUInt32BE(i);
    if (sum > 0xffffffff) sum -= 0xffffffff;
  }
  disk.writeUInt32BE(0xffffffff - sum, 4);
  return disk;
}

async function screenRow(page, full = false) {
  const { width, height } = page.viewportSize();
  const png = await page.screenshot({ clip: { x: full ? 0 : width / 2, y: height / 2, width: full ? width : 1, height: 1 } });
  return page.evaluate(async bytes => {
    const image = await createImageBitmap(new Blob([new Uint8Array(bytes)], { type: 'image/png' }));
    const ctx = new OffscreenCanvas(image.width, 1).getContext('2d');
    ctx.drawImage(image, 0, 0);
    image.close();
    return [...ctx.getImageData(0, 0, ctx.canvas.width, 1).data];
  }, [...png]);
}

async function expectStripes(page) {
  const row = await screenRow(page, true);
  let stripes = 0;
  for (let x = 4; x < row.length; x += 4) {
    if (row[x] > 220 && row[x - 4] <= 220) stripes++;
  }
  assert.equal(stripes, 128, 'The player lost single-pixel columns from the floppy display');
}

const browser = await chromium.launch({ executablePath, args: ['--enable-unsafe-swiftshader'] });
const mount = process.env.AMIGA_TEST_LIBRARY;
const folder = mkdtempSync(join(mount ?? tmpdir(), 'amiga-browser-'));
try {
  const images = new Map([
    ['A500/Color.ADZ', gzipSync(Buffer.concat([bootDisk(), Buffer.from([13])]))],
    ['A1200/Drive.hdz', gzipSync(Buffer.concat([hardDisk(), Buffer.from([13])]))],
    ['CD32/Blank.ChD', blankCd()],
  ]);
  for (const [name, bytes] of images) {
    mkdirSync(join(folder, name.split('/')[0]), { recursive: true });
    writeFileSync(join(folder, name), bytes);
  }
  writeFileSync(join(folder, 'Ignore.rom'), 'not a game');
  const page = await browser.newPage({ viewport: { width: 960, height: 660 } });
  async function expectPixel(expected, label, timeout = 45000) {
    const deadline = Date.now() + timeout;
    let pixel;
    do {
      await wait(500);
      pixel = await screenRow(page);
    } while (pixel.join() !== expected.join() && Date.now() < deadline);
    assert.deepEqual(pixel, expected, label);
  }
  const errors = [], downloads = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.route(/^https?:/, async route => {
    const request = route.request();
    if (new URL(request.url()).origin !== new URL(base).origin || request.method() !== 'GET') {
      errors.push(`${request.method()} ${request.url()}`);
      return route.abort();
    }
    if (request.url().startsWith(`${base}/emulator/library/`)) downloads.push(request.url());
    await route.continue();
  });
  await page.goto(`${base}/`);
  await page.click('a[href="emulator/"]');
  assert.equal(await page.evaluate(() => window.crossOriginIsolated), true);
  async function chooseImage(query, local = false) {
    await page.click('#browse summary');
    if (local) await page.setInputFiles('#folder', folder);
    await page.waitForSelector('#games:visible');
    await page.fill('#search', '');
    assert.equal(await page.locator('#games option').count(), images.size);
    await page.fill('#search', query);
    assert.equal(await page.locator('#games option').count(), 1);
    await page.selectOption('#games', { index: 0 });
    await page.click('#openGame');
    await page.waitForSelector('#browse:not([open])');
    await page.waitForSelector('#play:enabled');
  }
  if (mount) {
    await chooseImage('a500/');
    assert.equal(await page.inputValue('#model'), 'A500');
    assert.match(await page.textContent('#status'), /Color\.ADZ.*Floppy ready/);
    await chooseImage('hdz');
    assert.equal(await page.inputValue('#model'), 'A1200');
    assert.match(await page.textContent('#status'), /Drive\.hdz.*Hard drive ready/);
    await chooseImage('chd');
    assert.equal(await page.inputValue('#model'), 'CD32');
    assert.equal(await page.inputValue('#joyport'), 'joystick');
    assert.equal(await page.isDisabled('#model'), true);
    assert.equal(await page.locator('#cdFirmware').evaluate(e => e.hidden), false);
    assert.equal(downloads.length, 3);
    assert.equal(new Set(downloads).size, 3);
    await page.click('#play');
    await page.waitForSelector('#reset:enabled');
    await page.waitForFunction(() => {
      const emulator = window.frames[0].EJS_emulator;
      return emulator.fileName.endsWith('.chd') && emulator.gameManager.functions.getFrameNum() > 40;
    });
    await page.click('#back');
    await page.waitForSelector('#media:visible');
    console.log('Mounted ADZ/HDZ selection and CD32 CHD startup passed with AROS.');
  }
  for (const [name, buffer, expected] of [
    ['Color.adf', bootDisk(), [34, 187, 221, 255]],
    ['Disks.zip', zip(['Disk 2.adf', Buffer.alloc(901120)], ['Disk 1.adz', images.get('A500/Color.ADZ')]), [34, 187, 221, 255]],
    ['Signal.zip', whdInstall(), [221, 51, 34, 255]],
    ['Drive.zip', zip(['Game/Drive.HDF', hardDisk()]), [255, 221, 34, 255]],
    ['Drive.hdz', null, [255, 221, 34, 255]],
  ]) {
    if (name === 'Drive.hdz') {
      await chooseImage('hdz', true);
      assert.match(await page.textContent('#scanStatus'), /A1200\/Drive\.hdz$/);
    } else {
      await page.setInputFiles('#media', { name, mimeType: 'application/octet-stream', buffer });
    }
    await page.click('#play');
    for (const attempt of ['initial boot', 'reset']) {
      if (attempt === 'reset') await page.click('#reset');
      await page.waitForSelector('#reset:enabled');
      await expectPixel(expected, `${name}: unexpected display after ${attempt}`);
      if (attempt === 'initial boot' && (name === 'Color.adf' || name === 'Disks.zip')) {
        const machine = page.frames().find(f => f.parentFrame());
        await expectStripes(page);
        if (name === 'Color.adf') {
          const viewport = page.viewportSize();
          await page.setViewportSize({ width: 800, height: 720 });
          await machine.waitForFunction(() => {
            const { canvas } = window.EJS_emulator;
            return canvas.width === Math.round(innerWidth * devicePixelRatio)
              && canvas.height === Math.round(innerHeight * devicePixelRatio);
          }, null, { timeout: 5000 });
          await expectPixel(expected, 'The display did not recover after resizing', 5000);
          await expectStripes(page);
          await page.setViewportSize(viewport);
          await page.setInputFiles('#extra', { name: 'Bad.adf', mimeType: 'application/octet-stream', buffer: Buffer.alloc(128) });
          await page.waitForFunction(() => document.querySelector('#diskStatus').textContent.includes('ADF'));
          assert.equal(await page.inputValue('#disk'), '0');
          await expectPixel(expected, 'An invalid insertion interrupted the running disk', 2000);
          await page.setInputFiles('#extra', { name: 'Extra.adf', mimeType: 'application/octet-stream', buffer: Buffer.alloc(901120) });
        } else {
          await page.selectOption('#disk', '1');
        }
        await page.waitForFunction(() => document.querySelector('#disk').value === '1', null, { timeout: 5000 });
        assert.equal(await machine.evaluate(() => window.EJS_emulator.gameManager.getCurrentDisk()), 1);
        await expectPixel([187, 68, 221, 255], `${name}: DF0 did not signal a disk change`, 5000);
        assert.equal(machine.isDetached(), false);
        assert.equal(await page.inputValue('#disk'), '1');
        await page.selectOption('#disk', '0');
        assert.equal(await machine.evaluate(() => window.EJS_emulator.gameManager.getCurrentDisk()), 0);
      }
    }
    await page.click('#back');
    await page.waitForSelector('#media:visible');
  }
  for (const [name, bytes] of images) assert.deepEqual(readFileSync(join(folder, name)), bytes);
  assert.equal(downloads.length, mount ? 3 : 0);
  assert.deepEqual(errors, []);
  console.log('Floppies, DF0 insertion, WHDLoad, zipped HDF, HDZ and reset passed with AROS.');
} finally {
  await browser.close();
  rmSync(folder, { recursive: true });
}
