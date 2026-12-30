import { POINTER_ACTION, POINTER_DEVICE, MSG, pointerMessage, keyMessage, textMessage, stepMessage } from './protocol.js';
import { TouchGestureRecognizer, ZoomAccumulator, slopFor } from './gestures.js';

const BUTTONS = { left: 0, right: 1, middle: 2 };
const DOM_BUTTON = { 0: 0, 1: 2, 2: 1 }; // DOM main/aux/secondary → wire L/M/R
// Keys the browser would otherwise act on (scrolling, back navigation, find...).
const CAPTURE = new Set(['Tab', 'Backspace', 'Space', 'ArrowUp', 'ArrowDown', 'ArrowLeft', 'ArrowRight', 'PageUp', 'PageDown',
  'Home', 'End', 'F1', 'F2', 'F3', 'F4', 'F5', 'F6', 'F7', 'F8', 'F9', 'F10', 'Enter', 'Escape', 'Slash', 'Quote']);

/**
 * Maps DOM input to wire messages. Mouse/pen pass through; touch goes through the gesture recognizer
 * (tap → left click, long-press → right click, drag → held left, pinch → zoom steps). Wheel → scroll,
 * ctrl/meta+wheel → zoom. Physical keys send KEY; the on-screen keyboard (hidden input) sends TEXT.
 */
export class InputMapper {
  constructor(target, renderer, send, { onActivity } = {}) {
    this.target = target; this.renderer = renderer; this.send = send; this.onActivity = onActivity ?? (() => {});
    this.touches = new Map();
    this.gestures = new TouchGestureRecognizer();
    this.zoom = new ZoomAccumulator();
    this.wheelAcc = 0;
    this.heldMouse = new Set();
    this.lastMove = null;
    this.timer = 0;
    this.stats = { pointer: 0, keys: 0, text: 0, zoom: 0, scroll: 0 };
    this.bind();
  }

  bind() {
    const t = this.target, opts = { passive: false };
    t.addEventListener('pointerdown', e => this.onPointer(e, 'down'), opts);
    t.addEventListener('pointermove', e => this.onPointer(e, 'move'), opts);
    t.addEventListener('pointerup', e => this.onPointer(e, 'up'), opts);
    t.addEventListener('pointercancel', e => this.onPointer(e, 'cancel'), opts);
    t.addEventListener('lostpointercapture', e => { if (e.pointerType === 'touch' && this.touches.has(e.pointerId)) this.onPointer(e, 'cancel'); });
    t.addEventListener('contextmenu', e => e.preventDefault());
    t.addEventListener('wheel', e => this.onWheel(e), opts);
    // Stop iOS Safari's own pinch/double-tap zoom on the game.
    for (const n of ['gesturestart', 'gesturechange', 'touchstart', 'touchmove', 'dblclick'])
      t.addEventListener(n, e => { if (e.cancelable) e.preventDefault(); }, opts);
    window.addEventListener('keydown', e => this.onKey(e, true));
    window.addEventListener('keyup', e => this.onKey(e, false));
    window.addEventListener('blur', () => this.releaseAll());
  }

  pointer(action, device, button, x, y) {
    this.stats.pointer++;
    this.send(pointerMessage(POINTER_ACTION[action], POINTER_DEVICE[device], button, x, y));
  }

  onPointer(e, kind) {
    if (e.cancelable) e.preventDefault();
    this.onActivity(e);
    const device = e.pointerType === 'touch' ? 'touch' : e.pointerType === 'pen' ? 'pen' : 'mouse';
    const p = this.renderer.toGame(e.clientX, e.clientY);
    if (device === 'touch') {
      if (kind === 'down') { this.touches.set(e.pointerId, { id: e.pointerId, ...p }); try { this.target.setPointerCapture(e.pointerId); } catch {} }
      else if (kind === 'move') { if (!this.touches.has(e.pointerId)) return; this.touches.set(e.pointerId, { id: e.pointerId, ...p }); }
      else this.touches.delete(e.pointerId);
      this.runGestures();
      return;
    }
    // Mouse and pen: direct passthrough (pen behaves like a mouse; barrel button = right).
    const button = DOM_BUTTON[e.button] ?? 0;
    if (kind === 'move') {
      for (const ev of (e.getCoalescedEvents?.() ?? []).slice(-1)) Object.assign(p, this.renderer.toGame(ev.clientX, ev.clientY));
      if (this.lastMove && this.lastMove.x === p.x && this.lastMove.y === p.y) return;
      this.lastMove = p;
      this.pointer('move', device, 0, p.x, p.y);
    } else if (kind === 'down') {
      // preventDefault above suppresses the browser's usual click-to-focus.
      this.target.focus({ preventScroll: true });
      try { this.target.setPointerCapture(e.pointerId); } catch {}
      this.heldMouse.add(button);
      this.pointer('move', device, 0, p.x, p.y);
      this.pointer('down', device, button, p.x, p.y);
    } else {
      const buttons = kind === 'cancel' ? [...this.heldMouse] : [button];
      for (const b of buttons) if (this.heldMouse.delete(b)) this.pointer('up', device, b, p.x, p.y);
    }
  }

