using Colonization.Game.Logic;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using FoundingFather = Colonization.Game.State.FoundingFather;
using RulesUnitType = Colonization.Game.Rules.UnitTypeInfo;
using UnitType = Colonization.Game.State.UnitType;

namespace Colonization.Game.Tests;

public class EuropeLogicTests
{
    // ---------------------------------------------------------------- fixtures

    private static GameRules MakeRules()
    {
        var cargo = new CargoType[GameRules.CargoCount];
        for (int g = 0; g < cargo.Length; g++)
        {
            // InitialBidMin, InitialBidMax, MinBid, MaxBid, Spread, Rise, Fall, Drift, VolumeShift
            CargoMarket? m = g < GameRules.MarketCargoCount ? new CargoMarket(3, 5, 1, 19, 2, 10, 10, 0, 0) : null;
            cargo[g] = new CargoType(g, $"Goods{g}", m);
        }
        var units = new RulesUnitType[GameRules.UnitCount];
        for (int t = 0; t < units.Length; t++)
        {
            sbyte holds = t switch { 12 => 2, 13 => 2, 14 => 4, 15 => 6, 16 => 2, 17 => 4, 18 => 6, _ => 0 };
            sbyte size = t is >= 13 and <= 18 ? (sbyte)6 : (sbyte)1;
            sbyte moves = t is >= 13 and <= 18 ? (sbyte)12 : (sbyte)3;
            units[t] = new RulesUnitType(t, $"Unit{t}", 0, moves, 0, 1, holds, size, 0, 0, 0, 0, 0);
        }
        var jobs = new JobType[GameRules.JobCount];
        for (int j = 0; j < jobs.Length; j++)
            jobs[j] = new JobType(j, $"Job{j}", $"Expert{j}", 1, j switch { 0 => 1100, 5 => 1200, 21 => 2000, 19 => -1, _ => 0 });
        return new GameRules
        {
            Seasons = [], Terrain = [], OtherNames = [], Resources = [], Nations = [], Difficulties = [],
            Classes = [], Buildings = [],
            EuropeOffers =
            [
                new EuropeOffer(0, 0, 11, 2, -1, 500), new EuropeOffer(1, 0, 13, 2, -1, 1000),
                new EuropeOffer(2, 0, 14, 2, -1, 2000), new EuropeOffer(3, 0, 15, 2, -1, 3000),
                new EuropeOffer(4, 0, 16, 2, -1, 2000), new EuropeOffer(5, 0, 17, 2, -1, 5000),
            ],
            Scenario = new ScenarioStart("", []), Jobs = jobs, Cargo = cargo, Units = units, Orders = [],
            Actions = [], Values = [], Attitudes = [], Attitudinals = [], Levels = [], Tribes = [],
            ExtraTribeNames = [], FoundingTypes = [], Fathers = [], Colors = UiColors.Defaults,
        };
    }

    private sealed class World
    {
        public readonly GameState State = new();
        public readonly GameRules Rules = MakeRules();
        public readonly GameRandom Random = new(1234);
        public readonly EuropeMarket Market;
        public readonly UnitStacks Stacks;
        public readonly EuropeDocks Docks;
        public readonly EuropeTax Tax;
        public readonly EuropeTransit Transit;
        public readonly CustomHouse CustomHouse;
        public readonly TradeRouteRunner Routes;

        public World()
        {
            State.Players[0].Control = PlayerControl.Human;
            for (int i = 1; i < 4; i++) State.Players[i].Control = PlayerControl.Computer;
            State.Header.Difficulty = Difficulty.Conquistador;
            for (int n = 0; n < 4; n++)
                for (int g = 0; g < 16; g++) State.Nations[n].MarketBytes[g] = 10;
            Market = new EuropeMarket(State, Rules, Random);
            Stacks = new UnitStacks(State);
            Docks = new EuropeDocks(Market, Stacks, Random);
            Tax = new EuropeTax(Market, Random);
            Transit = new EuropeTransit(State, Rules, Stacks, Random);
            CustomHouse = new CustomHouse(Market);
            Routes = new TradeRouteRunner(Market, Transit, Stacks);
        }

        public NationState Nation(int n = 0) => State.Nations[n];

        public int DockUnit(UnitType type, int nation = 0)
        {
            int d = EuropeTiles.Docks + nation;
            return Stacks.Create(Rules, type, nation, d, d);
        }

        public Colony AddColony(int x, int y, int nation = 0)
        {
            var c = new Colony { X = (byte)x, Y = (byte)y, Owner = (Nation)nation };
            State.Colonies.Add(c);
            return c;
        }

