using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Colonization.Enhance;

/// <summary>Routing rule: assets whose key matches <see cref="Match"/> (glob: <c>*</c>, <c>?</c>, <c>[0-9]</c>,
/// case-insensitive) go to <see cref="Pipeline"/> ("raster", "vector" or "none").</summary>
public sealed record RoutingRule(
    [property: JsonPropertyName("match")] string Match,
    [property: JsonPropertyName("pipeline")] string Pipeline,
    [property: JsonPropertyName("note")] string? Note = null)
{
    private Regex? _re;
    public bool IsMatch(string key) => (_re ??= Glob(Match)).IsMatch(key);

    internal static Regex Glob(string glob)
    {
        var sb = new System.Text.StringBuilder("^");
        for (int i = 0; i < glob.Length; i++)
        {
            char c = glob[i];
            if (c == '*') sb.Append(".*");
            else if (c == '?') sb.Append('.');
            else if (c == '[')
            {
                int end = glob.IndexOf(']', i + 1);
                if (end < 0) { sb.Append(@"\["); continue; }
                sb.Append('[').Append(glob[(i + 1)..end].Replace("\\", "\\\\")).Append(']');
                i = end;
            }
            else sb.Append(Regex.Escape(c.ToString()));
        }
        return new Regex(sb.Append('$').ToString(), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}

/// <summary>
/// Which pipeline builds which asset. Rules are evaluated in order and the <b>last</b> match wins, so overrides are
/// appended after <see cref="DefaultRules"/>. Override files (<c>--routing f.json</c>, or <c>routing.json</c> in the pack
/// directory) look like <c>{ "replaceDefaults": false, "rules": [ { "match": "sheet:Icons.ss/*", "pipeline": "vector" } ] }</c>.
/// </summary>
public sealed class AssetRouting
{
    public const string Raster = "raster", Vector = "vector", None = "none";

    /// <summary>Defaults agreed between the raster and vector pipelines (see docs/ENHANCED.md, section C).</summary>
    public static readonly IReadOnlyList<RoutingRule> DefaultRules =
    [
        new("pik:*", Raster, "full-screen pictures: de-dither + ESRGAN"),
        new("sheet:*", Raster, "sprite sheets: ESRGAN per sheet"),
        new("sheet:Icons.ss/1[89]", Vector, "flat boxes"),
        new("sheet:Icons.ss/[2-4][0-9]", Vector, "boxes + goods icons"),
        new("sheet:Icons.ss/5[0-7]", Vector, "goods, X/cross/corn"),
        new("sheet:Icons.ss/6[3-9]", Vector, "frames/buttons"),
        new("sheet:Icons.ss/11[89]", Vector, "small markers"),
        new("sheet:Icons.ss/12[0134]", Vector, "markers, flag, crown"),
        new("font:*", Vector, "vector/HD fonts"),
        new("ui:*", Vector, "tool icons, frames, gadgets"),
    ];

    public IReadOnlyList<RoutingRule> Rules { get; }

    public AssetRouting(IEnumerable<RoutingRule> rules) => Rules = rules.ToList();

    public static AssetRouting Default => new(DefaultRules);

    public sealed class Config
    {
        [JsonPropertyName("replaceDefaults")] public bool ReplaceDefaults { get; set; }
        [JsonPropertyName("rules")] public List<RoutingRule> Rules { get; set; } = [];
    }

    /// <summary>Defaults followed by each existing override file in order.</summary>
    public static AssetRouting Load(params string?[] overrideFiles)
    {
        var rules = new List<RoutingRule>(DefaultRules);
        foreach (var f in overrideFiles)
        {
            if (f == null || !File.Exists(f)) continue;
            var cfg = JsonSerializer.Deserialize<Config>(File.ReadAllText(f), new JsonSerializerOptions { ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                      ?? throw new InvalidDataException($"Empty routing file {f}.");
            if (cfg.ReplaceDefaults) rules.Clear();
            rules.AddRange(cfg.Rules);
        }
        return new AssetRouting(rules);
    }

    /// <summary>Pipeline name for <paramref name="key"/>, or <see cref="None"/>.</summary>
    public string Route(string key)
    {
        for (int i = Rules.Count - 1; i >= 0; i--)
            if (Rules[i].IsMatch(key)) return Rules[i].Pipeline;
        return None;
    }
}
