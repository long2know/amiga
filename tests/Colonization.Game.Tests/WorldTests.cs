using Colonization.Formats.Data;
using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Rules;
using Colonization.Game.World;

namespace Colonization.Game.Tests.World;

public class WorldTests
{
    private static WorldMap Ocean(int w = 12, int h = 12)
    {
        var m = new WorldMap(w, h);
        Array.Fill(m.Terrain, (byte)TerrainCodes.Ocean);
        return m;
    }

    [Fact]
    public void Labeler_numbers_land_and_water_areas()
    {
        var m = Ocean();
        m.SetRaw(2, 2, TerrainCodes.Grassland);
        m.SetRaw(3, 2, TerrainCodes.Grassland);
        m.SetRaw(8, 8, TerrainCodes.Plains);
        var counts = new short[16];
        int overflow = AreaLabeler.Label(m, counts);
        Assert.Equal(0, overflow);
        Assert.Equal(m.Area(2, 2), m.Area(3, 2));
        Assert.NotEqual(m.Area(2, 2), m.Area(8, 8));
        Assert.Equal(2, counts[m.Area(2, 2)]);
        Assert.Equal(1, counts[m.Area(8, 8)]);
        Assert.Equal(1, m.Area(5, 5));
    }

    [Fact]
    public void Resource_hash_gives_two_cells_per_4x4_block()
    {
        var m = new WorldMap(18, 18) { Seed = 1234 };
        Array.Fill(m.Terrain, (byte)TerrainCodes.Grassland);
        int found = 0;
        for (int y = 4; y < 8; y++)
            for (int x = 4; x < 8; x++)
                if (m.ResourceAt(x, y) != MapResource.None) found++;
        Assert.Equal(2, found);
        m.Seed = 0;
        Assert.Equal(MapResource.None, m.ResourceAt(5, 5));
    }

    [Fact]
    public void Touches_water_picks_smallest_area()
    {
        var m = new WorldMap(8, 8);
        Array.Fill(m.Terrain, (byte)TerrainCodes.Plains);
        m.SetRaw(3, 2, TerrainCodes.Ocean);
        m.Areas[m.Index(3, 2)] = 3;
        m.SetRaw(4, 4, TerrainCodes.Ocean);
        m.Areas[m.Index(4, 4)] = 2;
        Assert.True(TileQueries.TouchesWater(m, 3, 3, out int wx, out int wy));
        Assert.Equal((4, 4), (wx, wy));
        Assert.False(TileQueries.TouchesWater(m, 1, 6, out _, out _));
        Assert.True(TileQueries.IsCoastal(m, 3, 3));
    }

    [Fact]
    public void Radius_shapes_match_original()
    {
        Assert.True(MapRenderer.WithinRadius(1, 0, 1));
        Assert.False(MapRenderer.WithinRadius(1, 1, 1));
        Assert.True(MapRenderer.WithinRadius(1, 1, 2));
        Assert.False(MapRenderer.WithinRadius(2, 0, 2));
        Assert.True(MapRenderer.WithinRadius(2, 0, 3));
        Assert.False(MapRenderer.WithinRadius(2, 1, 3));
        Assert.True(MapRenderer.WithinRadius(2, 1, 4));
        Assert.False(MapRenderer.WithinRadius(2, 2, 4));
    }

