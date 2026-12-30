using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Colonization.Web.Sessions;

public sealed record SaveFileInfo(string Name, long Size, DateTimeOffset Modified);

/// <summary>
/// Server-side save folders (the game's COLONIZATIONSAVES:). A browser that presents a client id (a random secret
/// kept in its localStorage) gets a persistent folder, so its saved games and the per-turn autosave outlive the
/// session and server restarts; the folder name is a hash of the id, so it can be neither guessed nor reversed.
/// Clients without an id get a temporary folder removed with the session. Only the game's own file names
/// (ColonyNN.sav, HallFame.dat) are accepted over HTTP.
/// </summary>
public sealed partial class SaveStore
{
    private readonly ILogger _log;
    private readonly TimeProvider _time;

    public SaveStore(WebHostSettings settings, ILogger<SaveStore> log, TimeProvider? time = null)
    {
        Root = Path.GetFullPath(settings.SaveDirectory ?? Path.Combine(AppContext.BaseDirectory, "saves"));
        MaxFileBytes = settings.MaxSaveFileBytes;
        Retention = settings.SaveRetention;
        _log = log;
        _time = time ?? TimeProvider.System;
    }

    public string Root { get; }
    public int MaxFileBytes { get; }
    public TimeSpan Retention { get; }
    private string ClientsRoot => Path.Combine(Root, "clients");
    private string TemporaryRoot => Path.Combine(Root, "sessions");

    [GeneratedRegex("^[A-Za-z0-9_-]{16,64}$")]
    private static partial Regex ClientIdPattern();

    [GeneratedRegex(@"^(?:colony(\d\d)\.sav|(hallfame\.dat))$", RegexOptions.IgnoreCase)]
    private static partial Regex FileNamePattern();

    public static bool IsValidClientId(string? id) => id != null && ClientIdPattern().IsMatch(id);

    /// <summary>The game's spelling of a save file name ("Colony03.sav", "HallFame.dat"), or null if not one.</summary>
    public static string? CanonicalFileName(string? name)
    {
        if (name == null) return null;
        var m = FileNamePattern().Match(name);
        return !m.Success ? null : m.Groups[1].Success ? $"Colony{m.Groups[1].Value}.sav" : "HallFame.dat";
    }

    /// <summary>The persistent folder of a client (created).</summary>
    public string ClientDirectory(string clientId)
    {
        if (!IsValidClientId(clientId)) throw new ArgumentException("Invalid client id.", nameof(clientId));
        string hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(clientId)))[..32];
        string dir = Path.Combine(ClientsRoot, hash);
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>A folder for a session without a client id; the caller deletes it when the session ends.</summary>
    public string TemporaryDirectory()
    {
        string dir = Path.Combine(TemporaryRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    public IReadOnlyList<SaveFileInfo> List(string clientId) =>
        new DirectoryInfo(ClientDirectory(clientId)).EnumerateFiles()
            .Where(f => CanonicalFileName(f.Name) == f.Name)
            .OrderBy(f => f.Name, StringComparer.Ordinal)
            .Select(f => new SaveFileInfo(f.Name, f.Length, f.LastWriteTimeUtc))
            .ToList();

    /// <summary>Null when the name is not a save file or the file does not exist.</summary>
    public byte[]? Read(string clientId, string name)
    {
        string? file = CanonicalFileName(name);
        if (file == null) return null;
        string path = Path.Combine(ClientDirectory(clientId), file);
        try { return File.ReadAllBytes(path); }
        catch (FileNotFoundException) { return null; }
    }

    /// <summary>Stores a file atomically (the game may read the folder at the same time).</summary>
    public string Write(string clientId, string name, ReadOnlySpan<byte> data)
    {
        string file = CanonicalFileName(name) ?? throw new ArgumentException("Not a save file name.", nameof(name));
        if (data.Length > MaxFileBytes) throw new ArgumentException("File too large.", nameof(data));
        string dir = ClientDirectory(clientId);
        string temp = Path.Combine(dir, $".upload-{Guid.NewGuid():N}");
        File.WriteAllBytes(temp, data.ToArray());
        File.Move(temp, Path.Combine(dir, file), overwrite: true);
        return file;
    }

    public bool Delete(string clientId, string name)
    {
        string? file = CanonicalFileName(name);
        if (file == null) return false;
        string path = Path.Combine(ClientDirectory(clientId), file);
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    /// <summary>Removes client folders untouched for <see cref="Retention"/> and session folders left by a crash.</summary>
    public int Prune(IEnumerable<string> activeDirectories)
    {
        var active = new HashSet<string>(activeDirectories.Select(Path.GetFullPath), StringComparer.Ordinal);
        var now = _time.GetUtcNow().UtcDateTime;
        int removed = 0;
        foreach (var (root, keep) in new[] { (ClientsRoot, Retention), (TemporaryRoot, TimeSpan.FromDays(1)) })
        {
            if (!Directory.Exists(root)) continue;
            foreach (var dir in new DirectoryInfo(root).EnumerateDirectories())
            {
                if (active.Contains(dir.FullName)) continue;
                var last = dir.EnumerateFiles().Select(f => f.LastWriteTimeUtc).DefaultIfEmpty(dir.LastWriteTimeUtc).Max();
                if (now - last <= keep) continue;
                try
                {
                    dir.Delete(recursive: true);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log.LogWarning(ex, "Cannot prune save folder {Dir}", dir.FullName);
                }
            }
        }
        return removed;
    }
}
