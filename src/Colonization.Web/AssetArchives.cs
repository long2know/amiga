using System.IO.Compression;
using System.Security.Cryptography;
using Populous.Game;

namespace Colonization.Web;

internal static class AssetArchives
{
    private const string Marker = ".archive-sha256";
    private sealed record Pack(string Game, string Archive, string Required, string Legacy);
    private static readonly Pack Original = new("colonization", "colonization-amiga.zip", "Exe/Viceroy.pal", "amiga");
    private static readonly Pack Hybrid = new("colonization", "colonization-hybrid-hd.zip", "manifest.json", "hybrid-hd");
    private static readonly Pack Populous = new("populous", "populous-amiga.zip", "level.dat", "populous");

    public static void Load(WebHostSettings settings, ILogger? log = null)
    {
        if (string.IsNullOrWhiteSpace(settings.AssetDirectory)) return;
        string root = Path.GetFullPath(settings.AssetDirectory);
        bool useVolume = string.IsNullOrWhiteSpace(settings.DataPath);
        if (useVolume)
            settings.DataPath = Resolve(root, Original, log);
        if (string.IsNullOrWhiteSpace(settings.HdPackPath))
            settings.HdPackPath = Resolve(root, Hybrid, log);
        if (!useVolume) return;
        if (settings.DataPath != null)
            settings.SaveDirectory ??= Path.Combine(root, "saves");
        else if (File.Exists(Environment.GetEnvironmentVariable("COLONIZATION_DATA")))
            settings.SaveDirectory ??= "/home/app/saves"; // Legacy image with a separate /data mount.
        else
            throw new InvalidOperationException($"Place colonization-amiga.zip in '{root}' and restart.");
    }

