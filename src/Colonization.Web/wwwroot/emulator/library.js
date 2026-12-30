import { maxDisks } from './media.js';

export function formatLabel(path) {
  const name = path.split('/').pop().toLowerCase();
  if (!name.includes('.') || path.split('/').some(part => part.startsWith('.') || part === '__MACOSX')) return null;
  if (['colonization-amiga.zip', 'colonization-hybrid-hd.zip', 'populous-amiga.zip'].includes(name)) return null;
  const ext = name.split('.').pop();
  if (ext === 'adf' || ext === 'adz') return 'Floppy';
  if (ext === 'hdf' || ext === 'hdz') return 'Hard drive';
  if (ext === 'chd' || ext === 'iso') return 'CD32';
  return ext === 'zip' ? 'ZIP' : null;
}

export function machineHint(path) {
  for (const part of path.split('/').slice(0, -1).reverse()) {
    const match = /^a(?:miga)?[ _-]?(500|600|1200)$/i.exec(part);
    if (match) return `A${match[1]}`;
  }
}

export function setupLibrary(selectMedia) {
  const $ = id => document.getElementById(id);
  const folder = $('folder'), search = $('search'), list = $('games'), open = $('openGame');
  const rescan = $('rescan'), status = $('scanStatus');
  const order = new Intl.Collator('en', { numeric: true, sensitivity: 'base' });
  let entries = [], generation = 0, download;

  function filter() {
    const query = search.value.trim().toLowerCase();
    const options = document.createDocumentFragment();
    for (const [index, entry] of entries.entries()) {
      if (entry.label.toLowerCase().includes(query)) options.append(new Option(entry.label, index));
    }
    list.replaceChildren(options);
    open.disabled = true;
    status.textContent = `${list.options.length} of ${entries.length} images`;
  }

  function show(files) {
    entries = [];
    for (const file of files) {
      const format = formatLabel(file.name);
      if (format && file.size > 0) entries.push({ ...file, format, label: `${format} · ${file.name}` });
    }
    entries.sort((a, b) => order.compare(a.name, b.name));
    search.value = '';
    $('catalog').hidden = !entries.length;
    filter();
    if (!entries.length) status.textContent = 'No supported Amiga or CD32 images found.';
  }

  function cancelDownload() {
    if (!download) return;
    download.abort();
    status.textContent = '';
  }

  async function scan() {
    cancelDownload();
    const ticket = ++generation;
    rescan.disabled = true;
    try {
      const response = await fetch('./library', { cache: 'no-store' });
      if (response.status === 204) return;
      rescan.hidden = false;
      if (!response.ok) throw new Error();
      const files = await response.json();
      if (generation === ticket) show(files);
    } catch {
      if (generation === ticket) status.textContent = 'Mounted library unavailable. You can still choose local files.';
    } finally {
      rescan.disabled = false;
    }
  }

  $('media').addEventListener('change', cancelDownload);
  folder.onchange = () => {
    if (!folder.files.length) return;
    cancelDownload();
    generation++;
    show(Array.from(folder.files, file => ({ name: file.webkitRelativePath || file.name, size: file.size, file })));
    folder.value = '';
  };
  rescan.onclick = scan;
  search.oninput = () => { cancelDownload(); filter(); };
  list.onchange = () => { cancelDownload(); open.disabled = !list.selectedOptions.length; };
  list.ondblclick = () => open.click();
  open.onclick = async () => {
    const games = Array.from(list.selectedOptions, option => entries[+option.value]);
    if (!games.length || games.length > maxDisks || (games.length > 1 && games.some(game => game.format !== 'Floppy'))) {
      status.textContent = `Choose up to ${maxDisks} floppies or one hard drive, CD or ZIP.`;
      return;
    }
    cancelDownload();
    const request = new AbortController();
    download = request;
    generation++;
    selectMedia([]);
    open.disabled = true;
    status.textContent = 'Loading…';
    try {
      const files = [];
      for (const game of games) {
        if (game.file) files.push(game.file);
        else {
          const response = await fetch(`./library/${game.id}`, { cache: 'no-store', signal: request.signal });
          if (!response.ok) throw new Error();
          files.push(new File([await response.blob()], game.name.split('/').pop()));
        }
      }
      if (request.signal.aborted) return;
      status.textContent = games.map(game => game.name).join(', ');
      $('browse').open = false;
      selectMedia(files, machineHint(games[0].name));
    } catch {
      if (!request.signal.aborted) status.textContent = 'Image unavailable or changed. Rescan and try again.';
    } finally {
      if (download === request) {
        download = null;
        open.disabled = !list.selectedOptions.length;
      }
    }
  };
  $('browse').addEventListener('toggle', () => {
    if ($('browse').open && generation === 0) scan();
  });
}
