using Colonization.App;
using Colonization.App.Headless;
using Colonization.App.Hosting;
using Colonization.App.Windowed;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Audio;
using Colonization.Game.Engine.Hosting;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.GameFlow;

HostOptions options;
try
{
    options = HostOptions.Parse(args);
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine(ex.Message);
    Console.Error.WriteLine(HostOptions.Usage);
    return 2;
}
if (options.ShowHelp)
{
    Console.WriteLine(HostOptions.Usage);
    return 0;
}

string? dataPath = GameDataLocator.Locate(options.DataPath);
if (dataPath == null)
{
    Console.Error.WriteLine($"Original game data not found. Pass the path to {GameDataLocator.ArchiveName} (or the extracted " +
                            $"ColonizationAGA folder) as an argument or set {GameDataLocator.EnvironmentVariable}.");
    return 1;
}

GameAssets assets;
try
{
    assets = GameAssets.Open(dataPath);
}
catch (Exception ex) when (ex is IOException or InvalidDataException)
{
    Console.Error.WriteLine($"Cannot open game data '{dataPath}': {ex.Message}");
    return 1;
}

if (options.MakeTestPack != null)
{
    int count = Colonization.Game.Engine.Rendering.TestPackGenerator.Generate(assets, options.MakeTestPack);
    Console.WriteLine($"Test HD pack: {count} entries in {Path.GetFullPath(options.MakeTestPack)}");
    return 0;
}

var mixer = new Mixer
{
    MasterVolume = options.Volume,
    MusicVolume = options.MusicVolume,
    EffectsVolume = options.EffectsVolume,
    Muted = options.Mute,
};
var stack = new SceneStack(new SoundBoardAudio(new SoundBoard(assets, mixer)));
Directory.CreateDirectory(options.SavePath);
using var launcher = GameLauncher.Start(stack, assets, options.SavePath, inlineWork: options.Headless);
if (options.Popup != null)
{
    var dialogs = Dialogs.Load(assets);
    void Report(PopupResult r) =>
        Console.WriteLine($"Popup {options.Popup}: choice {r.Choice}{(r.Help ? ", help" : "")}{(r.Text != null ? $", text \"{r.Text}\"" : "")}");
    var scene = options.PopupType switch
    {
        PopupKind.Text => dialogs.TextInput(stack, options.Popup, "Jamestown", 23, Report),
        PopupKind.Number => dialogs.NumberInput(stack, options.Popup, 100, Report),
        _ => dialogs.Show(stack, options.Popup, Report),
    };
    if (scene == null)
    {
        Console.Error.WriteLine($"No popup section '{options.Popup}' in Game{assets.Language}.txt.");
        return 2;
    }
}
var game = new GameSession(new SceneHost(stack, assets.Palette("Viceroy.pal")), options.HasKeyboard);
Colonization.App.Rendering.EnhancedFrameRenderer? enhanced = null;
if (options.Enhanced)
{
    var pack = Colonization.App.Rendering.EnhancedFrameRenderer.OpenPack(options.HdPackPath, dataPath, Console.Error);
    double hdScale = options.HdScale > 0 ? options.HdScale : pack?.Scale ?? 4;
    enhanced = new Colonization.App.Rendering.EnhancedFrameRenderer(game.Host, assets, pack, hdScale) { MissLog = Console.Error };
}

if (options.Headless)
{
    InputScript? script = null;
    try
    {
        if (options.ScriptPath != null) script = InputScript.Load(options.ScriptPath);
    }
    catch (Exception ex) when (ex is IOException or FormatException)
    {
        Console.Error.WriteLine(ex.Message);
        return 2;
    }
    // Widescreen headless: a fixed --screen-width, or the width for --window-size.
    if (options.ScreenWidth > 0) game.Host.Resize(options.ScreenWidth);
    else if (options.UseWidescreen && options.WindowSize is var (ww, wh))
        game.Host.Resize(Colonization.Game.Engine.Presentation.Viewport.WideGameWidth(ww, wh, options.Aspect));
    var runner = new HeadlessRunner(game, mixer, options.ScreenshotDir, options.AudioOut != null) { Enhanced = enhanced };
    if (script != null) runner.Execute(script);
    else
    {
        runner.Run(options.Frames);
        runner.Screenshot("final");
    }
    if (options.AudioOut != null) runner.SaveAudio(options.AudioOut);
    Console.WriteLine($"Headless run: {runner.TickCount} ticks, {runner.Screenshots.Count} screenshot(s).");
    foreach (var s in runner.Screenshots) Console.WriteLine($"  {s}");
    return 0;
}

new WindowedRunner(game, mixer, options, enhanced).Run();
return 0;
