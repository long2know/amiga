// Mirror of Colonization.Game.Engine.Presentation.TouchGestureRecognizer (keep in sync).
// Coordinates are in game pixels. tap → left click, long-press → right click, drag → held left + moves,
// pinch → zoom factor. Events: {type:'move',x,y} | {type:'button',button:'left'|'right',pressed,x,y} | {type:'zoom',factor,x,y}
/** Finger jitter tolerated by a tap / long-press, in CSS px (TouchGestureRecognizer.SlopPoints). */
export const SLOP_CSS = 10;
/** SLOP_CSS in game pixels for a canvas showing `gamePerCss` game px per CSS px (TouchGestureRecognizer.SlopFor). */
export const slopFor = gamePerCss => Math.max(2, SLOP_CSS * gamePerCss);

export class TouchGestureRecognizer {
  constructor({ longPressSeconds = 0.5, slop = 4, minZoomStep = 0.02 } = {}) {
    Object.assign(this, { longPressSeconds, slop, minZoomStep });
    this.phase = 'idle';
  }

  get isActive() { return this.phase !== 'idle'; }
  get isPending() { return this.phase === 'pending'; }
  reset() { this.phase = 'idle'; }

  /** touches: [{id,x,y}] currently down; time in seconds. Returns emitted events. */
  update(time, touches) {
    const out = [], n = touches.length, t0 = touches[0];
    switch (this.phase) {
      case 'idle':
        if (n === 1) this.beginPending(time, t0); else if (n >= 2) this.beginPinch(touches);
        break;
      case 'pending':
        if (n === 0) {
          out.push(this.ev('move'), this.btn('left', true), this.btn('left', false));
          this.phase = 'idle';
        } else if (n >= 2) this.beginPinch(touches);
        else if (t0.id !== this.id) this.beginPending(time, t0);
        else if (Math.hypot(t0.x - this.sx, t0.y - this.sy) > this.slop) {
          out.push(this.ev('move'), this.btn('left', true));
          this.move(t0, out);
          this.phase = 'dragging';
        } else if (time - this.st >= this.longPressSeconds) {
          out.push(this.ev('move'), this.btn('right', true), this.btn('right', false));
          this.phase = 'longPressed';
        }
        break;
      case 'dragging':
        if (n === 1 && t0.id === this.id) { if (t0.x !== this.lx || t0.y !== this.ly) this.move(t0, out); break; }
        out.push({ type: 'button', button: 'left', pressed: false, x: this.lx, y: this.ly });
        if (n >= 2) this.beginPinch(touches); else this.phase = n === 0 ? 'idle' : 'ignoring';
        break;
      case 'longPressed':
        if (n === 0) this.phase = 'idle'; else if (n >= 2) this.beginPinch(touches);
        break;
      case 'pinching': {
        if (n < 2) { this.phase = n === 0 ? 'idle' : 'ignoring'; break; }
        const d = Math.hypot(touches[1].x - t0.x, touches[1].y - t0.y);
        if (this.pd > 0 && d > 0 && Math.abs(d / this.pd - 1) >= this.minZoomStep) {
          out.push({ type: 'zoom', factor: d / this.pd, x: (t0.x + touches[1].x) / 2, y: (t0.y + touches[1].y) / 2 });
          this.pd = d;
        } else if (this.pd <= 0) this.pd = d;
        break;
      }
      case 'ignoring':
        if (n === 0) this.phase = 'idle'; else if (n >= 2) this.beginPinch(touches);
        break;
    }
    return out;
  }

  beginPending(time, t) { this.phase = 'pending'; this.id = t.id; this.sx = this.lx = t.x; this.sy = this.ly = t.y; this.st = time; }
  beginPinch(t) { this.phase = 'pinching'; this.pd = Math.hypot(t[1].x - t[0].x, t[1].y - t[0].y); }
  move(t, out) { this.lx = t.x; this.ly = t.y; out.push({ type: 'move', x: t.x, y: t.y }); }
  ev(type) { return { type, x: this.sx, y: this.sy }; }
  btn(button, pressed) { return { type: 'button', button, pressed, x: this.sx, y: this.sy }; }
}

/** Accumulates pinch factors into discrete zoom steps (one step per ±25 %). */
export class ZoomAccumulator {
  constructor(stepFactor = 1.25) { this.log = 0; this.step = Math.log(stepFactor); }
  add(factor) {
    this.log += Math.log(factor);
    const steps = Math.trunc(this.log / this.step);
    this.log -= steps * this.step;
    return steps;
  }
  reset() { this.log = 0; }
}
