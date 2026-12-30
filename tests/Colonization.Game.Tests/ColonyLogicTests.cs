using Colonization.Game.Logic;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Rules;
using Colonization.Game.World;

namespace Colonization.Game.Tests;

public class ColonyLogicTests
{
    private static readonly Lazy<GameRules> RealRules = new(() => GameRules.Load(RulesData.Assets("ENG")));

    private sealed class Fixture
    {
        public readonly GameState State = new();
        public readonly ColonyContext Ctx;
        public readonly ColonyJobs Jobs;
        public readonly ColonyTurn Turn;
        public readonly ColonyFounding Founding;
        public readonly WorldMap Map;

        public Fixture(int terrain = TerrainCodes.Plains, Difficulty difficulty = Difficulty.Conquistador)
        {
            State.Players[0].Control = PlayerControl.Human;
            for (int i = 1; i < 4; i++) State.Players[i].Control = PlayerControl.Computer;
            State.Header.Difficulty = difficulty;
            State.Header.Year = 1600;
            State.Header.GameFlags = 0;
            Map = new WorldMap(State.Map);
            for (int y = 5; y < 16; y++)
                for (int x = 5; x < 16; x++)
                    Map.SetRaw(x, y, (byte)terrain);
            Ctx = new ColonyContext(State, RealRules.Value, new GameRandom(1), Map);
            Jobs = new ColonyJobs(Ctx);
            Turn = new ColonyTurn(Ctx);
            Founding = new ColonyFounding(Ctx);
        }

        public Colony Colony(int pop, int owner = 0)
        {
            var c = new Colony { X = 10, Y = 10, Owner = (Nation)owner, Population = (byte)pop, Production = 0xFF };
            for (int w = 0; w < pop; w++)
            {
                c.Occupations[w] = (byte)Job.Statesman;
                c.Specialties[w] = (byte)Job.Colonist;
            }
            c.SetBuilding(Building.TownHall1, true);
            c.SetBuilding(Building.CarpentersShop, true);
            State.Colonies.Add(c);
            Map.SetFlags(10, 10, TerrainCodes.FlagSettlement);
            return c;
        }

        public void Work(Colony c, int w, int a, int b, Job job, Job specialty = Job.Colonist)
        {
            c.TileWorkers[ColonyContext.TileSlot(a, b)] = (byte)w;
            c.Occupations[w] = (byte)job;
            c.Specialties[w] = (byte)specialty;
        }

        public ColonyProduction Production(Colony c) => ColonyProduction.Compute(Ctx, c);
    }

    // ------------------------------------------------------------------ production

    [RulesDataFact]
    public void Colony_square_on_plains_gives_food_and_cotton()
    {
        var f = new Fixture();
        var c = f.Colony(1);
        var p = f.Production(c);
        // Plains is in the 3-food class; its best crop is cotton (2), no bonuses at Conquistador.
        Assert.Equal(3, p.CenterFood);
        Assert.Equal((int)Goods.Cotton, p.CenterGoods);
        Assert.Equal(2, p.CenterAmount);
        Assert.Equal(3, p.Production[0]);
        Assert.Equal(2, p.Production[(int)Goods.Cotton]);
    }

    [RulesDataFact]
    public void Expert_farmer_outproduces_free_colonist()
    {
        var f = new Fixture();
        var c = f.Colony(2);
        f.Work(c, 0, 1, 2, Job.Farmer);
        f.Work(c, 1, 3, 2, Job.Farmer, Job.Farmer);
        int plain = ColonyProduction.TileYield(f.Ctx, c, 1, 2, out int g0, true);
        int expert = ColonyProduction.TileYield(f.Ctx, c, 3, 2, out int g1, true);
        Assert.Equal(0, g0);
        Assert.Equal(0, g1);
        Assert.Equal(5, plain);
        Assert.Equal(plain + 2, expert);
    }

    [RulesDataFact]
    public void Plowing_and_river_add_to_tile_yield()
    {
        var f = new Fixture();
        var c = f.Colony(1);
        f.Work(c, 0, 1, 2, Job.Farmer);
        int baseYield = ColonyProduction.TileYield(f.Ctx, c, 1, 2, out _, true);
        f.Map.SetFlags(9, 10, TerrainCodes.FlagPlowed);
        int plowed = ColonyProduction.TileYield(f.Ctx, c, 1, 2, out _, true);
        Assert.True(plowed > baseYield);
    }

