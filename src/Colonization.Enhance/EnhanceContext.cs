using Colonization.Formats;

namespace Colonization.Enhance;

public sealed class EnhanceContext
{
    public required GameDataSource Data { get; init; }
    public required PaletteResolver Palettes { get; init; }
    /// <summary>Output pack directory (contract root).</summary>
    public required string PackDir { get; init; }
    /// <summary>HD pixels per original pixel.</summary>
    public int Scale { get; init; } = 4;
    public bool Force { get; init; }
    /// <summary>Downloaded models, Python venv, work files: <c>$COLONIZATION_ENHANCE_CACHE</c> or <c>~/.cache/colonization-enhance</c>.</summary>
    public required string CacheDir { get; init; }
    /// <summary>Repository <c>tools/enhance</c> directory (Python helpers).</summary>
    public required string ToolsDir { get; init; }
    public required PackManifest Manifest { get; init; }
    public TextWriter Log { get; init; } = Console.Out;
    /// <summary>Free-form pipeline options from the CLI (<c>--set key=value</c>).</summary>
    public IReadOnlyDictionary<string, string> Options { get; init; } = new Dictionary<string, string>();

    /// <summary>True when <paramref name="key"/> is in the manifest with the same input hash, its files exist, and --force is off.</summary>
    public bool IsUpToDate(string key, string inputHash)
    {
        if (Force) return false;
        var e = Manifest.Get(key);
        if (e == null || e.InputHash != inputHash) return false;
        foreach (var rel in new[] { e.File, e.Remap, e.Svg })
            if (rel != null && !File.Exists(Path.Combine(PackDir, rel))) return false;
        return true;
    }

    public string PackPath(string rel)
    {
        var p = Path.Combine(PackDir, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        return p;
    }
}