    public static GameData? LoadPopulous(WebHostSettings settings, string? adf, ILogger log)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(adf)) return GameData.FromAdf(File.ReadAllBytes(adf));
            if (string.IsNullOrWhiteSpace(settings.AssetDirectory)) return null;
            string root = Path.GetFullPath(settings.AssetDirectory);
            GameData? data = null;
            string? folder = Resolve(root, Populous, log, dir => data = GameData.FromDirectory(dir));
            if (folder != null) return data ?? GameData.FromDirectory(folder);
            string disk = Path.Combine(root, "populous.adf");
            if (File.Exists(disk)) return GameData.FromAdf(File.ReadAllBytes(disk));
            log.LogInformation("No Populous pack in {Root} or {Game}. Add {Archive} and restart.",
                root, Path.Combine(root, "amiga", Populous.Game), Populous.Archive);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException or ArgumentException)
        {
            log.LogWarning("Populous unavailable: {Reason}", e.Message);
        }
        return null;
    }

    private static string? Resolve(string root, Pack pack, ILogger? log, Action<string>? validate = null)
    {
        string game = Path.Combine(root, "amiga", pack.Game);
        string destination = pack == Hybrid ? Path.Combine(game, "hybrid-hd") : game;
        string? Find(string name) => new[] { Path.Combine(root, name), Path.Combine(game, name) }.FirstOrDefault(File.Exists);
        string? archive = null;
        string marker = Path.Combine(destination, Marker);
        string previous = destination + ".previous";
        string staging = destination + ".unpacking-" + Guid.NewGuid().ToString("N");
        try
        {
            Recover(destination, previous, pack);
            string legacy = Path.Combine(root, pack.Legacy);
            Migrate(legacy, destination, pack, log);
            bool ready = File.Exists(Path.Combine(destination, pack.Required));
            archive = Find(pack.Archive) ?? (pack == Populous ? Find("populous.zip") : null);
            if (archive == null)
            {
                if (ready) return destination;
                return File.Exists(Path.Combine(legacy, pack.Required)) ? legacy : null;
            }

            string hash;
            using (var input = File.OpenRead(archive))
            {
                hash = Convert.ToHexString(SHA256.HashData(input));
                input.Position = 0;
                using var zip = new ZipArchive(input, ZipArchiveMode.Read);
                if (ready && File.Exists(marker) && File.ReadAllText(marker) == hash && Intact(destination, zip, validate))
                {
                    log?.LogInformation("Reusing {Archive} in {Destination}", archive, destination);
                    return destination;
                }
                if (pack == Populous && zip.GetEntry("populous.adf") is { } disk && zip.GetEntry(pack.Required) == null)
                {
                    // The original disk ZIP is not a runtime pack. Persist only its decoded assets.
                    if (disk.Length != 901120) throw new InvalidDataException("Expected an 880 KiB populous.adf.");
                    using var stream = disk.Open();
                    byte[] bytes = new byte[disk.Length];
                    stream.ReadExactly(bytes);
                    GameData.FromAdf(bytes).WriteDirectory(staging);
                }
                else zip.ExtractToDirectory(staging);
            }
            if (Directory.Exists(destination) && !File.Exists(marker) &&
                Directory.EnumerateFileSystemEntries(destination).Any(path => !Keep(path, pack)))
                throw new InvalidDataException($"Move the unmanaged directory '{destination}' before importing.");
            if (Directory.EnumerateFileSystemEntries(staging).Any(path => Keep(path, pack)))
                throw new InvalidDataException("A pack cannot replace its source ZIP or another pack.");
            if (!File.Exists(Path.Combine(staging, pack.Required)))
                throw new InvalidDataException($"Missing {pack.Required} at the archive root.");
            if (pack == Hybrid)
                foreach (string file in HdPackEndpoints.AllowedFiles(staging))
                    if (!File.Exists(Path.Combine(staging, file)))
                        throw new InvalidDataException($"Missing HD asset: {file}");
            validate?.Invoke(staging);
            File.WriteAllText(Path.Combine(staging, Marker), hash);
            if (Directory.Exists(destination)) Directory.Move(destination, previous);
            Directory.Move(staging, destination);
            Recover(destination, previous, pack);
            log?.LogInformation("Imported {Archive} into {Destination}", archive, destination);
            return destination;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            throw new InvalidOperationException($"Cannot load '{archive ?? pack.Archive}' into '{destination}': {ex.Message}", ex);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }

    private static bool Intact(string destination, ZipArchive zip, Action<string>? validate)
    {
        if (validate == null)
            return zip.Entries.All(e => e.Name.Length == 0 ||
                new FileInfo(Path.Combine(destination, e.FullName)) is { Exists: true } f && f.Length == e.Length);
        // Populous checks the decoded files, which can differ from the ZIP entries.
        try { validate(destination); return true; }
        catch (Exception ex) when (ex is InvalidDataException or IOException) { return false; }
    }

    private static void Migrate(string legacy, string destination, Pack pack, ILogger? log)
    {
        if (File.Exists(Path.Combine(destination, Marker))) return;
        // A new game may already have recreated amiga/ after the old importer moved it aside.
        if (!File.Exists(Path.Combine(legacy, Marker)) && !File.Exists(Path.Combine(legacy, pack.Required)) &&
            File.Exists(Path.Combine(legacy + ".previous", Marker)))
            legacy += ".previous";
        string oldMarker = Path.Combine(legacy, Marker);
        if (!File.Exists(oldMarker)) return; // Never rearrange a manually extracted directory.

        if (pack == Original && !legacy.EndsWith(".previous", StringComparison.Ordinal))
        {
            // The old Colonization directory is now the parent of every game.
            Directory.CreateDirectory(destination);
            if (Directory.EnumerateFileSystemEntries(destination).Any(path =>
                !Keep(path, pack) && Path.GetFileName(path) is not ("Exe" or "Fonts"))) return;
            foreach (string name in new[] { "Exe", "Fonts" })
            {
                string from = Path.Combine(legacy, name);
                if (Directory.Exists(from)) Directory.Move(from, Path.Combine(destination, name));
            }
            File.Move(oldMarker, Path.Combine(destination, Marker));
        }
        else
        {
            if (Directory.Exists(destination)) return;
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            Directory.Move(legacy, destination);
        }
        log?.LogInformation("Migrated {Archive} to {Destination}", pack.Archive, destination);
    }

    // A game directory can also hold its input ZIPs and a separately managed HD pack.
    private static bool Keep(string path, Pack pack) =>
        path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
        (pack == Original && Path.GetFileName(path) is "hybrid-hd" or "hybrid-hd.previous");

    private static void Recover(string destination, string previous, Pack pack)
    {
        if (!Directory.Exists(previous)) return;
        if (!File.Exists(Path.Combine(previous, Marker)) &&
            Directory.EnumerateFileSystemEntries(previous).Any(path => !Keep(path, pack)))
            throw new InvalidDataException($"Cannot replace unmanaged backup '{previous}'.");
        if (!Directory.Exists(destination))
        {
            Directory.Move(previous, destination);
            return;
        }
        if (!File.Exists(Path.Combine(destination, Marker)))
            throw new InvalidDataException($"Cannot recover over unmanaged directory '{destination}'.");
        foreach (string path in Directory.EnumerateFileSystemEntries(previous).Where(p => Keep(p, pack)))
        {
            string target = Path.Combine(destination, Path.GetFileName(path));
            if (Directory.Exists(path)) Directory.Move(path, target);
            else File.Move(path, target);
        }
        Directory.Delete(previous, recursive: true);
    }
}