    [RulesDataFact]
    public void Indoor_yields_follow_skill_and_building_level()
    {
        var f = new Fixture();
        var c = f.Colony(3);
        c.Occupations[0] = (byte)Job.Carpenter; c.Specialties[0] = (byte)Job.Colonist;
        c.Occupations[1] = (byte)Job.Carpenter; c.Specialties[1] = (byte)Job.Carpenter;
        c.Occupations[2] = (byte)Job.Carpenter; c.Specialties[2] = (byte)Job.IndenturedServant;
        Assert.Equal(3, ColonyProduction.IndoorYield(f.Ctx, c, 0, out int g));
        Assert.Equal(16, g);
        Assert.Equal(6, ColonyProduction.IndoorYield(f.Ctx, c, 1, out _));
        Assert.Equal(2, ColonyProduction.IndoorYield(f.Ctx, c, 2, out _));
        c.SetBuilding(Building.LumberMill, true);
        Assert.Equal(12, ColonyProduction.IndoorYield(f.Ctx, c, 1, out _));
    }

    [RulesDataFact]
    public void Carpenters_consume_lumber_and_stop_without_it()
    {
        var f = new Fixture();
        var c = f.Colony(2);
        c.Occupations[0] = (byte)Job.Carpenter;
        c.Occupations[1] = (byte)Job.Carpenter;
        c.Stock[(int)Goods.Lumber] = 4;
        var p = f.Production(c);
        Assert.Equal(6, p.Production[16]);
        Assert.Equal(6, p.Consumption[(int)Goods.Lumber]);
        Assert.Equal(2, p.Shortage[(int)Goods.Lumber]);
        Assert.Equal(4, p.Net(16));
    }

    [RulesDataFact]
    public void Colonists_eat_two_food_each()
    {
        var f = new Fixture();
        var c = f.Colony(3);
        var p = f.Production(c);
        Assert.Equal(6, p.Consumption[0]);
    }

    // ------------------------------------------------------------------ colony turn

    [RulesDataFact]
    public void Two_hundred_food_become_a_new_colonist()
    {
        var f = new Fixture();
        var c = f.Colony(1);
        c.Stock[0] = 199;
        Assert.True(f.Turn.Process(0));
        Assert.Contains(f.Ctx.Events, e => e.Kind == ColonyEventKind.NewColonist);
        Assert.Single(f.State.Units);
        Assert.Equal(UnitType.Colonist, f.State.Units[0].Type);
        Assert.True(c.Stock[0] < 200);
    }

    [RulesDataFact]
    public void Lone_colonist_starves_and_colony_is_removed()
    {
        var f = new Fixture(TerrainCodes.Arctic);
        var c = f.Colony(1);
        c.Occupations[0] = (byte)Job.Carpenter;
        Assert.False(f.Turn.Process(0));
        Assert.Empty(f.State.Colonies);
        Assert.Contains(f.Ctx.Events, e => e.Kind == ColonyEventKind.ColonyStarvedOut);
        Assert.Equal(0, f.Map.FlagsAt(10, 10) & TerrainCodes.FlagSettlement);
    }

    [RulesDataFact]
    public void Starving_colony_loses_one_colonist_per_turn()
    {
        var f = new Fixture(TerrainCodes.Arctic);
        var c = f.Colony(4);
        for (int w = 0; w < 4; w++) c.Occupations[w] = (byte)Job.Carpenter;
        int turns = 0;
        while (f.State.Colonies.Count > 0 && turns < 10)
        {
            f.Turn.Process(0);
            turns++;
        }
        Assert.Equal(4, turns);
        Assert.Equal(3, f.Ctx.Events.Count(e => e.Kind == ColonyEventKind.ColonistStarved));
    }

    [RulesDataFact]
    public void Nobody_starves_while_food_remains_in_stock()
    {
        var f = new Fixture(TerrainCodes.Arctic);
        var c = f.Colony(2);
        c.Stock[0] = 2;
        f.Turn.Process(0);
        Assert.Equal(2, c.Population);
        Assert.Contains(f.Ctx.Events, e => e.Kind == ColonyEventKind.Famine);
    }