    [Fact]
    public void Route_distance_rejects_far_points()
    {
        int calls = 0;
        int Path(int x, int y, int tx, int ty, bool sea) { calls++; return 3; }
        Assert.Equal(0, RouteMaps.Distance(3, 3, 3, 3, false, Path));
        Assert.Equal(-1, RouteMaps.Distance(3, 3, 11, 3, false, Path));
        Assert.Equal(3, RouteMaps.Distance(3, 3, 7, 3, true, Path));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void Generator_is_deterministic_and_sane()
    {
        var a = WorldGenerator.Generate(WorldOptions.Default, new GameRandom(77), 0);
        var b = WorldGenerator.Generate(WorldOptions.Default, new GameRandom(77), 0);
        Assert.Equal(a.Map.Terrain, b.Map.Terrain);
        Assert.Equal(a.Map.Flags, b.Map.Flags);
        Assert.Equal(a.Map.Areas, b.Map.Areas);
        int land = 0;
        for (int y = 1; y < a.Map.Height - 1; y++)
            for (int x = 1; x < a.Map.Width - 1; x++)
                if (!a.Map.IsWater(x, y)) land++;
        Assert.InRange(land, 300, 2500);
        for (int y = 1; y < a.Map.Height - 1; y++)
            Assert.Equal(TerrainCodes.SeaLane, a.Map.Raw(a.Map.Width - 1, y) & TerrainCodes.TypeMask);
        for (int x = 0; x < a.Map.Width; x++) Assert.Equal(TerrainCodes.Arctic, a.Map.Raw(x, 0));
        foreach (var (x, y) in a.Starts)
        {
            Assert.True(a.Map.InBounds(x, y));
            Assert.True(a.Map.IsWater(x, y));
        }
        var c = WorldGenerator.Generate(WorldOptions.Default, new GameRandom(78), 0);
        Assert.NotEqual(a.Map.Terrain, c.Map.Terrain);
    }

    [RulesDataFact]
    public void America_map_loads_and_finishes()
    {
        var assets = RulesData.Assets("ENG");
        var world = AmericaMap.Create(assets, new GameRandom(5), 0);
        var m = world.Map;
        Assert.Equal(MapState.StandardWidth, m.Width);
        Assert.Equal(MapState.StandardHeight, m.Height);
        Assert.True(m.Seed != 0);
        int land = 0;
        for (int y = 1; y < m.Height - 1; y++)
            for (int x = 1; x < m.Width - 1; x++)
                if (!m.IsWater(x, y)) land++;
        Assert.InRange(land, 800, 2500);
        foreach (var (x, y) in world.Starts) Assert.True(m.IsWater(x, y));
        Assert.Contains(world.AreaCounts, c => c > 500);
    }

    [RulesDataFact]
    public void America_setup_applies_routes_and_state()
    {
        var assets = RulesData.Assets("ENG");
        var g = new GameState();
        AmericaMap.Setup(assets, new GameRandom(9), g);
        Assert.Contains(g.Map.SeaRoutes, b => b != 0);
        Assert.Contains(g.Map.LandRoutes, b => b != 0);
        Assert.NotEqual(0, g.Tail.Word7706A);
        Assert.True(g.Nations[0].EntryX > 0);
    }

    [RulesDataFact]
    public void Movement_cost_uses_rules_and_roads()
    {
        var rules = GameRules.Load(RulesData.Assets("ENG"));
        var m = new WorldMap(8, 8);
        Array.Fill(m.Terrain, (byte)(TerrainCodes.Grassland | TerrainCodes.Forested));
        Assert.Equal(rules.Terrain[TerrainCodes.Grassland | TerrainCodes.Forested].MoveCost * 3,
            TileQueries.MoveCost(m, rules, 2, 2, 3, 2));
        m.SetFlags(2, 2, TerrainCodes.FlagRoad);
        m.SetFlags(3, 2, TerrainCodes.FlagRoad);
        Assert.Equal(1, TileQueries.MoveCost(m, rules, 2, 2, 3, 2));
    }

    [RulesDataFact]
    public void Renderer_draws_america_view()
    {
        var assets = RulesData.Assets("ENG");
        var world = AmericaMap.Create(assets, new GameRandom(5), 0);
        var renderer = new MapRenderer(assets) { CentreX = 40, CentreY = 30 };
        var s = new Surface();
        s.Clear(IndexedImage.Transparent);
        var vp = renderer.Draw(s, world.Map, -1, 0, 8);
        Assert.Equal(15, vp.Width);
        int drawn = s.Image.Pixels.Count(p => p != IndexedImage.Transparent);
        Assert.True(drawn > 240 * 192 * 9 / 10);
        Minimap.DrawAll(s, world.Map, 40, 30, -1);
        Dump(assets, s, "world_america.png");

        var hidden = new Surface();
        renderer.Draw(hidden, world.Map, 0, 0, 8);
        Dump(assets, hidden, "world_america_fog.png");

        var gen = WorldGenerator.Generate(WorldOptions.Default, new GameRandom(1492), 0);
        var gs = new Surface();
        renderer.CentreX = gen.Starts[0].X - 6;
        renderer.CentreY = gen.Starts[0].Y;
        renderer.Draw(gs, gen.Map, -1, 0, 8);
        Minimap.DrawAll(gs, gen.Map, renderer.CentreX, renderer.CentreY, -1);
        Dump(assets, gs, "world_generated.png");

        foreach (int zoom in new[] { 1, 2, 3 })
        {
            var zs = new Surface();
            renderer.Zoom = zoom;
            renderer.Draw(zs, world.Map, -1, 0, 8);
            Dump(assets, zs, $"world_america_zoom{zoom}.png");
        }
        renderer.Zoom = 0;
        var rs = new Surface();
        renderer.CentreX = 27; renderer.CentreY = 20;
        renderer.DrawRadius(rs, world.Map, -1, 2, 0, 8);
        Dump(assets, rs, "world_radius.png");
    }

    /// <summary>Writes PNGs for visual inspection when WORLD_PNG_DIR is set.</summary>
    private static void Dump(GameAssets assets, Surface s, string name)
    {
        var dir = Environment.GetEnvironmentVariable("WORLD_PNG_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        PngWriter.WriteIndexed(Path.Combine(dir, name), s.Image, assets.Palette("Terrain.ss").ResolveRuntimeSlots().Colors);
    }

    /// <summary>Full-map overview PNG (every tile at 16 px) when WORLD_PNG_DIR is set.</summary>
    [RulesDataFact]
    public void Full_map_overview()
    {
        var dir = Environment.GetEnvironmentVariable("WORLD_PNG_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        var assets = RulesData.Assets("ENG");
        foreach (var (name, map) in new[]
                 {
                     ("america", AmericaMap.Create(assets, new GameRandom(5), 0).Map),
                     ("random", WorldGenerator.Generate(WorldOptions.Default, new GameRandom(1492), 0).Map),
                 })
        {
            var r = new MapRenderer(assets) { WindowTilesX = map.Width, WindowTilesY = map.Height, CentreX = map.Width / 2, CentreY = map.Height / 2 };
            var s = new Surface(map.Width * 16, map.Height * 16);
            r.Draw(s, map, -1);
            Dump(assets, s, $"world_full_{name}.png");
        }
    }
}
