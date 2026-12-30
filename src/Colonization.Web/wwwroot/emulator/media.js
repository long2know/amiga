const MiB = 1024 * 1024;
const maxZip = 128 * MiB;
const maxHardfile = 512 * MiB;
const maxFloppy = 12 * MiB;
const hardfileName = /\.(hdf|hdz)$/i;
const floppyName = /\.(adf|adz)$/i;
export const maxDisks = 20; // PUAE's DC_MAX_SIZE
const invalidZip = () => { throw new Error('The ZIP is damaged or incomplete. Choose a valid disk or WHDLoad ZIP.'); };

async function prepareAdf(file) {
  const maxTracks = 166; // PUAE supports up to 83 double-sided cylinders.
  const header = await file.slice(0, 12 + maxTracks * 12).arrayBuffer();
  const magic = new TextDecoder().decode(new Uint8Array(header).subarray(0, 8));
  const modern = magic === 'UAE-1ADF';
  if (!modern && magic !== 'UAE--ADF') {
    // PUAE identifies DD/HD, DiskSpare and sector-header layouts by exact length.
    // Exclude a partial trailer from the virtual floppy, not the source file.
    const trackSizes = [11 * 512, 22 * 512, 12 * 512, 24 * 512, 11 * 528, 22 * 528];
    for (const tracks of [160, 162, 164, 166]) {
      for (const trackSize of trackSizes) {
        const length = tracks * trackSize;
        if (file.size === length) return file;
        if (file.size > length && file.size - length < 512) return new File([file.slice(0, length)], file.name);
      }
    }
    throw new Error('Choose a raw ADF (usually 880 or 1,760 KiB) or a UAE extended ADF.');
  }

  const invalid = () => { throw new Error('The extended ADF track table is damaged or incomplete.'); };
  const view = new DataView(header);
  if (view.byteLength < 12) invalid();
  const tracks = modern ? view.getUint16(10) : 160;
  const first = modern ? 12 : 8, stride = modern ? 12 : 4;
  const end = first + tracks * stride;
  if (!tracks || tracks > maxTracks || end > view.byteLength) invalid();
  let bytes = 0;
  for (let pos = first; pos < end; pos += stride) {
    const length = modern ? view.getUint32(pos + 4) : view.getUint16(pos + 2);
    if (modern && (length > 65535 || length % 2 || view.getUint32(pos + 8) > length * 8)) invalid();
    bytes += length;
  }
  if (!bytes || end + bytes > file.size) invalid();
  return end + bytes === file.size ? file : new File([file.slice(0, end + bytes)], file.name);
}

// WHDLoad archives stay intact. Disk images are decoded before reaching PUAE.
function zipFiles(buffer) {
  const view = new DataView(buffer);
  const word = offset => view.getUint16(offset, true);
  const dword = offset => view.getUint32(offset, true);
  const text = new TextDecoder();
  const files = [];

  // The end-of-central-directory record can be followed by a 0–65535 byte comment.
  let end = buffer.byteLength - 22;
  const first = Math.max(0, end - 65535);
  while (end >= first && (dword(end) !== 0x06054b50 || end + 22 + word(end + 20) !== buffer.byteLength)) end--;
  if (end < first) invalidZip();
  const count = word(end + 10);
  const start = dword(end + 16);
  if (count === 65535 || dword(end + 4) || word(end + 8) !== count)
    throw new Error('Use a single, standard ZIP, not a split or ZIP64 archive.');
  if (start + dword(end + 12) !== end) invalidZip();

  let offset = start, total = 0;
  for (let i = 0; i < count; i++) {
    if (offset + 46 > end || dword(offset) !== 0x02014b50) invalidZip();
    const local = dword(offset + 42);
    const compressed = dword(offset + 20), size = dword(offset + 24);
    const length = word(offset + 28);
    const next = offset + 46 + length + word(offset + 30) + word(offset + 32);
    if (!length || next > end || local + 30 > start || dword(local) !== 0x04034b50 ||
        word(local + 26) !== length || word(local + 8) !== word(offset + 10) ||
        local + 30 + length + word(local + 28) + compressed > start) invalidZip();
    if (word(offset + 8) & 1 || ![0, 8].includes(word(offset + 10)))
      throw new Error('Use an unencrypted ZIP with standard Deflate or no compression.');
    total += size;
    if (total > maxHardfile) throw new Error('Choose a ZIP that expands to at most 512 MiB.');
    const name = text.decode(new Uint8Array(buffer, offset + 46, length));
    if (name !== text.decode(new Uint8Array(buffer, local + 30, length))) invalidZip();
    const path = name.replaceAll('\\', '/').replace(/^(\.\/)+/, '');
    if (path.startsWith('/') || path.includes('\0') || path.split('/').includes('..')) invalidZip();
    if (size && !path.endsWith('/') && !/(^|\/)(\.|__macosx\/)/i.test(path)) {
      const start = local + 30 + length + word(local + 28);
      files.push({ path, start, compressed, size, method: word(offset + 10), crc: dword(offset + 16) });
    }
    offset = next;
  }
  if (offset !== end) invalidZip();
  if (total > maxZip && (!files.some(e => hardfileName.test(e.path)) || files.some(e => /\.slave$/i.test(e.path))))
    throw new Error('Choose a floppy or WHDLoad ZIP that expands to at most 128 MiB.');
  return files;
}

