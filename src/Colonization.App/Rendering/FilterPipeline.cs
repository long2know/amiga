using System.Numerics;
using Colonization.Game.Engine;
using Raylib_cs;

namespace Colonization.App.Rendering;

/// <summary>
/// Runs a libretro-format multi-pass filter (FilterPresets) with Raylib: each pass draws its input texture with
/// the pass's shader into a render texture (or the window for the last pass). Every texture keeps the source's
/// orientation (row 0 = image top), as in the web client, so the shaders see identical inputs on both hosts.
/// </summary>
internal sealed class FilterPipeline : IDisposable
{
    private sealed class Program(Shader shader, Dictionary<string, float> defaults)
    {
        public Shader Shader { get; } = shader;
        public Dictionary<string, float> Defaults { get; } = defaults;
        private readonly Dictionary<string, int> _locs = [];
        public int Loc(string name)
        {
            if (!_locs.TryGetValue(name, out int l)) _locs[name] = l = Raylib.GetShaderLocation(Shader, name);
            return l;
        }
    }

    private sealed class Target
    {
        public RenderTexture2D Rt;
        public bool Float;
    }

    private readonly IReadOnlyList<FilterPass> _passes;
    private readonly Program[] _programs;
    private readonly List<Target?> _targets = [];
    private (int, int, int, int) _sized;
    private int _frameCount;

    public FilterSetting Setting { get; }

    private FilterPipeline(FilterSetting setting, IReadOnlyList<FilterPass> passes, Program[] programs)
    {
        Setting = setting;
        _passes = passes;
        _programs = programs;
    }

    /// <summary>Compiles the filter's shaders; throws with the shader log on failure.</summary>
    public static FilterPipeline Create(FilterSetting setting)
    {
        var passes = FilterPresets.Build(setting);
        var programs = new List<Program>();
        try
        {
            foreach (var p in passes)
            {
                string src = FilterPresets.LoadSource(p.Shader);
                var shader = Raylib.LoadShaderFromMemory(FilterPresets.StageSource(src, "VERTEX"), FilterPresets.StageSource(src, "FRAGMENT"));
                if (!Raylib.IsShaderValid(shader) || shader.Id == Rlgl.GetShaderIdDefault())
                    throw new InvalidOperationException($"Filter shader {p.Shader} failed to compile (see the log above).");
                programs.Add(new Program(shader, FilterPresets.ParseParameters(src)));
            }
        }
        catch
        {
            foreach (var p in programs) Raylib.UnloadShader(p.Shader);
            throw;
        }
        return new FilterPipeline(setting, passes, [.. programs]);
    }

    /// <summary>Renders the intermediate passes (call before BeginDrawing).</summary>
    public void Prepare(Texture2D source, Rectangle destPhysical)
    {
        int vw = (int)destPhysical.Width, vh = (int)destPhysical.Height;
        if (vw <= 0 || vh <= 0) return;
        Resize(source.Width, source.Height, vw, vh);
        var input = source;
        for (int i = 0; i < _passes.Count - 1; i++)
        {
            var rt = _targets[i]!.Rt;
            Raylib.BeginTextureMode(rt);
            Raylib.ClearBackground(Color.Black);
            // Negative source height: the render texture's row 0 receives the image's top row.
            RunPass(i, input, source, new Rectangle(0, 0, input.Width, -input.Height),
                new Rectangle(0, 0, rt.Texture.Width, rt.Texture.Height), new Vector2(rt.Texture.Width, rt.Texture.Height));
            Raylib.EndTextureMode();
            input = rt.Texture;
        }
        _lastInput = input;
    }

    private Texture2D _lastInput;

    /// <summary>Draws the last pass into the current frame at <paramref name="destPhysical"/> (physical px).</summary>
    public void Draw(Texture2D source, Rectangle destPhysical, Vector2 dpi)
    {
        if (destPhysical.Width <= 0 || destPhysical.Height <= 0 || _passes.Count == 0) return;
        var input = _passes.Count == 1 ? source : _lastInput;
        var dest = new Rectangle(destPhysical.X / dpi.X, destPhysical.Y / dpi.Y, destPhysical.Width / dpi.X, destPhysical.Height / dpi.Y);
        RunPass(_passes.Count - 1, input, source, new Rectangle(0, 0, input.Width, input.Height), dest,
            new Vector2(destPhysical.Width, destPhysical.Height));
        _frameCount++;
    }

