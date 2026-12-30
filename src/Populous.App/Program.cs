using Colonization.App.Rendering;
using Populous.App;
using Populous.Game;
using Raylib_cs;

const string usage = """
    Usage: Populous.App [populous.adf | pack.zip | extracted-directory] [--enhanced | --filter name]
    Without a path, use POPULOUS_DATA or populous.adf in the working directory.
    F10: toggle enhanced sprites. F11: cycle filters.
    Filters: none, xbrz[:2-6], scalefx, omniscale, crt, smooth. Upscalers also accept +crt.
    """;
string? path = null;
bool enhanced = false;
var filter = FilterSetting.None;
try
{
    for (int i = 0; i < args.Length; i++)
        switch (args[i])
        {
            case "-h" or "--help":
                Console.WriteLine(usage);
                return 0;
            case "--enhanced" when filter.IsNone:
                enhanced = true;
                break;
            case "--filter" when !enhanced && i + 1 < args.Length:
                filter = FilterSetting.Parse(args[++i]);
                break;
            default:
                if (args[i].StartsWith('-') || path != null) throw new ArgumentException($"Unexpected argument: {args[i]}");
                path = args[i];
                break;
        }
}
catch (ArgumentException ex)
{
    Console.Error.WriteLine($"{ex.Message}\n{usage}");
    return 2;
}

path ??= Environment.GetEnvironmentVariable("POPULOUS_DATA") ?? "populous.adf";
GameData data;
try
{
    data = Directory.Exists(path) ? GameData.FromDirectory(path)
        : Path.GetExtension(path).Equals(".adf", StringComparison.OrdinalIgnoreCase)
            ? GameData.FromAdf(File.ReadAllBytes(path)) : GameData.FromZip(path);
}
catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
{
    Console.Error.WriteLine($"{e.Message}\n{usage}");
    return 1;
}

Raylib.SetConfigFlags(ConfigFlags.ResizableWindow);
Raylib.InitWindow(960, 744, "Populous");
Raylib.SetWindowMinSize(640, 496);
Raylib.SetExitKey(KeyboardKey.Null);
Raylib.SetTargetFPS(60);
try
{
    using var sounds = new Sounds(data);
    new Desktop(data, sounds).Run(filter, enhanced);
}
finally
{
    Raylib.CloseWindow();
}
return 0;
