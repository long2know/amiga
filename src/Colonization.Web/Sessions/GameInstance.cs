using Colonization.Formats;
using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Audio;
using Colonization.Game.Engine.Hosting;
using Colonization.Game.Engine.Rendering;
using Colonization.Game.Ui.GameFlow;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colonization.Web.Sessions;

/// <summary>One running game as the web host sees it: a 50 Hz tick on the Game input contract, the indexed
/// screen + palette, mixed audio, quit flag, text-input request and context actions (a thin view of
/// <see cref="SceneHost"/>; an interface so tests can substitute a game without the original data).</summary>
public interface IGameInstance : IDisposable
{
    Surface Screen { get; }
    Palette Palette { get; }
    bool QuitRequested { get; }
    /// <summary>Non-null while the game edits text (open the on-screen keyboard).</summary>
    TextInputRequest? TextInput { get; }
    /// <summary>Actions to offer as on-screen buttons.</summary>
    IReadOnlyList<ContextAction> ContextActions { get; }
    /// <summary>The top scene's choices, offered as large buttons (picked with <see cref="GameKeys.Choice"/>).</summary>
    ChoiceList? Choices => null;
    /// <summary>Runs one tick (the caller has called <see cref="InputState.BeginTick"/> and fed the tick's input).</summary>
    void Tick(InputState input);
    /// <summary>Fills interleaved stereo 16-bit samples at the rate given to the factory.</summary>
    void RenderAudio(Span<short> stereo);
    /// <summary>Records the screen's draw list (Enhanced display mode); false when unsupported.</summary>
    bool RecordDrawList { get => false; set { } }
    /// <summary>The current frame's draw list with its palette (null unless <see cref="RecordDrawList"/>).</summary>
    DrawList? CaptureDrawList() => null;
    /// <summary>Default palette of an asset file (the palette HD pack entries are baked with).</summary>
    Palette? AssetPalette(string assetFile) => null;
    /// <summary>Widescreen: sets the logical screen width (see <see cref="SceneHost.Resize"/>); ignored when unsupported.</summary>
    void Resize(int width) { }
    /// <summary>Widescreen: the centred view beside which the side areas show a generated backdrop (null: none).</summary>
    Rect? Backdrop => null;
}

public interface IGameFactory
{
    /// <summary>Throws with a user-facing message when the game cannot be created (e.g. data missing).</summary>
    void EnsureReady();
    /// <param name="saveDirectory">Persistent save folder (kept); null: a temporary one removed with the game.</param>
    IGameInstance Create(int audioSampleRate, string? saveDirectory = null);
}

/// <summary>
/// Runs the game through the Game scene contract (<see cref="SceneHost"/> + <see cref="SoundBoardAudio"/> on a
/// per-session <see cref="Mixer"/>); <see cref="OriginalDataGameFactory"/> starts the main menu and the game
/// (<see cref="GameLauncher"/>) on it.
/// </summary>
public sealed class SceneGameInstance : IGameInstance
{
    private readonly SceneHost _host;
    private readonly GameAssets _assets;
    private readonly Mixer _mixer;
    private readonly IDisposable? _owned;
    private readonly string? _saveDirectory;

    public SceneGameInstance(GameAssets assets, int sampleRate, Func<GameAssets, IScene> firstScene)
        : this(assets, sampleRate, (a, stack) =>
        {
            stack.Push(firstScene(a));
            return null;
        })
    {
    }

    /// <param name="start">Puts the first scenes on the stack; returns what the instance disposes at the end.</param>
    /// <param name="saveDirectory">A temporary per-session folder deleted when the instance is disposed.</param>
    public SceneGameInstance(GameAssets assets, int sampleRate, Func<GameAssets, SceneStack, IDisposable?> start,
        string? saveDirectory = null)
    {
        _assets = assets;
        _mixer = new Mixer(sampleRate);
        var stack = new SceneStack(new SoundBoardAudio(new SoundBoard(assets, _mixer)));
        _owned = start(assets, stack);
        _saveDirectory = saveDirectory;
        _host = new SceneHost(stack, assets.Palette("Viceroy.pal"));
    }

    public Surface Screen => _host.Screen;
    public Palette Palette => _host.Palette;
    public bool QuitRequested => _host.QuitRequested;
    public TextInputRequest? TextInput => _host.TextInput;
    public IReadOnlyList<ContextAction> ContextActions => _host.ContextActions;
    public ChoiceList? Choices => _host.Choices;
    public void Tick(InputState input) => _host.Tick(input);
    public void RenderAudio(Span<short> stereo) => _mixer.Render(stereo);
    public bool RecordDrawList { get => _host.RecordDrawList; set => _host.RecordDrawList = value; }
    public DrawList? CaptureDrawList() => _host.CaptureDrawList();
    public Palette? AssetPalette(string assetFile) => _assets.Palette(assetFile);
    public void Resize(int width) => _host.Resize(width);
    public Rect? Backdrop => _host.Backdrop;

    public void Dispose()
    {
        _mixer.StopAll();
        _owned?.Dispose();
        foreach (var scene in _host.Stack.Scenes.ToList())
            if (scene is IDisposable d)
                d.Dispose();
        _host.Stack.Clear();
        if (_saveDirectory == null) return;
        try
        {
            if (Directory.Exists(_saveDirectory)) Directory.Delete(_saveDirectory, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Left for the operator; the folder name is unique.
        }
    }
}

/// <summary>
/// Opens the original data once (located like the desktop host: config <c>Colonization:DataPath</c>,
/// <c>$COLONIZATION_DATA</c>, or a search for the .lha) and gives each session its own <see cref="GameAssets"/>
/// cache over the shared, read-only <see cref="GameDataSource"/> (asset caches are not thread-safe).
/// The data is only ever read server-side; nothing of it is served to clients except rendered frames/audio.
/// </summary>
public sealed class OriginalDataGameFactory(WebHostSettings settings, ILogger<OriginalDataGameFactory> log) : IGameFactory
{
    private readonly Lock _lock = new();
    private GameDataSource? _data;

    public string? DataPath { get; private set; }

    public void EnsureReady() => Data();

    private GameDataSource Data()
    {
        lock (_lock)
        {
            if (_data != null) return _data;
            string? path = GameDataLocator.Locate(settings.DataPath);
            if (path == null)
                throw new InvalidOperationException(
                    $"Original game data not found. Set Colonization:DataPath or {GameDataLocator.EnvironmentVariable} to " +
                    $"{GameDataLocator.ArchiveName} (or the extracted ColonizationAGA folder).");
            try
            {
                _data = GameDataSource.Open(path);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException($"Cannot open game data '{path}': {ex.Message}", ex);
            }
            DataPath = Path.GetFullPath(path);
            log.LogInformation("Game data: {Path}", DataPath);
            return _data;
        }
    }

    public IGameInstance Create(int audioSampleRate, string? saveDirectory = null)
    {
        string? temporary = saveDirectory == null ? new SaveStore(settings, NullLogger<SaveStore>.Instance).TemporaryDirectory() : null;
        string saves = saveDirectory ?? temporary!;
        return new SceneGameInstance(new GameAssets(Data()), audioSampleRate,
            (assets, stack) => GameLauncher.Start(stack, assets, saves), temporary);
    }
}
