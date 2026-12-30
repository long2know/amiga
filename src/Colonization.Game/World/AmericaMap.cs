using Colonization.Formats.Data;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.State;

namespace Colonization.Game.World;

/// <summary>The pre-made "America" scenario map: Amer2.mp (FUN_0003c4b6) plus the America.mov route cache.</summary>
public static class AmericaMap
{
    public const string MapAsset = "Amer2.mp";
    public const string RoutesAsset = "America.mov";

    /// <summary>FUN_0003c4b6: copies the file's three layers into layers 0..2 of a fresh map.</summary>
    public static WorldMap Load(MapFile file)
    {
        if (file.HeaderValue3 > 4) throw new InvalidDataException($"Unsupported map version {file.HeaderValue3}.");
        var map = new WorldMap(file.Width, file.Height);
        byte[][] dst = [map.Terrain, map.Flags, map.Areas];
        for (int i = 0; i < Math.Min(3, file.Layers.Count); i++) file.Layers[i].CopyTo(dst[i], 0);
        return map;
    }

    public static WorldMap Load(GameAssets assets) => Load(MapFile.Parse(assets.Bytes(MapAsset)));

    /// <summary>Loads Amer2.mp and runs the generator's shared tail (seed, border, labels, Pacific, entry rows).</summary>
    public static GeneratedWorld Create(GameAssets assets, GameRandom rng, int humanNation) =>
        WorldGenerator.FinishAmerica(Load(assets), rng, humanNation);

    /// <summary>FUN_00027c98: America.mov → land routes (0x80DA2), sea routes (0x80EB0) and the 32 bytes at 0x80752.</summary>
    public static void ApplyRoutes(AmericaMov mov, MapState map, TailState tail)
    {
        map.LandRoutes = (byte[])mov.Record1.Clone();
        map.SeaRoutes = (byte[])mov.Record2.Clone();
        RouteMaps.StoreBytes80752(mov.Record3, tail);
    }

    /// <summary>The complete America new-game world setup applied to a game state.</summary>
    public static GeneratedWorld Setup(GameAssets assets, GameRandom rng, GameState g)
    {
        var world = Create(assets, rng, g.Header.HumanNation);
        world.Apply(g);
        ApplyRoutes(AmericaMov.Parse(assets.Bytes(RoutesAsset)), g.Map, g.Tail);
        return world;
    }
}
