using Colonization.Formats;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Rules;

namespace Colonization.Game.Tests.Rules;

/// <summary>Runs only when the original archive is available (it is not redistributable).</summary>
public sealed class RulesDataFactAttribute : FactAttribute
{
    public RulesDataFactAttribute()
    {
        if (RulesData.ArchivePath == null) Skip = "Colonization_v1.1_AGA_0452.lha not found (set COLONIZATION_LHA).";
    }
}

public sealed class RulesDataTheoryAttribute : TheoryAttribute
{
    public RulesDataTheoryAttribute()
    {
        if (RulesData.ArchivePath == null) Skip = "Colonization_v1.1_AGA_0452.lha not found (set COLONIZATION_LHA).";
    }
}

public static class RulesData
{
    public static readonly string? ArchivePath = Locate();
    private static readonly Lazy<GameDataSource> Source = new(() => GameDataSource.Open(ArchivePath!));

    public static GameAssets Assets(string language) => new(Source.Value) { Language = language };

    private static string? Locate()
    {
        var env = Environment.GetEnvironmentVariable("COLONIZATION_LHA");
        if (env != null && File.Exists(env)) return env;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "Colonization_v1.1_AGA_0452.lha");
            if (File.Exists(f)) return f;
        }
        return null;
    }
}

public class RulesTests
{
    [RulesDataTheory]
    [InlineData("ENG")]
    [InlineData("FRE")]
    [InlineData("GER")]
    public void Names_tables_parse_with_language_independent_numbers(string language)
    {
        var rules = GameRules.Load(RulesData.Assets(language));

        Assert.Equal(GameRules.UnitCount, rules.Units.Count);
        Assert.Equal(GameRules.BuildingCount, rules.Buildings.Count);
        Assert.Equal(GameRules.JobCount, rules.Jobs.Count);
        Assert.Equal(GameRules.CargoCount, rules.Cargo.Count);
        Assert.Equal(16, rules.Cargo.Count(c => c.Market != null));
        Assert.Equal(GameRules.FatherCount, rules.Fathers.Count);
        Assert.Equal(TerrainIds.Count, rules.Terrain.Count);
        Assert.Equal(GameRules.TribeCount, rules.Tribes.Count);
        Assert.Equal(18, rules.ExtraTribeNames.Count);
        Assert.All(rules.Units, u => Assert.False(string.IsNullOrWhiteSpace(u.Name)));
        Assert.All(rules.Buildings, b => Assert.False(string.IsNullOrWhiteSpace(b.Name)));

        // Artillery: attack 7, defence 5, hammers 6*32, tools 40.
        var art = rules.Units[11];
        Assert.Equal(7, art.Attack);
        Assert.Equal(5, art.Defense);
        Assert.Equal(192, art.HammerCost);
        Assert.Equal(40, art.ToolsCost);
        Assert.Equal(UnitFlags.Attacker | UnitFlags.Defender, art.Flags);
        // Caravel: 4 moves, 2 holds, cannot board, flags 10100010.
        var caravel = rules.Units[13];
        Assert.Equal(12, caravel.MovesThirds);
        Assert.Equal(2, caravel.Holds);
        Assert.False(caravel.CanBoard);
        Assert.Equal((UnitFlags)0xA2, caravel.Flags);
        // Man-O-War pursuit/evade; Colonists hammers clamp (1*32 → 40).
        Assert.Equal((32, 64), ((int)rules.Units[18].Pursuit, (int)rules.Units[18].Evade));
        Assert.Equal(40, rules.Units[0].HammerCost);

        // Fortress: 320 hammers, 200 tools, pop 8; chain Stockade → Fort → Fortress.
        var fortress = rules.Buildings[2];
        Assert.Equal(320, fortress.Hammers);
        Assert.Equal(200, fortress.Tools);
        Assert.Equal(8, fortress.MinPopulation);
        Assert.Equal((1, -1, 0), ((int)fortress.Previous, (int)fortress.Next, (int)fortress.Group));
        Assert.Equal((11, 31, 3), ((int)rules.Buildings[30].Previous, (int)rules.Buildings[30].Next, (int)rules.Buildings[30].Group));

        // Food market: spread 7; Silver initial bid 20..20.
        Assert.Equal(7, rules.Cargo[0].Market!.Spread);
        Assert.Equal((20, 20), ((int)rules.Cargo[7].Market!.InitialBidMin, (int)rules.Cargo[7].Market!.InitialBidMax));
        // NamesFRE.txt ships different numbers for Furs drift, Muskets and Wagon Train hammers.
        bool fre = language == "FRE";
        Assert.Equal(fre ? 13 : -13, rules.Cargo[4].Market!.Drift);
        Assert.Equal(fre ? 14 : 20, rules.Cargo[15].Market!.MaxBid);
        Assert.Equal(fre ? 64 : 40, rules.Units[12].HammerCost);

        // Terrain: Mountains move 3 / defence 6 / ore 4 / silver 1; computed best cash yield.
        var mountains = rules.Terrain[TerrainIds.Mountains];
        Assert.Equal(3, mountains.MoveCost);
        Assert.Equal(6, mountains.DefenseBonus);
        Assert.Equal(4, mountains.Yield(TerrainYield.Ore));
        Assert.Equal(1, mountains.Yield(TerrainYield.Silver));
        Assert.Equal(24, mountains.BestCashYield); // ore 6*4 > silver 20*1
        Assert.Equal(rules.Terrain[8].Yields, rules.Terrain[16].Yields);
        Assert.Equal(3, rules.Terrain[TerrainIds.Ocean].Yield(TerrainYield.Fish));

        Assert.Equal(1100, rules.Jobs[0].EuropePrice);
        Assert.Equal(4, rules.Jobs[18].SkillLevel);
        Assert.False(rules.Jobs[1].TrainableInEurope);

        Assert.Equal([12, 9, 14, 13], rules.Nations.Select(n => (int)n.ColorIndex));
        Assert.Equal(new LeaderTraits(1, -1, 0), rules.Nations[0].Leader);
        Assert.Equal([(34, 20), (39, 10), (47, 61), (50, 33)], rules.Scenario.NationStarts.Select(p => ((int)p.X, (int)p.Y)));
        Assert.Equal([3, 2, 1, 1, 1, 0, 0, 0], rules.Tribes.Select(t => t.Level));
        Assert.Equal(149, rules.Tribes[1].ColorIndex);
        Assert.Equal([2, 8, 6], rules.Fathers[0].Weights.Select(w => (int)w));
        Assert.Equal(4, rules.Fathers[24].Type);
        Assert.Equal(13, rules.Orders.Count);
        Assert.Equal(['-', 'S', 'T', 'G', 'L', 'F', 'F', 'B', 'P', 'R', '-', '-', '-'], rules.Orders.Select(o => o.Key));
        Assert.Equal(new UiColors(64, 144, 8, 128, 47, 116, 149, 134, 128, 138), rules.Colors);
        Assert.Equal(5, rules.Levels.Count);
        Assert.Equal(6, rules.FoundingTypes.Count);
        Assert.All(rules.Nations, n => Assert.False(string.IsNullOrWhiteSpace(n.IndependentName)));
    }

