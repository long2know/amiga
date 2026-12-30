import { MSG, WIDTH, MAX_WIDTH, supportsDeflate, decodeFrame, decodeAudio, ackMessage, keyframeRequest, screenMessage, wideWidth } from './protocol.js';
import { Renderer } from './renderer.js';
import { InputMapper, OnScreenKeyboard } from './input.js';
import { AudioPlayer } from './audio.js';
import { Controls } from './controls.js';
import { solveLayout } from './layout.js';
import { SavesDialog, clientId } from './saves.js';
import { DisplayController, SettingsDialog, registerRenderMode, onRenderModesChanged, isWide } from './settings.js';
import { FilterMode, FILTERS, XBRZ_SCALES } from './filters/index.js';

const $ = s => document.querySelector(s);
const params = new URLSearchParams(location.search);
const TOKEN_KEY = 'colz.token';

const canvas = $('#screen'), stage = $('#stage'), overlay = $('#overlay'), controlsRoot = $('#controls');
const renderer = new Renderer(canvas);
if (params.get('aspect')) renderer.options.aspect = params.get('aspect');
const audio = new AudioPlayer();
const isTouch = params.has('controls') ? params.get('controls') !== '0'
  : (navigator.maxTouchPoints > 0 && matchMedia('(pointer: coarse)').matches);

let ws = null, session = null, welcome = null, retry = 0, retryTimer = 0, closedFinal = false, restarting = false, toastTimer = 0;
let decodeChain = Promise.resolve(), decodeErrors = 0, lastSeq = -1;
const stats = { frames: 0, frameBytes: 0, audioPackets: 0, audioBytes: 0, connects: 0, resumed: 0, newSessions: 0, rtt: 0, lastError: null };

function toast(text, ms = 7000) {
  const t = $('#toast');
  t.textContent = text; t.hidden = false;
  clearTimeout(toastTimer);
  toastTimer = setTimeout(() => { t.hidden = true; }, ms);
}

function send(buf) { if (ws && ws.readyState === WebSocket.OPEN) ws.send(buf); }

const input = new InputMapper(canvas, renderer, send, { onActivity: unlock });
const osk = new OnScreenKeyboard($('#osk'), send);
const controls = new Controls(controlsRoot, {
  send,
  onKeyboard: () => { unlock(); document.activeElement === osk.el ? osk.close() : osk.open(); },
  onFullscreen: toggleFullscreen,
  onMute: () => { audio.setMuted(!audio.muted); updateTools(); },
  onToggle: layout,
});
controls.setCollapsed(localStorage.getItem('colz.controls') === 'collapsed');
const saves = new SavesDialog($('#saves'));
controls.tool($('#btn-saves'), () => saves.toggle());

// ---- display settings (render mode, scaling, filters; settings.js) ----
const socketListeners = new Set();
const filterMode = new FilterMode();
registerRenderMode('filtered', filterMode);
const display = new DisplayController({
  renderer, storage: localStorage, params,
  env: {
    stage, screen: canvas, send, params,
    onSocketMessage: fn => { socketListeners.add(fn); return () => socketListeners.delete(fn); },
    getViewport: () => renderer.view, dpr: () => window.devicePixelRatio || 1,
  },
  onFallback: reason => toast(reason),
  onChange: () => { settingsDialog.sync(); layout(); },
});
const settingsDialog = new SettingsDialog($('#settings'), display, { filters: FILTERS, scales: XBRZ_SCALES });
controls.tool($('#btn-settings'), () => settingsDialog.toggle());
// A mode registered later (the HD renderer module) is picked up if it is the stored choice.
onRenderModesChanged(() => { if (display.settings.mode !== display.activeName) display.refresh(); });
import('./enhanced/index.js').catch(() => {});
document.body.classList.toggle('touch', isTouch);

// ---- audio unlock (must happen inside a user gesture; iOS) ----
function unlock() {
  if (params.get('audio') === 'off') return;
  const p = audio.unlock();
  if (p) $('#audio-hint').hidden = true;
}
for (const n of ['pointerdown', 'keydown', 'touchend']) window.addEventListener(n, unlock, { capture: true, passive: true });

// ---- layout ----
function insets() {
  const s = getComputedStyle(document.documentElement);
  const v = n => parseFloat(s.getPropertyValue(n)) || 0;
  return { top: v('--sat'), right: v('--sar'), bottom: v('--sab'), left: v('--sal') };
}

// Layout hysteresis: the game area shrinks at once when more buttons are needed, but only grows back after the
// smaller set has lasted GROW_DELAY ms with no touch for as long, so a popup opening (fewer actions) does not
// move the game under a finger. A viewport / collapse change starts afresh.
const GROW_DELAY = 1500;
const budget = { key: '', buttons: 0, timer: 0 };
let lastTouch = 0;
window.addEventListener('pointerdown', () => { lastTouch = performance.now(); }, { capture: true, passive: true });
function buttonBudget(key, n) {
  clearTimeout(budget.timer);
  if (key !== budget.key || n >= budget.buttons) Object.assign(budget, { key, buttons: n });
  else {
    const grow = () => {
      const idle = performance.now() - lastTouch;
      if (input.touches.size || idle < GROW_DELAY) { budget.timer = setTimeout(grow, GROW_DELAY - Math.min(idle, GROW_DELAY) + 50); return; }
      budget.buttons = 0;
      layout();
    };
    budget.timer = setTimeout(grow, GROW_DELAY);
  }
  return budget.buttons;
}

