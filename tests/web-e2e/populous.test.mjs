import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { openDisk } from '../../src/Colonization.Web/wwwroot/populous/disk.js';

test('rejects unrelated or truncated floppy images', () => {
  assert.throws(() => openDisk(new ArrayBuffer(128)), /Populous/);
  assert.throws(() => openDisk(new ArrayBuffer(901120)), /Populous/);
});

test('Populous OFS boot copy and conquest names', { skip: !process.env.POPULOUS_ADF }, () => {
  const image = readFileSync(process.env.POPULOUS_ADF);
  const original = Buffer.from(image);
  const disk = openDisk(image.buffer);
  const boot = Buffer.from(disk.bootImage());
  assert.deepEqual(image, original);
  assert.ok(boot.includes('            \npopulous.prg\n'));
  const offset = Math.floor(boot.indexOf('populous.prg\n') / 512) * 512;
  let sum = 0;
  for (let i = 0; i < 512; i += 4) sum = (sum + boot.readUInt32BE(offset + i)) >>> 0;
  assert.equal(sum, 0);
  assert.equal(disk.worldName(0), 'GENESIS');
  assert.equal(disk.worldName(1), 'HURTOUTORD');
  assert.equal(disk.worldName(494), 'WEAVUSPERT');
  assert.throws(() => disk.worldName(495), RangeError);
});
