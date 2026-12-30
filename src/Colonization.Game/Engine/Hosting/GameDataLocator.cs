namespace Colonization.Game.Engine.Hosting;

/// <summary>
/// Finds the original game data for a host: explicit path, <c>$COLONIZATION_DATA</c>, or a search upwards
/// from the executable and the working directory for the .lha archive or an extracted ColonizationAGA folder.
/// (Same rules as Colonization.App's DataLocator, shared here so every host agrees.)
/// </summary>
public static class GameDataLocator
{
    public const string ArchiveName = "Colonization_v1.1_AGA_0452.lha";
    public const string EnvironmentVariable = "COLONIZATION_DATA";
    private const string ExtractedFolder = "ColonizationAGA";

    public static string? Locate(string? explicitPath = null, IEnumerable<string>? searchRoots = null)
    {
        if (!string.IsNullOrEmpty(explicitPath)) return explicitPath;
        string? env = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (!string.IsNullOrEmpty(env)) return env;
        foreach (string start in searchRoots ?? [AppContext.BaseDirectory, Directory.GetCurrentDirectory()])
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
            {
                string lha = Path.Combine(d.FullName, ArchiveName);
                if (File.Exists(lha)) return lha;
                string dir = Path.Combine(d.FullName, ExtractedFolder);
                if (Directory.Exists(Path.Combine(dir, "data", "Exe"))) return dir;
            }
        return null;
    }
}
