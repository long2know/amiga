// Run against the staged web host. No game, Kickstart ROM or native asset pack is required.
import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import { setTimeout as wait } from 'node:timers/promises';
import { chromium } from 'playwright-core';
import { whdInstall, zip } from './amiga-fixtures.mjs';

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

async function centerPixel(page) {
  const { width, height } = page.viewportSize();
  const png = await page.screenshot({ clip: { x: width / 2, y: height / 2, width: 1, height: 1 } });
  return page.evaluate(async bytes => {
    const image = await createImageBitmap(new Blob([new Uint8Array(bytes)], { type: 'image/png' }));
    const ctx = new OffscreenCanvas(1, 1).getContext('2d');
    ctx.drawImage(image, 0, 0);
    image.close();
    return [...ctx.getImageData(0, 0, 1, 1).data];
  }, [...png]);
}

const browser = await chromium.launch({ executablePath, args: ['--enable-unsafe-swiftshader'] });
try {
  const page = await browser.newPage({ viewport: { width: 960, height: 660 } });
  async function expectPixel(expected, label, timeout = 45000) {
    const deadline = Date.now() + timeout;
    let pixel;
    do {
      await wait(500);
      pixel = await centerPixel(page);
    } while (pixel.join() !== expected.join() && Date.now() < deadline);
    assert.deepEqual(pixel, expected, label);
  }
  const errors = [];
  page.on('pageerror', error => errors.push(error.message));
  await page.route(/^https?:/, async route => {
    const request = route.request();
    if (new URL(request.url()).origin !== new URL(base).origin || request.method() !== 'GET') {
      errors.push(`${request.method()} ${request.url()}`);
      return route.abort();
    }
    await route.continue();
  });
  await page.goto(`${base}/`);
  await page.click('a[href="emulator/"]');
  for (const [name, buffer, expected] of [
    ['Color.adf', bootDisk(), [34, 187, 221, 255]],
    ['Disks.zip', zip(['Disk 2.adf', Buffer.alloc(901120)], ['Disk 1.adf', bootDisk()]), [34, 187, 221, 255]],
    ['Signal.zip', whdInstall(), [221, 51, 34, 255]],
  ]) {
    await page.setInputFiles('#media', { name, mimeType: 'application/octet-stream', buffer });
    await page.click('#play');
    for (const attempt of ['initial boot', 'reset']) {
      if (attempt === 'reset') await page.click('#reset');
      await page.waitForSelector('#reset:enabled');
      await expectPixel(expected, `${name}: unexpected display after ${attempt}`);
      if (attempt === 'initial boot' && name !== 'Signal.zip') {
        const machine = page.frames().find(f => f.parentFrame());
        if (name === 'Color.adf') {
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
  assert.deepEqual(errors, []);
  console.log('Local ADF, DF0 insertion, ZIP disk sets, WHDLoad and reset passed with AROS.');
} finally {
  await browser.close();
}