    [RulesDataFact]
    public void English_names_match()
    {
        var rules = GameRules.Load(RulesData.Assets("ENG"));
        Assert.Equal("Artillery", rules.Units[11].Name);
        Assert.Equal("Fortress", rules.Buildings[2].Name);
        Assert.Equal("Sea Lane", rules.Terrain[TerrainIds.SeaLane].Name);
        Assert.Equal("Expert Farmers", rules.Jobs[0].ExpertName);
        Assert.Equal("Walter Raleigh", rules.Nations[0].LeaderName);
        Assert.Equal("United States of America", rules.Nations[0].IndependentName);
        Assert.Equal("New Netherlands", rules.Nations[3].ColonyName);
        Assert.Equal("Bartolme de las Casas", rules.Fathers[24].Name);
        Assert.Equal("Jewelled Relics", rules.Tribes[0].Treasure);
        Assert.Equal("Zapotec", rules.ExtraTribeNames[^1].Name);
        Assert.Equal("Spring", rules.Seasons[0]);
        Assert.Equal("AMER2", rules.Scenario.Name);
    }

    [RulesDataTheory]
    [InlineData("ENG", "Moves:", "RECRUIT")]
    [InlineData("FRE", null, null)]
    [InlineData("GER", null, null)]
    public void Labels_parse(string language, string? info0, string? euro0)
    {
        var labels = GameLabels.Load(RulesData.Assets(language));
        Assert.Equal(4, labels.Info.Count);
        Assert.Equal(0xdd, labels.Misc.Count);
        Assert.Equal(3, labels.EuropeLabel.Count);
        Assert.Equal(12, labels.PediaMiscellaneous.Count);
        Assert.All(labels.EuropeLabel, s => Assert.NotEqual("", s));
        if (info0 != null) Assert.Equal(info0, labels.Info[0]);
        if (euro0 != null) Assert.Equal(euro0, labels.EuropeLabel[0]);
    }

