using Colonization.Game.Engine;
using Colonization.Game.Engine.Rendering;

namespace Colonization.App.Rendering;

/// <summary>
/// Enhanced (HD) display mode of the desktop host (docs/ENHANCED.md B): records the screen's draw list every tick
/// and renders it with the reference <see cref="HdRenderer"/> (HD pack entries, upscaled fallbacks, HD text) into
/// an RGBA buffer of round(W·Scale)×round(H·Scale) for the screen's logical size W×H at any fractional scale (the
/// windowed host uses the viewport's device-pixel size). Renders only when the frame changed. Raylib-free (also used headless).
/// </summary>
public sealed class EnhancedFrameRenderer
{
    private readonly SceneHost _host;
    private readonly GameAssets _assets;
    private HdRenderer _renderer;
    private uint[] _rgba = [];
    private ulong _lastHash;
    private bool _valid;

    public EnhancedFrameRenderer(SceneHost host, GameAssets assets, HdPack? pack, double scale)
    {
        _host = host;
        _assets = assets;
        Pack = pack;
        host.RecordDrawList = true;
        _renderer = new HdRenderer(pack, Baked, scale);
    }

    public HdPack? Pack { get; }
    public double Scale => _renderer.Scale;
    /// <summary>Size of <see cref="Pixels"/> (the last rendered frame).</summary>
    public int Width { get; private set; }
    public int Height { get; private set; }
    /// <summary>Last rendered frame: packed R | G≪8 | B≪16 | A≪24.</summary>
    public uint[] Pixels => _rgba;
    public double LastRenderMs { get; private set; }
    public int PackHits => _renderer.PackHits;
    public int Fallbacks => _renderer.Fallbacks;
    /// <summary>Draw list and pack coverage of the last rendered frame.</summary>
    public DrawList? LastList { get; private set; }
    public PackCoverage? LastCoverage { get; private set; }
    /// <summary>When set, each tagged asset missing from the pack is reported once.</summary>
    public TextWriter? MissLog { get; set; }
    private readonly HashSet<string> _reported = [];

    private Formats.Graphics.Palette? Baked(string file)
    {
        try { return _assets.Palette(file); } catch (Exception e) when (e is IOException or InvalidDataException or KeyNotFoundException) { return null; }
    }

    /// <summary>Changes the output scale (e.g. the window was resized); the next <see cref="Update"/> re-renders.</summary>
    public void SetScale(double scale)
    {
        if (Math.Abs(scale - Scale) < 1e-9) return;
        _renderer = new HdRenderer(Pack, Baked, scale);
        _valid = false;
    }

    /// <summary>Renders the current frame if it changed since the last call; true when <see cref="Pixels"/> changed.</summary>
    public bool Update()
    {
        ulong hash = FrameHash(_host.Screen, _host.Palette);
        if (_valid && hash == _lastHash) return false;
        var list = _host.CaptureDrawList();
        if (list == null) return false;
        var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        var (w, h) = _renderer.OutputSize(list);
        if (_rgba.Length != w * h) _rgba = new uint[w * h];
        _renderer.Render(list, _rgba);
        Width = w;
        Height = h;
        LastList = list;
        LastCoverage = new PackCoverage().Add(list, Pack);
        if (MissLog != null && Pack != null)
            foreach (var e in LastCoverage.Entries)
                if (e.Kind == CoverageKind.Miss && _reported.Add(e.Key)) MissLog.WriteLine($"Enhanced: pack miss {e.Key} ({e.Reason})");
        LastRenderMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        _lastHash = hash;
        _valid = true;
        return true;
    }

    /// <summary>The pack for game data at <paramref name="dataPath"/>: <paramref name="explicitDir"/> ("off" = none), else
    /// <see cref="HdPack.Locate"/>. Problems are reported and give null (fallback rendering).</summary>
    public static HdPack? OpenPack(string? explicitDir, string? dataPath, TextWriter log)
    {
        if (string.Equals(explicitDir, "off", StringComparison.OrdinalIgnoreCase)) return null;
        string? dir = explicitDir ?? HdPack.Locate(dataPath);
        if (dir == null)
        {
            log.WriteLine("Enhanced: no HD pack found; original assets are upscaled.");
            return null;
        }
        try
        {
            var pack = HdPack.Load(dir);
            log.WriteLine($"Enhanced: HD pack {dir} ({pack.Entries.Count} entries, {pack.Scale}×).");
            return pack;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            log.WriteLine($"Enhanced: cannot load HD pack {dir} ({e.Message}); original assets are upscaled.");
            return null;
        }
    }

    private static ulong FrameHash(Surface s, Formats.Graphics.Palette p)
    {
        ulong h = 14695981039346656037;
        foreach (byte b in s.Image.Pixels) h = (h ^ b) * 1099511628211;
        for (int i = 0; i < Formats.Graphics.Palette.Size; i++)
        {
            var c = p[i];
            h = (h ^ c.R) * 1099511628211;
            h = (h ^ c.G) * 1099511628211;
            h = (h ^ c.B) * 1099511628211;
        }
        return h;
    }
}
