import { actionMessage, choiceMessage } from './protocol.js';
import { TARGET, GAP } from './layout.js';

// GameKeys codes (src/Colonization.Game/Engine/Input.cs). The game reads keypad digits as directions.
export const KEYS = { Enter: 0x0d, Escape: 0x1b, Space: 0x20, Backspace: 0x08, Menu: 0x200, F1: 0x13b };
const ch = c => c.charCodeAt(0);
const DPAD = [['7', '↖'], ['8', '↑'], ['9', '↗'], ['4', '←'], null, ['6', '→'], ['1', '↙'], ['2', '↓'], ['3', '↘']];
// Keypad digits: the d-pad already offers the scene's direction actions.
const DPAD_KEYS = new Set(DPAD.filter(Boolean).map(d => String(ch(d[0]))));

/**
 * On-screen controls for touch devices: 8-way d-pad (keypad digits, hold to repeat), Enter/Esc/Menu/Help, the
 * top scene's ContextActions (unit orders, end of turn, Continue …), keyboard/fullscreen/mute toggles. Collapsible; layout (dock below the
 * game or side columns, see layout.js) is computed by main.js and applied with place().
 */
export class Controls {
  constructor(root, { send, onKeyboard, onFullscreen, onMute, onToggle }) {
    this.root = root; this.send = send;
    this.collapsed = false;
    this.dpad = root.querySelector('#dpad');
    this.panel = root.querySelector('#choices');
    this.choices = null;
    this.zones = [...root.querySelectorAll('.zone')];
    this.ctx = [];
    this.fixed = [];
    this.pressed = 0;
    for (const d of DPAD) {
      const b = document.createElement('button');
      if (!d) { b.className = 'dpad-center'; b.textContent = '⏎'; b.title = 'Enter'; this.hold(b, KEYS.Enter, false); }
      else { b.textContent = d[1]; b.title = `Keypad ${d[0]}`; b.dataset.key = d[0]; this.hold(b, ch(d[0]), true); }
      this.dpad.append(b);
    }
    this.fixed = [
      this.button('Enter', 'Enter / end turn', KEYS.Enter, 'fixed'),
      this.button('Esc', 'Escape / cancel', KEYS.Escape, 'fixed'),
      this.button('Menu', 'Open the menu bar', KEYS.Menu, 'fixed'),
      this.button('Help', 'Help (F1)', KEYS.F1, 'fixed'),
    ];
    this.tool(document.querySelector('#btn-keyboard'), onKeyboard);
    this.tool(document.querySelector('#btn-fullscreen'), onFullscreen);
    this.tool(document.querySelector('#btn-mute'), onMute);
    this.tool(document.querySelector('#btn-collapse'), () => { this.setCollapsed(!this.collapsed); onToggle?.(); });
  }

  press(key) { this.pressed++; this.send(actionMessage(key)); navigator.vibrate?.(8); }

  /** A labelled action button; placed into a zone by {@link place}. Long labels wrap to two lines. */
  button(label, title, key, cls) {
    const b = document.createElement('button');
    const span = document.createElement('span');
    span.textContent = label;
    b.append(span);
    b.title = title; b.dataset.code = key; b.setAttribute('aria-label', title);
    b.className = cls;
    this.hold(b, key, false);
    return b;
  }

  /** Fires on pointerdown (no 300 ms click delay); repeats while held when `repeat`. */
  hold(el, key, repeat) {
    let timer = 0;
    const stop = () => { clearTimeout(timer); timer = 0; el.classList.remove('down'); };
    el.addEventListener('pointerdown', e => {
      e.preventDefault();
      el.classList.add('down');
      try { el.setPointerCapture(e.pointerId); } catch {}
      this.press(key);
      if (repeat) { const tick = d => { timer = setTimeout(() => { this.press(key); tick(140); }, d); }; tick(400); }
    });
    for (const n of ['pointerup', 'pointercancel', 'lostpointercapture']) el.addEventListener(n, stop);
    el.addEventListener('contextmenu', e => e.preventDefault());
  }

  tool(el, fn) {
    el.addEventListener('pointerdown', e => e.preventDefault());
    el.addEventListener('click', e => { e.preventDefault(); fn(e); });
  }

