using Colonization.Formats.Graphics;

namespace Colonization.Formats;

/// <summary>
/// Which palette each image is displayed with, as established from the executable and verified visually:
/// <list type="bullet">
/// <item>Background.pik → AGA.pal (hunk11 FUN_00019148 loads "AGA.pal" via SetRGB32 for the AGA backdrop window).</item>
/// <item>Ccbkgd.pik, Customiz.pik → their embedded palette.</item>
/// <item>CC-*.ss (Continental Congress portraits) → Ccbkgd.pik's palette (loaded together, strings "CC-"/"CCBKGD").</item>
/// <item>Everything else → Viceroy.pal (the main game palette, loaded at startup in hunk54 FUN_00035220).</item>
/// </list>
/// Reserved slots 0-3 and 17-19 are resolved with <see cref="Palette.RuntimeSlotDefaults"/>.
/// </summary>
public sealed class PaletteResolver
{
    private readonly Palette _viceroy, _aga, _ccbkgd, _customiz;

    public PaletteResolver(GameDataSource data)
    {
        _viceroy = data.ReadPalette("Exe/Viceroy.pal").ResolveRuntimeSlots();
        _aga = data.ReadPalette("Exe/AGA.pal");
        _ccbkgd = PikImage.Parse("Ccbkgd", data.Read("Exe/Ccbkgd.pik")).EmbeddedPalette!.ResolveRuntimeSlots();
        _customiz = PikImage.Parse("Customiz", data.Read("Exe/Customiz.pik")).EmbeddedPalette!.ResolveRuntimeSlots();
    }

    public Palette Viceroy => _viceroy;
    public Palette Aga => _aga;

    public Palette ForAsset(string fileName)
    {
        string n = Path.GetFileNameWithoutExtension(fileName);
        if (n.Equals("Background", StringComparison.OrdinalIgnoreCase)) return _aga;
        if (n.Equals("Ccbkgd", StringComparison.OrdinalIgnoreCase) || n.StartsWith("CC-", StringComparison.OrdinalIgnoreCase)) return _ccbkgd;
        if (n.Equals("Customiz", StringComparison.OrdinalIgnoreCase)) return _customiz;
        return _viceroy;
    }
}
