using Colonization.Formats.Archive;
using Colonization.Formats.Compression;
using Colonization.Formats.Graphics;

namespace Colonization.Formats;

/// <summary>
/// Read-only view of the game's files, from the original WHDLoad .lha archive or an extracted
/// directory. Paths are relative to the game's "data" directory (e.g. "Exe/Terrain.ss", "Fonts/fonttiny/8").
/// </summary>
public sealed class GameDataSource
{
    private readonly Dictionary<string, Func<byte[]>> _files = new(StringComparer.OrdinalIgnoreCase);

    public IEnumerable<string> Files => _files.Keys.Order(StringComparer.OrdinalIgnoreCase);

    public static GameDataSource Open(string path)
    {
        var src = new GameDataSource();
        if (File.Exists(path))
        {
            var lha = LhaArchive.Open(path);
            foreach (var e in lha.Entries)
            {
                if (e.Method == "-lhd-") continue;
                string? rel = Relative(e.Path);
                if (rel != null) src._files[rel] = () => lha.Extract(e);
            }
        }
        else if (Directory.Exists(path))
        {
            string root = FindDataRoot(path);
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                string rel = Path.GetRelativePath(root, f).Replace('\\', '/');
                src._files[rel] = () => File.ReadAllBytes(f);
            }
            var dataDir = new DirectoryInfo(root);
            if (dataDir.Name.Equals("data", StringComparison.OrdinalIgnoreCase) && dataDir.Parent != null)
                foreach (var f in dataDir.Parent.EnumerateFiles())
                    src._files["Package/" + f.Name] = () => File.ReadAllBytes(f.FullName);
        }
        else throw new FileNotFoundException("Game archive or directory not found.", path);
        if (!src._files.ContainsKey("Exe/Viceroy.pal"))
            throw new InvalidDataException("This does not look like Colonization (Amiga) data: Exe/Viceroy.pal is missing.");
        return src;
    }

    /// <summary>Maps "ColonizationAGA/data/Exe/x" to "Exe/x"; files outside data/ (Manual, Hints, ReadMe, WHDLoad slave) go under "Package/".</summary>
    private static string? Relative(string archivePath)
    {
        int i = archivePath.IndexOf("/data/", StringComparison.OrdinalIgnoreCase);
        if (i >= 0) return archivePath[(i + 6)..];
        int slash = archivePath.IndexOf('/');
        return "Package/" + (slash >= 0 ? archivePath[(slash + 1)..] : archivePath);
    }

    private static string FindDataRoot(string dir)
    {
        foreach (var candidate in new[] { dir, Path.Combine(dir, "data"), Path.Combine(dir, "ColonizationAGA", "data") })
            if (Directory.Exists(Path.Combine(candidate, "Exe"))) return candidate;
        throw new DirectoryNotFoundException($"No Exe directory found under {dir}.");
    }

    public bool Contains(string rel) => _files.ContainsKey(rel);

    /// <summary>Raw bytes exactly as stored on disk.</summary>
    public byte[] ReadRaw(string rel) => _files.TryGetValue(rel, out var f) ? f() : throw new FileNotFoundException(rel);

    /// <summary>Bytes with RNC ProPack compression removed (as the game loader does).</summary>
    public byte[] Read(string rel) => RncDecompressor.UnpackIfPacked(ReadRaw(rel));

    public Palette ReadPalette(string rel) => Palette.Parse(Path.GetFileNameWithoutExtension(rel), Read(rel));
}
