import { prepareMedia, maxDisks, kickstartName } from './media.js';
import { setupLibrary } from './library.js';

const $ = selector => document.querySelector(selector);
const media = $('#media'), kickstart = $('#kickstart'), model = $('#model');
const extended = $('#extended');
const play = $('#play'), status = $('#status'), reset = $('#reset');
const bootDisk = $('#bootDisk'), disk = $('#disk'), insert = $('#insert'), extra = $('#extra');
let selection, firmware, message = '', drive, noticeTimer;
let currentSelection = 0;
const requiresThreads = type => ['hdf', 'chd', 'iso'].includes(type);

function fillDisks(select, disks, index = 0) {
  select.replaceChildren(...disks.map((file, i) => new Option(`${i + 1}. ${file.name}`, String(i))));
  select.selectedIndex = index;
}

function notice(text) {
  clearTimeout(noticeTimer);
  $('#diskStatus').textContent = text;
  noticeTimer = setTimeout(() => $('#diskStatus').textContent = '', 4500);
}

function update() {
  play.disabled = true;
  const rom = kickstart.files[0];
  $('#cdFirmware').hidden = model.value !== 'CD32';
  $('#clear').hidden = !rom && !extended.files[0];
  $('#firmware').textContent = rom ? rom.name : 'Built-in AROS';
  try {
    if (selection && requiresThreads(selection.type) && (!window.crossOriginIsolated || !window.SharedArrayBuffer))
      throw new Error('Hard drives and CDs require HTTPS or localhost. The proxy must preserve the emulator’s COOP and COEP headers.');
    firmware = kickstartName(rom, model.value, extended.files[0]);
    status.textContent = message;
    play.disabled = !selection;
  } catch (error) {
    status.textContent = error.message;
  }
}

async function selectMedia(files, machine) {
  const ticket = ++currentSelection;
  const file = files[0];
  selection = undefined;
  model.disabled = false;
  $('#bootChoice').hidden = true;
  message = file ? 'Checking media…' : '';
  update();
  if (!file) return;
  try {
    const result = await prepareMedia(files);
    if (ticket !== currentSelection) return;
    selection = result;
    selection.label = file.name;
    const cd = result.type === 'iso' || result.type === 'chd';
    if (cd) {
      model.value = 'CD32';
      $('#joyport').value = 'joystick';
    } else {
      if (model.value === 'CD32') {
        model.value = 'A1200';
        $('#joyport').value = 'mouse';
      }
      if (machine) model.value = machine;
    }
    model.disabled = cd;
    fillDisks(bootDisk, result.disks);
    $('#bootChoice').hidden = result.disks.length < 2;
    message = file.name + ' — ' + (cd ? `CD32 ${result.type.toUpperCase()} ready. For retail titles, select CD32 ROMs under Firmware.` :
      result.type === 'hdf' ? 'Hard drive ready on DH0. The image must be bootable.' :
      result.type === 'zip' ? 'WHDLoad ZIP ready.' :
      result.disks.length === 1 ? 'Floppy ready. Use Insert disk to add another during play.' :
        `${result.disks.length} disks ready. Press Esc to release the mouse, then select the requested disk in DF0.`);
  } catch (error) {
    if (ticket !== currentSelection) return;
    message = error.message;
  }
  update();
}
media.onchange = () => selectMedia(media.files);
setupLibrary((files, machine) => {
  media.value = '';
  selectMedia(files, machine);
});
model.onchange = kickstart.onchange = extended.onchange = update;
$('#clear').onclick = () => {
  kickstart.value = '';
  extended.value = '';
  update();
};

play.onclick = () => {
  play.disabled = true;
  status.textContent = '';
  $('main').hidden = true;
  const { disks } = selection;
  if (bootDisk.selectedIndex > 0) disks.unshift(...disks.splice(bootDisk.selectedIndex, 1));
  $('#name').textContent = !disks.length || /\.zip$/i.test(selection.label) ? selection.label : model.value;
  $('#drive').hidden = !disks.length;
  $('#session').hidden = false;
  startMachine();
};

