using System.IO.Compression;
using System.Security.Cryptography;

namespace Colonization.Web;

internal static class AssetArchives
{
    public static void Load(WebHostSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.AssetDirectory)) return;
        string root = Path.GetFullPath(settings.AssetDirectory);
        if (string.IsNullOrWhiteSpace(settings.DataPath))
        {
            settings.DataPath = Resolve(root, "amiga", "Exe/Viceroy.pal");
            if (settings.DataPath != null)
                settings.SaveDirectory ??= Path.Combine(root, "saves");
            else if (File.Exists(Environment.GetEnvironmentVariable("COLONIZATION_DATA")))
                settings.SaveDirectory ??= "/home/app/saves"; // Legacy image with a separate /data mount.
            else
                throw new InvalidOperationException($"Place colonization-amiga.zip in '{root}' and restart.");
        }
        if (string.IsNullOrWhiteSpace(settings.HdPackPath))
            settings.HdPackPath = Resolve(root, "hybrid-hd", "manifest.json");
    }

    internal static string? Resolve(string root, string name, string required, string? archiveName = null,
        Action<string>? validate = null)
    {
        string archive = Path.Combine(root, archiveName ?? $"colonization-{name}.zip");
        string destination = Path.Combine(root, name);
        string marker = Path.Combine(destination, ".archive-sha256");
        string previous = destination + ".previous";
        string staging = destination + ".unpacking-" + Guid.NewGuid().ToString("N");
        try
        {
            // Recover an interrupted directory swap before checking for a new archive.
            if (!Directory.Exists(destination) && File.Exists(Path.Combine(previous, ".archive-sha256")))
                Directory.Move(previous, destination);
            bool ready = File.Exists(Path.Combine(destination, required));
            if (!File.Exists(archive)) return ready ? destination : null;

            using var input = File.OpenRead(archive);
            string hash = Convert.ToHexString(SHA256.HashData(input));
            input.Position = 0;
            using var zip = new ZipArchive(input, ZipArchiveMode.Read);
            if (ready && File.Exists(marker) && File.ReadAllText(marker) == hash &&
                zip.Entries.All(e => e.Name.Length == 0 ||
                    new FileInfo(Path.Combine(destination, e.FullName)) is { Exists: true } f && f.Length == e.Length))
                return destination;
            if (Directory.Exists(destination) && !File.Exists(marker))
                throw new InvalidDataException($"Move the unmanaged directory '{destination}' before importing.");

            zip.ExtractToDirectory(staging);
            if (!File.Exists(Path.Combine(staging, required)))
                throw new InvalidDataException($"Missing {required} at the archive root.");
            if (name == "hybrid-hd")
                foreach (string file in HdPackEndpoints.AllowedFiles(staging))
                    if (!File.Exists(Path.Combine(staging, file)))
                        throw new InvalidDataException($"Missing HD asset: {file}");
            validate?.Invoke(staging);
            File.WriteAllText(Path.Combine(staging, ".archive-sha256"), hash);
            bool replacing = Directory.Exists(destination);
            if (replacing) Directory.Move(destination, previous);
            Directory.Move(staging, destination);
            if (replacing) Directory.Delete(previous, recursive: true);
            return destination;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            throw new InvalidOperationException($"Cannot load '{archive}': {ex.Message}", ex);
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
        }
    }
}
