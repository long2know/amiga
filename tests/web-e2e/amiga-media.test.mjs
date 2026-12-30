import test from 'node:test';
import assert from 'node:assert/strict';
import { prepareMedia, maxDisks, kickstartName } from '../../src/Colonization.Web/wwwroot/emulator/media.js';
import { zip, whdInstall } from './amiga-fixtures.mjs';

const detectMedia = async file => (await prepareMedia([file])).type;

test('accepts standard DD and HD ADF sizes without requiring an AmigaDOS boot block', async () => {
  for (const size of [880, 1760, 82 * 11])
    assert.equal(await detectMedia(new File([Buffer.alloc(size * 1024)], 'custom.ADF')), 'adf');
  await assert.rejects(detectMedia(new File(['short'], 'disk.adf')), /880/);
  await assert.rejects(detectMedia(new File(['other'], 'disk.lha')), /ADF.*WHDLoad/);
});

test('reads both generations of UAE extended ADF and rejects a truncated track', async () => {
  const trackSize = 11 * 512;
  const old = Buffer.alloc(8 + 160 * (4 + trackSize));
  old.write('UAE--ADF');
  for (let i = 0; i < 160; i++) old.writeUInt16BE(trackSize, 8 + i * 4 + 2);
  const modern = Buffer.alloc(12 + 164 * (12 + trackSize));
  modern.write('UAE-1ADF');
  modern.writeUInt16BE(164, 10);
  for (let i = 0; i < 164; i++) {
    modern.writeUInt32BE(trackSize, 12 + i * 12 + 4);
    modern.writeUInt32BE(trackSize * 8, 12 + i * 12 + 8);
  }
  for (const disk of [old, modern]) {
    assert.equal(await detectMedia(new File([disk], 'disk.adf')), 'adf');
    await assert.rejects(detectMedia(new File([disk.subarray(0, -1)], 'disk.adf')), /extended ADF/);
  }
});

test('recognizes nested installed WHDLoad folders and root-level disk installs', async () => {
  for (const data of [
    whdInstall(),
    zip('Game.info', 'Game/Game.Slave', 'Game/Data/level.1'),
    zip('game.SLAVE', 'Disk.1'),
    zip('game.slave', 'levels.bin'),
    zip('game.slave', 'data/level.adf'),
    zip('./Installed/Game.Slave', './Installed/Install.info', './Installed/data/files/one'),
  ]) {
    assert.equal(await detectMedia(new File([data], 'install.ZIP')), 'zip');
  }
});

test('sorts ADF sets naturally and preserves zipped floppy names and bytes', async () => {
  const disks = [10, 2, 1].map(n => new File([Buffer.alloc(880 * 1024, n)], `disk${n}.ADF`));
  const packed = zip(...await Promise.all(disks.map(async f => [f.name, Buffer.from(await f.arrayBuffer())])));
  for (const files of [disks, [new File([packed], 'disks.zip')]]) {
    const result = await prepareMedia(files);
    assert.deepEqual(result.disks.map(f => f.name), ['disk1.ADF', 'disk2.ADF', 'disk10.ADF']);
    assert.deepEqual(await Promise.all(result.disks.map(async f => new Uint8Array(await f.arrayBuffer())[0])), [1, 2, 10]);
  }
  await assert.rejects(prepareMedia([disks[0], new File([packed], 'more.zip')]), /together/);
  await assert.rejects(prepareMedia(Array(maxDisks + 1).fill(disks[0])), /up to/);
  await assert.rejects(prepareMedia([new File([zip('bad.adf')], 'bad.zip')]), /ADF/);
  packed[packed.indexOf(Buffer.from('PK\x01\x02')) + 16] ^= 1;
  await assert.rejects(prepareMedia([new File([packed], 'bad-checksum.zip')]), /damaged/);
});

test('rejects installer scripts, metadata-only packages, and ZIPs missing a slave', async () => {
  const detect = (...names) => detectMedia(new File([zip(...names)], 'game.zip'));
  await assert.rejects(detect('Game/Install', 'Game/game.slave', 'Game/RawDIC', 'Game/ReadMe'), /installer/);
  await assert.rejects(detect('Game/game.slave', 'Game/Game.info', 'Other/Disk.1'), /game data/);
  await assert.rejects(detect('game.slave', 'Data/ReadMe', 'Data/Icon.info'), /game data/);
  await assert.rejects(detect('Game/data/level', 'Game/game.slave.info'), /\.slave/);
});

test('reports damaged ZIPs instead of passing them through to the emulator', async () => {
  const data = zip('game.slave', 'data/level');
  const brokenHeader = Buffer.from(data);
  brokenHeader[0] = 0;
  for (const bytes of [Buffer.from('not a zip'), data.subarray(0, -1), brokenHeader])
    await assert.rejects(detectMedia(new File([bytes], 'game.zip')), /damaged or incomplete/);
});

test('defaults to AROS and mounts a local Kickstart only for the matching machine', () => {
  assert.equal(kickstartName(undefined, 'A1200'), 'aros');
  const rom = new File([Buffer.alloc(512 * 1024)], 'local.rom');
  assert.equal(kickstartName(rom, 'A1200'), 'kick40068.A1200');
  assert.throws(() => kickstartName(rom, 'A500'), /256 KiB/);
  assert.throws(() => kickstartName(new File([rom], 'kick40063.A600'), 'A1200'), /A1200/);
});
