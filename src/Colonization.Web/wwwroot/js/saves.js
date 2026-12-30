// Saved games of this browser. The server keeps them in a folder bound to a random client id held in
// localStorage (sent as ?client= on the WebSocket and the X-Colonization-Client header here), so they
// survive the session and server restarts. This dialog lists them and offers download (backup / move to
// another device), upload into a slot, and delete.

const CLIENT_KEY = 'colz.client';
const SLOTS = 8;

/** The persistent client id of this browser (created on first use). */
export function clientId() {
  let id = localStorage.getItem(CLIENT_KEY);
  if (!/^[A-Za-z0-9_-]{16,64}$/.test(id ?? '')) {
    const bytes = crypto.getRandomValues(new Uint8Array(24));
    id = btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
    localStorage.setItem(CLIENT_KEY, id);
  }
  return id;
}

const api = (path, init = {}) =>
  fetch(`api/saves${path}`, { ...init, headers: { ...(init.headers ?? {}), 'X-Colonization-Client': clientId() } });

/** "Colony03.sav" → "Slot 4"; autosaves and the hall of fame get their own names. */
export function describe(name) {
  const m = /^Colony(\d\d)\.sav$/i.exec(name);
  if (!m) return 'Hall of fame';
  const n = Number(m[1]);
  return n < SLOTS ? `Slot ${n + 1}` : n === 9 ? 'Autosave (every turn)' : n === 8 ? 'Autosave (every 10 years)' : 'Autosave (final)';
}

export class SavesDialog {
  constructor(root) {
    this.root = root;
    this.list = root.querySelector('#saves-list');
    this.status = root.querySelector('#saves-status');
    this.slot = root.querySelector('#saves-slot');
    this.file = root.querySelector('#saves-file');
    for (let i = 0; i < SLOTS; i++) this.slot.append(new Option(`Slot ${i + 1}`, `Colony${String(i).padStart(2, '0')}.sav`));
    root.querySelector('#saves-close').addEventListener('click', () => this.close());
    root.querySelector('#saves-upload').addEventListener('click', () => this.file.click());
    this.file.addEventListener('change', () => this.upload(this.file.files?.[0]));
    root.addEventListener('pointerdown', e => { if (e.target === root) this.close(); });
  }

  get isOpen() { return !this.root.hidden; }
  toggle() { return this.isOpen ? this.close() : this.open(); }
  close() { this.root.hidden = true; }

  async open() {
    this.root.hidden = false;
    await this.refresh();
  }

  async refresh() {
    this.say('Loading…');
    try {
      const r = await api('');
      if (!r.ok) throw new Error(`HTTP ${r.status}`);
      this.files = await r.json();
      this.render();
      this.say(this.files.length ? '' : 'No saved games yet. Save from the in-game menu; the game also autosaves every turn.');
    } catch (e) { this.say(`Cannot list saves: ${e.message}`); }
  }

  render() {
    this.list.replaceChildren(...this.files.map(f => {
      const row = document.createElement('li');
      const label = document.createElement('span');
      label.textContent = `${describe(f.name)} · ${new Date(f.modified).toLocaleString()} · ${Math.ceil(f.size / 1024)} KB`;
      label.title = f.name;
      const dl = document.createElement('button');
      dl.textContent = '⬇'; dl.title = `Download ${f.name}`; dl.setAttribute('aria-label', dl.title);
      dl.addEventListener('click', () => this.download(f.name));
      const del = document.createElement('button');
      del.textContent = '🗑'; del.title = `Delete ${f.name}`; del.setAttribute('aria-label', del.title);
      del.addEventListener('click', () => this.remove(f.name));
      row.append(label, dl, del);
      return row;
    }));
  }

  async download(name) {
    const r = await api(`/${encodeURIComponent(name)}`);
    if (!r.ok) return this.say(`Download failed (HTTP ${r.status}).`);
    const url = URL.createObjectURL(await r.blob());
    const a = Object.assign(document.createElement('a'), { href: url, download: name });
    document.body.append(a); a.click(); a.remove();
    setTimeout(() => URL.revokeObjectURL(url), 10000);
  }

  async remove(name) {
    if (!confirm(`Delete ${describe(name)} (${name})?`)) return;
    const r = await api(`/${encodeURIComponent(name)}`, { method: 'DELETE' });
    if (!r.ok) this.say(`Delete failed (HTTP ${r.status}).`);
    await this.refresh();
  }

  /** Uploads into the chosen slot, or under the file's own name if it is a save file name. */
  async upload(file) {
    this.file.value = '';
    if (!file) return;
    const own = /^(Colony\d\d\.sav|HallFame\.dat)$/i.test(file.name) && !/^Colony0[0-7]\.sav$/i.test(file.name) ? file.name : null;
    const name = own ?? this.slot.value;
    const r = await api(`/${encodeURIComponent(name)}`, { method: 'PUT', body: file, headers: { 'Content-Type': 'application/octet-stream' } });
    await this.refresh();
    this.say(r.ok ? `Uploaded as ${describe(name)} — load it with the game’s Load Game option.` : `Upload failed (HTTP ${r.status}).`);
  }

  say(text) { this.status.textContent = text; }
}