function slot(i) {
  return `/disk-${i + 1}.adf`;
}

function changeDisk(index) {
  const { manager, frame } = drive;
  if (index < 0 || index >= selection.disks.length) return;
  try {
    if (index !== manager.getCurrentDisk()) manager.setCurrentDisk(index);
  } finally {
    disk.selectedIndex = manager.getCurrentDisk();
  }
  if (disk.selectedIndex !== index) throw new Error('Could not change the disk in DF0.');
  notice(`DF0: ${selection.disks[index].name}`);
  frame.focus();
}

disk.onchange = () => {
  try { changeDisk(disk.selectedIndex); }
  catch (error) { notice(error.message); }
};
insert.onclick = () => extra.click();
extra.onchange = async () => {
  const file = extra.files[0], session = drive;
  extra.value = '';
  if (!file || !session) return;
  insert.disabled = true;
  try {
    const { disks } = selection;
    if (!/\.(adf|adz)$/i.test(file.name)) throw new Error('Select a single ADF or ADZ disk image.');
    const image = await prepareMedia([file]);
    if (image.disks.length !== 1) throw new Error('Select a single floppy to insert in DF0.');
    const bytes = await image.file.arrayBuffer();
    if (session !== drive) return;
    if (disks.length >= session.manager.getDiskCount()) throw new Error('The disk list is full.');
    session.manager.writeFile(slot(disks.length), new session.frame.contentWindow.Uint8Array(bytes));
    disks.push(image.file);
    fillDisks(disk, disks, session.manager.getCurrentDisk());
    disk.disabled = false;
    changeDisk(disks.length - 1);
  } catch (error) {
    notice(error.message);
  } finally {
    if (session === drive) insert.disabled = selection.disks.length >= session.manager.getDiskCount();
  }
};

// Recreate the runtime rather than calling PUAE's synchronous reset, which
// can block the browser's main thread. The selected files stay in the launcher.
reset.onclick = startMachine;
function startMachine() {
  drive = null;
  reset.disabled = insert.disabled = disk.disabled = true;
  fillDisks(disk, selection.disks);
  notice('');
  const frame = document.createElement('iframe');
  frame.title = 'Amiga display';
  frame.allowFullscreen = true;
  // EmulatorJS replaces #display's inline styles and inherits its height from the body.
  frame.srcdoc = '<!doctype html><body style="margin:0;background:black;height:100vh"><div id="display"></div></body>';
  frame.addEventListener('load', () => boot(frame), { once: true });
  $('#player').replaceChildren(frame);
}

function fitFloppyDisplay(machine) {
  // The 4.2.1 floppy core expects the frontend to size its drawing buffer.
  // Newer cores handle this themselves; CSS alone stretches a 300x150 bitmap.
  const { canvas, Module } = machine.EJS_emulator;
  function resize() {
    const width = Math.round(canvas.clientWidth * machine.devicePixelRatio);
    const height = Math.round(canvas.clientHeight * machine.devicePixelRatio);
    if (width && height && (width !== canvas.width || height !== canvas.height))
      Module.setCanvasSize(width, height);
  }
  machine.addEventListener('resize', resize);
  resize();
}