    [RulesDataFact]
    public void Colony_names_and_tribe_sites_parse()
    {
        var assets = RulesData.Assets("ENG");
        var colonies = ColonyNames.Load(assets);
        Assert.Equal(4, colonies.Names.Count);
        Assert.Equal("Jamestown", colonies.Names[0][0]);
        Assert.Equal(1607, colonies.Years[0][0]);
        Assert.Equal("Quebec", colonies.Names[1][0]);
        short used = 0;
        Assert.Equal("Jamestown", colonies.Next(0, ref used));
        Assert.Equal("Plymouth", colonies.Next(0, ref used));
        Assert.Equal(2, used);
        short exhausted = (short)colonies.Names[0].Count;
        Assert.Equal("Jamestown", colonies.Next(0, ref exhausted));
        Assert.Equal(colonies.Names[0].Count, exhausted);

        var sites = TribeSites.Load(assets);
        Assert.Equal(8, sites.Sites.Count);
        Assert.Equal((36, 52), sites.Sites[0][0]);
        Assert.Equal(5, sites.Sites[0].Count);
        Assert.Equal(16, sites.Sites[7].Count);
    }
}

public class GameRandomTests
{
    [Fact]
    public void Rand_follows_the_original_lcg()
    {
        var rng = new GameRandom();
        int expectedSeed = 0;
        for (int i = 0; i < 1000; i++)
        {
            int r = (expectedSeed * 3677 + 3680) & 0x7FFF;
            expectedSeed = (r - 1) & 0xFFFF;
            Assert.Equal(r, rng.Rand());
            Assert.Equal(expectedSeed, rng.Seed);
        }
        Assert.Equal(3680, new GameRandom().Rand());
    }

    [Fact]
    public void Srand_stores_n_minus_one_so_seed_n_gives_the_same_stream()
    {
        var a = new GameRandom();
        a.Srand(0);
        Assert.Equal(0xFFFF, a.Seed);
        // srand(1) leaves the seed at 0, i.e. the power-on state.
        var b = new GameRandom();
        b.Srand(1);
        Assert.Equal(new GameRandom().Rand(), b.Rand());
        var c = new GameRandom();
        c.SeedFrom(0x18001);
        Assert.Equal(0, c.Seed);
    }

    [Fact]
    public void Next_maps_rand_to_range_like_FUN_00040406()
    {
        // rand() == 0x7FFF gives hi + 1: find a seed producing it.
        var rng = new GameRandom();
        ushort seed = 0;
        for (int s = 0; s < 0x10000; s++)
        {
            if (((s * 3677 + 3680) & 0x7FFF) == 0x7FFF) { seed = (ushort)s; break; }
        }
        rng.Seed = seed;
        Assert.Equal(7, rng.Next(1, 6));

        var g = new GameRandom(1234);
        for (int i = 0; i < 2000; i++)
        {
            var copy = g.Clone();
            int r = copy.Rand();
            int v = g.Next(-1, 1);
            Assert.Equal(-1 + r * 3 / 0x7FFF, v);
            Assert.InRange(v, -1, 2);
        }
    }
}
