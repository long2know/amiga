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