function checkInstall(files) {
  const dirs = new Set(), installers = new Set(), payloads = [];
  for (const path of files) {
    const split = path.lastIndexOf('/') + 1;
    const dir = path.slice(0, split), name = path.slice(split);
    if (name.endsWith('.slave')) dirs.add(dir);
    else if (name.startsWith('install')) installers.add(dir);
    else if (!/^(read[ ._-]?me|manual|history)|\.(info|txt|doc|guide|islave|imager|nfo)$/.test(name)) payloads.push(path);
  }
  if (!dirs.size) throw new Error('No WHDLoad .slave, ADF/ADZ or HDF/HDZ found. Select CD32 CHD or ISO files directly.');
  // Installer packs can contain both a slave and helper programs, but no installed game data.
  for (const path of payloads) {
    let dir = '';
    for (const part of path.split('/')) {
      if (dirs.has(dir) && (!installers.has(dir) || /^(data|disk[._ -]?\d+)$/.test(part))) return;
      dir += part + '/';
    }
  }
  throw new Error('This looks like a WHDLoad installer or an incomplete install. Zip the installed folder with its game data.');
}

async function expand(input, size, format) {
  let stream = input.stream();
  if (format) {
    if (!globalThis.DecompressionStream) throw new Error('Decompress the disk image before selecting it in this browser.');
    stream = stream.pipeThrough(new DecompressionStream(format));
  }
  const bytes = new Uint8Array(size);
  let pos = 0;
  const reader = stream.getReader();
  while (true) {
    const { done, value } = await reader.read();
    if (done) break;
    if (pos + value.length > size) {
      await reader.cancel();
      throw new Error('The disk image exceeds its declared size.');
    }
    bytes.set(value, pos);
    pos += value.length;
  }
  if (pos !== size) throw new Error('The disk image is incomplete.');
  return bytes;
}

const crcTable = Uint32Array.from({ length: 256 }, (_, sum) => {
  for (let i = 0; i < 8; i++) sum = (sum >>> 1) ^ ((sum & 1) ? 0xedb88320 : 0);
  return sum;
});

async function unzipDisk(file, entry) {
  const { path, start, compressed, size, method, crc } = entry;
  if (floppyName.test(path) && size > maxFloppy) throw new Error('The archived floppy is too large.');
  const bytes = await expand(file.slice(start, start + compressed), size, method === 8 ? 'deflate-raw' : null);
  let sum = -1;
  for (let i = 0; i < bytes.length; i++) sum = (sum >>> 8) ^ crcTable[(sum ^ bytes[i]) & 255];
  if ((~sum >>> 0) !== crc) invalidZip();
  return new File([bytes], path);
}

async function unpackGzip(file) {
  if (!/\.(hdz|adz)$/i.test(file.name)) return file;
  const hard = hardfileName.test(file.name);
  const limit = hard ? maxHardfile : maxFloppy;
  const header = new Uint8Array(await file.slice(0, 3).arrayBuffer());
  if (file.size < 18 || header[0] !== 0x1f || header[1] !== 0x8b || header[2] !== 8)
    throw new Error('HDZ and ADZ must contain a gzip-compressed disk image.');
  const size = new DataView(await file.slice(-4).arrayBuffer()).getUint32(0, true);
  if (!size || size > limit) throw new Error(`Choose a disk image that expands to at most ${limit / MiB} MiB.`);
  const bytes = await expand(file, size, 'gzip');
  // Some conversions gzip the original ZIP rather than the disk inside it.
  const zip = bytes.length >= 4 && new DataView(bytes.buffer).getUint32(0, true) === 0x04034b50;
  return new File([bytes], file.name.slice(0, -4) + (zip ? '.zip' : hard ? '.hdf' : '.adf'));
}

