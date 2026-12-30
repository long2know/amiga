#:project ../src/Populous.Game/Populous.Game.csproj
using Populous.Game;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: dotnet run tools/PackagePopulous.cs -- populous.adf populous-amiga.zip");
    return 1;
}
var data = GameData.FromAdf(File.ReadAllBytes(args[0]));
data.WritePack(args[1]);
Console.WriteLine($"{args[1]}: {data.Worlds.Length} worlds ({data.Worlds[0]} to {data.Worlds[^1]})");
return 0;