  /** ContextActions published by the top scene (labels + key codes). */
  setContextActions(all) {
    const list = all.filter(a => !DPAD_KEYS.has(String(a.key)));
    for (const b of this.ctx) b.remove();
    this.ctx = list.map(a => this.button(a.label, a.label, a.key, 'ctx'));
    // Fixed buttons duplicated by a context action (e.g. Enter/Esc/Menu) are hidden while it is shown.
    const keys = new Set(list.map(a => String(a.key)));
    for (const b of this.fixed) b.hidden = keys.has(b.dataset.code);
  }

  /**
   * The top scene's choice list (popup rows, menu items, Colonizopedia entries; null when none): shown as
   * large rows in place of the d-pad. A row fires on click (not pointerdown) so the list can be scrolled.
   */
  setChoices(c) {
    const old = this.choices;
    this.choices = c?.items?.length ? c : null;
    if (!this.choices) { this.panel.querySelector('.list').replaceChildren(); return; }
    const list = this.panel.querySelector('.list');
    if (!old || old.id !== c.id) {
      const keep = old && old.title === c.title ? list.scrollTop : 0;
      this.panel.querySelector('.title').textContent = c.title ?? '';
      list.replaceChildren(...c.items.map((it, i) => {
        const b = document.createElement('button');
        const span = document.createElement('span');
        span.textContent = (it.checked == null ? '' : it.checked ? '☑ ' : '☐ ') + it.label;
        b.append(span);
        b.disabled = !it.enabled;
        b.setAttribute('role', 'option');
        b.addEventListener('click', e => {
          e.preventDefault();
          this.pressed++;
          this.send(choiceMessage(i, this.choices.id));
          navigator.vibrate?.(8);
        });
        b.addEventListener('contextmenu', e => e.preventDefault());
        return b;
      }));
      const pager = this.panel.querySelector('.pager');
      const pages = [c.less, c.more].filter(Boolean);
      pager.replaceChildren(...pages.map(a => this.button(a.label, a.label, a.key, 'page')));
      pager.hidden = !pages.length;
      list.scrollTop = keep;
    }
    [...list.children].forEach((b, i) => {
      b.classList.toggle('selected', i === c.selected);
      b.setAttribute('aria-selected', String(i === c.selected));
    });
    if (!old || old.id !== c.id || old.selected !== c.selected) list.children[c.selected]?.scrollIntoView({ block: 'nearest' });
  }

  /** Buttons to lay out, in order: the scene's context actions, then the fixed keys not duplicated by them.
   * With a choice list only Esc stays: a row replaces Enter, scenes publish their own Help, Menu would close it. */
  get buttons() {
    const fixed = this.fixed.filter(b => !b.hidden && (!this.choices || b.dataset.code === String(KEYS.Escape)));
    return [...this.ctx, ...fixed];
  }

  /** Applies a {@link solveLayout} result: absolute boxes for the d-pad and the button zones. */
  place(layout) {
    const box = (el, r) => Object.assign(el.style, { left: `${r.x}px`, top: `${r.y}px`, width: `${r.width}px`, height: `${r.height}px` });
    const d = layout.dpad;
    box(this.dpad, { x: d.x, y: d.y, width: d.size, height: d.size });
    this.dpad.hidden = !!layout.choices;
    this.panel.hidden = !layout.choices;
    if (layout.choices) {
      box(this.panel, layout.choices);
      // The title only where it leaves room for about four rows (it repeats the popup's text).
      const pager = this.panel.querySelector('.pager').hidden ? 0 : TARGET + GAP;
      this.panel.querySelector('.title').hidden = !this.choices?.title || layout.choices.height - pager < 4 * (TARGET + GAP) + 60;
    }
    const list = this.buttons;
    let next = 0;
    this.zones.forEach((el, i) => {
      const z = layout.zones[i];
      el.hidden = !z;
      if (!z) { el.replaceChildren(); return; }
      box(el, z);
      const rows = Math.max(1, Math.ceil(z.count / z.cols));
      const rowH = Math.max(TARGET, Math.min(56, Math.floor((z.height + GAP) / rows) - GAP));
      Object.assign(el.style, { gridTemplateColumns: `repeat(${z.cols}, minmax(0, 1fr))`, gridAutoRows: `${rowH}px`, fontSize: `${z.font}px` });
      el.classList.toggle('scroll', z.overflow);
      el.replaceChildren(...list.slice(next, next + z.count));
      next += z.count;
    });
  }

  setVisible(v) { this.root.hidden = !v; }
  setCollapsed(c) { this.collapsed = c; this.root.classList.toggle('collapsed', c); localStorage.setItem('colz.controls', c ? 'collapsed' : 'open'); }
}