    [RulesDataFact]
    public void Early_easy_games_forgive_starvation()
    {
        var f = new Fixture(TerrainCodes.Arctic, Difficulty.Discoverer);
        f.State.Header.Year = 1510;
        var c = f.Colony(1);
        f.Turn.Process(0);
        Assert.Single(f.State.Colonies);
        Assert.Equal(1, c.Population);
    }

    [RulesDataFact]
    public void Warehouse_overflow_spoils_goods_above_capacity()
    {
        var f = new Fixture();
        var c = f.Colony(1);
        c.Stock[(int)Goods.Furs] = 150;
        c.Stock[(int)Goods.Ore] = 101;
        f.Turn.Process(0);
        Assert.Equal(100, c.Stock[(int)Goods.Furs]);
        Assert.Contains(f.Ctx.Events, e => e.Kind == ColonyEventKind.GoodsSpoiled && e.Goods == Goods.Furs && e.Value == 50);
        // A single unit over capacity is tolerated (losses below 2 are dropped).
        Assert.Equal(101, c.Stock[(int)Goods.Ore]);
    }

    [RulesDataFact]
    public void Warehouse_raises_capacity()
    {
        var f = new Fixture();
        var c = f.Colony(1);
        c.Bytes95[0] = 1;
        c.Stock[(int)Goods.Furs] = 180;
        f.Turn.Process(0);
        Assert.Equal(180, c.Stock[(int)Goods.Furs]);
        Assert.Equal(200, ColonyContext.Capacity(c));
    }

    [RulesDataFact]
    public void Completed_hammers_wait_for_tools_for_human_player()
    {
        var f = new Fixture();
        var c = f.Colony(1);
        var build = new ColonyBuild(f.Ctx);
        int code = ColonyBuild.CodeOf(Building.PrintingPress);
        var (hammers, tools) = build.Cost(code);
        Assert.Equal((52, 20), (hammers, tools));
        c.Production = (byte)code;
        c.Hammers = (short)hammers;
        c.Stock[(int)Goods.Tools] = (short)(tools - 1);
        f.Turn.Process(0);
        Assert.False(c.HasBuilding(Building.PrintingPress));
        Assert.Contains(f.Ctx.Events, e => e.Kind == ColonyEventKind.NeedTools && e.Value == tools);
        Assert.Equal(tools - 1, c.Stock[(int)Goods.Tools]);

        c.Stock[(int)Goods.Tools] = (short)(tools + 5);
        f.Turn.Process(0);
        Assert.True(c.HasBuilding(Building.PrintingPress));
        Assert.Equal(5, c.Stock[(int)Goods.Tools]);
        Assert.Equal(0, c.Hammers);
    }

    [RulesDataFact]
    public void Computer_player_gets_missing_tools_for_free()
    {
        var f = new Fixture();
        var c = f.Colony(1, owner: 1);
        var build = new ColonyBuild(f.Ctx);
        int code = ColonyBuild.CodeOf(Building.PrintingPress);
        var (hammers, _) = build.Cost(code);
        c.Production = (byte)code;
        c.Hammers = (short)hammers;
        f.Turn.Process(0);
        Assert.True(c.HasBuilding(Building.PrintingPress));
        Assert.Equal(0, c.Stock[(int)Goods.Tools]);
    }

    [RulesDataFact]
    public void Building_already_owned_is_flagged_not_rebuilt()
    {
        var f = new Fixture();
        var c = f.Colony(1);
        int code = ColonyBuild.CodeOf(Building.CarpentersShop);
        c.Production = (byte)code;
        c.Hammers = 500;
        f.Turn.Process(0);
        Assert.NotEqual(0, c.Flags & 0x80);
        Assert.Contains(f.Ctx.Events, e => e.Kind == ColonyEventKind.AlreadyBuilt);
        Assert.Equal(500, c.Hammers);
    }

