using Colonization.Formats;
using Colonization.Formats.Audio;
using Colonization.Formats.Graphics;
using Colonization.Formats.Text;
using Colonization.Game.Engine.Rendering;

namespace Colonization.Game.Engine;

/// <summary>
/// Cached access to all original game data (loaded from the user's .lha or install folder).
/// File names are the original ones under data/Exe (case-insensitive), e.g. "Terrain.ss".
/// </summary>
public sealed class GameAssets
{
    private readonly Dictionary<string, object> _cache = new(StringComparer.OrdinalIgnoreCase);

    public GameDataSource Data { get; }
    public PaletteResolver Palettes { get; }
    /// <summary>Language suffix used by text files: ENG, FRE or GER.</summary>
    public string Language { get; set; } = "ENG";

    public GameAssets(GameDataSource data)
    {
        Data = data;
        Palettes = new PaletteResolver(data);
    }

    public static GameAssets Open(string path) => new(GameDataSource.Open(path));

    private T Cached<T>(string key, Func<T> load) where T : notnull
    {
        if (!_cache.TryGetValue(key, out var v)) _cache[key] = v = load();
        return (T)v;
    }

    public byte[] Bytes(string exeFile) => Data.Read("Exe/" + exeFile);

    public SpriteSheet Sheet(string name) =>
        Cached("ss:" + name, () =>
        {
            string file = name.EndsWith(".ss", StringComparison.OrdinalIgnoreCase) ? name : name + ".ss";
            var sheet = SpriteSheet.Parse(name, Bytes(file));
            AssetTags.TagSheet(sheet, file);
            return sheet;
        });

    public PikImage Picture(string name) =>
        Cached("pik:" + name, () =>
        {
            string file = name.EndsWith(".pik", StringComparison.OrdinalIgnoreCase) ? name : name + ".pik";
            var pik = PikImage.Parse(name, Bytes(file));
            AssetTags.Tag(pik.Image, "pik:" + Path.GetFileNameWithoutExtension(file), file);
            return pik;
        });

    /// <summary>ToolIcons.dat (<paramref name="set"/> 1) or ToolIcons2.dat (2): the 18 tool pad icons.</summary>
    public IReadOnlyList<IndexedImage> ToolIcons(int set) =>
        Cached($"toolicons:{set}", () =>
        {
            string file = set == 2 ? "ToolIcons2.dat" : "ToolIcons.dat";
            var icons = Colonization.Formats.Graphics.ToolIcons.Parse(Bytes(file));
            for (int i = 0; i < icons.Count; i++) AssetTags.Tag(icons[i], $"ui:toolicon/{set}/{i}", file);
            return icons;
        });

    public Palette Palette(string assetFile) => Palettes.ForAsset(assetFile);

    /// <summary>Fonts: ("fonttiny", 6), ("fonttiny", 8), ("fontintr", 9).</summary>
    public BitmapFont Font(string name, int size) =>
        Cached($"font:{name}/{size}", () => new BitmapFont(AmigaFont.Parse(Data.Read($"Fonts/{name}/{size}")), $"font:{name}/{size}"));

    /// <summary>Text file sections, e.g. Text("Game") → GameENG.txt; Text("Tribe", localized:false) → Tribe.txt.</summary>
    public IReadOnlyDictionary<string, TextSection> Text(string baseName, bool localized = true) =>
        Cached($"txt:{baseName}:{(localized ? Language : "")}", () =>
        {
            string file = localized ? $"{baseName}{Language}.txt" : $"{baseName}.txt";
            var dict = new Dictionary<string, TextSection>(StringComparer.OrdinalIgnoreCase);
            foreach (var s in GameText.ParseSections(GameText.Decode(Bytes(file)))) dict.TryAdd(s.Name, s);
            return (IReadOnlyDictionary<string, TextSection>)dict;
        });

    public ProTrackerModule Song(int number) =>
        Cached($"song:{number}", () => ProTrackerModule.Parse(P41AConverter.ToProTracker(Bytes(SoundCatalog.MusicFile(number)))));

    /// <summary>Raw signed 8-bit PCM at <see cref="SoundCatalog.EffectSampleRate"/>.</summary>
    public byte[] Effect(int number) => Cached($"sfx:{number}", () => Bytes(SoundCatalog.EffectFile(number)));
}