        public void SetSeaLane(int x, int y) => new WorldMap(State.Map).SetRaw(x, y, TerrainCodes.SeaLane);
    }

    // ---------------------------------------------------------------- market

    [Fact]
    public void Prices_follow_bid_with_spread()
    {
        var w = new World();
        w.Nation().MarketBytes[3] = 7;
        Assert.Equal(9, w.Market.AskPrice(0, 3));
        Assert.Equal(6, w.Market.SellPrice(0, 3));
        w.Nation().MarketBytes[3] = 0;
        Assert.Equal(0, w.Market.SellPrice(0, 3));
    }

    [Fact]
    public void Selling_pays_taxed_gold_and_pushes_volume_with_dutch_two_thirds()
    {
        var w = new World();
        w.Nation().TaxRate = 10;
        int ship = w.DockUnit(UnitType.Galleon);
        UnitCargo.Load(w.Rules, w.State.Units[ship], Goods.Sugar, 100);

        var r = w.Market.Sell(ship, Goods.Sugar);

        Assert.True(r.Sold);
        Assert.Equal(100, r.Amount);
        Assert.Equal(900, r.Gross);       // (10 - 1) * 100
        Assert.Equal(90, r.Tax);
        Assert.Equal(810, w.Nation().Gold);
        Assert.Equal(90, w.Nation().Long22);
        Assert.Equal(810, w.Nation().Long26);
        Assert.Equal(0, w.State.Units[ship].HoldCount);
        // Volume 100 (+ (0 * 16 * 100) / 100 at Conquistador) for markets 0..2, 2/3 for the Dutch.
        Assert.Equal(100, w.Nation(1).MarketWords[1]);
        Assert.Equal(66, w.Nation(3).MarketWords[1]);
        Assert.Equal(100, w.Nation(0).TradeTotals[16 + 1]);
        Assert.Equal(810, w.Nation(0).TradeTotals[1]);
    }

    [Fact]
    public void Price_falls_after_enough_sales_and_rises_after_purchases()
    {
        var w = new World();
        w.Nation().Gold = 100000;
        int ship = w.DockUnit(UnitType.Galleon);
        // Fall volume 10 → one step per 1000 volume; sell 1000 ore.
        for (int i = 0; i < 10; i++)
        {
            UnitCargo.Load(w.Rules, w.State.Units[ship], Goods.Ore, 100);
            w.Market.Sell(ship, Goods.Ore);
            Assert.Equal(i < 9 ? 10 : 9, w.Market.Bid(0, 6));
        }
        Assert.Equal(0, w.Nation().MarketWords[6]);
        // The other markets gained the volume too, but only move when they are updated on their own turn.
        Assert.Equal(1000, w.Nation(1).MarketWords[6]);
        Assert.Equal(10, w.Market.Bid(1, 6));
        Assert.Contains((6, -1), w.Market.Update(1, setPrices: false));
        Assert.Equal(9, w.Market.Bid(1, 6));

        for (int i = 0; i < 10; i++)
        {
            w.Market.Buy(ship, Goods.Tools);
            UnitCargo.Unload(w.State.Units[ship], 0, out _);
        }
        Assert.Equal(11, w.Market.Bid(0, 14));
    }

    [Fact]
    public void Buying_fills_one_hold_and_respects_treasury()
    {
        var w = new World();
        int ship = w.DockUnit(UnitType.Caravel);
        w.Nation().Gold = 1199;                     // ask 12 × 100 = 1200
        Assert.Equal(0, w.Market.Buy(ship, Goods.Tools));
        Assert.Equal(1199, w.Nation().Gold);

        w.Nation().Gold = 5000;
        Assert.Equal(100, w.Market.Buy(ship, Goods.Tools));
        Assert.Equal(3800, w.Nation().Gold);
        var u = w.State.Units[ship];
        Assert.Equal(1, u.HoldCount);
        Assert.Equal(Goods.Tools, u.GetCargoType(0));
        Assert.Equal(-100, w.Nation(2).MarketWords[14]); // purchases lower every market's volume
        Assert.Equal(30, w.Market.Buy(ship, Goods.Tools, requested: 30));
        Assert.Equal(30, UnitCargo.Amount(u, Goods.Tools) - 100);
    }

