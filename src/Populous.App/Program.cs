using Populous.App;
using Populous.Game;
using Raylib_cs;

const string usage = "Usage: Populous.App [populous.adf | pack.zip | extracted-directory] (or set POPULOUS_DATA)";
if (args is ["-h" or "--help"] || args.Length > 1)
{
    Console.WriteLine(usage);
    return args.Length > 1 ? 2 : 0;
}

var path = args.FirstOrDefault() ?? Environment.GetEnvironmentVariable("POPULOUS_DATA") ?? "populous.adf";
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
    new Desktop(data, sounds).Run();
}
finally
{
    Raylib.CloseWindow();
}
return 0;
