// Touch layout solver: places the game, the d-pad, the toolbar and any number of action buttons so that
// nothing is cut off, every tap target is at least TARGET CSS px, and the game gets the largest possible
// scale. Two arrangements are evaluated and the one giving the bigger game wins:
//   side   – d-pad + toolbar (+ overflow buttons) in a left column, buttons in a right column of 0–3 sub-columns
//   bottom – a dock under the game: d-pad on the left, toolbar row + button grid to its right
// Controls first get their minimum size; space the game cannot use (aspect slack) is then given back to them.
// With `choices` (a popup/menu list is open, see Controls.setChoices) the d-pad's whole free cell becomes the
// choice panel; the game, toolbar and zones keep exactly the rects they have without it (no jump on open).
// Pure function (no DOM) so it can be checked for every viewport in tests.

export const TARGET = 44;   // minimum tap target (CSS px)
export const GAP = 6;
export const PAD = 6;
export const CELL_MIN = 64; // minimum width of a labelled button
const DPAD_MIN = 3 * TARGET + 2 * GAP;
const DPAD_MAX = 210;
const CELL_MAX = 180;

const rowsIn = h => Math.max(0, Math.floor((h + GAP) / (TARGET + GAP)));
const colsIn = (w, cell) => Math.max(0, Math.floor((w + GAP) / (cell + GAP)));
const span = (n, cell) => (n > 0 ? n * cell + (n - 1) * GAP : 0);

/** Game display size (CSS px) for an area; dh = 200 (square pixels) or 240 (4:3); mw = widest logical width
 * (320, or up to 480 in the widescreen layout, where the game widens to fill the area). */
function fit(w, h, dh, mw = 320) {
  const s = Math.max(0, Math.min(w / 320, h / dh));
  return { s, w: Math.min(w, mw * s), h: dh * s };
}

function fontFor(cell) { return cell >= 120 ? 15 : cell >= 88 ? 14 : 12; }

function zone(x, y, width, height, cols, count) {
  cols = Math.max(1, cols);
  const cell = (width - (cols - 1) * GAP) / cols;
  const rows = Math.ceil(count / cols);
  return { x, y, width, height, cols, count, rows, overflow: span(rows, TARGET) > height + 0.5, font: fontFor(cell) };
}

/**
 * @param {object} o
 * @param {number} o.width  viewport width (CSS px)
 * @param {number} o.height viewport height
 * @param {{top,right,bottom,left}} [o.insets] safe-area insets
 * @param {number} o.buttons number of labelled action buttons
 * @param {number} o.tools   number of toolbar icon buttons
 * @param {number} [o.gameHeight] 200 (square pixels) or 240 (4:3 display aspect)
 * @param {boolean} [o.choices] replace the d-pad with the choice panel (result.choices)
 * @param {number} [o.maxGameWidth] widest logical game width: 320 (classic) or 480 (widescreen layout)
 */
export function solveLayout({ width, height, insets = {}, buttons, tools, gameHeight = 200, choices = false, maxGameWidth = 320 }) {
  const i = { top: 0, right: 0, bottom: 0, left: 0, ...insets };
  const area = { x: i.left, y: i.top, w: Math.max(0, width - i.left - i.right), h: Math.max(0, height - i.top - i.bottom) };
  const dh = { h: gameHeight, mw: maxGameWidth };
  const all = [solveSide(area, buttons, tools, dh, false, choices), solveSide(area, buttons, tools, dh, true, choices),
    solveBottom(area, buttons, tools, dh, choices)].filter(Boolean);
  if (!all.length) return null;
  // Everything visible beats a bigger game; then the bigger game wins; on a near tie the orientation decides.
  const portrait = area.h > area.w;
  all.sort((p, q) => (p.overflow - q.overflow)
    || (Math.abs(p.scale - q.scale) < 0.01 * Math.max(p.scale, q.scale) ? (p.mode === 'bottom') === portrait ? -1 : 1 : q.scale - p.scale));
  return all[0];
}

/**
 * Column holding (top → bottom) the toolbar, a button grid and the d-pad. The toolbar moves out
 * (toolbarInside = false) when the column is too short for it.
 */
function column(w, h, nt) {
  const tcols = Math.max(1, colsIn(w, TARGET));
  const toolbarH = span(Math.ceil(nt / tcols), TARGET);
  const toolbarInside = h >= DPAD_MIN + GAP + toolbarH;
  const avail = h - (toolbarInside ? toolbarH + GAP : 0);
  const cols = Math.max(1, colsIn(w, CELL_MIN));
  return { w, h, tcols, toolbarH, toolbarInside, avail, cols, cap: rowsIn(avail - DPAD_MIN - GAP) * cols };
}

/** Places a column at (x, y) with `count` buttons in its grid; with `choices` the grid takes only the rows it
 * needs and the choice panel everything below it. */
function placeColumn(c, x, y, count, choices) {
  const rows = Math.ceil(count / c.cols);
  const grid = rows ? span(rows, TARGET) + GAP : 0;
  const dpad = Math.max(DPAD_MIN, Math.min(c.w, DPAD_MAX, c.avail - grid));
  const zy = y + (c.toolbarInside ? c.toolbarH + GAP : 0);
  const zh = choices ? Math.max(0, grid - GAP) : Math.max(0, c.avail - dpad - GAP);
  return {
    dpad: { x: x + Math.floor((c.w - dpad) / 2), y: y + c.h - dpad, size: dpad },
    choices: choices ? { x, y: zy + grid, width: c.w, height: Math.max(0, y + c.h - zy - grid) } : null,
    toolbar: c.toolbarInside ? { x, y, width: c.w, cols: c.tcols } : null,
    zone: count ? zone(x, zy, c.w, zh, c.cols, count) : null,
  };
}

