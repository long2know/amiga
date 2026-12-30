// Jitter buffer for streamed game audio. Used inside the AudioWorklet (registered below) and, when
// AudioWorklet is unavailable (plain-HTTP LAN origins are not secure contexts), by the ScriptProcessor fallback.
export class JitterBuffer {
  constructor(sampleRate, { targetMs = 120, maxTargetMs = 400, growMs = 40, shrinkAfterS = 30, maxSkew = 0.005 } = {}) {
    this.rate = sampleRate;
    this.capacity = Math.ceil(sampleRate * 2);
    this.l = new Float32Array(this.capacity); this.r = new Float32Array(this.capacity);
    this.read = 0; this.size = 0;
    this.frac = 0;          // fractional read position (drift compensation resamples by up to ±maxSkew)
    this.fill = 0;          // smoothed buffer level (samples)
    this.baseTarget = this.target = Math.round(sampleRate * targetMs / 1000);
    this.maxTarget = Math.round(sampleRate * maxTargetMs / 1000);
    this.grow = Math.round(sampleRate * growMs / 1000);
    this.shrinkAfter = Math.round(sampleRate * shrinkAfterS);
    this.maxSkew = maxSkew;
    this.smooth = 0;        // samples played since the last underrun or target change
    this.fadeIn = 0;        // samples of fade-in left after (re)starting
    this.ratio = 1;
    this.buffering = true;
    this.stats = { underruns: 0, dropped: 0, played: 0 };
  }

  push(left, right) {
    const n = left.length;
    const limit = Math.min(this.capacity, this.target * 2 + Math.round(this.rate * 0.1));
    if (this.size + n > limit) {
      // Too far behind real time (e.g. after a tab was in the background): skip to the target latency.
      const drop = Math.min(this.size, this.size + n - this.target);
      this.read = (this.read + drop) % this.capacity; this.size -= drop; this.stats.dropped += drop;
      this.fill = this.target;
    }
    let w = (this.read + this.size) % this.capacity;
    for (let i = 0; i < n; i++) {
      this.l[w] = left[i]; this.r[w] = right[i];
      if (++w === this.capacity) w = 0;
    }
    this.size = Math.min(this.capacity, this.size + n);
    if (this.buffering && this.size >= this.target) {
      this.buffering = false;
      this.fill = this.size; this.frac = 0; this.fadeIn = 64;
    }
  }

  /**
   * Fills outL/outR. The server's clock and the sound card's never run at exactly the same rate, so the
   * buffer level would slowly drift until it overflows (dropped audio) or runs dry (underrun). The read
   * speed is nudged by at most ±maxSkew (inaudible) to hold the smoothed level at the target.
   */
  pull(outL, outR) {
    const n = outL.length;
    if (this.buffering) { outL.fill(0); outR.fill(0); return false; }
    this.fill += (this.size - this.fill) * Math.min(1, n / (this.rate * 0.5));
    const err = (this.fill - this.target) / this.target;
    this.ratio = 1 + Math.max(-this.maxSkew, Math.min(this.maxSkew, err * 0.02));
    const need = Math.floor(this.frac + (n - 1) * this.ratio) + 2;
    if (this.size < need) {
      // Underrun: play out what is left with a fade (no click), then silence until the buffer refills.
      const m = Math.min(this.size, n);
      let p = this.read;
      for (let i = 0; i < m; i++) {
        const g = (m - i) / m;
        outL[i] = this.l[p] * g; outR[i] = this.r[p] * g;
        if (++p === this.capacity) p = 0;
      }
      outL.fill(0, m); outR.fill(0, m);
      this.read = p; this.size -= m; this.stats.played += m; this.frac = 0;
      this.buffering = true; this.stats.underruns++; this.smooth = 0;
      this.target = Math.min(this.maxTarget, this.target + this.grow);
      return false;
    }
    const cap = this.capacity, L = this.l, R = this.r, read = this.read;
    let pos = this.frac;
    for (let i = 0; i < n; i++) {
      const k = Math.floor(pos), t = pos - k;
      let a = read + k; if (a >= cap) a -= cap;
      let b = a + 1; if (b === cap) b = 0;
      let g = 1;
      if (this.fadeIn > 0) g = 1 - this.fadeIn-- / 64;
      outL[i] = (L[a] + (L[b] - L[a]) * t) * g;
      outR[i] = (R[a] + (R[b] - R[a]) * t) * g;
      pos += this.ratio;
    }
    const used = Math.floor(pos);
    this.read = (read + used) % cap; this.size -= used; this.frac = pos - used; this.stats.played += used;
    // A long run without underruns lets the latency creep back down towards the base target.
    if ((this.smooth += n) >= this.shrinkAfter && this.target > this.baseTarget) {
      this.target = Math.max(this.baseTarget, this.target - this.grow);
      this.smooth = 0;
    }
    return true;
  }

  clear() { this.size = 0; this.frac = 0; this.buffering = true; }
}

if (typeof registerProcessor === 'function') {
  class GameAudioProcessor extends AudioWorkletProcessor {
    constructor() {
      super();
      this.buffer = new JitterBuffer(sampleRate);
      this.frames = 0;
      this.port.onmessage = e => {
        const m = e.data;
        if (m.type === 'samples') this.buffer.push(m.left, m.right);
        else if (m.type === 'clear') this.buffer.clear();
      };
    }
    process(_inputs, outputs) {
      const out = outputs[0];
      const l = out[0], r = out[1] ?? out[0];
      this.buffer.pull(l, r);
      if (++this.frames % 375 === 0) // ~1 s at 128-frame quanta
        this.port.postMessage({ type: 'stats', ...this.buffer.stats, buffered: this.buffer.size, target: this.buffer.target, ratio: this.buffer.ratio });
      return true;
    }
  }
  registerProcessor('game-audio', GameAudioProcessor);
}