    [Fact]
    public void Human_paying_arrears_lifts_boycott_but_aborts_the_sale()
    {
        var w = new World();
        w.Nation().Gold = 10000;
        w.Market.SetBoycott(0, 2, true);
        int ship = w.DockUnit(UnitType.Caravel);
        UnitCargo.Load(w.Rules, w.State.Units[ship], Goods.Tobacco, 50);

        Assert.False(w.Market.Sell(ship, Goods.Tobacco, payArrears: false).Sold);
        Assert.True(w.Market.IsBoycotted(0, 2));

        Assert.Equal(6000, w.Market.ArrearsCost(0, 2)); // ask 12 × 500
        Assert.False(w.Market.Sell(ship, Goods.Tobacco, payArrears: true).Sold);
        Assert.False(w.Market.IsBoycotted(0, 2));
        Assert.Equal(4000, w.Nation().Gold);
        Assert.Equal(6000, w.Nation().Long22);
        Assert.Equal(50, UnitCargo.Amount(w.State.Units[ship], Goods.Tobacco));

        Assert.True(w.Market.Sell(ship, Goods.Tobacco).Sold);
    }

    [Fact]
    public void Arrears_need_enough_gold_and_computer_lifts_all_boycotts_free()
    {
        var w = new World();
        w.Nation().Gold = 5999;
        w.Market.SetBoycott(0, 2, true);
        Assert.False(w.Market.PayArrears(0, 2, accept: true, out bool paid));
        Assert.False(paid);
        Assert.True(w.Market.IsBoycotted(0, 2));

        w.Nation(1).Words1E[1] = 0x00F0;
        int ship = w.DockUnit(UnitType.Caravel, nation: 1);
        UnitCargo.Load(w.Rules, w.State.Units[ship], Goods.Furs, 40);
        Assert.True(w.Market.Sell(ship, Goods.Furs).Sold);
        Assert.Equal(0, w.Nation(1).Words1E[1]);
    }

    [Fact]
    public void Update_applies_drift_and_caps_computer_military_prices()
    {
        var w = new World();
        var rules = MakeRules();
        var cargo = rules.Cargo.ToArray();
        cargo[7] = cargo[7] with { Market = new CargoMarket(3, 5, 1, 19, 2, 1, 1, 60, 0) };
        var r2 = new GameRules
        {
            Seasons = [], Terrain = [], OtherNames = [], Resources = [], Nations = [], Difficulties = [],
            Classes = [], Buildings = [], EuropeOffers = rules.EuropeOffers, Scenario = rules.Scenario,
            Jobs = rules.Jobs, Cargo = cargo, Units = rules.Units, Orders = [], Actions = [], Values = [],
            Attitudes = [], Attitudinals = [], Levels = [], Tribes = [], ExtraTribeNames = [], FoundingTypes = [],
            Fathers = [], Colors = UiColors.Defaults,
        };
        var market = new EuropeMarket(w.State, r2, w.Random);
        Assert.DoesNotContain((7, -1), market.Update(0, setPrices: false));
        Assert.Equal(60, w.Nation().MarketWords[7]);
        Assert.Contains((7, -1), market.Update(0, setPrices: false)); // 120 ≥ fall 1 × 100
        Assert.Equal(9, market.Bid(0, 7));
        Assert.Equal(20, w.Nation().MarketWords[7]);

        // Computer market: horses/tools/muskets capped at (3 × (4 - diff) >> 1) + 3 = 6 at Conquistador.
        market.Update(1, setPrices: false);
        Assert.Equal(6, market.Bid(1, 8));
        Assert.Equal(6, market.Bid(1, 14));
        Assert.Equal(6, market.Bid(1, 15));
        Assert.Equal(10, market.Bid(0, 15));
    }

    [Fact]
    public void Initial_prices_are_shared_and_manufactured_goods_balanced()
    {
        var w = new World();
        w.Docks.InitializeNations();
        for (int g = 0; g < 16; g++)
        {
            int bid = w.Market.Bid(0, g);
            for (int n = 1; n < 4; n++) Assert.Equal(bid, w.Market.Bid(n, g));
            if (g is < 9 or > 12) Assert.InRange(bid, 3, 6);
        }
        // No trade yet: target 3 × 1 / 1 = 3 for rum..coats.
        Assert.Equal(3, w.Market.Bid(0, 9));
        Assert.Equal(0, w.Nation(0).Gold); // only Discoverer/Explorer humans start with gold
        Assert.Equal((byte)Job.Missionary, w.Nation(2).Bytes02[0]);
        Assert.Equal((byte)Job.IndenturedServant, w.Nation(1).Bytes02[0]);
    }

    // ---------------------------------------------------------------- tax