/** Side columns; with `strip` the toolbar sits in a row above the game (uses height the game cannot fill). */
function solveSide(a, nb, nt, dh, strip, choices) {
  const h = a.h - 2 * PAD;
  if (h < DPAD_MIN) return null;
  const top = strip ? TARGET + 2 * PAD : 0;
  const colTools = strip ? 0 : nt;
  let L = DPAD_MIN + 2 * PAD;
  const leftCap = column(L - 2 * PAD, h, colTools).cap;
  const rrows = rowsIn(h);
  let k = 0;
  while (k < 3 && leftCap + k * rrows < nb) k++;
  let R = k ? span(k, CELL_MIN) + 2 * PAD : 0;
  if (a.w - L - R < 160) return null;

  // Give the width the game cannot use (its height binds) back to the columns.
  let g = fit(a.w - L - R, a.h - top, dh.h, dh.mw);
  const slack = a.w - L - R - g.w;
  if (slack > 0) {
    const growR = k ? Math.min(slack / 2, span(k, CELL_MAX) + 2 * PAD - R) : 0;
    const growL = Math.min(slack - growR, DPAD_MAX + 2 * PAD - L);
    R += Math.max(0, Math.floor(growR));
    L += Math.max(0, Math.floor(growL));
    g = fit(a.w - L - R, a.h - top, dh.h, dh.mw);
  }
  const gw = a.w - L - R;
  if (strip && span(nt, TARGET) > gw - 2 * PAD) return null;

  // The left column fills first (it is there anyway); the right one takes the rest.
  const left = column(L - 2 * PAD, h, colTools);
  let rightCount = k ? Math.max(0, nb - left.cap) : 0;
  // The choice panel wants the left column to itself: the right column takes all buttons it can hold.
  if (choices && k) rightCount = Math.min(nb, rrows * k);
  const lc = placeColumn(left, a.x + PAD, a.y + PAD, nb - rightCount, choices);
  const zones = [];
  if (k) zones.push(zone(a.x + a.w - R + PAD, a.y + PAD, R - 2 * PAD, h, k, rightCount));
  if (lc.zone) zones.push(lc.zone);
  return {
    mode: 'side', scale: g.s,
    game: { x: a.x + L, y: a.y + top, width: gw, height: a.h - top },
    dpad: lc.dpad,
    choices: lc.choices,
    toolbar: strip ? { x: a.x + L + PAD, y: a.y + PAD, width: gw - 2 * PAD, cols: nt, center: true } : lc.toolbar,
    zones,
    overflow: zones.some(z => z.overflow),
  };
}

function solveBottom(a, nb, nt, dh, choices) {
  const colW = Math.max(DPAD_MIN, Math.min(DPAD_MAX, Math.floor((a.w - 2 * PAD - GAP) * 0.45)));
  const zw = a.w - 2 * PAD - colW - GAP;
  if (zw < CELL_MIN) return null;
  const rcols = Math.max(1, colsIn(zw, CELL_MIN));
  const rToolbarH = span(Math.ceil(nt / Math.max(1, colsIn(zw, TARGET))), TARGET);
  const cap = D => {
    const c = column(colW, D - 2 * PAD, nt);
    return c.cap + rowsIn(D - 2 * PAD - (c.toolbarInside ? 0 : rToolbarH + GAP)) * rcols;
  };
  let D = DPAD_MIN + 2 * PAD;
  const maxD = Math.max(D, Math.floor(a.h * 0.7));
  while (cap(D) < nb && D + TARGET + GAP <= maxD) D += TARGET + GAP;
  if (a.h - D < 100) return null;

  // Height the game cannot use (its width binds) goes to the dock.
  let g = fit(a.w, a.h - D, dh.h, dh.mw);
  const slack = Math.floor(a.h - D - g.h);
  if (slack > 0) { D += slack; g = fit(a.w, a.h - D, dh.h, dh.mw); }

  const top = a.y + a.h - D, inner = D - 2 * PAD;
  const c = column(colW, inner, nt);
  const zh = inner - (c.toolbarInside ? 0 : rToolbarH + GAP);
  // Right grid first (wider cells); the rest goes above the d-pad.
  const rightCount = Math.min(nb, Math.max(rowsIn(zh) * rcols, nb - c.cap));
  const lc = placeColumn(c, a.x + PAD, top + PAD, nb - rightCount, choices);
  const zx = a.x + PAD + colW + GAP;
  const rows = Math.max(1, rowsIn(zh));
  const cols = Math.min(rcols, Math.max(Math.ceil(rightCount / rows), Math.min(2, rcols)));
  const zones = [];
  if (rightCount || !lc.zone) zones.push(zone(zx, top + PAD + (c.toolbarInside ? 0 : rToolbarH + GAP), zw, zh, cols, rightCount));
  if (lc.zone) zones.push(lc.zone);
  return {
    mode: 'bottom', scale: g.s,
    game: { x: a.x, y: a.y, width: a.w, height: a.h - D },
    dpad: lc.dpad,
    choices: lc.choices,
    toolbar: lc.toolbar ?? { x: zx, y: top + PAD, width: zw, cols: Math.max(1, colsIn(zw, TARGET)) },
    zones,
    overflow: zones.some(z => z.overflow),
  };
}