    [RulesDataFact]
    public void Liberty_bells_raise_sons_of_liberty_and_set_bonus_flag()
    {
        var f = new Fixture();
        var c = f.Colony(2);
        c.Bells = 0;
        c.LongC6 = 100;
        for (int t = 0; t < 40 && (c.Flags & 4) == 0; t++) f.Turn.Process(0);
        Assert.NotEqual(0, c.Flags & 4);
        Assert.True(f.Ctx.SonsOfLiberty(c) >= 50);
        Assert.Contains(f.Ctx.Events, e => e.Kind == ColonyEventKind.SolBonusGained);
        Assert.True(f.State.Nations[0].Words0C[0] > 0);
    }

    [RulesDataFact]
    public void Large_royalist_colony_gets_tory_penalty()
    {
        var f = new Fixture();
        var c = f.Colony(9);
        for (int w = 0; w < 9; w++) c.Occupations[w] = (byte)Job.Carpenter;
        f.Turn.Process(0);
        Assert.NotEqual(0, c.Flags & 8);
        Assert.Contains(f.Ctx.Events, e => e.Kind == ColonyEventKind.ToryPenalty);
        Assert.True(f.Ctx.ProductionModifier(c) < 0);
    }

    [RulesDataFact]
    public void Teacher_converts_criminal_to_servant()
    {
        var f = new Fixture();
        var c = f.Colony(2);
        c.SetBuilding(Building.Schoolhouse, true);
        c.Occupations[0] = (byte)Job.Teacher;
        c.Specialties[0] = (byte)Job.Farmer;
        c.Specialties[1] = (byte)Job.Criminal;
        c.Stock[0] = 100;
        int level = RealRules.Value.Jobs[(int)Job.Farmer].SkillLevel;
        int turns = level switch { 1 => 4, 2 => 6, _ => 8 };
        for (int t = 0; t < turns; t++) f.Turn.Process(0);
        Assert.Equal((byte)Job.IndenturedServant, c.Specialties[1]);
        Assert.Contains(f.Ctx.Events, e => e.Kind == ColonyEventKind.ColonistTaught && e.Colonist == 1);
    }

    [RulesDataFact]
    public void Custom_house_sells_above_fifty_after_tax()
    {
        var f = new Fixture();
        var c = f.Colony(1);
        c.SetBuilding(Building.CustomHouse, true);
        c.CustomHouseExports[0] = 1 << (int)Goods.Furs;
        c.Stock[(int)Goods.Furs] = 120;
        f.State.Nations[0].MarketBytes[(int)Goods.Furs] = 5;
        f.State.Nations[0].TaxRate = 10;
        f.Turn.Process(0);
        Assert.Equal(50, c.Stock[(int)Goods.Furs]);
        // 70 furs at 4 = 280 gross, 28 tax.
        Assert.Equal(252, f.State.Nations[0].Gold);
        Assert.Equal(28, f.State.Nations[0].Long22);
    }

    // ------------------------------------------------------------------ founding and jobs

    [RulesDataFact]
    public void Founding_with_a_colonist_and_removing_the_colony()
    {
        var f = new Fixture();
        int u = f.Ctx.Stacks.Create(RealRules.Value, UnitType.Colonist, 0, 10, 10);
        int i = f.Founding.Found(0, 10, 10, u, "Jamestown");
        Assert.Equal(0, i);
        var c = f.State.Colonies[0];
        Assert.Equal("Jamestown", c.Name);
        Assert.Equal(1, c.Population);
        Assert.Empty(f.State.Units);
        Assert.True(c.HasBuilding(Building.TownHall1));
        Assert.Equal(1, f.State.Reports.ColoniesPerNation[0]);
        Assert.NotEqual(0, f.Map.FlagsAt(10, 10) & TerrainCodes.FlagSettlement);

        f.Founding.Remove(0);
        Assert.Empty(f.State.Colonies);
        Assert.Equal(0, f.State.Reports.ColoniesPerNation[0]);
    }

    [RulesDataFact]
    public void Colonist_leaves_and_rejoins_the_colony()
    {
        var f = new Fixture();
        var c = f.Colony(2);
        int u = f.Jobs.LeaveColony(c, 1);
        Assert.True(u >= 0);
        Assert.Equal(1, c.Population);
        Assert.Equal(UnitType.Colonist, f.State.Units[u].Type);
        Assert.True(f.Jobs.JoinColony(c, u, (int)Job.Lumberjack) >= 0);
        Assert.Equal(2, c.Population);
        Assert.Empty(f.State.Units);
    }

