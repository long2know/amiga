import { detectMedia, kickstartName } from './media.js';

const $ = selector => document.querySelector(selector);
const media = $('#media'), kickstart = $('#kickstart'), model = $('#model');
const play = $('#play'), status = $('#status'), reset = $('#reset');
let type, firmware, message = '';

function update() {
  play.disabled = true;
  const rom = kickstart.files[0];
  $('#clear').hidden = !rom;
  $('#firmware').textContent = rom ? rom.name : 'Built-in AROS';
  try {
    firmware = kickstartName(rom, model.value);
    status.textContent = message;
    play.disabled = !type;
  } catch (error) {
    status.textContent = error.message;
  }
}

media.onchange = async () => {
  const file = media.files[0];
  type = undefined;
  message = file ? 'Checking media…' : '';
  update();
  if (!file) return;
  try {
    const result = await detectMedia(file);
    if (file !== media.files[0]) return;
    type = result;
    message = type === 'adf' ? 'ADF disk ready.' : 'WHDLoad ZIP ready.';
  } catch (error) {
    if (file !== media.files[0]) return;
    message = error.message;
  }
  update();
};
model.onchange = kickstart.onchange = update;
$('#clear').onclick = () => {
  kickstart.value = '';
  update();
};

play.onclick = () => {
  play.disabled = true;
  status.textContent = '';
  $('main').hidden = true;
  $('#name').textContent = media.files[0].name;
  $('#session').hidden = false;
  startMachine();
};

// Recreate the runtime rather than calling PUAE's synchronous reset, which
// can block the browser's main thread. The selected files stay in the launcher.
reset.onclick = startMachine;
function startMachine() {
  reset.disabled = true;
  const frame = document.createElement('iframe');
  frame.title = 'Amiga display';
  frame.allowFullscreen = true;
  frame.srcdoc = '<!doctype html><body style="margin:0;background:black"><div id="display" style="height:100vh"></div></body>';
  frame.addEventListener('load', () => boot(frame), { once: true });
  $('#player').replaceChildren(frame);
}

function boot(frame) {
  const machine = frame.contentWindow;
  const doc = frame.contentDocument;
  const file = media.files[0];
  const url = URL.createObjectURL(file);
  const base = file.name.slice(0, -4).replace(/[^\w .-]/g, '_').slice(0, 100);
  const joyport = $('#joyport').value;
  const failure = $('#failure');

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
    reset.disabled = true;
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
    EJS_player: '#display', EJS_core: 'puae', EJS_threads: false, EJS_startOnLoaded: true,
    EJS_disableDatabases: true, EJS_disableAutoLang: false, EJS_disableLocalStorage: true,
    EJS_Buttons: { exitEmulation: false, restart: false },
    EJS_gameUrl: url, EJS_gameName: `${base || 'media'}.${type}`,
    // A blob URL has no filename. Mount the local ROM under PUAE's expected system name.
    EJS_externalFiles: firmware === 'aros' ? {} : { [`/${firmware}`]: new machine.File([kickstart.files[0]], firmware) },
    EJS_defaultOptions: {
      puae_model: model.value, puae_kickstart: firmware, puae_use_whdload: 'files',
      puae_floppy_speed: '800', puae_floppy_sound: '0', puae_autoloadfastforward: 'enabled',
      puae_joyport: joyport, keyboardInput: joyport === 'mouse' ? 'enabled' : 'disabled',
    },
    EJS_onGameStart: () => {
      finishLoading();
      machine.requestAnimationFrame(() => {
        if (!machine.EJS_emulator?.started || machine.EJS_emulator.failedToStart) fail();
        else if (failure.hidden && frame.isConnected) {
          reset.disabled = false;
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