    [Fact]
    public void Tax_is_clamped_to_zero_and_seventy_five()
    {
        var w = new World();
        w.Nation(1).TaxRate = 70;
        var r = w.Tax.ChangeTax(1, 10);
        Assert.Equal(5, r.Delta);
        Assert.Equal(75, w.Nation(1).TaxRate);
        r = w.Tax.ChangeTax(1, -80);
        Assert.Equal(-75, r.Delta);
        Assert.Equal(0, w.Nation(1).TaxRate);
    }

    [Fact]
    public void Refused_tax_raise_holds_a_party_and_boycotts_the_goods()
    {
        var w = new World();
        w.Nation().TaxRate = 5;
        var c = w.AddColony(10, 10);
        c.Flags = 0x40;
        c.Stock[(int)Goods.Furs] = 150;
        w.Nation().TradeTotals[16 + 4] = 500;

        EuropeTax.TaxRaiseOffer seen = default;
        var r = w.Tax.ChangeTax(0, 3, o => { seen = o; return false; });

        Assert.Equal(4, seen.Goods);
        Assert.Equal(8, seen.NewRate);
        Assert.True(r.Refused);
        Assert.Equal(5, w.Nation().TaxRate);
        Assert.Equal(50, c.Stock[4]);
        Assert.Equal(100, c.Bells);
        Assert.True(w.Market.IsBoycotted(0, 4));

        // Already boycotted goods are never named again; the raise just happens.
        r = w.Tax.ChangeTax(0, 3, _ => false);
        Assert.False(r.Refused);
        Assert.Equal(8, w.Nation().TaxRate);
    }

    [Fact]
    public void King_offer_pays_gold_for_a_raise_below_sixty()
    {
        var w = new World();
        Assert.Equal(400, w.Tax.KingOfferGold(0)); // 6 - 0 - 2
        Assert.True(w.Tax.KingTaxOffer(0, (gold, raise) => raise == 6, _ => true));
        Assert.Equal(400, w.Nation().Gold);
        Assert.Equal(6, w.Nation().TaxRate);
        Assert.Equal(1, w.Nation().Bytes02[3]);
        w.Nation().TaxRate = 60;
        Assert.False(w.Tax.KingTaxOffer(0, (_, _) => true));
    }

    // ---------------------------------------------------------------- docks

    [Fact]
    public void Recruit_price_falls_with_crosses_and_counter_is_capped()
    {
        var w = new World();
        var n = w.Nation();
        Assert.Equal(180, w.Docks.RecruitPrice(0)); // 20 × (0 + 2 + 7)
        n.Word2E = 50;
        n.Word30 = 99;
        Assert.Equal(140, w.Docks.RecruitPrice(0)); // 180 - 50 × 80 / 100
        n.Bytes02[4] = 100;
        n.Word2E = 0;
        Assert.Equal(2180, w.Docks.RecruitPrice(0));

        n.Gold = 1_000_000;
        n.Bytes02[4] = EuropeDocks.MaxRecruitCounter - 1;
        n.Bytes02[0] = (byte)Job.Farmer;
        int price = w.Docks.RecruitPrice(0);
        int u = w.Docks.Recruit(0, 0);
        Assert.True(u >= 0);
        Assert.Equal(Job.Farmer, w.State.Units[u].Specialty);
        Assert.Equal(1_000_000 - price, n.Gold);
        Assert.Equal(EuropeDocks.MaxRecruitCounter, n.Bytes02[4]);
        w.Docks.Recruit(0, 1);
        Assert.Equal(EuropeDocks.MaxRecruitCounter, n.Bytes02[4]);
    }

    [Fact]
    public void Recruit_needs_gold_and_free_pick_keeps_crosses()
    {
        var w = new World();
        var n = w.Nation();
        n.Gold = 100;
        Assert.Equal(-1, w.Docks.Recruit(0, 0));
        n.Word2E = 77;
        Assert.True(w.Docks.Recruit(0, 2, free: true) >= 0);
        Assert.Equal(100, n.Gold);
        Assert.Equal(77, n.Word2E);
        Assert.Equal(0, n.Bytes02[4]);
    }

    [Fact]
    public void Crosses_threshold_counts_population_and_units()
    {
        var w = new World();
        var c = w.AddColony(5, 5);
        c.Population = 6;
        w.DockUnit(UnitType.Colonist);
        // (6 + 1) × 2 + 8 = 22; English need two thirds.
        Assert.Equal(14, w.Docks.CrossesThreshold(0, out int d));
        Assert.Equal(2, d);
        // Waiting dock units reduce the crosses once flag 0x40 is set.
        w.Nation().Flags = 0x40;
        w.DockUnit(UnitType.Soldier);
        w.Docks.CrossesThreshold(0, out d);
        Assert.Equal(-4, d);
        // Computer (France): (2 × 0 + 8) × (8 - 2) / 8.
        Assert.Equal(6, w.Docks.CrossesThreshold(1, out _));
    }

