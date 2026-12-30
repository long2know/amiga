import test from 'node:test';
import assert from 'node:assert/strict';
import { gzipSync } from 'node:zlib';
import { formatLabel, machineHint } from '../../src/Colonization.Web/wwwroot/emulator/library.js';
import { prepareMedia, maxDisks, kickstartName } from '../../src/Colonization.Web/wwwroot/emulator/media.js';
import { blankCd, zip, whdInstall } from './amiga-fixtures.mjs';

const detectMedia = async file => (await prepareMedia([file])).type;

test('indexes compressed Amiga disks and CD32 images without showing firmware or native packs', () => {
  assert.equal(formatLabel('Amiga/Level 2.ADZ'), 'Floppy');
  assert.equal(formatLabel('A1200/Boot.hDz'), 'Hard drive');
  assert.equal(formatLabel('CD32/Game.chd'), 'CD32');
  assert.equal(formatLabel('games/colonization-amiga.zip'), null);
  assert.equal(formatLabel('kick40060.CD32'), null);
  assert.equal(formatLabel('Game.chd.txt'), null);
  assert.equal(formatLabel('CD32/.hidden/game.chd'), null);
  assert.equal(machineHint('amiga/Amiga 500/Games/Level 1.ADZ'), 'A500');
  assert.equal(machineHint('a1200/Game.hdz'), 'A1200');
  assert.equal(machineHint('Amiga/Game.adz'), undefined);
});

test('decodes an HDF or HDZ directly or nested in a ZIP without a WHDLoad slave', async () => {
  const hdf = Buffer.alloc(128 * 1024);
  hdf.write('DOS\x01');
  for (const [name, data] of [['Game.HDF', hdf], ['Game.HDZ', gzipSync(hdf)]]) {
    for (const file of [new File([data], name), new File([zip('README', [`Disk/${name}`, data])], 'Game.zip')]) {
      const image = await prepareMedia([file]);
      assert.equal(image.type, 'hdf');
      assert.equal(image.disks.length, 0);
      assert.deepEqual(Buffer.from(await image.file.arrayBuffer()), hdf);
    }
  }
  await assert.rejects(detectMedia(new File(['incomplete'], 'Boot.hdf')), /sector/);
  await assert.rejects(detectMedia(new File([hdf], 'Boot.hdz')), /gzip/);
  await assert.rejects(detectMedia(new File([zip('a.hdf', 'b.hdf')], 'Game.zip')), /one bootable/);
});

test('preserves the full hardfile when the last sector is partial', async () => {
  const disk = Buffer.alloc(128 * 1024 + 13, 0x5a);
  disk.write('DOS\x01');
  const hdz = gzipSync(disk);
  for (const [name, bytes] of [['Game.hdf', disk], ['Game.hdz', hdz], ['Game.zip', zip(['Drive.HDZ', hdz])]]) {
    const image = await prepareMedia([new File([bytes], name)]);
    assert.equal(image.type, 'hdf');
    assert.deepEqual(Buffer.from(await image.file.arrayBuffer()), disk);
  }
  await assert.rejects(detectMedia(new File([gzipSync(Buffer.alloc(511))], 'Short.hdz')), /511 bytes/);
});

test('opens an HDZ made from a ZIP through the same bounded disk checks', async () => {
  const disk = Buffer.alloc(128 * 1024);
  disk.write('DOS\x01');
  const convert = (...entries) => new File([gzipSync(zip(...entries))], 'Converted.hdz');
  const image = await prepareMedia([convert(['Folder/Drive.HDF', disk])]);
  assert.equal(image.type, 'hdf');
  assert.deepEqual(Buffer.from(await image.file.arrayBuffer()), disk);
  await assert.rejects(detectMedia(convert('a.hdf', 'b.hdf')), /one bootable/);
  await assert.rejects(detectMedia(convert(['nested.hdz', gzipSync(zip(['Drive.hdf', disk]))])), /another ZIP/);
});

test('mixes compressed ADZ and ADF floppies and rejects damaged gzip', async () => {
  const disk = Buffer.alloc(880 * 1024, 3);
  const compressed = gzipSync(disk);
  const result = await prepareMedia([new File([compressed], 'Disk 2.adz'), new File([disk], 'Disk 1.adf')]);
  assert.deepEqual(result.disks.map(f => f.name), ['Disk 1.adf', 'Disk 2.adf']);
  assert.deepEqual(Buffer.from(await result.disks[1].arrayBuffer()), disk);
  compressed[compressed.length - 8] ^= 1;
  await assert.rejects(detectMedia(new File([compressed], 'Bad.adz')));
});

test('mounts complete tracks from ADZ with trailing bytes or a wrapped disk ZIP', async () => {
  const disk = Buffer.alloc(880 * 1024, 3);
  const extra = Buffer.concat([disk, Buffer.from('trailer')]);
  for (const data of [extra, zip(['Game.adf', extra])]) {
    const image = await prepareMedia([new File([gzipSync(data)], 'Game.adz')]);
    assert.equal(image.type, 'adf');
    assert.deepEqual(Buffer.from(await image.file.arrayBuffer()), disk);
  }
  await assert.rejects(detectMedia(new File([gzipSync(disk.subarray(1))], 'Short.adz')), /ADF/);
});

test('recognizes a CD-ROM CHD without sector padding and distinguishes it from a hard drive', async () => {
  const cd = blankCd();
  assert.equal(await detectMedia(new File([cd], 'Disc.CHD')), 'chd');
  await assert.rejects(detectMedia(new File([cd.subarray(0, 124)], 'Truncated.chd')), /CD-ROM/);
  cd.writeUInt32BE(512, 60);
  await assert.rejects(detectMedia(new File([cd], 'Other.chd')), /CD-ROM/);
  const iso = Buffer.alloc(32 * 2048);
  iso.write('CD001', 16 * 2048 + 1);
  assert.equal(await detectMedia(new File([iso], 'Disc.ISO')), 'iso');
  await assert.rejects(detectMedia(new File([iso.subarray(1)], 'Other.iso')), /ISO-9660/);
});

test('accepts split or combined CD32 firmware', () => {
  const ks = new File([Buffer.alloc(512 * 1024)], 'kick40060.CD32');
  const extended = new File([ks], 'kick40060.CD32.ext');
  assert.equal(kickstartName(new File([ks, extended], 'combined.rom'), 'CD32'), 'kick40060.CD32');
  assert.equal(kickstartName(ks, 'CD32', extended), 'kick40060.CD32');
  assert.throws(() => kickstartName(ks, 'CD32'), /extended ROM/);
});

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
    const adz = new File([gzipSync(Buffer.concat([disk, Buffer.from([1])]))], 'disk.adz');
    assert.equal((await prepareMedia([adz])).file.size, disk.length);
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