// ---- widescreen layout: the logical screen width follows the game area's aspect (docs/WEB.md) ----
const displayRows = () => (renderer.options.aspect === '4:3' ? 240 : 200);
const wide = () => { try { return isWide(display.settings); } catch { return false; } };
let wantedWidth = WIDTH;
function requestWidth(w) {
  if (w === wantedWidth) return;
  wantedWidth = w;
  send(screenMessage(w));
}

function layout() {
  const W = window.innerWidth, H = window.innerHeight, i = insets();
  let area = { x: i.left, y: i.top, width: W - i.left - i.right, height: H - i.top - i.bottom };
  const showControls = isTouch && !closedFinal;
  controls.setVisible(showControls);
  const toolbar = $('#toolbar');
  let solved = null;
  if (showControls && !controls.collapsed) {
    const tools = [...toolbar.children].filter(b => !b.hidden && getComputedStyle(b).display !== 'none').length;
    const buttons = buttonBudget(`${W}x${H}:${tools}:${i.top},${i.right},${i.bottom},${i.left}`, controls.buttons.length);
    solved = solveLayout({ width: W, height: H, insets: i, buttons, tools,
      gameHeight: displayRows(), choices: !!controls.choices, maxGameWidth: wide() ? MAX_WIDTH : WIDTH });
  }
  if (solved) {
    controls.place(solved);
    const t = solved.toolbar;
    Object.assign(toolbar.style, { left: `${t.x}px`, top: `${t.y}px`, width: `${t.width}px`, right: 'auto', justifyContent: t.center ? 'center' : '' });
    area = solved.game;
  } else toolbar.removeAttribute('style');
  toolbar.classList.toggle('docked', !!solved);
  controlsRoot.dataset.layout = solved?.mode ?? 'none';
  controlsRoot.dataset.overflow = solved?.overflow ? '1' : '0';
  requestWidth(wide() ? wideWidth(area.width, area.height, displayRows()) : WIDTH);
  renderer.options.fill = wide(); // widescreen: Auto scaling fills the area (viewport.js)
  renderer.layout(area);
  const portraitPhone = isTouch && H > W && W < 600;
  $('#rotate-hint').hidden = !portraitPhone || sessionStorage.getItem('colz.rotateDismissed') === '1';
}
new ResizeObserver(layout).observe(document.documentElement);
window.addEventListener('resize', layout);
window.addEventListener('orientationchange', () => setTimeout(layout, 100));
matchMedia('(resolution: 1dppx)').addEventListener?.('change', layout); // DPR change (zoom / moving monitors)
window.visualViewport?.addEventListener('resize', layout);
// The rotate hint never blocks input; it is shown for a few seconds once per browser session.
setTimeout(() => { sessionStorage.setItem('colz.rotateDismissed', '1'); layout(); }, 5000);

// ---- fullscreen ----
function toggleFullscreen() {
  const d = document, el = d.documentElement;
  if (d.fullscreenElement || d.webkitFullscreenElement) (d.exitFullscreen || d.webkitExitFullscreen).call(d);
  else {
    const req = el.requestFullscreen || el.webkitRequestFullscreen;
    if (req) Promise.resolve(req.call(el, { navigationUI: 'hide' })).then(() => screen.orientation?.lock?.('landscape').catch(() => {})).catch(() => {});
  }
}
document.addEventListener('fullscreenchange', () => { updateTools(); layout(); });
window.addEventListener('keydown', e => { if (e.code === 'F11' && !e.repeat) { e.preventDefault(); toggleFullscreen(); } });

function updateTools() {
  $('#btn-mute').textContent = audio.muted ? '🔇' : '🔊';
  $('#btn-fullscreen').hidden = !(document.fullscreenEnabled || document.webkitFullscreenEnabled);
}

// ---- connection ----
function showOverlay(text, button, action) {
  overlay.hidden = !text;
  $('#overlay-text').textContent = text ?? '';
  const b = $('#overlay-button');
  b.hidden = !button; b.textContent = button ?? '';
  b.onclick = action ?? null;
}

function connect() {
  clearTimeout(retryTimer);
  closedFinal = false;
  const q = new URLSearchParams();
  const token = localStorage.getItem(TOKEN_KEY);
  if (token) q.set('token', token);
  q.set('client', clientId());
  q.set('enc', params.get('enc') ?? (supportsDeflate() ? 'deflate' : 'rle'));
  q.set('audio', params.get('audio') ?? 'adpcm');
  if (isTouch) q.set('touch', '1');
  if (wantedWidth !== WIDTH) q.set('width', String(wantedWidth));
  const url = new URL(`ws?${q}`, location.href);
  url.protocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
  const sock = new WebSocket(url);
  sock.binaryType = 'arraybuffer';
  ws = sock;
  stats.connects++;
  if (!session) showOverlay('Connecting…');
  sock.onmessage = e => { if (ws === sock) onMessage(e.data); };
  sock.onclose = e => { if (ws === sock) onClose(e); };
}

