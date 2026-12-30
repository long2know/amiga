import { clientId } from '../js/saves.js';
import { createDisplay } from './display.js';

const $ = id => document.getElementById(id);
const screen = $('screen'), world = $('world'), code = $('code'), result = $('result');
const themes = ['Grass plains', 'Desert', 'Snow and ice', 'Rocky'];
const effects = { swamp: 66, battle: 67, knight: 69, fire: 70, armageddon: 73, flood: 74, volcano: 75, quake: 76, magnet: 77 };
let worlds, state, socket, enabled = true, timeout;
export const display = createDisplay(scale => send('display', scale));
const music = new Audio('sound/music');
music.loop = true;
music.volume = .35;
music.preload = 'none';
function sound(name) {
  if (enabled) new Audio(`sound/${name}`).play().catch(() => {});
}
function message(text) {
  clearTimeout(timeout);
  $('status').textContent = text;
  timeout = setTimeout(() => $('status').textContent = '', 3500);
}
async function portrait(s) {
  const frames = await (await fetch('portrait')).arrayBuffer();
  const frame = i => display.renderer.draw(result.querySelector('canvas'), new Uint8Array(frames, i * 256000, 256000));
  frame(0);
  if (!enabled || !s.speech || !result.open) return;
  let tick = 0;
  const timer = setInterval(() => frame(4 - Math.abs(++tick % 8 - 4)), 80);
  try {
    for (const id of s.speech) {
      if (!enabled || !result.open) break;
      const clip = new Audio(`sound/word${id}`);
      await new Promise(done => {
        const stop = () => { clip.pause(); done(); };
        result.addEventListener('close', stop, { once: true });
        clip.onended = clip.onerror = () => { result.removeEventListener('close', stop); done(); };
        clip.play().catch(clip.onerror);
      });
    }
  } finally {
    clearInterval(timer);
    frame(s.world === 494 ? 5 : 0);
  }
}
function select(i) {
  const w = worlds[i];
  if (!w) return;
  world.value = i;
  code.value = w.name;
  code.setCustomValidity('');
  $('summary').textContent = `${themes[w.theme]} · ${w.good} against ${w.evil} · ${w.rules & 1 ? 'Fatal' : 'Harmful'} water`;
}
const powers = ['Quake', 'Swamp', 'Knight', 'Volcano', 'Flood', 'Armageddon'];
for (const t of themes) $('theme').add(new Option(t));
function checks(id, labels, mask) {
  labels.forEach((label, i) => {
    const element = document.createElement('label');
    const input = document.createElement('input');
    input.type = 'checkbox';
    input.checked = !!(mask & (1 << i));
    element.append(input, label);
    $(id).append(element);
  });
}
checks('rules', ['Fatal water', 'Bottomless swamps', 'No building', 'Raise only', 'Build near people'], 3);
checks('goodPowers', powers, 63);
checks('evilPowers', powers, 63);
const mask = id => [...$(id).querySelectorAll('input')].reduce((a, b, i) => a + (b.checked << i), 0);
$('mode').onchange = () => {
  const mode = $('mode').value;
  $('options').hidden = mode === 'conquest' || mode === 'join';
  $('options').open = !$('options').hidden;
  $('invite').hidden = mode !== 'join';
  $('room').required = mode === 'join';
  $('play').textContent = mode === 'conquest' ? 'Begin conquest' : mode === 'join' ? 'Join' : 'Start game';
};
function send(action, x = 0, y = 0, extra = {}) {
  if (socket?.readyState === WebSocket.OPEN) socket.send(JSON.stringify({ action, x, y, ...extra }));
}
function start(load) {
  socket?.close();
  state = null;
  const url = new URL('ws', location.href);
  url.protocol = location.protocol === 'https:' ? 'wss:' : 'ws:';
  url.searchParams.set('client', clientId());
  const mode = load ? 'load' : $('mode').value;
  if (mode === 'host') url.searchParams.set('host', '1');
  if (mode === 'join') url.searchParams.set('join', $('room').value.trim().toUpperCase());
  const ws = socket = new WebSocket(url);
  ws.binaryType = 'arraybuffer';
  ws.onopen = () => {
    if (ws !== socket) return;
    if (display.activeName === 'enhanced') send('display', 3);
    if (load) return send('load');
    if (mode === 'join') return;
    const options = mode === 'conquest' ? null : {
      theme: $('theme').selectedIndex, side: $('side').selectedIndex,
      good: +$('goodCount').value, evil: +$('evilCount').value,
      rules: mask('rules'), goodPowers: mask('goodPowers'), evilPowers: mask('evilPowers'),
      rating: 11 - $('skill').value, reaction: 11 - $('reaction').value,
      paint: mode === 'paint', demo: mode === 'demo'
    };
    send('start', world.valueAsNumber, 0, { options });
  };
  ws.onmessage = ({ data }) => {
    if (ws !== socket) return;
    if (typeof data === 'string') update(JSON.parse(data));
    else display.renderer.draw(screen, data, state.frameScale);
  };
  ws.onclose = () => {
    if (ws !== socket) return;
    menu();
    message('Disconnected. Start again or load your save.');
  };
  if (enabled) music.play().catch(() => {});
}
function menu() {
  socket?.close();
  socket = state = null;
  music.pause();
  result.close();
  $('game').hidden = true;
  $('setup').hidden = false;
  display.renderer.relayout();
}
function update(s) {
  if (s.error) { menu(); message(s.error); return; }
  if (!state) {
    $('setup').hidden = true;
    $('game').hidden = false;
    screen.focus();
  }
  if (s.notice) message(s.notice);
  $('name').textContent = `${s.world} · ${worlds[s.world].name}`;
  $('stats').textContent = `Good ${s.population[0]}  /  Evil ${s.population[1]}  ·  ${s.side ? 'Evil' : 'Good'} mana ${s.mana[s.side]}  ·  Score ${s.score}`;
  $('multiplayer').hidden = !s.code;
  $('roomInfo').textContent = `Room ${s.code} · ${s.waiting ? 'Waiting for opponent' : 'Connected'}`;
  if (s.chat) message(`Opponent: ${s.chat}`);
  $('load').hidden = !!s.code;
  $('brushes').hidden = !s.painting;
  $('paint').hidden = !s.custom || !!s.code;
  $('paint').textContent = s.painting ? 'Play game' : 'Paint map';
  $('pause').disabled = s.painting || s.waiting;
  $('pause').textContent = s.paused ? 'Resume' : 'Pause';
  $('speed').textContent = `${s.speed}×`;
  for (const b of document.querySelectorAll('#powers button, #orders button, #brushes button')) {
    b.setAttribute('aria-pressed', b.id === s.tool || b.id === s.order);
    b.disabled = s.armageddon || (s.painting ? !['raise','lower','level','swamp','tree','rock','erase','good','evil'].includes(b.id)
      : b.parentNode.id === 'powers' && !s.available.includes(b.id));
  }
  if (state?.ticks !== s.ticks) for (const e of s.effects) if (effects[e]) sound(`fx${effects[e]}`);
  state = s;
  if (s.winner >= 0 && !result.open) {
    music.pause();
    const won = s.winner === s.side;
    result.querySelector('h2').textContent = won ? (s.world === 494 ? 'Conquest complete' : 'Victory') : 'Defeat';
    result.querySelector('p').textContent = `Score ${s.score} · Battles ${s.battles.join(' / ')}`;
    select(won ? s.nextWorld : s.world);
    $('next').textContent = `${won ? 'Continue' : 'Retry'} · ${code.value}`;
    $('next').hidden = !!s.code;
    result.showModal();
    portrait(s);
  }
}
function controls(parent, labels) {
  for (const [id, label] of Object.entries(labels)) {
    const b = document.createElement('button');
    b.id = id;
    b.textContent = label;
    b.onclick = () => { send(id); screen.focus(); };
    $(parent).append(b);
  }
}
controls('powers', { raise: 'Raise', lower: 'Lower', level: 'Level', magnet: 'Magnet', quake: 'Quake',
  swamp: 'Swamp', knight: 'Knight', volcano: 'Volcano', flood: 'Flood', armageddon: 'Armageddon' });
