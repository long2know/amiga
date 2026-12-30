using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Web.Sessions;

namespace Colonization.Web.Tests;

/// <summary>Game stand-in: records what each tick saw and draws a pixel per tick so frames change.</summary>
public sealed class FakeGame : IGameInstance
{
    public Surface Screen { get; } = new();
    public Palette Palette { get; } = new("test", Enumerable.Range(0, 32).Select(i => new Rgb((byte)(i * 8), (byte)(255 - i * 8), (byte)i)).ToArray());
    public bool QuitRequested { get; set; }
    public TextInputRequest? TextInput { get; set; }
    public IReadOnlyList<ContextAction> ContextActions { get; set; } = [];
    public ChoiceList? Choices { get; set; }
    public List<string> Ticks { get; } = [];
    public bool Animate { get; set; } = true;
    private int _n;

    public void Tick(InputState input)
    {
        var parts = new List<string>();
        if (input.Pressed != 0) parts.Add($"press {input.Pressed} {input.Pointer} {input.MouseX},{input.MouseY}");
        if (input.Released != 0) parts.Add($"release {input.Released}");
        while (input.TryReadKey(out int k)) parts.Add($"key {k:x}");
        if (input.Zoom != 0) parts.Add($"zoom {input.Zoom}");
        Ticks.Add(string.Join("; ", parts));
        if (Animate) Screen.Image.Pixels[_n++ % Screen.Image.Pixels.Length] = (byte)(1 + _n % 31);
    }

    public void RenderAudio(Span<short> stereo)
    {
        for (int i = 0; i < stereo.Length; i++) stereo[i] = (short)(Math.Sin(i * 0.05) * 8000);
    }

    public void Dispose() { }
}

public sealed class FakeGameFactory : IGameFactory
{
    public List<FakeGame> Created { get; } = [];
    public List<string?> SaveDirectories { get; } = [];
    public bool Fail { get; set; }
    public void EnsureReady() { }
    public IGameInstance Create(int audioSampleRate, string? saveDirectory = null)
    {
        if (Fail) throw new IOException("no data");
        lock (SaveDirectories) SaveDirectories.Add(saveDirectory);
        var g = new FakeGame();
        lock (Created) Created.Add(g);
        return g;
    }
}
