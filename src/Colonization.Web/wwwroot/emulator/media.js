const maxZip = 128 * 1024 * 1024;
const invalidZip = () => { throw new Error('The ZIP is damaged or incomplete. Choose a valid WHDLoad ZIP.'); };

async function checkAdf(file) {
  const maxTracks = 166; // PUAE supports up to 83 double-sided cylinders.
  const header = await file.slice(0, 12 + maxTracks * 12).arrayBuffer();
  const magic = new TextDecoder().decode(new Uint8Array(header).subarray(0, 8));
  const modern = magic === 'UAE-1ADF';
  if (!modern && magic !== 'UAE--ADF') {
    // Raw disks can use custom boot blocks. Check DD/HD, DiskSpare and sector-header geometries.
    const trackSizes = [11 * 512, 22 * 512, 12 * 512, 24 * 512, 11 * 528, 22 * 528];
    if (![160, 162, 164, 166].some(tracks => trackSizes.includes(file.size / tracks)))
      throw new Error('Choose a raw ADF (usually 880 or 1,760 KiB) or a UAE extended ADF.');
    return;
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
  if (!bytes || end + bytes !== file.size) invalid();
}

// Inspect the directory without unpacking or rewriting the ZIP passed to the runtime.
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
    if (total > maxZip) throw new Error('Choose a ZIP that expands to at most 128 MiB.');
    const name = text.decode(new Uint8Array(buffer, offset + 46, length));
    if (name !== text.decode(new Uint8Array(buffer, local + 30, length))) invalidZip();
    const path = name.toLowerCase().replaceAll('\\', '/').replace(/^(\.\/)+/, '');
    if (path.startsWith('/') || path.includes('\0') || path.split('/').includes('..')) invalidZip();
    if (size && !path.endsWith('/') && !/(^|\/)(\.|__macosx\/)/.test(path)) files.push(path);
    offset = next;
  }
  if (offset !== end) invalidZip();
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
  if (!dirs.size) {
    if (files.some(path => path.endsWith('.adf'))) throw new Error('Extract the ADF and select it directly.');
    throw new Error('No WHDLoad .slave found. Choose a ZIP of the installed game, not its installer.');
  }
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

export async function detectMedia(file) {
  if (/\.adf$/i.test(file.name)) {
    await checkAdf(file);
    return 'adf';
  }
  if (!/\.zip$/i.test(file.name)) throw new Error('Choose an ADF disk (.adf) or an installed WHDLoad game (.zip).');
  if (file.size > maxZip) throw new Error('Choose a ZIP no larger than 128 MiB.');
  checkInstall(zipFiles(await file.arrayBuffer()));
  return 'zip';
}

export function kickstartName(file, model) {
  if (!file) return 'aros';
  const size = model === 'A500' ? 256 : 512;
  if (file.size !== size * 1024 || !new RegExp(`\\.(rom|bin|${model})$`, 'i').test(file.name))
    throw new Error(`Choose a raw ${size} KiB Kickstart ROM for the ${model}, or use AROS.`);
  return { A500: 'kick34005.A500', A600: 'kick40063.A600', A1200: 'kick40068.A1200' }[model];
}
