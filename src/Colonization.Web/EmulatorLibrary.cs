using System.Security.Cryptography;
using System.Text;

namespace Colonization.Web;

/// <summary>Optional read-only media mount. The browser never supplies a path to the server.</summary>
internal sealed class EmulatorLibrary(DirectoryInfo root)
{
    private sealed record Image(string Name, long Size, long Modified);
    private readonly Lock gate = new();
    private Dictionary<string, Image> images = [];

    public static void Map(WebApplication app)
    {
        var group = app.MapGroup("/emulator/library");
        string? directory = app.Configuration["AMIGA_ROM_DIRECTORY"];
        if (string.IsNullOrWhiteSpace(directory))
        {
            group.MapGet("/", () => Results.NoContent());
            return;
        }

        if (!Path.IsPathFullyQualified(directory) || Path.GetFullPath(directory) == Path.GetPathRoot(directory))
            throw new InvalidOperationException("AMIGA_ROM_DIRECTORY must point to an absolute media directory, not a filesystem root.");

        var library = new EmulatorLibrary(new DirectoryInfo(directory));
        group.MapGet("/", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "private, no-store";
            try { return library.Scan(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                app.Logger.LogWarning("Could not scan the Amiga media mount: {Reason}", ex.Message);
                return Results.Text("Cannot read the mounted media folder.", statusCode: 503);
            }
        });
        group.MapGet("/{id}", (HttpContext context, string id) =>
        {
            context.Response.Headers.CacheControl = "private, no-store";
            return library.Open(id);
        });
    }

    private static bool Supported(FileInfo file) =>
        file.Extension.ToLowerInvariant() is ".adf" or ".adz" or ".hdf" or ".hdz" or ".iso" or ".chd" or ".zip" &&
        file.Name.ToLowerInvariant() is not ("colonization-amiga.zip" or "colonization-hybrid-hd.zip" or "populous-amiga.zip");

    private IResult Scan()
    {
        lock (gate)
        {
            root.Refresh();
            if (!root.Exists || root.Attributes.HasFlag(FileAttributes.ReparsePoint))
                return Results.Text("The configured media directory is unavailable.", statusCode: 503);
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.ReparsePoint | FileAttributes.System,
                IgnoreInaccessible = false,
            };
            Dictionary<string, Image> found = [];
            foreach (var file in root.EnumerateFiles("*", options))
            {
                if (!Supported(file) || file.Length == 0) continue;
                string name = Path.GetRelativePath(root.FullName, file.FullName);
                var entry = new Image(name, file.Length, file.LastWriteTimeUtc.Ticks);
                string id = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{name}\0{entry.Size}\0{entry.Modified}")));
                found.Add(id, entry);
            }
            images = found;
            return Results.Ok(found.Select(pair => new
            {
                id = pair.Key,
                name = pair.Value.Name.Replace(Path.DirectorySeparatorChar, '/'),
                size = pair.Value.Size
            }));
        }
    }

    private IResult Open(string id)
    {
        Image? image;
        lock (gate) images.TryGetValue(id, out image);
        if (image == null) return Results.NotFound();
        try
        {
            var file = new FileInfo(Path.Combine(root.FullName, image.Name));
            // The mount may have changed since the last scan, including intermediate folders.
            for (var dir = file.Directory; dir != null; dir = dir.Parent)
            {
                if (!dir.Exists || dir.Attributes.HasFlag(FileAttributes.ReparsePoint)) return Results.NotFound();
                if (dir.FullName == root.FullName) break;
            }
            if (!file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint)) return Results.NotFound();
            if (file.Length != image.Size || file.LastWriteTimeUtc.Ticks != image.Modified)
                return Results.Text("The disk changed. Rescan the media folder.", statusCode: 409);
            return Results.Stream(file.OpenRead(), "application/octet-stream", enableRangeProcessing: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Results.NotFound();
        }
    }
}
