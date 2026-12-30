import { openDisk } from './disk.js';

const $ = selector => document.querySelector(selector);
let disk;
function choose(buffer) {
  disk = openDisk(buffer);
  $('#ready').hidden = false;
  $('#world').oninput = () => {
    const field = $('#world');
    $('output').value = field.value && field.validity.valid ? disk.worldName(field.valueAsNumber) : '';
  };
  $('#world').oninput();
}

function storage(buffer) {
  return new Promise((resolve, reject) => {
    const req = indexedDB.open('amiga-populous', 1);
    req.onupgradeneeded = () => req.result.createObjectStore('media');
    req.onerror = () => reject(req.error);
    req.onsuccess = () => {
      const db = req.result;
      const tx = db.transaction('media', buffer ? 'readwrite' : 'readonly');
      const store = tx.objectStore('media');
      const op = buffer ? store.put(buffer, 'adf') : store.get('adf');
      tx.oncomplete = () => resolve(op.result);
      tx.onabort = () => reject(tx.error);
      db.close();
    };
  });
}

const status = $('#status');
try {
  const saved = await storage();
  if (saved) {
    choose(saved);
    status.textContent = 'Using the disk saved in this browser.';
  }
} catch { status.textContent = 'Select a local disk to play.'; }

$('#disk').disabled = false;
$('#disk').onchange = async event => {
  const file = event.target.files[0];
  if (!file) return;
  $('#ready').hidden = true;
  try {
    if (file.size !== 901120) throw new Error('Expected an 880 KiB ADF.');
    const data = await file.arrayBuffer();
    choose(data);
    status.textContent = 'Disk ready.';
    try { await storage(data); } catch { status.textContent = 'Disk ready for this visit only.'; }
  } catch (error) { status.textContent = error.message; }
};

$('#play').onclick = () => {
  const url = URL.createObjectURL(new Blob([disk.bootImage()]));
  Object.assign(window, {
    EJS_player: '#player', EJS_gameUrl: url, EJS_gameName: 'populous.adf',
    EJS_core: 'puae', EJS_threads: false, EJS_startOnLoaded: true,
    EJS_disableDatabases: true, EJS_disableAutoLang: false, EJS_disableLocalStorage: true,
    EJS_defaultOptions: {
      puae_model: 'A1200', puae_chipmem_size: '2', puae_kickstart: 'aros',
      puae_floppy_speed: '800', puae_floppy_sound: '0', puae_autoloadfastforward: 'enabled',
      puae_joyport: 'mouse', keyboardInput: 'enabled',
    },
    EJS_onGameStart: () => URL.revokeObjectURL(url),
  });
  $('main').hidden = true;
  $('#player').hidden = false;
  const script = document.createElement('script');
  script.src = 'runtime/loader.js';
  script.onerror = () => {
    URL.revokeObjectURL(url);
    $('#player').hidden = true;
    $('main').hidden = false;
    status.textContent = 'Amiga runtime unavailable. The server needs the Populous runtime files.';
  };
  document.head.append(script);
};