function boot(frame) {
  const machine = frame.contentWindow;
  const doc = frame.contentDocument;
  const { file, disks } = selection;
  const external = {};
  if (firmware !== 'aros') external[`/${firmware}`] = new machine.File([kickstart.files[0]], firmware);
  if (model.value === 'CD32' && extended.files[0])
    external['/kick40060.CD32.ext'] = new machine.Blob([extended.files[0]]);
  // PUAE reads its playlist once. Reserve empty virtual paths so later inserts
  // do not require rebooting, overwriting an existing disk or editing the source.
  const paths = [];
  if (disks.length) {
    for (let i = 0; i < maxDisks; i++) {
      paths.push(slot(i));
      external[slot(i)] = new machine.Blob(disks[i] ? [disks[i]] : []);
    }
  }
  const url = URL.createObjectURL(disks.length ? new Blob([paths.join('\n') + '\n']) : file);
  const base = (disks[0] ?? file).name.slice(0, -4).replace(/[^\w .-]/g, '_').slice(0, 100);
  const joyport = $('#joyport').value;
  const failure = $('#failure');
  const corePaths = {};
  if (disks.length) {
    for (const asset of ['puae-wasm.data', 'puae-legacy-wasm.data', 'reports/puae.json'])
      corePaths[asset.split('/').at(-1)] = new URL(`./runtime/floppy/${asset}`, import.meta.url).href;
  }

  // EmulatorJS reports some startup failures in its UI and others as uncaught WASM errors.
  const startup = new MutationObserver(() => {
    if (machine.EJS_emulator?.failedToStart || doc.querySelector('.ejs_error_text')) fail();
  });
  startup.observe(doc.body, { childList: true, attributes: true, subtree: true });
  const timeout = setTimeout(() => fail('The Amiga emulator timed out while starting.'), 60000);
  function finishLoading() {
    clearTimeout(timeout);
    startup.disconnect();
    URL.revokeObjectURL(url);
  }
  function fail(reason = 'The Amiga emulator failed to start. Try a different file, machine or Kickstart ROM.') {
    if (!frame.isConnected || !failure.hidden) return;
    finishLoading();
    drive = null;
    reset.disabled = insert.disabled = disk.disabled = true;
    $('#player').hidden = true;
    failure.textContent = reason;
    failure.hidden = false;
    $('#back').focus();
  }
  function onError(event) {
    if (reset.disabled) fail();
    else if ((event.error ?? event.reason) instanceof machine.WebAssembly.RuntimeError)
      fail('The Amiga emulator stopped unexpectedly. Return to the launcher to try another file.');
  }
  machine.addEventListener('error', onError);
  machine.addEventListener('unhandledrejection', onError);

  Object.assign(machine, {
    EJS_player: '#display', EJS_core: 'puae', EJS_threads: requiresThreads(selection.type), EJS_startOnLoaded: true,
    EJS_paths: corePaths,
    EJS_disableDatabases: true, EJS_disableAutoLang: false, EJS_disableLocalStorage: true,
    EJS_Buttons: { exitEmulation: false, restart: false, diskButton: false },
    EJS_gameUrl: url, EJS_gameName: `${base || 'media'}.${disks.length ? 'm3u' : selection.type}`,
    EJS_externalFiles: external,
    EJS_defaultOptions: {
      puae_model: model.value, puae_kickstart: firmware === 'kick40060.CD32' ? 'auto' : firmware,
      puae_use_whdload: selection.type === 'zip' ? 'files' : 'disabled',
      puae_floppy_multidrive: 'disabled', puae_floppy_speed: '800', puae_floppy_sound: '0', puae_autoloadfastforward: 'enabled',
      puae_joyport: joyport, keyboardInput: joyport === 'mouse' ? 'enabled' : 'disabled',
    },
    EJS_onGameStart: () => {
      finishLoading();
      machine.requestAnimationFrame(() => {
        if (!machine.EJS_emulator?.started || machine.EJS_emulator.failedToStart) fail();
        else if (failure.hidden && frame.isConnected) {
          reset.disabled = false;
          if (disks.length) {
            fitFloppyDisplay(machine);
            const manager = machine.EJS_emulator.gameManager;
            drive = { frame, manager };
            const count = manager.getDiskCount();
            disk.disabled = disks.length < 2 || count < disks.length;
            insert.disabled = disks.length >= count;
            if (count < disks.length) notice('The emulator could not mount the complete disk set.');
          }
          frame.focus();
        }
      });
    },
  });
  const script = doc.createElement('script');
  script.src = new URL('./runtime/loader.js', import.meta.url).href;
  script.onerror = () => fail('Amiga runtime unavailable. The host needs the local EmulatorJS and PUAE files.');
  doc.head.append(script);
}