    [Fact]
    public void Immigrant_arrives_when_crosses_exceed_threshold()
    {
        var w = new World();
        var n = w.Nation(1);
        n.Bytes02[0] = n.Bytes02[1] = n.Bytes02[2] = (byte)Job.Statesman;
        n.Word2E = 5;
        var r = w.Docks.ProcessImmigration(1);
        Assert.True(r.Immigrated);
        Assert.Equal(Job.Statesman, r.Job);
        Assert.Equal(0, n.Word2E);
        Assert.Equal(0x40, n.Flags & 0x40);
        var u = w.State.Units[r.Unit];
        Assert.Equal(EuropeTiles.Docks + 1, u.X);
        Assert.Equal(UnitOrders.Sentry, u.Orders);

        n.Word2E = 0;
        r = w.Docks.ProcessImmigration(1);
        Assert.False(r.Immigrated);
        Assert.Equal(0, n.Word2E); // -2 because one immigrant waits on the docks, floored at 0
    }

    [Fact]
    public void Brewster_lets_the_player_choose_the_immigrant()
    {
        var w = new World();
        var n = w.Nation();
        n.FatherBits[(int)FoundingFather.WilliamBrewster >> 3] |= (byte)(1 << ((int)FoundingFather.WilliamBrewster & 7));
        n.Bytes02[0] = (byte)Job.Farmer;
        n.Bytes02[1] = (byte)Job.Fisherman;
        n.Bytes02[2] = (byte)Job.Scout;
        n.Word2E = 100;
        var r = w.Docks.ProcessImmigration(0, () => 2);
        Assert.True(r.Immigrated);
        Assert.Equal(Job.Scout, r.Job);
        Assert.Equal(UnitType.Scout, w.State.Units[r.Unit].Type);
        Assert.Equal(0, n.Gold);
        Assert.Equal(0, n.Word2E);
        // Brewster: never criminals or servants from the random rolls.
        for (int i = 0; i < 200; i++)
        {
            var job = w.Docks.GenerateRecruit(0, false);
            Assert.NotEqual(Job.Criminal, job);
            Assert.NotEqual(Job.IndenturedServant, job);
        }
    }

    [Fact]
    public void Expert_generator_skips_experts_already_in_the_pool()
    {
        var w = new World();
        var n = w.Nation();
        n.Bytes40[4] = 7;
        n.Bytes40[5] = 3;
        n.Bytes02[0] = (byte)Job.Colonist;
        n.Bytes02[1] = (byte)Job.Carpenter;
        n.Bytes02[2] = (byte)Job.Scout;
        for (int i = 0; i < 50; i++)
        {
            var job = w.Docks.GenerateRecruit(0, true);
            Assert.NotEqual(Job.Carpenter, job);
            Assert.NotEqual(Job.Scout, job);
            Assert.True((int)job <= 0x18 || job == Job.NotApplicable);
        }
        n.Bytes02[0] = (byte)Job.Farmer; // no non-expert left
        Assert.Equal(Job.NotApplicable, w.Docks.GenerateRecruit(0, true));
    }

    [Fact]
    public void Training_creates_expert_and_rejects_untrainable_or_unaffordable()
    {
        var w = new World();
        w.Nation().Gold = 2500;
        int u = w.Docks.Train(0, Job.Farmer);
        Assert.True(u >= 0);
        Assert.Equal(1400, w.Nation().Gold);
        Assert.Equal(Job.Farmer, w.State.Units[u].Specialty);
        Assert.True(w.Docks.Train(0, Job.Lumberjack) >= 0);
        Assert.Equal(200, w.Nation().Gold);
        Assert.Equal(-1, w.Docks.Train(0, Job.Lumberjack));   // 1200 > 200
        w.Nation().Gold = 100000;
        Assert.Equal(-1, w.Docks.Train(0, Job.Colonist));     // not offered (-1)
        Assert.Equal(-1, w.Docks.Train(0, Job.TobaccoPlanter)); // price 0
        int soldier = w.Docks.Train(0, Job.Soldier);
        Assert.Contains(w.State.Units[soldier].Type, new[] { UnitType.Soldier, UnitType.Dragoon });
    }

