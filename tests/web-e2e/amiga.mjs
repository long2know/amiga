// Run against the staged web host. No game, Kickstart ROM or native asset pack is required.
import assert from 'node:assert/strict';
import { existsSync } from 'node:fs';
import { setTimeout as wait } from 'node:timers/promises';
import { chromium } from 'playwright-core';
import { whdInstall } from './amiga-fixtures.mjs';

const base = process.env.BASE ?? 'http://127.0.0.1:5080/amiga';
const executablePath = process.env.CHROME ?? ['/usr/local/bin/google-chrome', '/usr/bin/google-chrome', '/usr/bin/chromium'].find(existsSync);

function bootDisk() {
  const disk = Buffer.alloc(880 * 1024);
  disk.write('DOS');
  disk.writeUInt32BE(880, 8);
  // Our 68000 bootblock disables display DMA, clears the bitplanes and loops writing COLOR00 = $2bd.
  Buffer.from('33fc03ff00dff09633fc000000dff10033fc02bd00dff18060f6', 'hex').copy(disk, 12);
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
    ['Signal.zip', whdInstall(), [221, 51, 34, 255]],
  ]) {
    await page.setInputFiles('#media', { name, mimeType: 'application/octet-stream', buffer });
    await page.click('#play');
    for (const attempt of ['initial boot', 'reset']) {
      if (attempt === 'reset') await page.click('#reset');
      await page.waitForSelector('#reset:enabled');
      const deadline = Date.now() + 45000;
      let pixel;
      do {
        await wait(500);
        pixel = await centerPixel(page);
      } while (pixel.join() !== expected.join() && Date.now() < deadline);
      assert.deepEqual(pixel, expected, `${name}: unexpected display after ${attempt}`);
    }
    await page.click('#back');
    await page.waitForSelector('#media:visible');
  }
  assert.deepEqual(errors, []);
  console.log('Local ADF and WHDLoad ZIP both booted with AROS and rendered their test colors.');
} finally {
  await browser.close();
}
