// WebGL2 runner for libretro-format GLSL shaders (the "glsl" shader spec used by RetroArch's glsl-shaders repo):
// each file holds a VERTEX and a FRAGMENT section; uniforms Texture/TextureSize/InputSize/OutputSize/FrameCount/
// MVPMatrix, OrigTexture*, PassPrev<N>Texture*; attributes VertexCoord/TexCoord/COLOR. The sources are compiled
// unchanged apart from a GLSL ES 3.00 prelude and highp precision (4K outputs overflow mediump coordinates).
import { parseParameters, passSizes } from './presets.js';

const ATTR = { VertexCoord: 0, TexCoord: 1, COLOR: 2 };
const IDENTITY = new Float32Array([1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1]);

/** Adapts a libretro .glsl source to one GLSL ES 3.00 stage. */
export function stageSource(source, stage) {
  const body = source
    .replace(/^\s*#version.*$/gm, '')
    .replace(/#define\s+COMPAT_PRECISION\s+mediump/g, '#define COMPAT_PRECISION highp');
  return `#version 300 es\n#define ${stage}\n#define PARAMETER_UNIFORM\nprecision highp float;\nprecision highp int;\n${body}`;
}

function compile(gl, type, src, name) {
  const s = gl.createShader(type);
  gl.shaderSource(s, src);
  gl.compileShader(s);
  if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) {
    const log = gl.getShaderInfoLog(s);
    gl.deleteShader(s);
    throw new Error(`${name}: ${type === gl.VERTEX_SHADER ? 'vertex' : 'fragment'} shader failed: ${log}`);
  }
  return s;
}

/** A linked libretro shader program with its uniform locations and parameter defaults. */
export class ShaderProgram {
  constructor(gl, name, source) {
    this.gl = gl; this.name = name;
    const vs = compile(gl, gl.VERTEX_SHADER, stageSource(source, 'VERTEX'), name);
    const fs = compile(gl, gl.FRAGMENT_SHADER, stageSource(source, 'FRAGMENT'), name);
    const p = gl.createProgram();
    gl.attachShader(p, vs); gl.attachShader(p, fs);
    for (const [n, i] of Object.entries(ATTR)) gl.bindAttribLocation(p, i, n);
    gl.linkProgram(p);
    gl.deleteShader(vs); gl.deleteShader(fs);
    if (!gl.getProgramParameter(p, gl.LINK_STATUS)) throw new Error(`${name}: link failed: ${gl.getProgramInfoLog(p)}`);
    this.program = p;
    this.defaults = parseParameters(source);
    this.locs = new Map();
  }

  loc(name) {
    let l = this.locs.get(name);
    if (l === undefined) { l = this.gl.getUniformLocation(this.program, name); this.locs.set(name, l); }
    return l;
  }

  dispose() { this.gl.deleteProgram(this.program); }
}

/** Fetches (once per path) the shader sources a pipeline needs. */
const sourceCache = new Map();
export function loadShaderSource(name, base = new URL('./shaders/', import.meta.url)) {
  const url = new URL(`${name}.glsl`, base).href;
  if (!sourceCache.has(url)) sourceCache.set(url, fetch(url).then(r => {
    if (!r.ok) throw new Error(`${name}.glsl: HTTP ${r.status}`);
    return r.text();
  }).catch(e => { sourceCache.delete(url); throw e; }));
  return sourceCache.get(url);
}

/**
 * Multi-pass filter chain on a WebGL2 context. Intermediate images are stored top row first (texture row 0 =
 * image top) in every texture, so all passes see the same orientation; only the final pass to the canvas flips.
 */
export class FilterPipeline {
  /** @param programs Map shader name → ShaderProgram (shared between pipelines of one context). */
  constructor(gl, passes, programs) {
    this.gl = gl;
    this.passes = passes.map(p => ({ ...p, program: programs.get(p.shader) }));
    for (const p of this.passes) if (!p.program) throw new Error(`shader ${p.shader} not loaded`);
    this.floatTargets = !!gl.getExtension('EXT_color_buffer_float');
    this.targets = [];
    this.frameCount = 0;
    const quad = (flip) => {
      const vao = gl.createVertexArray();
      gl.bindVertexArray(vao);
      const buf = gl.createBuffer();
      gl.bindBuffer(gl.ARRAY_BUFFER, buf);
      // x, y, u, v — TexCoord v=0 at clip y=-1 (framebuffer row 0) for targets, at the top for the canvas.
      const t = flip ? [0, 1, 1, 0] : [0, 0, 1, 1];
      gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 0, t[1], 1, -1, 1, t[1], -1, 1, 0, t[3], 1, 1, 1, t[3]]), gl.STATIC_DRAW);
      gl.enableVertexAttribArray(ATTR.VertexCoord);
      gl.vertexAttribPointer(ATTR.VertexCoord, 2, gl.FLOAT, false, 16, 0);
      gl.enableVertexAttribArray(ATTR.TexCoord);
      gl.vertexAttribPointer(ATTR.TexCoord, 2, gl.FLOAT, false, 16, 8);
      gl.bindVertexArray(null);
      return { vao, buf };
    };
    this.quadTarget = quad(false);
    this.quadScreen = quad(true);
    this.nearest = this.sampler(gl.NEAREST);
    this.linear = this.sampler(gl.LINEAR);
  }

  sampler(filter) {
    const gl = this.gl, s = gl.createSampler();
    gl.samplerParameteri(s, gl.TEXTURE_MIN_FILTER, filter);
    gl.samplerParameteri(s, gl.TEXTURE_MAG_FILTER, filter);
    gl.samplerParameteri(s, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
    gl.samplerParameteri(s, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
    return s;
  }

  /** (Re)allocates the render targets for every pass except the last (which draws to `output`). */
  resize(srcW, srcH, outW, outH) {
    const sizes = passSizes(this.passes, srcW, srcH, outW, outH);
    this.sizes = sizes;
    const gl = this.gl;
    for (let i = 0; i < this.passes.length - 1; i++) {
      const s = sizes[i], t = this.targets[i], fl = this.passes[i].float && this.floatTargets;
      if (t && t.width === s.width && t.height === s.height && t.float === fl) continue;
      if (t) { gl.deleteTexture(t.tex); gl.deleteFramebuffer(t.fbo); }
      const tex = gl.createTexture();
      gl.bindTexture(gl.TEXTURE_2D, tex);
      gl.texStorage2D(gl.TEXTURE_2D, 1, fl ? gl.RGBA16F : gl.RGBA8, s.width, s.height);
      const fbo = gl.createFramebuffer();
      gl.bindFramebuffer(gl.FRAMEBUFFER, fbo);
      gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, tex, 0);
      this.targets[i] = { tex, fbo, width: s.width, height: s.height, float: fl };
    }
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
  }

  /**
   * Runs every pass on `source` ({tex, width, height}, top row first). The last pass renders into `output`
   * ({fbo|null, width, height, flip}); flip = true for the default framebuffer (canvas, top-left origin).
   */
  run(source, output, overrides = {}) {
    const gl = this.gl;
    if (!this.sizes || this.srcW !== source.width || this.srcH !== source.height || this.outW !== output.width || this.outH !== output.height) {
      this.resize(source.width, source.height, output.width, output.height);
      Object.assign(this, { srcW: source.width, srcH: source.height, outW: output.width, outH: output.height });
    }
    gl.disable(gl.BLEND); gl.disable(gl.DEPTH_TEST); gl.disable(gl.SCISSOR_TEST);
    const images = [source]; // images[k+1] = output of pass k; images[0] = original
    for (let i = 0; i < this.passes.length; i++) {
      const p = this.passes[i], prog = p.program, last = i === this.passes.length - 1;
      const input = images[i];
      const out = last ? output : this.targets[i];
      gl.bindFramebuffer(gl.FRAMEBUFFER, out.fbo ?? null);
      gl.viewport(0, 0, out.width, out.height);
      gl.useProgram(prog.program);
      gl.bindVertexArray(last && output.flip ? this.quadScreen.vao : this.quadTarget.vao);
      gl.vertexAttrib4f(ATTR.COLOR, 1, 1, 1, 1);
      const set2 = (n, w, h) => { const l = prog.loc(n); if (l) gl.uniform2f(l, w, h); };
      const seti = (n, v) => { const l = prog.loc(n); if (l) gl.uniform1i(l, v); };
      gl.uniformMatrix4fv(prog.loc('MVPMatrix'), false, IDENTITY);
      seti('FrameDirection', 1);
      seti('FrameCount', this.frameCount);
      set2('OutputSize', out.width, out.height);
      set2('TextureSize', input.width, input.height);
      set2('InputSize', input.width, input.height);
      let unit = 0;
      const bind = (uniform, img, linear) => {
        const l = prog.loc(uniform);
        if (!l && uniform !== 'Texture') return;
        gl.activeTexture(gl.TEXTURE0 + unit);
        gl.bindTexture(gl.TEXTURE_2D, img.tex);
        gl.bindSampler(unit, linear ? this.linear : this.nearest);
        if (l) gl.uniform1i(l, unit);
        unit++;
      };
      bind('Texture', input, p.linear);
      bind('OrigTexture', source, false);
      set2('OrigTextureSize', source.width, source.height);
      set2('OrigInputSize', source.width, source.height);
      for (let k = 1; k <= i + 1; k++) {
        const img = images[i + 1 - k];
        bind(`PassPrev${k}Texture`, img, false);
        set2(`PassPrev${k}TextureSize`, img.width, img.height);
        set2(`PassPrev${k}InputSize`, img.width, img.height);
      }
      const params = { ...prog.defaults, ...p.params, ...overrides[p.shader] };
      for (const [n, v] of Object.entries(params)) { const l = prog.loc(n); if (l) gl.uniform1f(l, v); }
      gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
      if (!last) images.push(this.targets[i]);
    }
    for (let u = 0; u < 8; u++) gl.bindSampler(u, null);
    gl.bindVertexArray(null);
    gl.bindFramebuffer(gl.FRAMEBUFFER, null);
    this.frameCount++;
  }

  dispose() {
    const gl = this.gl;
    for (const t of this.targets) if (t) { gl.deleteTexture(t.tex); gl.deleteFramebuffer(t.fbo); }
    for (const q of [this.quadTarget, this.quadScreen]) { gl.deleteVertexArray(q.vao); gl.deleteBuffer(q.buf); }
    gl.deleteSampler(this.nearest); gl.deleteSampler(this.linear);
    this.targets = [];
  }
}