    [Fact]
    public void Artillery_gets_dearer_with_each_purchase()
    {
        var w = new World();
        w.Nation().Gold = 10000;
        w.Nation().EntryX = 30;
        w.Nation().EntryY = 40;
        Assert.Equal(500, w.Docks.OfferPrice(0, 0));
        int a = w.Docks.Purchase(0, 0);
        Assert.Equal(UnitType.Artillery, w.State.Units[a].Type);
        Assert.Equal(600, w.Docks.OfferPrice(0, 0));
        w.Docks.Purchase(0, 0);
        Assert.Equal(10000 - 500 - 600, w.Nation().Gold);
        int ship = w.Docks.Purchase(0, 1);
        var s = w.State.Units[ship];
        Assert.Equal(UnitType.Caravel, s.Type);
        Assert.Equal((30, 40), (s.DestX, s.DestY));
        Assert.Equal(0x40, s.Byte04 & 0x40);
        Assert.Equal(1000, w.Docks.OfferPrice(0, 1));
        Assert.Equal(7900, w.Nation().Gold);
        Assert.True(w.Docks.Purchase(0, 5) >= 0);
        Assert.Equal(-1, w.Docks.Purchase(0, 3)); // galleon 3000 > 2900
        Assert.Equal(2900, w.Nation().Gold);
    }

    // ---------------------------------------------------------------- cargo

    [Fact]
    public void Cargo_holds_take_at_most_one_hundred_each()
    {
        var w = new World();
        int ship = w.DockUnit(UnitType.Caravel);
        var u = w.State.Units[ship];
        Assert.Equal(2, UnitCargo.FreeSpace(w.Rules, u, Goods.Ore, out int amount));
        Assert.Equal(200, amount);
        Assert.Equal(0, UnitCargo.Load(w.Rules, u, Goods.Ore, 60));
        Assert.Equal(0, UnitCargo.Load(w.Rules, u, Goods.Silver, 100));
        // Every hold used: only the partial ore hold has room (40).
        Assert.Equal(1, UnitCargo.FreeSpace(w.Rules, u, Goods.Ore, out amount));
        Assert.Equal(40, amount);
        Assert.Equal(0, UnitCargo.FreeSpace(w.Rules, u, Goods.Silver, out _));
        Assert.Equal(10, UnitCargo.Load(w.Rules, u, Goods.Ore, 50));
        Assert.Equal(100, UnitCargo.Amount(u, Goods.Ore));

        Assert.Equal(100, UnitCargo.Unload(u, 0, out var g));
        Assert.Equal(Goods.Ore, g);
        Assert.Equal(1, u.HoldCount);
        Assert.Equal(Goods.Silver, u.GetCargoType(0));
    }

    // ---------------------------------------------------------------- transit

    [Fact]
    public void Ship_sails_to_america_with_passengers_and_is_placed_on_a_sea_lane()
    {
        var w = new World();
        w.SetSeaLane(22, 20);
        int ship = w.DockUnit(UnitType.Caravel);
        w.State.Units[ship].DestX = 20;
        w.State.Units[ship].DestY = 20;
        int colonist = w.DockUnit(UnitType.Colonist);
        w.State.Units[colonist].Orders = UnitOrders.Sentry;
        int idle = w.DockUnit(UnitType.Colonist);

        w.Transit.SailToAmerica(ship);
        Assert.Equal(EuropeTiles.ToAmerica, w.State.Units[ship].X);
        Assert.Equal(EuropeTiles.ToAmerica, w.State.Units[colonist].X);
        Assert.Equal(EuropeTiles.Docks, w.State.Units[idle].X);

        int turns = 0;
        while (w.State.Units[ship].X != 22 && turns < 10)
        {
            w.Transit.ProcessTurn(0);
            turns++;
        }
        Assert.InRange(turns, 2, 3);
        Assert.Equal((22, 20), (w.State.Units[ship].X, w.State.Units[ship].Y));
        Assert.Equal((22, 20), (w.State.Units[colonist].X, w.State.Units[colonist].Y));
        Assert.Equal(ship, w.Stacks.Top(22, 20));
    }

    [Fact]
    public void Ship_sails_to_europe_and_remembers_entry_point()
    {
        var w = new World();
        w.SetSeaLane(10, 12);
        int ship = w.Stacks.Create(w.Rules, UnitType.Merchantman, 0, 10, 12);
        int t = w.Transit.SailToEurope(ship);
        Assert.InRange(t, 1, 2);
        Assert.Equal((10, 12), (w.Nation().EntryX, w.Nation().EntryY));
        Assert.Equal(-1, w.Stacks.Top(10, 12));
        for (int i = 0; i < 4 && !EuropeTiles.IsInEurope(w.State.Units[ship]); i++) w.Transit.ProcessTurn(0);
        Assert.True(EuropeTiles.IsInEurope(w.State.Units[ship]));
    }

