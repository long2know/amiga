// Amiga OFS: 512-byte blocks with a 24-byte header and a big-endian additive checksum.
const text = new TextDecoder('ascii');
const invalid = () => { throw new Error('Choose the supported 880 KiB Populous Amiga disk (ADF).'); };

export function openDisk(buffer) {
  const bytes = new Uint8Array(buffer);
  const view = new DataView(buffer);
  if (bytes.length !== 901120 || view.getUint32(0) !== 0x444f5300) invalid();
  function block(index) {
    if (index < 2 || index >= 1760) invalid();
    const offset = index * 512;
    if (checksum(view, offset)) invalid();
    return offset;
  }
  function checksum(source, offset) {
    let sum = 0;
    for (let i = 0; i < 512; i += 4) sum = (sum + source.getUint32(offset + i)) >>> 0;
    return sum;
  }
  function name(offset) {
    const length = bytes[offset + 432];
    return text.decode(bytes.subarray(offset + 433, offset + 433 + length)).toLowerCase();
  }
  if (name(block(880)) !== 'populous') invalid();
  const files = new Map();
  for (let index = 2; index < 1760; index++) {
    const offset = index * 512;
    if (view.getUint32(offset) === 2 && view.getInt32(offset + 508) === -3 &&
        view.getUint32(offset + 4) === index) files.set(name(block(index)), offset);
  }
  function read(file) {
    const header = files.get(file);
    if (!header) invalid();
    const size = view.getUint32(header + 324);
    if (!size || size > bytes.length) invalid();
    const data = new Uint8Array(size);
    let next = view.getUint32(header + 16);
    for (let pos = 0; pos < size;) {
      const offset = block(next);
      const count = view.getUint32(offset + 12);
      if (view.getUint32(offset) !== 8 || view.getUint32(offset + 4) !== header / 512 ||
          !count || count > 488 || count > size - pos) invalid();
      data.set(bytes.subarray(offset + 24, offset + 24 + count), pos);
      pos += count;
      next = view.getUint32(offset + 16);
    }
    if (next) invalid();
    return data;
  }
  const startup = read('startup-sequence');
  if (text.decode(startup) !== 'pop\npopulous\npopulous.prg\n\n' || !files.has('populous.prg')) invalid();
  const code = new DataView(read('dad').buffer, 4);
  if (code.getUint32(2) !== 0x70f38 || read('level.dat').length !== 990) invalid();

  // $6961a: concatenate three syllables pointed to by the executable's A4-relative tables.
  const base = 0x5e7c8;
  const tables = [0x740e2, 0x741e2, 0x74162].map(table => Array.from({ length: 32 }, (_, i) => {
    const start = code.getUint32(table - base + i * 4) - base;
    if (start < 0 || start + 8 > code.byteLength) invalid();
    const syllable = text.decode(new Uint8Array(code.buffer, code.byteOffset + start, 8)).split('\0')[0];
    if (!/^[A-Z]+$/.test(syllable)) invalid();
    return syllable;
  }));
  return {
    worldName(number) {
      if (!Number.isInteger(number) || number < 0 || number >= 495) throw new RangeError('World must be 0–494.');
      if (!number) return 'GENESIS';
      // $698f4 increments by five, then calls the 15-bit random generator at $6c25e.
      const value = (number * 5 * 0x24a1 + 0x24df) & 0x7fff;
      return tables.map((table, i) => table[(value >> (5 * i)) & 31]).join('');
    },
    bootImage() {
      // Run populous.prg directly. The preceding two commands are intros, not the game.
      const offset = block(view.getUint32(files.get('startup-sequence') + 16));
      if (view.getUint32(offset + 12) !== startup.length) invalid();
      const copy = bytes.slice();
      copy.fill(32, offset + 24, offset + 36);
      const output = new DataView(copy.buffer);
      output.setUint32(offset + 20, output.getUint32(offset + 20) - checksum(output, offset));
      return copy;
    },
  };
}
