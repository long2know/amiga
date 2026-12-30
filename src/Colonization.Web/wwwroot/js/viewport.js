// Mirror of Colonization.Game.Engine.Presentation.Viewport.Compute (keep in sync): placement of the
// 320×200 frame in a window of physical pixels — integer scale when it fills well, else aspect-correct
// fit drawn sharp-bilinear (nearest prescale by an integer factor, then smooth to the final size).
const EPS = 1e-9;

export const Aspect = { Square: 'square', Display43: '4:3', Stretch: 'stretch' };
export const Scaling = { Auto: 'auto', Integer: 'integer', Fit: 'fit' };

export function displayHeight(gameHeight, aspect) {
  return aspect === Aspect.Display43 ? Math.round(gameHeight * 1.2) : gameHeight;
}

export function computeViewport(ww, wh, { aspect = Aspect.Square, scaling = Scaling.Auto, minIntegerFill = 0.85, fill = false } = {}, gw = 320, gh = 200) {
  ww = Math.max(0, Math.floor(ww)); wh = Math.max(0, Math.floor(wh));
  if (ww === 0 || wh === 0) return make(ww, wh, gw, gh, 0, 0);
  if (aspect === Aspect.Stretch) return make(ww, wh, gw, gh, ww, wh);
  const dh = displayHeight(gh, aspect);
  const fit = Math.min(ww / gw, wh / dh);
  const n = Math.floor(fit + EPS);
  const integralY = n >= 1 && (n * dh) % gh === 0;
  const useInteger = scaling === Scaling.Integer ? n >= 1
    : scaling === Scaling.Auto ? !fill && n >= 1 && integralY && n / fit >= minIntegerFill - EPS
    : false;
  let w, h;
  if (useInteger) { w = gw * n; h = dh * n; }
  else {
    w = Math.min(ww, Math.round(gw * fit)); h = Math.min(wh, Math.round(dh * fit));
    // Widescreen fill: Auto is a fit, and a gap under one game pixel (rounding of the wide width) is stretched away.
    if (fill) { if (ww - w < fit) w = ww; if (wh - h < fit * dh / gh) h = wh; }
  }
  return make(ww, wh, gw, gh, w, h);
}

function make(ww, wh, gw, gh, w, h) {
  const integer = w > 0 && h > 0 && w % gw === 0 && h % gh === 0 && w >= gw && h >= gh;
  return {
    windowWidth: ww, windowHeight: wh, gameWidth: gw, gameHeight: gh,
    dest: { x: Math.floor((ww - w) / 2), y: Math.floor((wh - h) / 2), width: w, height: h },
    mode: integer ? 'integer' : 'sharp-bilinear',
    prescaleX: Math.max(1, Math.ceil(w / gw)), prescaleY: Math.max(1, Math.ceil(h / gh)),
  };
}