    [Fact]
    public void Treasure_at_the_docks_is_cashed_with_tax_capped_at_fifty()
    {
        var w = new World();
        w.Nation().TaxRate = 70;
        int tr = w.DockUnit(UnitType.Treasure);
        w.State.Units[tr].Specialty = (Job)50; // 5000 gold
        var r = w.Transit.ProcessTurn(0);
        Assert.Equal(2500, r.TreasureGold);
        Assert.Equal(2500, w.Nation().Gold);
        Assert.Empty(w.State.Units);
    }

    [Fact]
    public void Arriving_ship_is_lost_without_a_free_sea_lane()
    {
        var w = new World();
        int ship = w.DockUnit(UnitType.Caravel);
        w.Transit.SailToAmerica(ship);
        for (int i = 0; i < 5; i++) w.Transit.ProcessTurn(0);
        Assert.Empty(w.State.Units);
    }

    [Fact]
    public void Nearest_high_seas_sets_go_to()
    {
        var w = new World();
        w.SetSeaLane(13, 10);
        w.SetSeaLane(10, 6);
        int unit = w.Stacks.Create(w.Rules, UnitType.Caravel, 0, 10, 10);
        Assert.True(w.Transit.FindNearestHighSeas(unit, out int x, out int y));
        Assert.Equal((13, 10), (x, y));
        Assert.Equal(UnitOrders.GoTo, w.State.Units[unit].Orders);

        w.State.Players[0].Control = PlayerControl.Computer;     // 0x38716: computer nations get AI go-to 11
        w.State.Units[unit].Orders = UnitOrders.None;
        Assert.True(w.Transit.FindNearestHighSeas(unit, out _, out _));
        Assert.Equal((UnitOrders)11, w.State.Units[unit].Orders);
        Assert.Equal(EuropeTransit.HighSeasOrderTag, w.State.Units[unit].Byte07);
    }

    [Fact]
    public void Stacks_keep_links_consistent_after_delete()
    {
        var w = new World();
        int a = w.DockUnit(UnitType.Colonist);
        int b = w.DockUnit(UnitType.Soldier);
        int c = w.DockUnit(UnitType.Pioneer);
        Assert.Equal(new List<int> { c, b, a }, w.Stacks.UnitsAt(EuropeTiles.Docks, EuropeTiles.Docks));
        Assert.Equal(100, w.State.Units[c].Tools);
        w.Stacks.MoveToBottom(c);
        Assert.Equal(new List<int> { b, a, c }, w.Stacks.UnitsAt(EuropeTiles.Docks, EuropeTiles.Docks));
        w.Stacks.Delete(a);
        Assert.Equal(new List<int> { 0, 1 }, w.Stacks.UnitsAt(EuropeTiles.Docks, EuropeTiles.Docks));
        Assert.Equal(UnitType.Pioneer, w.State.Units[1].Type);
    }

    // ---------------------------------------------------------------- custom house, trade routes

    [Fact]
    public void Custom_house_exports_above_one_hundred_keeping_fifty()
    {
        var w = new World();
        w.Nation().TaxRate = 20;
        var c = w.AddColony(5, 5);
        c.Buildings[(int)Building.CustomHouse >> 3] |= (byte)(1 << ((int)Building.CustomHouse & 7));
        c.CustomHouseExports[0] = 1 << 1 | 1 << 2;
        c.Stock[1] = 130;
        c.Stock[2] = 99;
        c.Stock[3] = 300;
        var exports = w.CustomHouse.SellExports(0);
        var e = Assert.Single(exports);
        Assert.Equal((1, 80, 720, 144, 576), (e.Goods, e.Amount, e.Gross, e.Tax, e.Net));
        Assert.Equal(50, c.Stock[1]);
        Assert.Equal(576, w.Nation().Gold);
        Assert.Equal(10, w.Market.Bid(0, 1)); // no market update
    }

    private static void SetupRoute(World w, int routeIndex, short stop0, short stop1, Goods unload0, Goods load0)
    {
        var route = w.State.TradeRoutes[routeIndex];
        route.StopsUsed = 2;
        route.Stops[0].Colony = stop0;
        route.Stops[1].Colony = stop1;
        foreach (var s in new[] { route.Stops[0], route.Stops[1] })
        {
            s.Data[0] = 0x11;            // one unload, one load
            s.Data[4] = (byte)unload0;   // unload goods 0 (low nibble)
            s.Data[1] = (byte)load0;     // load goods 0 (low nibble)
        }
    }

