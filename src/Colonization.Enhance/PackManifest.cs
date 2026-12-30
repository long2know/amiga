using System.Text.Json;
using System.Text.Json.Nodes;

namespace Colonization.Enhance;

/// <summary>One <c>entries</c> value of manifest.json. Unknown properties round-trip through <see cref="Extra"/>
/// (flattened into the entry object).</summary>
public sealed class ManifestEntry
{
    public string? File { get; set; }
    public string? Remap { get; set; }
    public string? Method { get; set; }
    public string? Kind { get; set; }
    public string? Svg { get; set; }
    /// <summary>Hash of everything the output depends on (source pixels, palette, settings); used for incremental builds.</summary>
    public string? InputHash { get; set; }
    public JsonObject? Extra { get; set; }

    private static readonly string[] Known = ["file", "remap", "method", "kind", "svg", "inputHash"];

    public JsonObject ToJson()
    {
        var o = new JsonObject { ["file"] = File, ["remap"] = Remap };
        if (Method != null) o["method"] = Method;
        if (Kind != null) o["kind"] = Kind;
        if (Svg != null) o["svg"] = Svg;
        if (InputHash != null) o["inputHash"] = InputHash;
        if (Extra != null)
            foreach (var (k, v) in Extra)
                if (!Known.Contains(k)) o[k] = v?.DeepClone();
        return o;
    }

    public static ManifestEntry FromJson(JsonObject o)
    {
        var e = new ManifestEntry
        {
            File = (string?)o["file"], Remap = (string?)o["remap"], Method = (string?)o["method"],
            Kind = (string?)o["kind"], Svg = (string?)o["svg"], InputHash = (string?)o["inputHash"],
        };
        foreach (var (k, v) in o)
            if (!Known.Contains(k)) (e.Extra ??= [])[k] = v?.DeepClone();
        return e;
    }
}

/// <summary>
/// manifest.json of an HD pack (contract in docs/ENHANCED.md). Several pipelines (and processes) write the same file:
/// <see cref="Save"/> takes an exclusive lock file, re-reads the manifest on disk and applies only this instance's
/// changes, so entries written by other pipelines survive. Writes are atomic (temp file + rename).
/// </summary>
public sealed class PackManifest
{
    public const int Format = 1;
    public const string Generator = "Colonization.Enhance 1.0";

    private readonly string _dir;
    private readonly Dictionary<string, ManifestEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ManifestEntry?> _changes = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sync = new();

    public int Scale { get; private set; }
    public string? SourceArchive { get; set; }
    public string? SourceSha256 { get; set; }

    public string Path => System.IO.Path.Combine(_dir, "manifest.json");

    private PackManifest(string dir, int scale) { _dir = dir; Scale = scale; }

    /// <summary>Opens (or starts) the manifest in <paramref name="packDir"/>. A different existing scale is an error unless
    /// <paramref name="resetOnScaleChange"/>, in which case existing entries are dropped.</summary>
    public static PackManifest Open(string packDir, int scale, bool resetOnScaleChange = false)
    {
        Directory.CreateDirectory(packDir);
        var m = new PackManifest(packDir, scale);
        var doc = m.ReadDisk();
        if (doc != null)
        {
            int s = (int?)doc["scale"] ?? scale;
            if (s != scale)
            {
                if (!resetOnScaleChange)
                    throw new InvalidOperationException($"{m.Path} was built with scale {s}; use --force to rebuild at scale {scale}.");
                m._resetAll = true;
            }
            else m.Load(doc);
        }
        return m;
    }

    private bool _resetAll;

    private void Load(JsonObject doc)
    {
        _entries.Clear();
        SourceArchive ??= (string?)doc["source"]?["archive"];
        SourceSha256 ??= (string?)doc["source"]?["sha256"];
        if (doc["entries"] is JsonObject es)
            foreach (var (k, v) in es)
                if (v is JsonObject o) _entries[k] = ManifestEntry.FromJson(o);
    }

    private JsonObject? ReadDisk()
    {
        if (!File.Exists(Path)) return null;
        return JsonNode.Parse(File.ReadAllText(Path)) as JsonObject;
    }

    public IReadOnlyDictionary<string, ManifestEntry> Entries { get { lock (_sync) return new Dictionary<string, ManifestEntry>(_entries, StringComparer.OrdinalIgnoreCase); } }

    public ManifestEntry? Get(string key) { lock (_sync) return _entries.GetValueOrDefault(key); }

    public void Set(string key, ManifestEntry entry)
    {
        lock (_sync) { _entries[key] = entry; _changes[key] = entry; }
    }

    public void Remove(string key)
    {
        lock (_sync) { _entries.Remove(key); _changes[key] = null; }
    }

    /// <summary>Merges this instance's changes into the on-disk manifest under an exclusive lock.</summary>
    public void Save()
    {
        lock (_sync)
        {
            using var lk = AcquireLock();
            var doc = _resetAll ? null : ReadDisk();
            var merged = new Dictionary<string, JsonObject>(StringComparer.OrdinalIgnoreCase);
            if (doc?["entries"] is JsonObject es)
                foreach (var (k, v) in es)
                    if (v is JsonObject o) merged[k] = (JsonObject)o.DeepClone();
            foreach (var (k, e) in _changes)
                if (e == null) merged.Remove(k); else merged[k] = e.ToJson();
            _changes.Clear();
            _resetAll = false;

            var entries = new JsonObject();
            foreach (var k in merged.Keys.Order(StringComparer.OrdinalIgnoreCase)) entries[k] = merged[k];
            var root = new JsonObject
            {
                ["format"] = Format,
                ["scale"] = Scale,
                ["generator"] = Generator,
                ["source"] = new JsonObject
                {
                    ["archive"] = SourceArchive ?? (string?)doc?["source"]?["archive"],
                    ["sha256"] = SourceSha256 ?? (string?)doc?["source"]?["sha256"],
                },
                ["entries"] = entries,
            };
            string tmp = Path + $".{Environment.ProcessId}.tmp";
            File.WriteAllText(tmp, root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(tmp, Path, overwrite: true);
            _entries.Clear();
            foreach (var (k, v) in merged) _entries[k] = ManifestEntry.FromJson(v);
        }
    }

    private FileStream AcquireLock()
    {
        string lockPath = System.IO.Path.Combine(_dir, "manifest.lock");
        var deadline = DateTime.UtcNow.AddMinutes(2);
        while (true)
        {
            try { return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException) when (DateTime.UtcNow < deadline) { Thread.Sleep(50); }
        }
    }
}