    private void RunPass(int i, Texture2D input, Texture2D source, Rectangle src, Rectangle dest, Vector2 outputSize)
    {
        var pass = _passes[i];
        var prog = _programs[i];
        var sh = prog.Shader;
        Raylib.SetTextureFilter(input, pass.Linear ? TextureFilter.Bilinear : TextureFilter.Point);
        Raylib.BeginShaderMode(sh);
        SetVec2(prog, "OutputSize", outputSize);
        SetVec2(prog, "TextureSize", new Vector2(input.Width, input.Height));
        SetVec2(prog, "InputSize", new Vector2(input.Width, input.Height));
        SetInt(prog, "FrameCount", _frameCount);
        SetInt(prog, "FrameDirection", 1);
        SetTexture(prog, "OrigTexture", source);
        SetVec2(prog, "OrigTextureSize", new Vector2(source.Width, source.Height));
        SetVec2(prog, "OrigInputSize", new Vector2(source.Width, source.Height));
        // PassPrevK = output of pass i-K (pass -1 = the original).
        for (int k = 1; k <= i + 1; k++)
        {
            int j = i - k;
            var img = j < 0 ? source : _targets[j]!.Rt.Texture;
            SetTexture(prog, $"PassPrev{k}Texture", img);
            SetVec2(prog, $"PassPrev{k}TextureSize", new Vector2(img.Width, img.Height));
            SetVec2(prog, $"PassPrev{k}InputSize", new Vector2(img.Width, img.Height));
        }
        foreach (var (name, v) in prog.Defaults) SetFloat(prog, name, pass.Params?.GetValueOrDefault(name, v) ?? v);
        // Passes may store data in alpha (ScaleFX metrics): write the shader output unblended, as on the web.
        Rlgl.DisableColorBlend();
        Raylib.DrawTexturePro(input, src, dest, Vector2.Zero, 0, Color.White);
        Raylib.EndShaderMode();
        Rlgl.EnableColorBlend();
    }

    private static unsafe void SetVec2(Program p, string name, Vector2 v)
    {
        int l = p.Loc(name);
        if (l >= 0) Raylib.SetShaderValue(p.Shader, l, &v, ShaderUniformDataType.Vec2);
    }

    private static unsafe void SetInt(Program p, string name, int v)
    {
        int l = p.Loc(name);
        if (l >= 0) Raylib.SetShaderValue(p.Shader, l, &v, ShaderUniformDataType.Int);
    }

    private static unsafe void SetFloat(Program p, string name, float v)
    {
        int l = p.Loc(name);
        if (l >= 0) Raylib.SetShaderValue(p.Shader, l, &v, ShaderUniformDataType.Float);
    }

    private static void SetTexture(Program p, string name, Texture2D t)
    {
        int l = p.Loc(name);
        if (l >= 0) Raylib.SetShaderValueTexture(p.Shader, l, t);
    }

    private void Resize(int sw, int sh, int vw, int vh)
    {
        if (_sized == (sw, sh, vw, vh)) return;
        _sized = (sw, sh, vw, vh);
        var sizes = FilterPresets.Sizes(_passes, sw, sh, vw, vh);
        while (_targets.Count < _passes.Count - 1) _targets.Add(null);
        for (int i = 0; i < _passes.Count - 1; i++)
        {
            var (w, h) = sizes[i];
            var t = _targets[i];
            if (t != null && t.Rt.Texture.Width == w && t.Rt.Texture.Height == h) continue;
            if (t != null) Unload(t);
            _targets[i] = CreateTarget(w, h, _passes[i].Float);
        }
    }

    /// <summary>A render target; RGBA16F for passes that store metrics (ScaleFX), RGBA8 otherwise or as fallback.</summary>
    private static unsafe Target CreateTarget(int w, int h, bool wantFloat)
    {
        if (wantFloat)
        {
            uint fbo = Rlgl.LoadFramebuffer();
            if (fbo != 0)
            {
                Rlgl.EnableFramebuffer(fbo);
                uint tex = Rlgl.LoadTexture(null, w, h, PixelFormat.UncompressedR16G16B16A16, 1);
                Rlgl.FramebufferAttach(fbo, tex, FramebufferAttachType.ColorChannel0, FramebufferAttachTextureType.Texture2D, 0);
                bool ok = tex != 0 && Rlgl.FramebufferComplete(fbo);
                Rlgl.DisableFramebuffer();
                if (ok)
                    return new Target
                    {
                        Float = true,
                        Rt = new RenderTexture2D
                        {
                            Id = fbo,
                            Texture = new Texture2D { Id = tex, Width = w, Height = h, Mipmaps = 1, Format = PixelFormat.UncompressedR16G16B16A16 },
                        },
                    };
                if (tex != 0) Rlgl.UnloadTexture(tex);
                Rlgl.UnloadFramebuffer(fbo);
            }
        }
        return new Target { Rt = Raylib.LoadRenderTexture(w, h) };
    }

    private static void Unload(Target t)
    {
        if (t.Float)
        {
            Rlgl.UnloadTexture(t.Rt.Texture.Id);
            Rlgl.UnloadFramebuffer(t.Rt.Id);
        }
        else Raylib.UnloadRenderTexture(t.Rt);
    }

    public void Dispose()
    {
        foreach (var t in _targets) if (t != null) Unload(t);
        _targets.Clear();
        foreach (var p in _programs) Raylib.UnloadShader(p.Shader);
    }
}