    [Fact]
    public void Trade_route_in_europe_sells_then_buys_and_advances_stop()
    {
        var w = new World();
        w.Nation().Gold = 1000;
        w.AddColony(5, 5);
        SetupRoute(w, 3, TradeRouteRunner.EuropeStop, 0, Goods.Sugar, Goods.TradeGoods);
        int ship = w.DockUnit(UnitType.Caravel);
        var u = w.State.Units[ship];
        u.Orders = UnitOrders.TradeRoute;
        u.Specialty = (Job)3;
        UnitCargo.Load(w.Rules, u, Goods.Sugar, 200);

        var r = w.Routes.Execute(ship);

        Assert.Equal(TradeRouteRunner.Outcome.Serviced, r);
        Assert.Equal(0, UnitCargo.Amount(u, Goods.Sugar));
        Assert.Equal(100, UnitCargo.Amount(u, Goods.TradeGoods));
        Assert.Equal(1000 + 1800 - 1200, w.Nation().Gold);
        Assert.Equal(1, TradeRouteRunner.StopOf(u));
        Assert.Equal(12, u.Byte05);

        // Next step: heading for the colony from Europe sails for the New World.
        Assert.Equal(TradeRouteRunner.Outcome.SailedToAmerica, w.Routes.Execute(ship));
    }

    [Fact]
    public void Trade_route_at_colony_unloads_and_loads_most_valuable_stock()
    {
        var w = new World();
        var c = w.AddColony(5, 5);
        var route = w.State.TradeRoutes[0];
        route.StopsUsed = 2;
        route.Stops[0].Colony = 0;
        route.Stops[1].Colony = TradeRouteRunner.EuropeStop;
        route.Stops[0].Data[0] = 0x21;              // 1 unload, 2 loads
        route.Stops[0].Data[4] = (byte)Goods.Cloth;
        route.Stops[0].Data[1] = (byte)((byte)Goods.Furs | ((byte)Goods.Ore << 4));
        c.Stock[(int)Goods.Furs] = 60;
        c.Stock[(int)Goods.Ore] = 250;
        int wagon = w.Stacks.Create(w.Rules, UnitType.WagonTrain, 0, 5, 5);
        var u = w.State.Units[wagon];
        u.Orders = UnitOrders.TradeRoute;
        UnitCargo.Load(w.Rules, u, Goods.Cloth, 80);

        Assert.Equal(TradeRouteRunner.Outcome.Serviced, w.Routes.Execute(wagon));
        Assert.Equal(80, c.Stock[(int)Goods.Cloth]);
        Assert.Equal(Goods.Ore, u.GetCargoType(0));  // 9 × 250 beats 9 × 60
        Assert.Equal(100, u.CargoAmounts[0]);
        Assert.Equal(Goods.Ore, u.GetCargoType(1));   // ore still worth more than furs
        Assert.Equal(50, c.Stock[(int)Goods.Ore]);
        Assert.Equal(60, c.Stock[(int)Goods.Furs]);
    }

    [Fact]
    public void Trade_route_with_identical_stops_reports_loop()
    {
        var w = new World();
        w.AddColony(5, 5);
        var route = w.State.TradeRoutes[0];
        route.StopsUsed = 2;
        int wagon = w.Stacks.Create(w.Rules, UnitType.WagonTrain, 0, 5, 5);
        w.State.Units[wagon].Orders = UnitOrders.TradeRoute;
        Assert.Equal(TradeRouteRunner.Outcome.RouteLoop, w.Routes.Execute(wagon));
        w.State.Units[wagon].Orders = UnitOrders.GoTo;
        Assert.Equal(TradeRouteRunner.Outcome.NotOnRoute, w.Routes.Execute(wagon));
        Assert.Equal(UnitOrders.None, w.State.Units[wagon].Orders);
    }

    [Fact]
    public void Literal_sort_orders_values_and_carries_indices()
    {
        var rnd = new System.Random(5);
        for (int trial = 0; trial < 200; trial++)
        {
            var a = new ushort[16];
            var b = new byte[16];
            for (int i = 0; i < 16; i++)
            {
                a[i] = (ushort)(trial % 3 == 0 ? rnd.Next(4) : rnd.Next(65536));
                b[i] = (byte)i;
            }
            var original = (ushort[])a.Clone();
            TradeRouteRunner.SortAscending(16, a, b);
            for (int i = 0; i < 15; i++) Assert.True(a[i] <= a[i + 1]);
            for (int i = 0; i < 16; i++) Assert.Equal(original[b[i]], a[i]);
            Assert.Equal(16, b.Distinct().Count());
        }
    }
}