controls('orders', { settle: 'Settle', gather: 'Gather', join: 'Join', fight: 'Fight' });
controls('navigation', { home: 'My people', enemy: 'Enemy' });
controls('brushes', { tree: 'Tree', rock: 'Rock', good: 'Good', evil: 'Evil', erase: 'Erase' });
controls('controls', { pause: 'Pause', speed: '1×', paint: 'Paint map', save: 'Save', load: 'Load',
  surrender: 'Surrender', back: 'World selection' });
$('surrender').onclick = () => { if (confirm('Surrender this game?')) send('surrender'); };
$('chat').onkeydown = e => {
  e.stopPropagation();
  if (e.key === 'Enter') {
    send('say', 0, 0, { text: e.target.value });
    e.target.value = '';
  }
};
$('back').onclick = $('menu').onclick = menu;
$('next').onclick = () => { result.close(); start(false); };
result.oncancel = menu;
$('sound').onclick = () => {
  enabled = !enabled;
  $('sound').textContent = enabled ? 'Sound on' : 'Sound off';
  if (enabled && state) music.play().catch(() => {}); else music.pause();
};
$('fullscreen').onclick = () => document.fullscreenElement ? document.exitFullscreen() : document.documentElement.requestFullscreen();
screen.oncontextmenu = e => e.preventDefault();
screen.onpointermove = screen.onpointerenter = e => {
  const pointer = $('pointer');
  pointer.hidden = e.pointerType === 'touch';
  if (pointer.hidden) return;
  pointer.style.left = `${e.clientX}px`;
  pointer.style.top = `${e.clientY}px`;
};
screen.onpointerleave = screen.onpointercancel = () => $('pointer').hidden = true;
screen.onpointerdown = e => {
  if (e.button !== 0 && e.button !== 2) return;
  const r = screen.getBoundingClientRect();
  const x = Math.max(0, Math.min(319, Math.floor((e.clientX - r.left) * 320 / r.width)));
  const y = Math.max(0, Math.min(199, Math.floor((e.clientY - r.top) * 200 / r.height)));
  const icons = [[16,128,'magnet'],[32,136,'armageddon'],[48,144,'quake'],[16,144,'volcano'],
    [32,152,'knight'],[16,160,'flood'],[16,176,'settle'],[32,184,'gather'],[48,192,'join'],
    [16,192,'fight'],[96,184,'raise'],[304,192,'home'],[272,192,'pause'],[256,184,'speed']];
  for (const [cx,cy,action] of icons) if (Math.abs(x-cx)+2*Math.abs(y-cy)<16) return send(action);
  for (let dx = -1; dx <= 1; dx++) for (let dy = -1; dy <= 1; dy++) {
    if (Math.abs(x-64-16*(dx-dy))+2*Math.abs(y-168-8*(dx+dy)) < 16)
      return dx || dy ? send('pan',dx,dy) : send('home');
  }
  send(e.button === 2 ? 'right' : 'click', x, y);
};
window.onkeydown = e => {
  if (!state || result.open || $('settings').open || e.target.tagName === 'BUTTON') return;
  const keys = { ArrowLeft: [-1,1], ArrowRight: [1,-1], ArrowUp: [-1,-1], ArrowDown: [1,1] };
  if (keys[e.key]) send('pan', ...keys[e.key]);
  else if (e.key === ' ') send('pause');
  else return;
  e.preventDefault();
};
try {
  const response = await fetch('worlds');
  if (!response.ok) throw new Error(await response.text());
  worlds = await response.json();
  select(0);
  world.oninput = () => select(world.valueAsNumber);
  code.oninput = () => {
    const i = worlds.findIndex(w => w.name === code.value.trim().toUpperCase());
    code.setCustomValidity(i < 0 ? 'Unknown world name' : '');
    if (i >= 0) select(i);
  };
  const form = document.querySelector('form');
  form.onsubmit = e => { e.preventDefault(); start(false); };
  $('resume').onclick = () => start(true);
  form.hidden = false;
  $('status').textContent = '';
  display.renderer.draw($('title'), await (await fetch('title')).arrayBuffer());
} catch (e) { $('status').textContent = e.message; }
