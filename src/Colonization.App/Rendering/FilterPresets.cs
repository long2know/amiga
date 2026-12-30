using System.Globalization;
using System.Text.RegularExpressions;

namespace Colonization.App.Rendering;

/// <summary>One shader pass: output scale (factor of its input, or 0 = the viewport), input filtering, float target.</summary>
public sealed record FilterPass(string Shader, float Scale, bool Linear = false, bool Float = false,
    IReadOnlyDictionary<string, float>? Params = null)
{
    public bool ToViewport => Scale == 0;
}

/// <summary>A filter choice: <c>none</c>, <c>xbrz</c> (factor 2–6 or 0 = viewport), <c>scalefx</c>, <c>omniscale</c>, <c>crt</c>, <c>smooth</c>, optionally + CRT.</summary>
public readonly record struct FilterSetting(string Filter, int Scale = 0, bool Crt = false)
{
    public static readonly FilterSetting None = new("none");
    public bool IsNone => Filter == "none";

    /// <summary>Parses <c>none|xbrz[:N]|scalefx|omniscale|crt|smooth</c> with an optional <c>+crt</c> suffix.</summary>
    public static FilterSetting Parse(string text)
    {
        string s = text.Trim().ToLowerInvariant();
        bool crt = s.EndsWith("+crt", StringComparison.Ordinal);
        if (crt) s = s[..^4];
        int scale = 0;
        int colon = s.IndexOf(':');
        if (colon >= 0)
        {
            if (!int.TryParse(s[(colon + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out scale) || scale is < 2 or > 6)
                throw new ArgumentException($"Filter factor must be 2-6 in '{text}'.");
            s = s[..colon];
            if (s != "xbrz") throw new ArgumentException("Only xbrz takes a factor.");
        }
        if (!FilterPresets.Names.Contains(s)) throw new ArgumentException($"Unknown filter '{text}'.");
        if (crt && s is "none" or "crt") throw new ArgumentException("+crt goes with an upscaling filter (xbrz, scalefx, omniscale, smooth).");
        return new FilterSetting(s, scale, crt);
    }

    public override string ToString() => Filter + (Scale > 0 ? $":{Scale}" : "") + (Crt ? "+crt" : "");
}

/// <summary>
/// Pass chains of the filters; mirrors src/Colonization.Web/wwwroot/js/filters/presets.js (the shaders are the
/// same libretro files, see ATTRIBUTION.md next to them). The last pass always renders at the viewport size.
/// </summary>
public static class FilterPresets
{
    public static readonly string[] Names = ["none", "xbrz", "scalefx", "omniscale", "crt", "smooth"];

    /// <summary>The F11 cycle.</summary>
    public static readonly FilterSetting[] Cycle =
    [
        FilterSetting.None, new("xbrz"), new("scalefx"), new("omniscale"), new("crt"), new("smooth"), new("xbrz", 0, true),
    ];

    public static FilterSetting Next(FilterSetting current)
    {
        int i = Array.IndexOf(Cycle, current);
        return Cycle[(i + 1) % Cycle.Length];
    }

    public static IReadOnlyList<FilterPass> Build(FilterSetting s)
    {
        var passes = new List<FilterPass>();
        switch (s.Filter)
        {
            case "none": return passes;
            case "xbrz": passes.Add(new("xbrz-freescale", s.Scale)); break;
            case "scalefx": // scalefx.glslp
                passes.Add(new("scalefx-pass0", 1, Float: true));
                passes.Add(new("scalefx-pass1", 1, Float: true));
                passes.Add(new("scalefx-pass2", 1));
                passes.Add(new("scalefx-pass3", 1));
                passes.Add(new("scalefx-pass4", 3));
                break;
            case "omniscale": passes.Add(new("omniscale", 0)); break;
            // Flat screen (no barrel warp) so the picture stays aligned with the pointer.
            case "crt": return [new("crt-lottes", 0, Params: new Dictionary<string, float> { ["warpX"] = 0, ["warpY"] = 0 })];
            case "smooth": break;
            default: throw new ArgumentException($"Unknown filter '{s.Filter}'.");
        }
        bool lastToViewport = passes.Count > 0 && passes[^1].ToViewport;
        if (s.Crt) passes.Add(new("crt-overlay", 0, Linear: true));
        else if (!lastToViewport) passes.Add(new("stock", 0, Linear: true));
        return passes;
    }

    /// <summary>Output size of each pass for a w×h source drawn into vw×vh.</summary>
    public static (int Width, int Height)[] Sizes(IReadOnlyList<FilterPass> passes, int w, int h, int vw, int vh)
    {
        var sizes = new (int, int)[passes.Count];
        for (int i = 0; i < passes.Count; i++)
        {
            var p = passes[i];
            if (p.ToViewport) { w = vw; h = vh; }
            else { w = (int)Math.Round(w * p.Scale); h = (int)Math.Round(h * p.Scale); }
            sizes[i] = (w, h);
        }
        return sizes;
    }

    /// <summary><c>#pragma parameter NAME "label" default min max step</c> → { NAME: default }.</summary>
    public static Dictionary<string, float> ParseParameters(string source)
    {
        var result = new Dictionary<string, float>();
        foreach (Match m in Regex.Matches(source, @"^\s*#pragma\s+parameter\s+(\w+)\s+""[^""]*""\s+(-?[\d.]+)", RegexOptions.Multiline))
            result[m.Groups[1].Value] = float.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
        return result;
    }

    /// <summary>A libretro .glsl source as one GLSL 3.30 stage with Raylib's attribute/uniform names.</summary>
    public static string StageSource(string source, string stage)
    {
        string body = Regex.Replace(source, @"^\s*#version.*$", "", RegexOptions.Multiline)
            .Replace("#define COMPAT_PRECISION mediump", "#define COMPAT_PRECISION highp");
        return "#version 330\n" +
               $"#define {stage}\n" +
               "#define PARAMETER_UNIFORM\n" +
               "#define VertexCoord vertexPosition\n" +
               "#define TexCoord vertexTexCoord\n" +
               "#define COLOR vertexColor\n" +
               "#define MVPMatrix mvp\n" +
               "#define Texture texture0\n" +
               body;
    }

    /// <summary>The shader source embedded from the web client's js/filters/shaders folder.</summary>
    public static string LoadSource(string name)
    {
        using var s = typeof(FilterPresets).Assembly.GetManifestResourceStream($"filters/{name}.glsl")
            ?? throw new FileNotFoundException($"Embedded shader {name}.glsl not found.");
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }
}