  runGestures() {
    const now = performance.now() / 1000;
    // The slop is in game px but fingers jitter in CSS px: rescale it for the current canvas size.
    if (!this.gestures.isActive) this.gestures.slop = slopFor(this.renderer.gamePerCss());
    for (const ev of this.gestures.update(now, [...this.touches.values()])) {
      const x = Math.round(ev.x), y = Math.round(ev.y);
      if (ev.type === 'move') this.pointer('move', 'touch', 0, x, y);
      else if (ev.type === 'button') this.pointer(ev.pressed ? 'down' : 'up', 'touch', BUTTONS[ev.button], x, y);
      else if (ev.type === 'zoom') { const s = this.zoom.add(ev.factor); if (s) { this.stats.zoom++; this.send(stepMessage(MSG.ZOOM, s)); } }
    }
    if (!this.gestures.isActive) this.zoom.reset();
    // A held, motionless finger must still turn into a long-press without further events.
    clearTimeout(this.timer);
    if (this.gestures.isPending) this.timer = setTimeout(() => this.runGestures(), 60);
  }

  onWheel(e) {
    e.preventDefault();
    this.onActivity(e);
    const unit = e.deltaMode === 1 ? 1 : e.deltaMode === 2 ? 3 : 1 / 100;
    this.wheelAcc += e.deltaY * unit;
    const steps = Math.trunc(this.wheelAcc);
    if (!steps) return;
    this.wheelAcc -= steps;
    if (e.ctrlKey || e.metaKey) { this.stats.zoom++; this.send(stepMessage(MSG.ZOOM, -steps)); } // pinch on trackpads arrives as ctrl+wheel
    else { this.stats.scroll++; this.send(stepMessage(MSG.SCROLL, steps)); }
  }

  onKey(e, down) {
    if (e.target?.dataset?.osk) return; // on-screen keyboard input handles itself
    if (e.target?.closest?.('[data-no-game-keys]')) return; // dialogs (display settings) keep their keys
    if (e.target instanceof HTMLButtonElement && (e.key === 'Enter' || e.key === ' ')) return;
    if (e.isComposing) return;
    if (CAPTURE.has(e.code) || e.key.length === 1 || /^F\d+$/.test(e.key)) e.preventDefault();
    if (e.code === 'F11') return;
    this.onActivity(e);
    const mods = (e.shiftKey ? 1 : 0) | (e.ctrlKey ? 2 : 0) | (e.altKey ? 4 : 0) | (e.metaKey ? 8 : 0);
    if (down) this.stats.keys++;
    this.send(keyMessage(down, e.code || '', e.key || '', mods, e.repeat));
  }

  /** Sends a key press+release from an on-screen control (marked virtual: no physical keyboard implied). */
  tapKey(code, key = '') {
    this.send(keyMessage(true, code, key, 0, false, true));
    this.send(keyMessage(false, code, key, 0, false, true));
  }

  releaseAll() {
    for (const b of this.heldMouse) this.pointer('up', 'mouse', b, this.lastMove?.x ?? 0, this.lastMove?.y ?? 0);
    this.heldMouse.clear();
    this.touches.clear();
    this.runGestures();
  }
}

/**
 * Hidden text field that brings up the phone's keyboard while the game requests text. Typed characters are
 * diffed against a sentinel value and sent as TEXT; Backspace/Enter go out as virtual KEY messages.
 */
export class OnScreenKeyboard {
  constructor(el, send) {
    this.el = el; this.send = send; this.active = false;
    el.dataset.osk = '1';
    const SENT = '\u200b\u200b';
    this.sentinel = SENT;
    const resetValue = () => { el.value = SENT; el.setSelectionRange(SENT.length, SENT.length); };
    resetValue();
    el.addEventListener('beforeinput', e => {
      if (!e.cancelable) return; // the 'input' diff below handles non-cancelable IME edits
      if (e.inputType === 'deleteContentBackward') { e.preventDefault(); this.key('Backspace'); }
      else if (e.inputType === 'insertLineBreak' || e.inputType === 'insertParagraph') { e.preventDefault(); this.key('Enter'); }
    });
    el.addEventListener('input', () => {
      const v = el.value;
      if (v.length < SENT.length) { for (let i = v.length; i < SENT.length; i++) this.key('Backspace'); }
      else { const typed = v.replaceAll('\u200b', ''); if (typed) this.send(textMessage(typed)); }
      resetValue();
    });
    el.addEventListener('keydown', e => {
      if (e.key === 'Enter' || e.key === 'Escape' || e.key === 'Tab') { e.preventDefault(); this.key(e.key === 'Tab' ? 'Tab' : e.key); }
    });
  }
  key(name) {
    this.send(keyMessage(true, name, name, 0, false, true));
    this.send(keyMessage(false, name, name, 0, false, true));
  }
  setRequest({ active, numeric = false, maxLength = 0 }) {
    this.active = active;
    this.el.inputMode = numeric ? 'numeric' : 'text';
    if (maxLength) this.el.dataset.max = maxLength;
  }
  /** Must run inside a user gesture on iOS for the keyboard to appear. */
  open() { this.el.focus({ preventScroll: true }); }
  close() { this.el.blur(); }
}
