namespace Colonization.Formats.Graphics;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public override string ToString() => $"#{R:X2}{G:X2}{B:X2}";
    public static Rgb FromAmiga12(int r4, int g4, int b4) => new((byte)(r4 * 17), (byte)(g4 * 17), (byte)(b4 * 17));
}

/// <summary>
/// 32-colour palette in the game's on-disk layout: 32 × big-endian 0x00RRGGBB (128 bytes).
/// Used by AGA.pal, Viceroy.pal and the tail of 40384-byte .pik files.
/// </summary>
public sealed class Palette
{
    public const int Size = 32;
    public static readonly Rgb Placeholder = new(0xFF, 0x00, 0xFF);

    public Rgb[] Colors { get; }
    public string Name { get; }

    public Palette(string name, Rgb[] colors)
    {
        if (colors.Length != Size) throw new ArgumentException("Palette must have 32 colours.");
        Name = name;
        Colors = colors;
    }

    public Rgb this[int i] => Colors[i];

    public static Palette Parse(string name, ReadOnlySpan<byte> d)
    {
        if (d.Length < Size * 4) throw new InvalidDataException($"Palette {name} is shorter than 128 bytes.");
        var c = new Rgb[Size];
        for (int i = 0; i < Size; i++) c[i] = new Rgb(d[i * 4 + 1], d[i * 4 + 2], d[i * 4 + 3]);
        return new Palette(name, c);
    }

    public Palette With(string name, IReadOnlyDictionary<int, Rgb> overrides)
    {
        var c = (Rgb[])Colors.Clone();
        foreach (var (k, v) in overrides) c[k] = v;
        return new Palette(name, c);
    }

    /// <summary>
    /// Slots the game never loads from palette files (flag table at 0x735A0 in the executable):
    /// 0-3 are the Intuition UI pens and 17-19 the mouse-pointer sprite colours. Their file
    /// entries are magenta placeholders.
    /// </summary>
    public static readonly int[] ReservedSlots = [0, 1, 2, 3, 17, 18, 19];

    /// <summary>
    /// Pens 0-3 as set by the executable with SetRGB4 (hunk05, 0x13EB2) when running on pre-V36 Kickstart.
    /// On V36+ the screen inherits Workbench preferences instead (no SA_Colors tag).
    /// Pointer colours 17-19 are the Kickstart 2/3 default Pointer preferences (assumed).
    /// </summary>
    public static readonly IReadOnlyDictionary<int, Rgb> RuntimeSlotDefaults = new Dictionary<int, Rgb>
    {
        [0] = Rgb.FromAmiga12(2, 6, 8),
        [1] = Rgb.FromAmiga12(15, 15, 15),
        [2] = Rgb.FromAmiga12(0, 0, 0),
        [3] = Rgb.FromAmiga12(13, 5, 1),
        [17] = Rgb.FromAmiga12(14, 4, 4),
        [18] = Rgb.FromAmiga12(0, 0, 0),
        [19] = Rgb.FromAmiga12(14, 14, 12),
    };

    /// <summary>Replaces magenta placeholder entries in reserved slots with the runtime defaults.</summary>
    public Palette ResolveRuntimeSlots()
    {
        var o = new Dictionary<int, Rgb>();
        foreach (int s in ReservedSlots)
            if (Colors[s] == Placeholder) o[s] = RuntimeSlotDefaults[s];
        return With(Name, o);
    }
}