function hardfile(file) {
  if (file.size > maxHardfile) throw new Error('Choose a hard drive image no larger than 512 MiB.');
  if (file.size < 1024) throw new Error(`Only ${file.size} bytes of HDF data. Choose a bootable image with at least two sectors.`);
  // PUAE uses the complete sectors and ignores a partial tail. Keep the image intact.
  return { type: 'hdf', file, disks: [] };
}

async function cdImage(file) {
  const type = file.name.slice(-3).toLowerCase();
  if (type === 'chd') {
    const header = new DataView(await file.slice(0, 124).arrayBuffer());
    // CD-ROM CHDs have 2448-byte frames and both a hunk map and track metadata.
    const inFile = offset => offset >= 124n && offset < BigInt(file.size);
    if (header.byteLength < 124 || new TextDecoder().decode(new Uint8Array(header.buffer, 0, 8)) !== 'MComprHD' ||
        header.getUint32(8) !== 124 || header.getUint32(12) !== 5 || header.getUint32(60) !== 2448 ||
        !inFile(header.getBigUint64(40)) || !inFile(header.getBigUint64(48)))
      throw new Error('Expected a CD-ROM CHD v5 image. Create it from the CUE sheet with chdman createcd.');
  } else {
    const magic = new TextDecoder().decode(await file.slice(32769, 32774).arrayBuffer());
    if (magic !== 'CD001' || file.size % 2048) throw new Error('Expected an ISO-9660 data CD image.');
  }
  return { type, file, disks: [] };
}

export async function prepareMedia(selection) {
  let disks = Array.from(selection);
  if (disks.length === 1) disks[0] = await unpackGzip(disks[0]);
  if (disks.length === 1 && hardfileName.test(disks[0].name)) return hardfile(disks[0]);
  if (disks.length === 1 && /\.(iso|chd)$/i.test(disks[0].name)) return cdImage(disks[0]);
  if (disks.length === 1 && /\.zip$/i.test(disks[0].name)) {
    const [file] = disks;
    if (file.size > maxZip) throw new Error('Choose a ZIP no larger than 128 MiB.');
    const entries = zipFiles(await file.arrayBuffer());
    const adfs = entries.filter(e => floppyName.test(e.path));
    const hdfs = entries.filter(e => hardfileName.test(e.path));
    if (entries.some(e => /\.slave$/i.test(e.path)) || (!adfs.length && !hdfs.length)) {
      checkInstall(entries.map(e => e.path.toLowerCase()));
      return { type: 'zip', file, disks: [] };
    }
    if (hdfs.length) {
      if (hdfs.length !== 1 || adfs.length) throw new Error('Extract the ZIP and select one bootable HDF or HDZ.');
      const disk = await unpackGzip(await unzipDisk(file, hdfs[0]));
      if (/\.zip$/i.test(disk.name)) throw new Error('The HDZ contains another ZIP. Select that HDZ directly.');
      return hardfile(disk);
    }
    if (adfs.length > maxDisks) throw new Error(`Choose up to ${maxDisks} floppy disks.`);
    disks = [];
    for (const entry of adfs) disks.push(await unzipDisk(file, entry));
  }
  if (!disks.length || disks.some(file => !floppyName.test(file.name)))
    throw new Error('Choose ADF/ADZ disks together, one HDF/HDZ, one CD32 CHD/ISO, or one disk or WHDLoad ZIP.');
  if (disks.length > maxDisks) throw new Error(`Choose up to ${maxDisks} floppy disks.`);
  for (let i = 0; i < disks.length; i++) {
    const disk = await unpackGzip(disks[i]);
    if (/\.zip$/i.test(disk.name)) throw new Error('The ADZ contains a ZIP. Select that ADZ directly.');
    disks[i] = await prepareAdf(disk);
  }
  disks.sort((a, b) => a.name.localeCompare(b.name, 'en', { numeric: true, sensitivity: 'base' }));
  return { type: 'adf', file: disks[0], disks };
}

export function kickstartName(file, model, extended) {
  if (model === 'CD32') {
    if (!file && !extended) return 'aros';
    if (file?.size === MiB && !extended) return 'kick40060.CD32';
    if (file?.size === 512 * 1024 && extended?.size === 512 * 1024) return 'kick40060.CD32';
    throw new Error('CD32 needs a combined 1 MiB ROM or both 512 KiB Kickstart and extended ROMs.');
  }
  if (!file) return 'aros';
  const size = model === 'A500' ? 256 : 512;
  if (file.size !== size * 1024 || !new RegExp(`\\.(rom|bin|${model})$`, 'i').test(file.name))
    throw new Error(`Choose a raw ${size} KiB Kickstart ROM for the ${model}, or use AROS.`);
  return { A500: 'kick34005.A500', A600: 'kick40063.A600', A1200: 'kick40068.A1200' }[model];
}
