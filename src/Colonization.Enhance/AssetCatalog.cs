using Colonization.Formats;
using Colonization.Formats.Graphics;

namespace Colonization.Enhance;

/// <summary>Enumerates every enhanceable asset in the game data as contract keys.</summary>
public static class AssetCatalog
{
    public static IEnumerable<AssetRef> Enumerate(GameDataSource data)
    {
        foreach (var f in data.Files)
        {
            if (!f.StartsWith("Exe/", StringComparison.OrdinalIgnoreCase)) continue;
            string name = Path.GetFileName(f);
            if (name.EndsWith(".ss", StringComparison.OrdinalIgnoreCase))
            {
                int count = SpriteSheet.Parse(name, data.Read(f)).Frames.Count;
                for (int i = 0; i < count; i++) yield return new AssetRef($"sheet:{name}/{i}", AssetKind.SheetFrame, f, i);
            }
            else if (name.EndsWith(".pik", StringComparison.OrdinalIgnoreCase))
                yield return new AssetRef($"pik:{Path.GetFileNameWithoutExtension(name)}", AssetKind.Picture, f);
            else if (name.Equals("ToolIcons.dat", StringComparison.OrdinalIgnoreCase) || name.Equals("ToolIcons2.dat", StringComparison.OrdinalIgnoreCase))
            {
                int set = name.Contains('2') ? 2 : 1;
                for (int i = 0; i < ToolIcons.Count; i++) yield return new AssetRef($"ui:toolicon/{set}/{i}", AssetKind.Ui, f, i);
            }
        }
        foreach (var f in data.Files)
        {
            // Fonts/<name>/<size>
            var parts = f.Split('/');
            if (parts.Length == 3 && parts[0].Equals("Fonts", StringComparison.OrdinalIgnoreCase) && int.TryParse(parts[2], out int size))
                yield return new AssetRef($"font:{parts[1]}/{size}", AssetKind.Font, f, size);
        }
    }
}