function onMessage(data) {
  for (const fn of socketListeners) if (fn(data) === true) return;
  if (typeof data === 'string') return onControl(JSON.parse(data));
  const type = new Uint8Array(data, 0, 1)[0];
  if (type === MSG.FRAME) {
    stats.frameBytes += data.byteLength;
    decodeChain = decodeChain.then(() => decodeFrame(data)).then(f => {
      renderer.applyFrame(f);
      stats.frames++; lastSeq = f.seq;
      send(ackMessage(f.seq));
    }).catch(err => {
      decodeErrors++; stats.lastError = String(err);
      console.warn('frame decode failed; requesting keyframe', err);
      send(keyframeRequest());
    });
  } else if (type === MSG.AUDIO) {
    stats.audioPackets++; stats.audioBytes += data.byteLength;
    try { audio.push(decodeAudio(data)); } catch (err) { stats.lastError = String(err); }
  }
}

function onControl(m) {
  switch (m.type) {
    case 'welcome': {
      // A stored token that did not resume: the old session is gone (server restart, idle timeout).
      const lost = !m.resumed && (restarting || !!localStorage.getItem(TOKEN_KEY));
      welcome = m; session = m.session; retry = 0; restarting = false;
      if (m.resumed) stats.resumed++;
      else stats.newSessions++;
      if (lost) toast(m.saves === 'persistent'
        ? 'The previous session ended (server restart or timeout) and a new one was started. Your saved games are kept — use Load Game.'
        : 'The previous session ended; a new one was started.');
      localStorage.setItem(TOKEN_KEY, m.token);
      audio.clear();
      showOverlay(null);
      if (!audio.unlocked && m.audio && params.get('audio') !== 'off') $('#audio-hint').hidden = false;
      break;
    }
    case 'textInput':
      osk.setRequest(m);
      document.body.classList.toggle('text-input', m.active);
      if (m.active) { if (isTouch) osk.open(); } else osk.close();
      break;
    case 'actions': controls.setContextActions(m.actions ?? []); controls.setChoices(m.choices ?? null); layout(); break;
    // Ordered with the frames (decoded asynchronously) so a pending old-width frame is applied first.
    case 'screen': decodeChain = decodeChain.then(() => renderer.resize(m.width)); break;
    case 'backdrop': decodeChain = decodeChain.then(() => renderer.setBackdrop(m.x, m.width)); break;
    case 'pong': stats.rtt = Math.round(performance.now() - m.t); break;
    case 'ended':
      if (m.reason === 'restart') {
        // Server going down: keep reconnecting; the next welcome starts a new session.
        restarting = true;
        showOverlay('Server restarting — reconnecting…');
        break;
      }
      closedFinal = true;
      { localStorage.removeItem(TOKEN_KEY); session = null; showOverlay(`Game ended (${m.reason}).`, 'New game', () => connect()); }
      break;
    case 'error':
      stats.lastError = m.code;
      if (m.code === 'server_full') showOverlay('Server is full — retrying…');
      else if (m.code === 'unavailable') showOverlay('Game data unavailable on the server.');
      break;
  }
}

function onClose(e) {
  ws = null;
  input.releaseAll();
  if (closedFinal) return;
  if (e.reason === 'replaced') {
    closedFinal = true;
    showOverlay('This game was opened in another tab or device.', 'Continue here', () => connect());
    return;
  }
  const delay = Math.min(restarting ? 3000 : 8000, 500 * 2 ** retry++);
  showOverlay(`${restarting ? 'Server restarting' : 'Connection lost'} — reconnecting in ${Math.round(delay / 1000) || 1} s…`, 'Retry now', () => connect());
  retryTimer = setTimeout(connect, delay);
}
window.addEventListener('online', () => { if (!ws && !closedFinal) connect(); });
document.addEventListener('visibilitychange', () => { if (!document.hidden && !ws && !closedFinal) connect(); });
setInterval(() => { if (ws?.readyState === WebSocket.OPEN) ws.send(JSON.stringify({ type: 'ping', t: performance.now() })); }, 5000);

// ---- debug hooks (used by the e2e script) ----
window.colz = {
  stats, input: input.stats, audio: audio.stats, controls,
  get session() { return session; }, get welcome() { return welcome; }, get lastSeq() { return lastSeq; },
  get viewport() { return renderer.view; }, get decodeErrors() { return decodeErrors; },
  get screenWidth() { return renderer.width; }, get wantedWidth() { return wantedWidth; },
  hash: () => renderer.hash(), layout, solveLayout,
  dropConnection: () => ws?.close(4000, 'test'), saves, clientId, display, settingsDialog, filterMode, renderer,
};

if ('serviceWorker' in navigator && window.isSecureContext && params.get('sw') !== '0')
  navigator.serviceWorker.register('sw.js').catch(() => {});

updateTools();
layout();
display.start();
connect();
