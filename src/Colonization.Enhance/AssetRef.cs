namespace Colonization.Enhance;

public enum AssetKind { SheetFrame, Picture, Font, Ui }

/// <summary>
/// One pack entry candidate. <paramref name="Key"/> follows the pack contract (docs/ENHANCED.md):
/// <c>sheet:Terrain.ss/12</c>, <c>pik:OpenMenu</c>, <c>font:fonttiny/8</c>, <c>ui:&lt;id&gt;</c>.
/// <paramref name="SourceFile"/> is the data-relative path (e.g. <c>Exe/Terrain.ss</c>); <paramref name="Frame"/> is the
/// frame/glyph/icon index or -1.
/// </summary>
public sealed record AssetRef(string Key, AssetKind Kind, string SourceFile, int Frame = -1)
{
    /// <summary>File name without directory, e.g. <c>Terrain.ss</c>.</summary>
    public string FileName => Path.GetFileName(SourceFile);
}