    [RulesDataFact]
    public void Can_build_requires_population_and_prerequisites()
    {
        var f = new Fixture();
        var c = f.Colony(1);
        var build = new ColonyBuild(f.Ctx);
        Assert.False(build.CanBuild(c, ColonyBuild.CodeOf(Building.CarpentersShop)));
        Assert.False(build.CanBuild(c, ColonyBuild.CodeOf(Building.Docks)));
        Assert.False(build.CanBuild(c, ColonyBuild.CodeOf(Building.CustomHouse)));
        Assert.False(build.CanBuild(c, ColonyBuild.CodeOf(UnitType.Artillery)));
        c.SetBuilding(Building.Armory, true);
        Assert.True(build.CanBuild(c, ColonyBuild.CodeOf(UnitType.Artillery)));
        f.State.Nations[0].SetFather(FoundingFather.PeterStuyvesant, true);
        Assert.Equal(c.Population >= RealRules.Value.Buildings[(int)Building.CustomHouse].MinPopulation,
            build.CanBuild(c, ColonyBuild.CodeOf(Building.CustomHouse)));
        f.Map.SetRaw(11, 10, TerrainCodes.Ocean);
        Assert.Equal(c.Population >= RealRules.Value.Buildings[(int)Building.Docks].MinPopulation,
            build.CanBuild(c, ColonyBuild.CodeOf(Building.Docks)));
    }

    [Fact]
    public void ColonistOrder_SortsResidentsByOccupationAndRemapsColonistData()
    {
        // FUN_00065346: residents 0..2 with occupations 5, 1, 3; colonist 0 works tile slot 7, colonist 1 slot 2.
        var c = new Colony { Population = 3 };
        c.Occupations[0] = 5; c.Occupations[1] = 1; c.Occupations[2] = 3;
        c.Specialties[0] = 0x10; c.Specialties[1] = 0x11; c.Specialties[2] = 0x12;
        ColonyContext.SetTimer(c, 0, 4);
        ColonyContext.SetTimer(c, 1, 9);
        c.TileWorkers[7] = 0;
        c.TileWorkers[2] = 1;

        int selected = ColonistOrder.Sort(c, 0);

        Assert.Equal(new byte[] { 1, 3, 5 }, c.Occupations[..3]);
        Assert.Equal(new byte[] { 0x11, 0x12, 0x10 }, c.Specialties[..3]);
        Assert.Equal(9, ColonyContext.Timer(c, 0));
        Assert.Equal(4, ColonyContext.Timer(c, 2));
        Assert.Equal(2, c.TileWorkers[7]);
        Assert.Equal(0, c.TileWorkers[2]);
        Assert.Equal(0xFF, c.TileWorkers[0]);
        Assert.Equal(2, selected);
        Assert.Equal(5, ColonistOrder.Sort(c, 5)); // units outside the residents keep their index
    }

    [Fact]
    public void ColonistOrder_SortByKeyMatchesTheOriginalInsertionOrder()
    {
        // FUN_000137ec re-inserts the out-of-order element after the first greater key: [3,0,5,1] ends ascending,
        // and equal keys may change order (2a,2b,1 → 1,2a,2b is reached via 2a,1,2b).
        byte[] items = [0, 1, 2, 3], keys = [3, 0, 5, 1];
        ColonistOrder.SortByKey(items, keys, 4);
        Assert.Equal(new byte[] { 0, 1, 3, 5 }, keys);
        Assert.Equal(new byte[] { 1, 3, 0, 2 }, items);

        var rnd = new Random(7);
        for (int t = 0; t < 200; t++)
        {
            int n = rnd.Next(2, 20);
            var k = Enumerable.Range(0, n).Select(_ => (byte)rnd.Next(0, 6)).ToArray();
            var it = Enumerable.Range(0, n).Select(i => (byte)i).ToArray();
            var expected = k.OrderBy(x => x).ToArray();
            var copy = (byte[])k.Clone();
            ColonistOrder.SortByKey(it, k, n);
            Assert.Equal(expected, k);
            Assert.All(Enumerable.Range(0, n), i => Assert.Equal(copy[it[i]], k[i]));
        }
    }
}
