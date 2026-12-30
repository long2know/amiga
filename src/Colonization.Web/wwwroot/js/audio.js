import { JitterBuffer } from './audio-worklet.js';

/** Linear resampler from the stream rate to the AudioContext rate, continuous across packets. */
class Resampler {
  constructor(from, to) { this.step = from / to; this.pos = 0; this.lastL = 0; this.lastR = 0; }
  process(l, r) {
    const n = l.length;
    if (this.step === 1) return [l, r];
    const count = Math.max(0, Math.floor((n - this.pos) / this.step));
    const ol = new Float32Array(count), or = new Float32Array(count);
    let p = this.pos;
    for (let i = 0; i < count; i++, p += this.step) {
      const i0 = Math.floor(p), f = p - i0; // sample index -1 is the previous packet's last sample
      const a0 = i0 < 0 ? this.lastL : l[i0], b0 = i0 < 0 ? this.lastR : r[i0];
      const a1 = l[Math.min(n - 1, i0 + 1)], b1 = r[Math.min(n - 1, i0 + 1)];
      ol[i] = a0 + (a1 - a0) * f; or[i] = b0 + (b1 - b0) * f;
    }
    this.pos = p - n; this.lastL = l[n - 1]; this.lastR = r[n - 1];
    return [ol, or];
  }
}

/**
 * Plays streamed PCM through Web Audio with a jitter buffer. The context must be created/resumed from a user
 * gesture (iOS), so `unlock()` is called on the first touch/click/key; packets before that are discarded.
 */
export class AudioPlayer {
  constructor() {
    this.ctx = null; this.node = null; this.fallback = null; this.gain = null;
    this.resampler = null; this.streamRate = 0;
    this.muted = localStorage.getItem('colz.muted') === '1';
    this.stats = { packets: 0, samples: 0, mode: 'locked', underruns: 0, dropped: 0, buffered: 0 };
    this.starting = null;
  }

  get unlocked() { return !!this.ctx && this.ctx.state === 'running'; }

  unlock() {
    if (this.ctx) { if (this.ctx.state !== 'running') this.ctx.resume().catch(() => {}); return this.starting; }
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) { this.stats.mode = 'unsupported'; return null; }
    this.ctx = new AC({ latencyHint: 'interactive' });
    // iOS: playing a silent buffer inside the gesture unlocks output.
    const b = this.ctx.createBuffer(1, 1, this.ctx.sampleRate), s = this.ctx.createBufferSource();
    s.buffer = b; s.connect(this.ctx.destination); s.start(0);
    this.ctx.resume().catch(() => {});
    this.gain = this.ctx.createGain();
    this.gain.gain.value = this.muted ? 0 : 1;
    this.gain.connect(this.ctx.destination);
    this.starting = this.startNode().catch(err => console.warn('audio init failed', err));
    return this.starting;
  }

  async startNode() {
    if (this.ctx.audioWorklet && window.isSecureContext) {
      try {
        await this.ctx.audioWorklet.addModule(new URL('./audio-worklet.js', import.meta.url));
        this.node = new AudioWorkletNode(this.ctx, 'game-audio', { numberOfInputs: 0, outputChannelCount: [2] });
        this.node.port.onmessage = e => { if (e.data.type === 'stats') Object.assign(this.stats, { underruns: e.data.underruns, dropped: e.data.dropped, buffered: e.data.buffered, target: e.data.target, ratio: e.data.ratio }); };
        this.node.connect(this.gain);
        this.stats.mode = 'worklet';
        return;
      } catch (e) { console.warn('AudioWorklet unavailable, using ScriptProcessor', e); }
    }
    const buf = new JitterBuffer(this.ctx.sampleRate);
    const sp = this.ctx.createScriptProcessor(1024, 0, 2);
    sp.onaudioprocess = e => {
      buf.pull(e.outputBuffer.getChannelData(0), e.outputBuffer.getChannelData(1));
      Object.assign(this.stats, { underruns: buf.stats.underruns, dropped: buf.stats.dropped, buffered: buf.size, target: buf.target, ratio: buf.ratio });
    };
    sp.connect(this.gain);
    this.fallback = { buf, sp };
    this.stats.mode = 'script-processor';
  }

  /** packet: {sampleRate, channels:[Float32Array...]} from protocol.decodeAudio. */
  push(packet) {
    this.stats.packets++;
    if (!this.ctx || this.ctx.state !== 'running' || (!this.node && !this.fallback)) return;
    if (this.streamRate !== packet.sampleRate) { this.streamRate = packet.sampleRate; this.resampler = new Resampler(packet.sampleRate, this.ctx.sampleRate); }
    const l = packet.channels[0], r = packet.channels[1] ?? l.slice();
    const [ol, or] = this.resampler.process(l, r);
    this.stats.samples += ol.length;
    if (this.node) this.node.port.postMessage({ type: 'samples', left: ol, right: or }, [ol.buffer, or.buffer]);
    else this.fallback.buf.push(ol, or);
  }

  clear() {
    this.node?.port.postMessage({ type: 'clear' });
    this.fallback?.buf.clear();
  }

  setMuted(m) {
    this.muted = m;
    localStorage.setItem('colz.muted', m ? '1' : '0');
    if (this.gain) this.gain.gain.value = m ? 0 : 1;
  }
}
