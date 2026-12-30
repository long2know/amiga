import { crc32, deflateRawSync } from 'node:zlib';

// Small, synthetic Deflate archives, including a ZIP comment and no actual game files.
export function zip(...files) {
  const local = [], directory = [];
  let offset = 0;
  for (const file of files) {
    const [name, data] = typeof file === 'string' ? [file, Buffer.from('test')] : file;
    const path = Buffer.from(name);
    const compressed = deflateRawSync(data);
    const header = Buffer.alloc(30);
    header.writeUInt32LE(0x04034b50);
    header.writeUInt16LE(20, 4);
    header.writeUInt16LE(8, 8);
    header.writeUInt32LE(crc32(data), 14);
    header.writeUInt32LE(compressed.length, 18);
    header.writeUInt32LE(data.length, 22);
    header.writeUInt16LE(path.length, 26);
    local.push(header, path, compressed);
    const entry = Buffer.alloc(46);
    entry.writeUInt32LE(0x02014b50);
    entry.writeUInt16LE(20, 4);
    header.copy(entry, 6, 4);
    entry.writeUInt32LE(offset, 42);
    directory.push(entry, path);
    offset += header.length + path.length + compressed.length;
  }
  const end = Buffer.alloc(22);
  const comment = Buffer.from('test');
  end.writeUInt32LE(0x06054b50);
  end.writeUInt16LE(files.length, 8);
  end.writeUInt16LE(files.length, 10);
  end.writeUInt32LE(Buffer.concat(directory).length, 12);
  end.writeUInt32LE(offset, 16);
  end.writeUInt16LE(comment.length, 20);
  return Buffer.concat([...local, ...directory, end, comment]);
}

export function whdInstall() {
  // A v17 WHDLoad slave in one AmigaDOS HUNK_CODE. Its own 68000 code writes COLOR00 = $d32.
  const code = Buffer.alloc(112);
  code.writeUInt32BE(0x70ff4e75);
  code.write('WHDLOADS', 4);
  code.writeUInt16BE(17, 12);
  code.writeUInt32BE(0x80000, 16);
  code.writeUInt16BE(52, 24);
  Buffer.from('33fc03ff00dff09633fc000000dff10033fc0d3200dff18060f6', 'hex').copy(code, 52);
  let pos = 78;
  for (const [offset, text] of [[26, 'data'], [36, 'Red Signal'], [38, 'Homebrew'], [40, 'Test']]) {
    code.writeUInt16BE(pos, offset);
    pos += code.write(text, pos) + 1;
  }
  const header = Buffer.alloc(32), words = code.length / 4;
  [1011, 0, 1, 0, 0, words, 1001, words].forEach((n, i) => header.writeUInt32BE(n, i * 4));
  const slave = Buffer.concat([header, code, Buffer.from('000003f2', 'hex')]);
  return zip(['Signal/RedSignal.slave', slave], 'Signal/data/Signal.bin');
}

// CHD v5, one blank MODE1 track. The uncompressed map uses zeroes for sparse
// hunks, so the browser can mount a real CD image without any game data.
export function blankCd() {
  const unit = 2448, hunk = unit * 8, frames = 320;
  const metadata = 124 + 4 * (frames / 8);
  const track = `TRACK:1 TYPE:MODE1 SUBTYPE:NONE FRAMES:${frames} PREGAP:0 PGTYPE:MODE1 PGSUB:NONE POSTGAP:0\0`;
  const cd = Buffer.alloc(metadata + 16 + track.length);
  cd.write('MComprHD');
  cd.writeUInt32BE(124, 8);
  cd.writeUInt32BE(5, 12);
  cd.writeBigUInt64BE(BigInt(frames * unit), 32);
  cd.writeBigUInt64BE(124n, 40);
  cd.writeBigUInt64BE(BigInt(metadata), 48);
  cd.writeUInt32BE(hunk, 56);
  cd.writeUInt32BE(unit, 60);
  cd.write('CHT2', metadata);
  cd.writeUInt32BE(0x01000000 | track.length, metadata + 4);
  cd.write(track, metadata + 16);
  return cd;
}

// Minimal, single-partition Amiga FFS image. The startup script runs our
// own HUNK_CODE program, which sets COLOR00 to yellow ($fd2) and loops.
export function hardDisk() {
  const disk = Buffer.alloc(1024 * 1024);
  const root = 1024, bitmap = root + 1;
  const block = n => disk.subarray(n * 512, (n + 1) * 512);
  const put = (n, index, word) => block(n).writeUInt32BE(word >>> 0, index * 4);
  function checksum(n, index) {
    let sum = 0;
    for (let i = 0; i < 512; i += 4) sum += block(n).readUInt32BE(i);
    put(n, index, -sum);
  }
  function header(n, name, kind, parent) {
    put(n, 0, 2);
    if (parent) {
      put(n, 1, n);
      put(n, 125, parent);
      let hash = name.length;
      for (const char of name.toUpperCase()) hash = (hash * 13 + char.charCodeAt(0)) & 2047;
      put(parent, 6 + hash % 72, n);
    }
    block(n)[432] = name.length;
    block(n).write(name, 433);
    put(n, 127, kind);
  }
  function file(n, name, parent, bytes) {
    header(n, name, -3, parent);
    put(n, 2, 1);
    put(n, 4, n + 1);
    put(n, 77, n + 1);
    put(n, 81, bytes.length);
    bytes.copy(block(n + 1));
    checksum(n, 5);
  }
  disk.write('DOS\x01');
  put(0, 2, root);
  header(root, 'Signal', 1);
  put(root, 3, 72);
  put(root, 78, -1);
  put(root, 79, bitmap);
  header(50, 'S', 2, root);
  file(51, 'startup-sequence', 50, Buffer.from('SYS:Signal\n'));
  const program = Buffer.alloc(72);
  [1011, 0, 1, 0, 0, 9, 1001, 9].forEach((word, i) => program.writeUInt32BE(word, i * 4));
  program.write('33fc7fff00dff09a33fc03ff00dff09633fc000000dff10033fc0fd200dff18060f6', 32, 'hex');
  program.writeUInt32BE(1010, 68);
  file(53, 'Signal', root, program);
  checksum(50, 5);
  checksum(root, 5);
  for (let n = 2; n < disk.length / 512; n++) {
    if ((n >= 50 && n <= 54) || n === root || n === bitmap) continue;
    const index = 1 + ((n - 2) >> 5);
    put(bitmap, index, block(bitmap).readUInt32BE(index * 4) | (1 << ((n - 2) & 31)));
  }
  checksum(bitmap, 0);
  return disk;
}
