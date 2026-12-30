using Colonization.Game.Logic;
using Colonization.Game.Logic.Natives;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Tests;

public class NativeLogicTests
{
    // ---------------------------------------------------------------- fixtures

    // @UNIT attack / holds / moves (thirds) per unit type 0..22.
    private static readonly int[] Attack = [0, 2, 0, 0, 3, 1, 0, 0, 0, 0, 0, 7, 0, 0, 2, 0, 8, 0, 4, 1, 2, 2, 3];
    private static readonly int[] Holds = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 1, 2, 4, 2, 4, 6, 0, 0, 0, 0];
    private static readonly int[] Moves = [3, 3, 3, 3, 12, 12, 3, 3, 3, 3, 3, 3, 3, 12, 12, 15, 24, 18, 18, 3, 3, 12, 12];

    private sealed class World
    {
        public required GameState State;
        public required WorldMap Map;
        public required NativeContext Ctx;
    }

    private static World Make(int seed = 1, long ticks = 1, byte terrain = TerrainCodes.Grassland, Difficulty diff = Difficulty.Conquistador)
    {
        var st = new GameState();
        for (int i = 0; i < 4; i++) st.Players[i].Control = i == 0 ? PlayerControl.Human : PlayerControl.Computer;
        st.Header.CurrentPlayer = 0;
        st.Header.ViewNation = 0;
        st.Header.HumanNation = 0;
        st.Header.Difficulty = diff;
        st.Header.GameFlags = 0;
        var map = new WorldMap(40, 40);
        for (int y = 0; y < 40; y++)
        for (int x = 0; x < 40; x++)
            map.SetRaw(x, y, terrain);
        var ctx = new NativeContext(st, map, new GameRandom((ushort)seed), Attack, Holds, () => ticks, Moves);
        return new World { State = st, Map = map, Ctx = ctx };
    }

    private static int AddVillage(World w, Tribe tribe, int x, int y, bool capital = false)
    {
        int s = w.Ctx.CreateSettlement((int)tribe + 4, x, y);
        if (capital) w.State.Settlements[s].Flags |= 4;
        w.State.Reports.Data80922[(int)tribe]++;
        return s;
    }

    private static void Meet(World w, int nation, Tribe tribe)
    {
        w.Ctx.SetRelation(nation, (int)tribe + 4, w.Ctx.Relation(nation, (int)tribe + 4) | 0x60);
        w.Ctx.SetRelation((int)tribe + 4, nation, w.Ctx.Relation((int)tribe + 4, nation) | 0x60);
    }

    private static int AddUnit(World w, UnitType type, int nation, int x, int y) => w.Ctx.CreateUnit(type, nation, x, y);

    /// <summary>Runs <paramref name="attempt"/> for successive timer values until it reports success.</summary>
    private static T Find<T>(Func<long, (bool Ok, T Value)> attempt)
    {
        for (long t = 0; t < 32768; t++)
        {
            var (ok, v) = attempt(t);
            if (ok) return v;
        }
        throw new InvalidOperationException("no seed produced the requested outcome");
    }

    // ---------------------------------------------------------------- alarm / tension

    [Theory]
    [InlineData(0, 0), InlineData(24, 0), InlineData(25, 1), InlineData(49, 1), InlineData(50, 2), InlineData(74, 2), InlineData(75, 3), InlineData(100, 3)]
    public void AttitudeThresholds(int tension, int attitude) => Assert.Equal(attitude, NativeContext.Attitude(tension));

    [Fact]
    public void AddTensionClampsAndHalvesForFranceAndPocahontas()
    {
        var w = Make();
        var tr = w.State.Tribes[(int)Tribe.Sioux];
        tr.Tension[0] = 10;
        tr.Tension[1] = 10;
        tr.Tension[2] = 10;
        w.State.Nations[2].SetFather(FoundingFather.Pocahontas, true);
        Assert.Equal(30, NativeAlarm.AddTension(w.Ctx, (int)Tribe.Sioux, 0, 20));
        Assert.Equal(20, NativeAlarm.AddTension(w.Ctx, (int)Tribe.Sioux, 1, 20));
        Assert.Equal(20, NativeAlarm.AddTension(w.Ctx, (int)Tribe.Sioux, 2, 20));
        Assert.Equal(90, NativeAlarm.AddTension(w.Ctx, (int)Tribe.Sioux, 0, 60));
        Assert.Equal(100, NativeAlarm.AddTension(w.Ctx, (int)Tribe.Sioux, 0, 60));
        Assert.Equal(0, NativeAlarm.AddTension(w.Ctx, (int)Tribe.Sioux, 0, -500));
        // Negative changes are never halved.
        tr.Tension[1] = 50;
        Assert.Equal(30, NativeAlarm.AddTension(w.Ctx, (int)Tribe.Sioux, 1, -20));
    }

    [Fact]
    public void FallingTensionCapsTheAlarmOfEveryVillage()
    {
        var w = Make();
        int a = AddVillage(w, Tribe.Sioux, 10, 10);
        int b = AddVillage(w, Tribe.Sioux, 20, 20);
        w.State.Settlements[a].Alarm[0] = 300;
        w.State.Settlements[b].Alarm[0] = 10;
        w.State.Tribes[(int)Tribe.Sioux].Tension[0] = 80;
        NativeAlarm.AddTension(w.Ctx, (int)Tribe.Sioux, 0, -20); // attitude 3 → 2: cap 0x60
        Assert.Equal(0x60, w.State.Settlements[a].Alarm[0]);
        Assert.Equal(10, w.State.Settlements[b].Alarm[0]);
        NativeAlarm.AddTension(w.Ctx, (int)Tribe.Sioux, 0, -40); // attitude 2 → 0: cap 0x20
        Assert.Equal(0x20, w.State.Settlements[a].Alarm[0]);
    }

    [Fact]
    public void FullTensionWithPeaceBurnsMissionsOnlyOnALowRoll()
    {
        bool sawBurn = false, sawKeep = false;
        for (int seed = 1; seed < 200 && !(sawBurn && sawKeep); seed++)
        {
            var w = Make(seed);
            int s = AddVillage(w, Tribe.Aztec, 10, 10);
            w.State.Settlements[s].Mission = 0;
            Meet(w, 0, Tribe.Aztec);
            w.State.Tribes[(int)Tribe.Aztec].Tension[0] = 95;
            var probe = new GameRandom((ushort)seed);
            int r = probe.Next(0, 10);
            NativeAlarm.AddTension(w.Ctx, (int)Tribe.Aztec, 0, 10);
            bool burned = w.State.Settlements[s].Mission == 0xFF;
            Assert.Equal(r <= w.Ctx.Difficulty + 1, burned);
            if (burned)
            {
                sawBurn = true;
                Assert.Contains(w.Ctx.Messages, m => m.Key == "INDIANBURN");
            }
            else sawKeep = true;
        }
        Assert.True(sawBurn && sawKeep);
    }

    [Fact]
    public void MissionAndMilitaryPressureFeedGoodwillAndAlarm()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Cherokee, 10, 10);
        var v = w.State.Settlements[s];
        v.Population = 1;
        v.Mission = 0x10; // Jesuit mission of nation 0
        v.Alarm[0] = 30;
        Meet(w, 1, Tribe.Cherokee);
        w.State.Header.GameFlags = 1; // skip the random goodwill roll
        w.State.Colonies.Add(new Colony { X = 13, Y = 10, Owner = (Nation)1, Population = 4 });
        AddUnit(w, UnitType.Dragoon, 1, 11, 10);
        NativeTurn.SettlementTurn(w.Ctx, s);
        var tr = w.State.Tribes[(int)Tribe.Cherokee];
        Assert.Equal(4, (sbyte)tr.Bytes36[0]);
        Assert.Equal(18, v.Alarm[0]);
        Assert.True(v.Alarm[1] > 0);
        Assert.True((sbyte)tr.Bytes36[1] < 0);
    }

    [Fact]
    public void GoodwillAccumulatorLowersTensionInStepsOfEight()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Cherokee, 10, 10);
        w.State.Header.GameFlags = 1;
        var tr = w.State.Tribes[(int)Tribe.Cherokee];
        tr.Tension[2] = 40;
        tr.Bytes36[2] = 17;
        NativeTurn.SettlementTurn(w.Ctx, s);
        Assert.Equal(38, tr.Tension[2]);
        Assert.Equal(1, tr.Bytes36[2]);
    }

    // ---------------------------------------------------------------- settlement / tribe turns

    [Fact]
    public void VillageGrowsAfterTwentyPopulationPoints()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Inca, 10, 10);
        var v = w.State.Settlements[s];
        w.State.Header.GameFlags = 1;
        v.Population = 2;
        v.Byte06 = 18;
        var r = NativeTurn.SettlementTurn(w.Ctx, s);
        Assert.True(r.Grew);
        Assert.Equal(3, v.Population);
        Assert.Equal(0, v.Byte06);
    }

    [Fact]
    public void LostBraveIsReplacedArmedAndMountedFromTribeStock()
    {
        var w = Make(diff: Difficulty.Discoverer);
        int s = AddVillage(w, Tribe.Sioux, 10, 10);
        var v = w.State.Settlements[s];
        w.State.Header.GameFlags = 1;
        v.Population = (byte)w.Ctx.PopulationMax(v);
        v.Flags |= 1;
        v.Byte06 = 19;
        var tr = w.State.Tribes[(int)Tribe.Sioux];
        tr.Bytes00[7] = 2;
        tr.Words0A[0] = 60;
        var r = NativeTurn.SettlementTurn(w.Ctx, s);
        Assert.False(r.Grew);
        Assert.True(r.NewBrave >= 0);
        Assert.Equal(UnitType.MountedWarriors, w.State.Units[r.NewBrave].Type);
        Assert.Equal(s, w.State.Units[r.NewBrave].Home);
        Assert.Equal(1, tr.Bytes00[7]); // Next(0, 0) always uses up the musket at Discoverer
        Assert.Equal(10, tr.Words0A[0]);
        Assert.Equal(0, v.Flags & 1);
    }

    [Fact]
    public void IdleBraveAtHomePicksUpMusketsAndHorses()
    {
        var w = Make(diff: Difficulty.Discoverer);
        AddVillage(w, Tribe.Apache, 10, 10);
        int u = AddUnit(w, UnitType.Braves, (int)Nation.Apache, 10, 10);
        var tr = w.State.Tribes[(int)Tribe.Apache];
        tr.Bytes00[7] = 1;
        tr.Words0A[0] = 30;
        Assert.True(NativeTurn.Idle(w.Ctx, u));
        Assert.Equal(UnitType.MountedWarriors, w.State.Units[u].Type);
        Assert.Equal(0, tr.Bytes00[7]);
        Assert.Equal(5, tr.Words0A[0]);
        Assert.Equal(12, w.State.Units[u].Byte05);
        // Away from home nothing changes.
        int away = AddUnit(w, UnitType.Braves, (int)Nation.Apache, 20, 20);
        tr.Bytes00[7] = 5;
        Assert.False(NativeTurn.Idle(w.Ctx, away));
    }

    [Fact]
    public void TribeTurnDecaysStocksAndBreedsHorses()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Arawak, 10, 10);
        w.State.Settlements[s].Population = 4;
        var tr = w.State.Tribes[(int)Tribe.Arawak];
        tr.Bytes00[2] = 1;
        tr.Words0A[2 + (int)Goods.Furs] = 5;
        tr.Words0A[2 + (int)Goods.Sugar] = -1;
        tr.Bytes00[8] = 3;
        tr.Words0A[0] = 0;
        var r = NativeTurn.TribeTurn(w.Ctx, (int)Tribe.Arawak);
        Assert.Single(r.Settlements);
        Assert.Equal(3, tr.Words0A[2 + (int)Goods.Furs]);
        Assert.Equal(0, tr.Words0A[2 + (int)Goods.Sugar]);
        Assert.Equal(3, tr.Words0A[0]);
        Assert.Equal((short)((int)Tribe.Arawak + 4), w.State.Header.CurrentPlayer);
    }

    [Fact]
    public void ForcedGrudgeDeclaresWarOnTheHuman()
    {
        var r = Find(t =>
        {
            var w2 = Make(seed: 7, ticks: t, diff: Difficulty.Viceroy);
            AddVillage(w2, Tribe.Aztec, 10, 10);
            var tr2 = w2.State.Tribes[(int)Tribe.Aztec];
            w2.State.Header.GameFlags = 1;
            w2.State.Header.Words4AE[0] = 1;
            tr2.Tension[1] = 50;
            tr2.Bytes00[3] = 0x40;
            tr2.Bytes00[7] = 9;
            tr2.Bytes00[8] = 7;
            var res = NativeTurn.TribeTurn(w2.Ctx, (int)Tribe.Aztec);
            return (res.Grudge, w2);
        });
        var t2 = r.State.Tribes[(int)Tribe.Aztec];
        Assert.Equal(100, t2.Tension[0]);
        Assert.Equal(0, t2.Tension[1]);
        Assert.Equal(4, t2.Bytes00[7]); // min(9, 1 dwelling) << 2
        Assert.Equal(1, t2.Bytes00[8]);
        Assert.NotEqual(0, t2.Bytes00[3] & 0x20);
        Assert.Contains(r.Ctx.Messages, m => m.Key == "INDIANGRUDGE");
    }

    [Fact]
    public void DestroyingTheLastVillageMakesTheTribeExtinct()
    {
        var w = Make();
        int a = AddVillage(w, Tribe.Tupi, 10, 10);
        AddVillage(w, Tribe.Tupi, 20, 20);
        int brave = AddUnit(w, UnitType.Braves, (int)Nation.Tupi, 11, 10);
        w.State.Units[brave].Home = (byte)a;
        var tr = w.State.Tribes[(int)Tribe.Tupi];
        tr.Bytes00[8] = 10;
        Assert.False(w.Ctx.DestroySettlement(a));
        Assert.Empty(w.State.Units);
        Assert.Equal(5, tr.Bytes00[8]);
        Assert.True(w.Ctx.DestroySettlement(0));
        Assert.NotEqual(0, tr.Bytes00[3] & 0x80);
        Assert.Equal(0, w.Map.FlagsAt(20, 20) & TerrainCodes.FlagSettlement);
    }

    // ---------------------------------------------------------------- land

    [Fact]
    public void LandPriceFollowsDistanceTensionCapitalAndMinuit()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Iroquois, 10, 10);
        Meet(w, 0, Tribe.Iroquois);
        var tr = w.State.Tribes[(int)Tribe.Iroquois];
        tr.Bytes00[2] = 2;
        // human: (0 + 2·2 + 2 − 1 + 6) × 65 × (att 0 + 1) / 2
        Assert.Equal(11 * 65 / 2, LandClaims.LandPrice(w.Ctx, s, 0, 11, 10));
        tr.Tension[0] = 60;
        Assert.Equal(11 * 65 * 3 / 2, LandClaims.LandPrice(w.Ctx, s, 0, 11, 10));
        w.State.Settlements[s].Flags |= 4;
        Assert.Equal((11 * 65 * 3 + (11 * 65 * 3 >> 1)) >> 1, LandClaims.LandPrice(w.Ctx, s, 0, 11, 10));
        // computer: (0 + 2 − 1 − 2 + 12) × 50 / 2
        // computer: (0 + 2 − 1 − 2 + 12) × 50, no tension factor, capital +½, halved
        Assert.Equal((550 + 275) >> 1, LandClaims.LandPrice(w.Ctx, s, 1, 11, 10));
        w.State.Nations[0].SetFather(FoundingFather.PeterMinuit, true);
        Assert.Equal(0, LandClaims.LandPrice(w.Ctx, s, 0, 11, 10));
    }

    [Fact]
    public void ClaimsBuyAndTakeLand()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Iroquois, 10, 10);
        w.State.Tribes[(int)Tribe.Iroquois].Bytes00[2] = 1;
        Assert.Equal(-1, LandClaims.ClaimingSettlement(w.Ctx, 0, 11, 10)); // not met yet
        Meet(w, 0, Tribe.Iroquois);
        Assert.Equal(s, LandClaims.ClaimingSettlement(w.Ctx, 0, 11, 10));
        Assert.Equal(-1, LandClaims.ClaimingSettlement(w.Ctx, 0, 12, 10)); // outside radius 1
        int price = LandClaims.LandPrice(w.Ctx, s, 0, 11, 10);
        w.State.Nations[0].Gold = price - 1;
        Assert.False(LandClaims.BuyLand(w.Ctx, s, 0, 11, 10));
        w.State.Nations[0].Gold = price;
        Assert.True(LandClaims.BuyLand(w.Ctx, s, 0, 11, 10));
        Assert.Equal(0, w.State.Nations[0].Gold);
        Assert.Equal(1, w.State.Tribes[(int)Tribe.Iroquois].Bytes00[5]);
        Assert.Equal(-1, LandClaims.ClaimingSettlement(w.Ctx, 0, 11, 10));
        // Seizing an adjacent tile: (diff+5)·2 + diff+5 = 21 at Conquistador.
        Assert.Equal(21, LandClaims.TakeLand(w.Ctx, s, 0, 10, 11));
        Assert.Equal(21, w.State.Tribes[(int)Tribe.Iroquois].Tension[0]);
        // Computer price (1 sale + level 1 − 1 − 2 + 12) × 50 / 2 = 275: buys only when 137 would remain.
        Assert.Equal(275, LandClaims.LandPrice(w.Ctx, s, 1, 10, 11));
        w.State.Nations[1].Gold = 412;
        Assert.True(LandClaims.AiShouldBuy(w.Ctx, s, 1, 10, 11));
        w.State.Nations[1].Gold = 411;
        Assert.False(LandClaims.AiShouldBuy(w.Ctx, s, 1, 10, 11));
    }

    // ---------------------------------------------------------------- village actions

    [Fact]
    public void MenuOffersActionsByUnitType()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Sioux, 10, 10);
        Meet(w, 0, Tribe.Sioux);
        int scout = AddUnit(w, UnitType.Scout, 0, 11, 10);
        int colonist = AddUnit(w, UnitType.Colonist, 0, 11, 11);
        int missionary = AddUnit(w, UnitType.Missionary, 0, 9, 10);
        int soldier = AddUnit(w, UnitType.Soldier, 0, 9, 9);
        int wagon = AddUnit(w, UnitType.WagonTrain, 0, 9, 11);
        Assert.Equal([VillageAction.SpeakWithChief, VillageAction.DemandTribute, VillageAction.Attack, VillageAction.Cancel],
            VillageActions.AvailableActions(w.Ctx, scout, s));
        Assert.Equal([VillageAction.LiveAmongNatives, VillageAction.Cancel], VillageActions.AvailableActions(w.Ctx, colonist, s));
        Assert.Equal([VillageAction.EstablishMission, VillageAction.InciteNatives, VillageAction.Cancel],
            VillageActions.AvailableActions(w.Ctx, missionary, s));
        Assert.Equal([VillageAction.Attack, VillageAction.DemandTribute, VillageAction.Cancel], VillageActions.AvailableActions(w.Ctx, soldier, s));
        Assert.Equal(VillageAction.Trade, VillageActions.AvailableActions(w.Ctx, wagon, s)[0]);
        w.State.Tribes[(int)Tribe.Sioux].Tension[0] = 80;
        Assert.Equal(VillageAction.Gift, VillageActions.AvailableActions(w.Ctx, wagon, s)[0]);
    }

    [Theory]
    [InlineData(80, 0, Tribe.Sioux, "VILLAGEWAR")]
    [InlineData(55, 0, Tribe.Sioux, "VILLAGEBAD")]
    [InlineData(30, 0, Tribe.Sioux, "VILLAGEMEDIUM")]
    [InlineData(0, 0x80, Tribe.Sioux, "VILLAGEMEDIUM")]
    [InlineData(0, 0, Tribe.Arawak, "VILLAGESAVAGE")]
    [InlineData(0, 0, Tribe.Sioux, "VILLAGEHAPPY")]
    public void GreetingDependsOnTensionAndAlarm(int tension, int alarm, Tribe tribe, string key)
    {
        var w = Make();
        int s = AddVillage(w, tribe, 10, 10);
        w.State.Tribes[(int)tribe].Tension[0] = (short)tension;
        w.State.Settlements[s].Alarm[0] = (short)alarm;
        int u = AddUnit(w, UnitType.Scout, 0, 11, 10);
        Assert.Equal(key, VillageActions.GreetingKey(w.Ctx, u, s));
    }

    [Fact]
    public void ShipsNeedContactAndCalmVillages()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Arawak, 10, 10);
        int ship = AddUnit(w, UnitType.Caravel, 0, 11, 10);
        Assert.Equal("", VillageActions.ShipRefusal(w.Ctx, ship, s));
        Meet(w, 0, Tribe.Arawak);
        Assert.Null(VillageActions.ShipRefusal(w.Ctx, ship, s));
        w.State.Settlements[s].Alarm[0] = 0x40;
        Assert.Equal("MADATSHIPS", VillageActions.ShipRefusal(w.Ctx, ship, s));
    }

    [Theory]
    [InlineData("CHIEFKILL")]
    [InlineData("CHIEFGUIDES")]
    [InlineData("CHIEFAREA")]
    [InlineData("CHIEFGIFT")]
    [InlineData("CHIEFBORED")]
    public void ScoutSpeaksWithChief(string key)
    {
        var w = Find(seed =>
        {
            var w = Make((int)seed + 1, ticks: seed);
            int s = AddVillage(w, Tribe.Arawak, 10, 10);
            Meet(w, 0, Tribe.Arawak);
            w.State.Tribes[(int)Tribe.Arawak].Tension[0] = (short)(key == "CHIEFBORED" ? 60 : 0);
            int u = AddUnit(w, UnitType.Scout, 0, 11, 10);
            var r = VillageActions.SpeakWithChief(w.Ctx, u, s);
            return (r.MessageKey == key, (w, r));
        });
        var (world, res) = w;
        switch (key)
        {
            case "CHIEFKILL":
                Assert.True(res.UnitLost);
                Assert.Empty(world.State.Units);
                break;
            case "CHIEFGUIDES":
                Assert.True(res.BecameSeasoned);
                Assert.Equal(Job.Scout, world.State.Units[0].Specialty);
                break;
            case "CHIEFGIFT":
                Assert.True(res.Gold > 0);
                Assert.Equal(res.Gold, world.State.Nations[0].Gold);
                Assert.Equal(0, res.Gold % 4);
                break;
            case "CHIEFAREA":
                Assert.True(res.RevealArea);
                break;
        }
        if (key != "CHIEFKILL")
        {
            Assert.Contains("CHIEFHOWDY", res.FollowUps);
            Assert.Equal(3, res.WantedGoods.Count);
        }
    }

    [Fact]
    public void CoronadoSavesTheScout()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Sioux, 10, 10);
        w.State.Tribes[(int)Tribe.Sioux].Tension[0] = 90;
        w.State.Nations[0].SetFather(FoundingFather.FranciscoCoronado, true);
        int u = AddUnit(w, UnitType.Scout, 0, 11, 10);
        Assert.Equal("CHIEFBORED", VillageActions.SpeakWithChief(w.Ctx, u, s).MessageKey);
        Assert.Single(w.State.Units);
    }

    [Theory]
    [InlineData("KILLWAGONS")]
    [InlineData("GRUDGEWAGONS")]
    [InlineData("MADATWAGONS")]
    public void WagonsApproachingAngryVillages(string key)
    {
        var (w, r) = Find(seed =>
        {
            var w = Make((int)seed + 1, ticks: seed);
            int s = AddVillage(w, Tribe.Sioux, 10, 10);
            w.State.Tribes[(int)Tribe.Sioux].Tension[0] = 90;
            int u = AddUnit(w, UnitType.WagonTrain, 0, 11, 10);
            var r = VillageActions.ApproachWithWagon(w.Ctx, u, s);
            return (r.MessageKey == key, (w, r));
        });
        Assert.Equal(key == "KILLWAGONS", r.UnitLost);
        Assert.Equal(key == "KILLWAGONS" ? 0 : 1, w.State.Units.Count);
    }

    [Fact]
    public void MissionaryEstablishesAMission()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Inca, 10, 10);
        Meet(w, 0, Tribe.Inca);
        int u = AddUnit(w, UnitType.Missionary, 0, 11, 10);
        w.State.Units[u].Specialty = (Job)0x18; // Jesuit missionary
        var r = VillageActions.EstablishMission(w.Ctx, u, s);
        Assert.StartsWith("MISSION", r.MessageKey);
        Assert.True(r.UnitLost);
        Assert.Equal(0x10, w.State.Settlements[s].Mission);
        Assert.Empty(w.State.Units);
    }

    [Theory]
    [InlineData("HERESY0")]
    [InlineData("HERESY1")]
    public void DenouncingAForeignMission(string key)
    {
        var (w, s) = Find(seed =>
        {
            var w = Make((int)seed + 1, ticks: seed);
            int s = AddVillage(w, Tribe.Inca, 10, 10);
            Meet(w, 0, Tribe.Inca);
            w.State.Settlements[s].Mission = 1;
            int u = AddUnit(w, UnitType.Missionary, 0, 11, 10);
            return (VillageActions.DenounceMission(w.Ctx, u, s).MessageKey == key, (w, s));
        });
        Assert.Equal(key == "HERESY0" ? 0 : 1, w.State.Settlements[s].Mission);
        Assert.Empty(w.State.Units);
    }

    [Theory]
    [InlineData("EXTORTLAUGH")]
    [InlineData("EXTORTSTUFF")]
    public void SoldierDemandsTribute(string key)
    {
        var (w, r) = Find(seed =>
        {
            var w = Make((int)seed + 1, ticks: seed);
            int s = AddVillage(w, Tribe.Inca, 10, 10);
            Meet(w, 0, Tribe.Inca);
            w.State.Colonies.Add(new Colony { X = 14, Y = 10, Owner = Nation.England });
            w.State.Reports.Words806C4[0] = 40;
            w.State.Reports.Data80912[(int)Tribe.Inca] = 40;
            int u = AddUnit(w, UnitType.Soldier, 0, 11, 10);
            var r = VillageActions.DemandTribute(w.Ctx, u, s);
            return (r.MessageKey == key, (w, r));
        });
        int t = w.State.Tribes[(int)Tribe.Inca].Tension[0];
        if (key == "EXTORTSTUFF")
        {
            Assert.True(r.Amount >= 10);
            Assert.Equal(r.Amount, w.State.Colonies[0].Stock[r.Goods]);
            Assert.Equal((w.Ctx.Difficulty + 1) * 2, t);
        }
        else Assert.Equal(w.Ctx.Difficulty + 1, t);
    }

    [Fact]
    public void InciteCostAndOutcome()
    {
        var w = Make();
        int s = AddVillage(w, Tribe.Aztec, 10, 10);
        Meet(w, 0, Tribe.Aztec);
        Meet(w, 2, Tribe.Aztec);
        w.State.Reports.Data80912[(int)Tribe.Aztec] = 80;
        int u = AddUnit(w, UnitType.Missionary, 0, 11, 10);
        // (0 + 75) × ((10 − 1)·2 + 1·8) = 1950
        Assert.Equal(1950, VillageActions.InciteCost(w.Ctx, u, s));
        Assert.Equal("NOCONTACT", VillageActions.InciteNatives(w.Ctx, u, s, 3).MessageKey);
        Assert.Equal("UNFORTUNATE", VillageActions.InciteNatives(w.Ctx, u, s, 2).MessageKey);
        w.State.Nations[0].Gold = 5000;
        var r = VillageActions.InciteNatives(w.Ctx, u, s, 2);
        Assert.Equal("INDIANWARFARE", r.MessageKey);
        Assert.Equal(3050, w.State.Nations[0].Gold);
        Assert.Equal(100, w.State.Tribes[(int)Tribe.Aztec].Tension[2]);
        Assert.Equal("ALREADYSMITE", VillageActions.InciteNatives(w.Ctx, u, s, 2).MessageKey);
    }

    [Fact]
    public void LivingAmongTheNativesTeachesOnce()
    {
        var (w, r) = Find(seed =>
        {
            var w = Make((int)seed + 1, ticks: seed);
            int s = AddVillage(w, Tribe.Cherokee, 10, 10);
            Meet(w, 0, Tribe.Cherokee);
            int u = AddUnit(w, UnitType.Colonist, 0, 11, 10);
            var r = VillageActions.LiveAmongNatives(w.Ctx, u, s);
            return (r.MessageKey == "LEARNDONE", (w, r));
        });
        Assert.True(r.Skill >= 0);
        Assert.Equal(r.Skill, (int)w.State.Units[0].Specialty);
        Assert.NotEqual(0, w.State.Settlements[0].Flags & 2);
        int other = AddUnit(w, UnitType.Colonist, 0, 11, 11);
        Assert.Equal("LEARNALREADY", VillageActions.LiveAmongNatives(w.Ctx, other, 0).MessageKey);
    }

    // ---------------------------------------------------------------- lost city rumours

    private static (World W, RumourResult R) Rumour(long ticks, byte terrain, UnitType type, Action<World>? setup = null, bool enter = true)
    {
        var w = Make(1, ticks, terrain);
        w.Ctx.RumourCounter = 10;
        w.State.Reports.PerNation806AC[2][0] = 20;
        w.State.Players[0].Byte30 = 0x40;
        int u = AddUnit(w, type, 0, 15, 15);
        setup?.Invoke(w);
        var r = LostCityRumours.Explore(w.Ctx, u, 15, 15, enter);
        return (w, r);
    }

    [Theory]
    [InlineData(LostCityRumours.FountainOfYouth)]
    [InlineData(LostCityRumours.Cibola)]
    [InlineData(LostCityRumours.SmallTreasure)]
    [InlineData(LostCityRumours.Vanished)]
    [InlineData(LostCityRumours.Nothing)]
    [InlineData(LostCityRumours.Trinkets)]
    [InlineData(LostCityRumours.BurialGround)]
    [InlineData(LostCityRumours.FreeColonist)]
    public void RumourOutcomes(int outcome)
    {
        byte terrain = outcome == LostCityRumours.Cibola ? (byte)TerrainCodes.Desert : (byte)TerrainCodes.Grassland;
        void Setup(World w)
        {
            if (outcome != LostCityRumours.BurialGround) return;
            AddVillage(w, Tribe.Sioux, 18, 18);
            Meet(w, 0, Tribe.Sioux);
        }
        var (w, r) = Find(t =>
        {
            var x = Rumour(t, terrain, UnitType.Colonist, Setup);
            return (x.R.Outcome == outcome, x);
        });
        Assert.Equal("LOSTCITY" + outcome, r.MessageKey);
        Assert.Equal(r.MessageKey, w.Ctx.Messages[0].Key);
        switch (outcome)
        {
            case LostCityRumours.FountainOfYouth:
                Assert.Equal(8, r.FountainImmigrants);
                break;
            case LostCityRumours.Cibola:
                Assert.InRange(r.TreasureAmount, 2100, 4000);
                Assert.Equal(UnitType.Treasure, w.State.Units[r.TreasureUnit].Type);
                Assert.Equal(1, w.Ctx.CibolaCounter);
                break;
            case LostCityRumours.SmallTreasure:
                Assert.InRange(r.Gold, 30, 240);
                Assert.Equal(r.Gold, w.State.Nations[0].Gold);
                break;
            case LostCityRumours.Trinkets:
                Assert.InRange(r.Gold, 8, 80);
                break;
            case LostCityRumours.Vanished:
                Assert.True(r.UnitLost);
                Assert.Empty(w.State.Units);
                break;
            case LostCityRumours.BurialGround:
                Assert.Equal((int)Tribe.Sioux, r.AngeredTribe);
                Assert.True(w.State.Tribes[(int)Tribe.Sioux].Tension[0] > 0);
                break;
            case LostCityRumours.FreeColonist:
                Assert.Equal(UnitType.Colonist, w.State.Units[r.NewUnit].Type);
                Assert.Equal(2, w.State.Units.Count);
                break;
            case LostCityRumours.Nothing:
                Assert.Equal(0, r.Gold);
                Assert.Single(w.State.Units);
                break;
        }
    }

    [Theory]
    [InlineData("BURIAL1")]
    [InlineData("BURIAL2")]
    [InlineData("BURIAL3")]
    public void FirstVanishingBecomesBurialMounds(string key)
    {
        var (w, r) = Find(t =>
        {
            var x = Rumour(t, TerrainCodes.Grassland, UnitType.Colonist, w => w.State.Players[0].Byte30 = 0);
            // Outcome 4 is also rolled directly; require the converted first "vanish" (flag now set).
            return (x.R.BurialKey == key && (x.W.State.Players[0].Byte30 & 0x40) != 0, x);
        });
        Assert.Equal(LostCityRumours.BurialMounds, r.Outcome);
        Assert.NotEqual(0, w.State.Players[0].Byte30 & 0x40);
        if (key == "BURIAL3") Assert.Equal(UnitType.Treasure, w.State.Units[r.TreasureUnit].Type);
        if (key == "BURIAL2") Assert.InRange(r.Gold, 30, 240);
    }

    [Fact]
    public void DesecratedMoundsEnrageTheNearestTribe()
    {
        var (w, r) = Find(t =>
        {
            var x = Rumour(t, TerrainCodes.Grassland, UnitType.Colonist, w =>
            {
                w.State.Players[0].Byte30 = 0;
                AddVillage(w, Tribe.Apache, 16, 15);
                Meet(w, 0, Tribe.Apache);
            });
            return (x.R.Desecrated, x);
        });
        Assert.Equal(100, w.State.Tribes[(int)Tribe.Apache].Tension[0]);
        Assert.Contains(w.Ctx.Messages, m => m.Key == "SCREWED");
        Assert.Equal((int)Tribe.Apache, r.AngeredTribe);
    }

    [Fact]
    public void DeSotoScoutsNeverFindNothingOrVanish()
    {
        for (long t = 0; t < 300; t++)
        {
            var (_, r) = Rumour(t, TerrainCodes.Grassland, UnitType.Scout, w => w.State.Nations[0].SetFather(FoundingFather.HernandoDeSoto, true));
            Assert.True(r.DeSoto);
            Assert.NotEqual(LostCityRumours.Nothing, r.Outcome);
            Assert.NotEqual(LostCityRumours.Vanished, r.Outcome);
        }
    }

    [Fact]
    public void RumoursAreDeterministicForAGivenTimer()
    {
        var a = Rumour(1234, TerrainCodes.Grassland, UnitType.Colonist).R;
        var b = Rumour(1234, TerrainCodes.Grassland, UnitType.Colonist).R;
        Assert.Equal(a.Outcome, b.Outcome);
        Assert.Equal(a.Gold, b.Gold);
    }

    // ---------------------------------------------------------------- placement

    [Fact]
    public void RandomMapPlacementSpreadsTribesWithBraves()
    {
        var w = Make(ticks: 99);
        var st = w.State;
        st.Header.StartParameter = 0;
        // Make a 58×72-like map out of a larger grassland continent with an ocean border.
        var map = new WorldMap(58, 72);
        for (int y = 0; y < 72; y++)
        for (int x = 0; x < 58; x++)
            map.SetRaw(x, y, (byte)(x < 3 || y < 3 || x > 54 || y > 68 ? TerrainCodes.Ocean : TerrainCodes.Grassland));
        var ctx = new NativeContext(st, map, new GameRandom(5), Attack, Holds, () => 99, Moves);
        int n = SettlementPlacement.Place(ctx, [0, 1, 2, 3, 0, 1, 2, 1]);
        Assert.InRange(n, 8, GameState.MaxSettlements);
        Assert.Equal(8, st.Settlements.Count(s => s.IsCapital));
        Assert.Equal(n, st.Units.Count(u => u.Type == UnitType.Braves));
        foreach (var u in st.Units)
        {
            Assert.InRange(u.X - st.Settlements[u.Home].X, -2, 2); // Next(-2, 2) per axis
            Assert.InRange(u.Y - st.Settlements[u.Home].Y, -2, 2);
        }
        for (int t = 0; t < 8; t++)
        {
            Assert.Equal(new[] { 0, 1, 2, 3, 0, 1, 2, 1 }[t], st.Tribes[t].Level);
            Assert.InRange(st.Tribes[t].Tension[0], 4, 18); // human: Next(0, 14) + difficulty·2
            Assert.InRange(st.Tribes[t].Tension[1], 0, 14);
        }
        for (int i = 0; i < n; i++)
        for (int j = i + 1; j < n; j++)
            Assert.True(NativeContext.Distance(st.Settlements[i].X - st.Settlements[j].X, st.Settlements[i].Y - st.Settlements[j].Y) > 1);
    }

    [Fact]
    public void AmericaMapUsesTribeSitesAndMarksTheFirstAsCapital()
    {
        var w = Make(ticks: 3);
        w.State.Header.StartParameter = 1;
        var sites = Enumerable.Range(0, 8)
            .Select(t => (IReadOnlyList<(int X, int Y)>)new List<(int, int)> { (5 + t * 4, 8), (5 + t * 4, 20), (0, 0) })
            .ToList();
        int n = SettlementPlacement.Place(w.Ctx, [0, 0, 0, 0, 0, 0, 0, 0], sites);
        Assert.Equal(16, n);
        Assert.Equal(8, w.State.Settlements.Count(s => s.IsCapital));
        Assert.All(w.State.Settlements.Where(s => s.IsCapital), s => Assert.True(s.Y < 14));
    }

    // ---------------------------------------------------------------- trade (FUN_00058b96)

    private sealed class Script(params int[] answers) : ITradeDecisions
    {
        private readonly Queue<int> _q = new(answers);
        private int Next() => _q.TryDequeue(out int v) ? v : 4;
        public int ChooseCargo(Unit unit) => Next();
        public int SellResponse(TradeOffer offer) => Next();
        public int ChooseBuy(IReadOnlyList<int> goods) => Next();
        public int BuyResponse(TradeOffer offer) => Next();
    }

    private sealed record TradeSetup(World W, int Village, int Wagon, int Goods);

    private static TradeSetup TradeWorld(long ticks = 7, int nation = 0, int amount = 100, int padUnits = 0, int goods = -1)
    {
        var w = Make(1, ticks);
        int s = AddVillage(w, Tribe.Sioux, 10, 10);
        Meet(w, nation, Tribe.Sioux);
        for (int i = 0; i < padUnits; i++) AddUnit(w, UnitType.Colonist, nation, 30, 30);
        int u = AddUnit(w, UnitType.WagonTrain, nation, 11, 10);
        if (goods < 0) goods = NativeTrade.WantedGoods(w.Ctx, s)[0];
        if (amount > 0)
        {
            var unit = w.State.Units[u];
            unit.HoldCount = 1;
            unit.SetCargoType(0, (Goods)goods);
            unit.CargoAmounts[0] = (byte)amount;
        }
        w.State.Nations[nation].Gold = 5000;
        return new TradeSetup(w, s, u, goods);
    }

    [Fact]
    public void TradeAcceptSellsThenBuysWithTheProceeds()
    {
        var t = TradeWorld();
        var w = t.W;
        var tr = w.State.Tribes[(int)Tribe.Sioux];
        int stock = tr.Words0A[2 + t.Goods];
        var r = NativeTrade.Trade(w.Ctx, t.Wagon, t.Village, 0, new Script(1, 1, 1));
        var vil = w.State.Settlements[t.Village];
        Assert.Equal("TRADE0", r.Offers[0].Key);
        Assert.Equal(r.Offers[0].Price, r.GoldReceived);
        Assert.Equal(100, r.AmountSold);
        Assert.Equal(stock + 100, tr.Words0A[2 + t.Goods]);
        Assert.Equal(t.Goods, vil.LastBought);
        Assert.Equal(0xFF, vil.Byte07);
        Assert.Equal("BUY0", r.Offers[1].Key);
        Assert.True(r.GoodsBought >= 0);
        Assert.True(r.GoldPaid >= 50);
        Assert.Equal(5000 + r.GoldReceived - r.GoldPaid, w.State.Nations[0].Gold);
        var wagon = w.State.Units[t.Wagon];
        Assert.Equal(1, wagon.HoldCount);
        Assert.Equal((Goods)r.GoodsBought, wagon.GetCargoType(0));
        Assert.Equal(100, wagon.CargoAmounts[0]);
        Assert.Equal(r.GoodsBought == (int)Goods.Rum ? 0xFF : r.GoodsBought, vil.LastSold);
    }

    [Fact]
    public void TradeLastBoughtUsesTheUnitIndexForMusketsAndHorses()
    {
        // Original bug (0x591f6): unit index 8 is mistaken for "horses" and the goods are not remembered.
        var t = TradeWorld(padUnits: 8);
        Assert.Equal(8, t.Wagon);
        NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script(1, 0));
        Assert.Equal(0xFF, t.W.State.Settlements[t.Village].LastBought);
    }

    [Fact]
    public void TradeHagglingRaisesTheOffer()
    {
        var r = Find(ticks =>
        {
            var t = TradeWorld(ticks);
            var res = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script(2, 1, 0));
            return (res.Offers.Count >= 2 && res.Offers[1].Key == "TRADE1", res);
        });
        Assert.True(r.Offers[1].Price > r.Offers[0].Price);
        Assert.Equal(r.Offers[1].Price, r.GoldReceived);
    }

    [Fact]
    public void TradeFailedHagglingInsultsTheVillage()
    {
        var (r, t) = Find(ticks =>
        {
            var t = TradeWorld(ticks);
            var res = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script(2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2));
            return (res.Messages.Any(m => m.Key == "BADHAGGLE0"), (res, t));
        });
        Assert.Equal(t.Goods, t.W.State.Settlements[t.Village].Byte07);
        Assert.DoesNotContain(r.Offers, o => o.Key.StartsWith("BUY"));
        Assert.Equal(1, t.W.State.Units[t.Wagon].HoldCount);
        // The same goods are now refused outright.
        var again = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script());
        Assert.Equal("BADHAGGLE1", Assert.Single(again.Messages).Key);
    }

    [Fact]
    public void TradeRefusesGoodsTheVillageJustTraded()
    {
        var t = TradeWorld();
        t.W.State.Settlements[t.Village].LastSold = (byte)t.Goods;
        var r = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script());
        var m = Assert.Single(r.Messages);
        Assert.Equal("BADCARGO", m.Key);
        Assert.Equal(t.Goods, m.Goods[0]);
        Assert.Equal(4, m.Goods.Count);
        Assert.Empty(r.Offers);
    }

    [Fact]
    public void TradeGiftLowersAlarm()
    {
        var t = TradeWorld(amount: 40);
        var vil = t.W.State.Settlements[t.Village];
        vil.Alarm[0] = 100;
        var r = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script(3, 0));
        Assert.True(r.Gift);
        Assert.Equal(0, r.GoldReceived);
        Assert.Equal(5000, t.W.State.Nations[0].Gold);
        Assert.Equal(20, vil.Alarm[0]);
        Assert.Equal(0, t.W.State.Units[t.Wagon].HoldCount);
    }

    [Fact]
    public void ComputerGivesGoodsAwayWhenTense()
    {
        var t = TradeWorld(nation: 1);
        t.W.State.Tribes[(int)Tribe.Sioux].Tension[1] = 60;
        t.W.State.Nations[1].Gold = 0;
        var r = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 1);
        Assert.True(r.Gift);
        Assert.Empty(r.Offers);
        Assert.Equal(-1, r.GoodsBought); // no gold to buy with
        Assert.Equal(0, t.W.State.Nations[1].Gold);
    }

    [Fact]
    public void TradeWithAnEmptyWagonAsksForGoodsFirst()
    {
        var t = TradeWorld(amount: 0);
        var r = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script());
        Assert.Equal("DEFICIT", r.Messages[^1].Key);
        Assert.Equal(-1, r.GoodsOffered);
    }

    [Fact]
    public void TradeNotEnoughGoldAngersTheVillage()
    {
        var t = TradeWorld(amount: 1);
        t.W.State.Nations[0].Gold = 0;
        var r = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script(1, 1, 1));
        Assert.True(r.GoldReceived < 50);
        var m = Assert.Single(r.Messages, x => x.Key == "NOTENOUGH");
        Assert.Equal(r.GoldReceived, m.Numbers[0]);
        Assert.Equal(-1, r.GoodsBought);
        Assert.Equal(r.GoldReceived, t.W.State.Nations[0].Gold);
    }

    [Fact]
    public void TradeBuyHagglingLowersThePrice()
    {
        var r = Find(ticks =>
        {
            var t = TradeWorld(ticks);
            var res = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script(1, 1, 2, 1));
            return (res.Offers.Any(o => o.Key == "BUY1"), res);
        });
        var b0 = r.Offers.First(o => o.Key == "BUY0");
        var b1 = r.Offers.First(o => o.Key == "BUY1");
        Assert.Equal(Math.Max(10, b0.Price - Math.Max(1, b0.Price >> 2)), b1.Price);
        Assert.Equal(b1.Price, r.GoldPaid);
    }

    [Fact]
    public void TradeFailedBuyHagglingStopsAllSales()
    {
        var (r, t) = Find(ticks =>
        {
            var t = TradeWorld(ticks);
            var res = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script(1, 1, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2, 2));
            return (res.Messages.Any(m => m.Key == "BADHAGGLE2"), (res, t));
        });
        Assert.Equal(-1, r.GoodsBought);
        Assert.Equal(0xFE, t.W.State.Settlements[t.Village].Byte07);
        // An empty wagon coming back is told the village will not sell.
        var again = NativeTrade.Trade(t.W.Ctx, t.Wagon, t.Village, 0, new Script());
        Assert.Equal("BADHAGGLE3", again.Messages[^1].Key);
    }

    // ---------------------------------------------------------------- contact (FUN_0006167e)

    // Terrain 2: the village grows more food than it eats; terrain 3: it needs food (demand 29, supply 17).
    private const byte FoodRich = 2, FoodPoor = 3;
    private const int Sioux = (int)Tribe.Sioux, SiouxNation = Sioux + 4;

    private sealed class Answers(params int[] answers) : IContactDecisions
    {
        private readonly Queue<int> _q = new(answers);
        public int Answer(ContactMessage message) => _q.TryDequeue(out int v) ? v : 1;
    }

    private sealed record ContactSetup(World W, int Village, int Brave, int Colony);

    /// <summary>A Sioux village at (10,10), a brave of it at (12,10) and a colony of <paramref name="nation"/> at (13,10).</summary>
    private static ContactSetup ContactWorld(int seed, byte terrain = FoodRich, int nation = 0, int tension = 0, int alarm = 0,
        int food = 50, bool colony = true, bool met = true)
    {
        var w = Make(seed, 1, terrain);
        int s = AddVillage(w, Tribe.Sioux, 10, 10);
        if (met) Meet(w, nation, Tribe.Sioux);
        int b = AddUnit(w, UnitType.Braves, SiouxNation, 12, 10);
        w.State.Units[b].Home = (byte)s;
        int c = -1;
        if (colony)
        {
            w.State.Colonies.Add(new Colony { X = 13, Y = 10, Owner = (Nation)nation, Population = 1 });
            c = w.State.Colonies.Count - 1;
            w.State.Colonies[c].Stock[0] = (short)food;
        }
        w.State.Tribes[Sioux].Tension[nation] = (short)tension;
        w.State.Settlements[s].Alarm[nation] = (short)alarm;
        return new ContactSetup(w, s, b, c);
    }

    private static ContactResult Contact(ContactSetup t, int nation = 0, IContactDecisions? answers = null, int unit = -1, int dir = 2) =>
        NativeContact.Meet(t.W.Ctx, nation, SiouxNation, unit < 0 ? t.Brave : unit, dir, answers);

    [Fact]
    public void FirstContactMakesPeace()
    {
        var t = ContactWorld(1, met: false, tension: 40);
        var r = Contact(t, answers: new Answers(1));
        Assert.Equal(ContactOutcome.Peace, r.Outcome);
        Assert.True(r.Returned);
        // INDIANCOME follows because the misaddressed tension word (a missing dwelling record) reads 0.
        Assert.Equal(["INDIANWELCOME", "INDIANPEACE", "INDIANCOME"], r.Messages.Select(m => m.Key));
        Assert.Equal(1, r.Messages[0].Numbers![0]);
        Assert.Equal(0x60, t.W.Ctx.Relation(0, SiouxNation));
        Assert.Equal(0x60, t.W.Ctx.Relation(SiouxNation, 0));
        Assert.Equal(20, t.W.State.Tribes[Sioux].Tension[0]);
        Assert.Equal(2, t.W.State.Tribes[Sioux].Words0A[18]);
    }

    [Fact]
    public void FirstContactShunRaisesTensionToTheMaximum()
    {
        var t = ContactWorld(1, met: false);
        var r = Contact(t, answers: new Answers(2));
        Assert.Equal(ContactOutcome.Shunned, r.Outcome);
        Assert.Equal(["INDIANWELCOME", "INDIANSHUN"], r.Messages.Select(m => m.Key));
        Assert.Equal(100, t.W.State.Tribes[Sioux].Tension[0]);
        Assert.Equal(0x20, t.W.Ctx.Relation(0, SiouxNation));
    }

    [Fact]
    public void ComputerFirstContactIsSilentPeace()
    {
        var t = ContactWorld(1, nation: 1, met: false);
        var r = Contact(t, nation: 1);
        Assert.Equal(ContactOutcome.Peace, r.Outcome);
        Assert.Empty(r.Messages);
        Assert.Equal(0x60, t.W.Ctx.Relation(1, SiouxNation));
    }

    [Fact]
    public void TenseTribeKeepsAway()
    {
        var t = ContactWorld(1, tension: 75, food: 10);
        var r = Contact(t);
        Assert.Equal(ContactOutcome.None, r.Outcome);
        Assert.False(r.Returned);
        Assert.Equal(10, t.W.State.Colonies[t.Colony].Stock[0]);
    }

    [Fact]
    public void FriendlyBravesBringFoodToAStarvingColony()
    {
        var t = ContactWorld(3, food: 10);
        var r = Contact(t);
        Assert.Equal(ContactOutcome.FoodGift, r.Outcome);
        Assert.Equal(75, t.W.State.Colonies[t.Colony].Stock[0]);
        Assert.Equal(65, r.Amount);
        Assert.Equal("INDIANGIVEFOOD", Assert.Single(r.Messages).Key);
        Assert.Equal(2, t.W.State.Tribes[Sioux].Words0A[18]);
        Assert.Equal(3, t.W.State.Units[t.Brave].Byte05);   // FUN_000250e4: the brave's moves are spent
    }

    [Fact]
    public void FriendlyBravesBringGoodsTheyHavePlentyOf()
    {
        var t = ContactWorld(5, terrain: FoodPoor, food: 50);
        var r = Contact(t);
        Assert.Equal(ContactOutcome.GoodsGift, r.Outcome);
        // Supply ranking: cloth (11), cotton (3), then the last zero-weight goods (muskets); amounts read Supply[15..13] = 0.
        Assert.Contains(r.Goods, new[] { 11, 3, 15 });
        Assert.Equal(5, r.Amount);
        Assert.Equal(5, t.W.State.Colonies[t.Colony].Stock[r.Goods]);
        Assert.Equal("INDIANGIVESTUFF", r.Messages[0].Key);
    }

    [Fact]
    public void MissionConvertJoinsTheColony()
    {
        var t = Find(seed =>
        {
            var c = ContactWorld((int)seed, food: 10);
            c.W.State.Settlements[c.Village].Mission = 0x10;
            var r = Contact(c);
            return (r.Outcome == ContactOutcome.Convert, (c, r));
        });
        var (setup, res) = t;
        var u = setup.W.State.Units[res.NewUnit];
        Assert.Equal(UnitType.Colonist, u.Type);
        Assert.Equal((13, 10, 0), (u.X, u.Y, u.NationByte & 0x0F));
        Assert.Equal((Job)0x1B, u.Specialty);
        Assert.Equal("INDIANSCONVERT", res.Messages[0].Key);
        // Without a convert the same visit is a food gift.
        var other = Find(seed =>
        {
            var c = ContactWorld((int)seed, food: 10);
            c.W.State.Settlements[c.Village].Mission = 0x10;
            var r = Contact(c);
            return (r.Outcome != ContactOutcome.Convert, r);
        });
        Assert.Equal(ContactOutcome.FoodGift, other.Outcome);
    }

    [Fact]
    public void BeggingForFoodGivenLowersTensionAndThenVisits()
    {
        var (t, r) = Find(seed =>
        {
            var c = ContactWorld((int)seed, terrain: FoodPoor, food: 200, tension: 30);
            var res = Contact(c, answers: new Answers(2));
            return (res.FoodBegged, (c, res));
        });
        Assert.Equal(100, r.FoodGiven);
        Assert.Equal("INDIANBEGFOOD", r.Messages[0].Key);
        Assert.Equal([100, 200], r.Messages[0].Numbers!);
        Assert.Equal(25, t.W.State.Tribes[Sioux].Tension[0]);
        Assert.Equal(ContactOutcome.GoodsGift, r.Outcome);
        Assert.Equal(100, t.W.State.Colonies[t.Colony].Stock[0]);
    }

    [Fact]
    public void BeggingForFoodRefusedRaisesAlarmAndHitsTheNextTribesRecord()
    {
        var (t, r) = Find(seed =>
        {
            var c = ContactWorld((int)seed, terrain: FoodPoor, food: 200, alarm: 0);
            var res = Contact(c, answers: new Answers(1));
            return (res.FoodBegged, (c, res));
        });
        Assert.Equal(0, r.FoodGiven);
        Assert.True(r.Returned);
        Assert.Equal(200, t.W.State.Colonies[t.Colony].Stock[0]);
        Assert.Equal(0, t.W.State.Tribes[Sioux].Tension[0]);
        // FUN_0005b4ae(tribe, tribeNation): the word 0x46 + 2*10 of the Sioux record is the Tupi record's word at +0x0C.
        // Conquistador: ((2 + 1) >> 1) + 1 = 2, halved for a friendly brave.
        Assert.Equal(1, t.W.State.Tribes[(int)Tribe.Tupi].Words0A[1]);
    }

    [Fact]
    public void ComputerPaysHorseDemandAndTheBraveMounts()
    {
        var t = ContactWorld(1, nation: 1, food: 10);
        t.W.State.Tribes[Sioux].Words0A[18 + 1] = 1;
        t.W.State.Colonies[t.Colony].Stock[(int)Goods.Horses] = 50;
        var r = Contact(t, nation: 1);
        Assert.Equal(ContactOutcome.CityDemand, r.Outcome);
        Assert.Equal((int)Goods.Horses, r.Goods);
        Assert.Contains(r.Amount, new[] { 50, 25 });
        Assert.True(r.DemandPaid);
        Assert.Equal(50 - r.Amount, t.W.State.Colonies[t.Colony].Stock[(int)Goods.Horses]);
        Assert.Equal(UnitType.MountedBraves, t.W.State.Units[t.Brave].Type);
        Assert.Equal(1, t.W.State.Tribes[Sioux].Bytes00[8]);
        Assert.Empty(r.Messages);
    }

    [Fact]
    public void ComputerWithSoldiersRefusesDemand()
    {
        var t = ContactWorld(1, nation: 1, food: 10, alarm: 20);
        t.W.State.Tribes[Sioux].Words0A[18 + 1] = 1;
        t.W.State.Colonies[t.Colony].Stock[(int)Goods.Horses] = 50;
        AddUnit(t.W, UnitType.Soldier, 1, 13, 10);
        var r = Contact(t, nation: 1);
        Assert.Equal(ContactOutcome.CityDemand, r.Outcome);
        Assert.False(r.DemandPaid);
        Assert.Equal(20 + 128, t.W.State.Settlements[t.Village].Alarm[1]);
        Assert.Equal(50, t.W.State.Colonies[t.Colony].Stock[(int)Goods.Horses]);
    }

    [Fact]
    public void HumanPaysMusketDemandAndTheBraveArms()
    {
        var t = ContactWorld(1, food: 10);
        t.W.State.Tribes[Sioux].Words0A[18] = 1;
        t.W.State.Colonies[t.Colony].Stock[(int)Goods.Muskets] = 100;
        var r = Contact(t, answers: new Answers(2));
        Assert.Equal("INDIANCITY", Assert.Single(r.Messages).Key);
        Assert.Equal((int)Goods.Muskets, r.Goods);
        Assert.True(r.DemandPaid);
        Assert.Equal(UnitType.ArmedBraves, t.W.State.Units[t.Brave].Type);
    }

    [Fact]
    public void TenseButCalmBravesOnlyComment()
    {
        var t = ContactWorld(1, tension: 60, alarm: 40);
        var r = Contact(t);
        Assert.Equal(ContactOutcome.Comment, r.Outcome);
        Assert.False(r.Returned);
        Assert.Equal("INDIANCOMMENT", Assert.Single(r.Messages).Key);
        Assert.Equal(0, t.W.State.Settlements[t.Village].Alarm[0]);
    }

    [Fact]
    public void WagonCargoDemandedAndHandedOver()
    {
        var t = ContactWorld(1, nation: 1, tension: 40, colony: false);
        t.W.State.Tribes[Sioux].Words0A[18 + 1] = 1;
        t.W.State.Nations[1].MarketBytes[(int)Goods.Cloth] = 5;
        int wagon = AddUnit(t.W, UnitType.WagonTrain, 1, 13, 10);
        var wu = t.W.State.Units[wagon];
        wu.HoldCount = 1;
        wu.SetCargoType(0, Goods.Cloth);
        wu.CargoAmounts[0] = 100;
        var r = Contact(t, nation: 1);
        Assert.Equal(ContactOutcome.WagonDemand, r.Outcome);
        Assert.Equal(((int)Goods.Cloth, 100), (r.Goods, r.Amount));
        Assert.True(r.DemandPaid);
        Assert.Equal(0, wu.HoldCount);
        // −(100 × (5 − 1) × 4 / 100) = −16.
        Assert.Equal(24, t.W.State.Tribes[Sioux].Tension[1]);
    }

    [Fact]
    public void EuropeanMovingNextToBravesStartsNothing()
    {
        var t = ContactWorld(1, colony: false);
        int col = AddUnit(t.W, UnitType.Colonist, 0, 11, 10);
        var r = Contact(t, unit: col, dir: 2);
        Assert.Equal(ContactOutcome.None, r.Outcome);
        Assert.False(r.Returned);
    }

    // ---------------------------------------------------------------- brave AI (FUN_00056310)

    private sealed class FakeBraveServices(World w) : INativeUnitServices
    {
        public readonly List<(int Unit, int X, int Y)> Moves = [];
        public readonly List<(int Unit, int Nation)> Meetings = [];
        public int Step = -1;
        public bool SpendOnMove = true;
        public int NextStep(int unit) => Step;
        public void Move(int unit, int x, int y)
        {
            Moves.Add((unit, x, y));
            if (SpendOnMove) w.State.Units[unit].Byte05 = (byte)w.Ctx.MovesOf(w.State.Units[unit]);
        }
        public void MeetForeign(int unit, int x, int y, int nation) => Meetings.Add((unit, nation));
    }

    private sealed record BraveSetup(World W, int Village, int Brave, FakeBraveServices Services);

    /// <summary>A Sioux village at (10,10) with a brave at (<paramref name="bx"/>,10); all land unowned.</summary>
    private static BraveSetup BraveWorld(int seed = 1, int bx = 11, int[]? defense = null)
    {
        var st = new GameState();
        for (int i = 0; i < 4; i++) st.Players[i].Control = i == 0 ? PlayerControl.Human : PlayerControl.Computer;
        st.Header.HumanNation = 0;
        st.Header.Difficulty = Difficulty.Conquistador;
        st.Header.Turn = 10;
        var map = new WorldMap(40, 40);
        for (int y = 0; y < 40; y++)
        for (int x = 0; x < 40; x++)
        {
            map.SetRaw(x, y, TerrainCodes.Grassland);
            map.SetOwner(x, y, -1);
        }
        var ctx = new NativeContext(st, map, new GameRandom((ushort)seed), Attack, Holds, () => 1, Moves, defense);
        var w = new World { State = st, Map = map, Ctx = ctx };
        int s = AddVillage(w, Tribe.Sioux, 10, 10);
        int b = AddUnit(w, UnitType.Braves, SiouxNation, bx, 10);
        st.Units[b].Home = (byte)s;
        return new BraveSetup(w, s, b, new FakeBraveServices(w));
    }

    private static int Dir(int dx, int dy)
    {
        for (int d = 0; d < 8; d++)
            if (Directions.Dx8(d) == dx && Directions.Dy8(d) == dy) return d;
        throw new ArgumentException("no such direction");
    }

    private static void Flood(World w, int cx, int cy)
    {
        for (int d = 0; d < 8; d++) w.Map.SetRaw(cx + Directions.Dx8(d), cy + Directions.Dy8(d), TerrainCodes.Ocean);
    }

    [Fact]
    public void BraveWithoutAValidHomeIsDeleted()
    {
        var t = BraveWorld();
        t.W.State.Units[t.Brave].Home = 0xFF;
        var d = NativeUnitAi.Move(t.W.Ctx, t.Brave, t.Services);
        Assert.True(d.Deleted);
        Assert.Empty(t.Services.Moves);
        Assert.Equal(-1, t.W.Ctx.Stacks.Top(11, 10));
    }

    [Fact]
    public void HatedLoneColonistIsAttacked()
    {
        for (int seed = 1; seed < 20; seed++)
        {
            var t = BraveWorld(seed);
            AddUnit(t.W, UnitType.Colonist, 0, 12, 10);
            t.W.State.Tribes[Sioux].Tension[0] = 100;
            var d = NativeUnitAi.Move(t.W.Ctx, t.Brave, t.Services);
            Assert.True(d.Attack);
            Assert.Equal(Dir(1, 0), d.Direction);
            Assert.Equal(0, d.TargetNation);
            Assert.True(d.Flags.HasFlag(BraveMoveFlags.Occupied | BraveMoveFlags.Hated | BraveMoveFlags.Alarmed));
            Assert.Equal([(t.Brave, 12, 10)], t.Services.Moves);
            // Words0A[18]: the tribe has raided England.
            Assert.Equal(1, t.W.State.Tribes[Sioux].Words0A[18]);
        }
    }

    [Fact]
    public void CalmTribeLeavesALoneColonistAlone()
    {
        var t = BraveWorld();
        AddUnit(t.W, UnitType.Colonist, 0, 12, 10);
        var d = NativeUnitAi.Move(t.W.Ctx, t.Brave, t.Services);
        Assert.False(d.Attack);
        Assert.NotEqual(Dir(1, 0), d.Direction);
    }

    [Fact]
    public void AttackNeedsThreeMovesLeft()
    {
        var t = BraveWorld();
        AddUnit(t.W, UnitType.Colonist, 0, 12, 10);
        t.W.State.Tribes[Sioux].Tension[0] = 100;
        t.W.State.Units[t.Brave].Byte05 = 1;
        var d = NativeUnitAi.Move(t.W.Ctx, t.Brave, t.Services);
        Assert.Equal(8, d.Direction);
        Assert.Empty(t.Services.Moves);
        Assert.Equal(t.W.Ctx.MovesOf(t.W.State.Units[t.Brave]), t.W.State.Units[t.Brave].Byte05);
        Assert.Equal(1, t.W.State.Tribes[Sioux].Words0A[18]);
    }

    [Fact]
    public void TribeToldToStopDoesNotRaid()
    {
        var t = BraveWorld();
        AddUnit(t.W, UnitType.Colonist, 0, 12, 10);
        t.W.State.Tribes[Sioux].Tension[0] = 100;
        t.W.State.Tribes[Sioux].Words0A[18] = 2;
        var d = NativeUnitAi.Move(t.W.Ctx, t.Brave, t.Services);
        Assert.Equal(8, d.Direction);
        Assert.Empty(t.Services.Moves);
        Assert.Equal(2, t.W.State.Tribes[Sioux].Words0A[18]);
    }

    [Fact]
    public void AttackOnTheHumanPostsIndianSurprise()
    {
        var t = BraveWorld();
        AddUnit(t.W, UnitType.Colonist, 0, 12, 10);
        t.W.State.Colonies.Add(new Colony { X = 20, Y = 10, Owner = Nation.England, Population = 1 });
        t.W.State.Tribes[Sioux].Tension[0] = 100;
        var d = NativeUnitAi.Move(t.W.Ctx, t.Brave, t.Services);
        Assert.True(d.Attack);
        Assert.Equal(0, d.SurpriseColony);
        Assert.Contains(t.W.Ctx.Messages, m => m.Key == "INDIANSURPRISE");
    }

    [Fact]
    public void BraveAtHomeStaysAndTakesMusketsAndHorses()
    {
        var t = BraveWorld(bx: 10);
        Flood(t.W, 10, 10);
        var tr = t.W.State.Tribes[Sioux];
        tr.Bytes00[7] = 3;
        tr.Words0A[0] = 30;
        var d = NativeUnitAi.Move(t.W.Ctx, t.Brave, t.Services);
        var u = t.W.State.Units[t.Brave];
        Assert.Equal(8, d.Direction);
        Assert.Equal(UnitType.ArmedBraves + 2, u.Type);
        Assert.Equal(5, tr.Words0A[0]);
        Assert.Equal((UnitOrders)5, u.Orders);
        Assert.Equal(t.W.Ctx.MovesOf(u), u.Byte05);
        Assert.Empty(t.Services.Moves);
    }

    [Fact]
    public void PendingVisitMeetsTheNeighbour()
    {
        var t = BraveWorld(bx: 20);
        Flood(t.W, 20, 10);
        t.W.Map.SetRaw(21, 10, TerrainCodes.Grassland);
        AddUnit(t.W, UnitType.Colonist, 1, 21, 10);
        var u = t.W.State.Units[t.Brave];
        u.Byte04 |= 8;
        var d = NativeUnitAi.Move(t.W.Ctx, t.Brave, t.Services);
        Assert.True(d.Met);
        Assert.Equal(8, d.Direction);
        Assert.Equal([(t.Brave, 1)], t.Services.Meetings);
        Assert.Equal(0, u.Byte04 & 8);
        Assert.Equal(t.W.Ctx.MovesOf(u), u.Byte05);
    }

    [Fact]
    public void BraveHeadsForANearbyColonyAfterWaiting()
    {
        var t = BraveWorld(bx: 20);
        Flood(t.W, 20, 10);
        t.W.State.Colonies.Add(new Colony { X = 12, Y = 10, Owner = Nation.France, Population = 4 });
        t.W.State.Header.Turn = 200; // the brave was created on turn 10
        t.Services.Step = Dir(-1, 0);
        var d = NativeUnitAi.Move(t.W.Ctx, t.Brave, t.Services);
        var u = t.W.State.Units[t.Brave];
        Assert.True(d.GoTo);
        Assert.Equal(Dir(-1, 0), d.Direction);
        Assert.Equal((12, 10), ((int)u.DestX, (int)u.DestY));
        Assert.Equal([(t.Brave, 19, 10)], t.Services.Moves);
    }

    [Fact]
    public void MoveLoopStopsAUnitAfterTwentyTries()
    {
        var t = BraveWorld();
        AddUnit(t.W, UnitType.Braves, SiouxNation, 30, 30);
        t.W.State.Units[^1].Home = (byte)t.Village;
        t.Services.SpendOnMove = false;
        var list = NativeUnitAi.MoveAll(t.W.Ctx, Sioux, t.Services);
        // Nothing invites a brave to stay, so each tries 20 moves that the fake never carries out.
        Assert.Equal(40, list.Count);
        Assert.All(list, d => Assert.InRange(d.Direction, 0, 7));
        Assert.Equal(20, t.Services.Moves.Count(m => m.Unit == t.Brave));
        Assert.All(t.W.State.Units.Where(u => (u.NationByte & 0x0F) == SiouxNation),
            u => Assert.Equal(t.W.Ctx.MovesOf(u), u.Byte05));
    }

    [Fact]
    public void MoveLoopMovesEveryBraveOnce()
    {
        var t = BraveWorld();
        AddUnit(t.W, UnitType.Braves, SiouxNation, 30, 30);
        t.W.State.Units[^1].Home = (byte)t.Village;
        AddUnit(t.W, UnitType.Colonist, 0, 5, 5);
        var list = NativeUnitAi.MoveAll(t.W.Ctx, Sioux, t.Services);
        Assert.Equal(2, list.Count);
        Assert.Equal(SiouxNation, t.W.State.Header.CurrentPlayer);
    }

    [Fact]
    public void DefenseStrengthBonuses()
    {
        int[] defense = [1, 1, 0, 0, 2, 1, 0, 0, 0, 0, 0, 5, 1, 1, 1, 2, 6, 4, 8, 1, 1, 1, 2];
        var t = BraveWorld(defense: defense);
        var ctx = t.W.Ctx;
        // Brave in its own (non-capital, level 0) village: bonus 2 → 8 · 6 / 4.
        int home = AddUnit(t.W, UnitType.Braves, SiouxNation, 10, 10);
        Assert.Equal(12, NativeUnitAi.DefenseStrength(ctx, home, t.Brave));
        t.W.State.Settlements[t.Village].Flags |= 4; // capital: 4
        Assert.Equal(16, NativeUnitAi.DefenseStrength(ctx, home, t.Brave));
        // Soldier in the open, attacked by a brave: no terrain bonus; fortified +2.
        int soldier = AddUnit(t.W, UnitType.Soldier, 0, 15, 15);
        Assert.Equal(8, NativeUnitAi.DefenseStrength(ctx, soldier, t.Brave));
        t.W.State.Units[soldier].Orders = (UnitOrders)6;
        Assert.Equal(12, NativeUnitAi.DefenseStrength(ctx, soldier, t.Brave));
        Assert.Equal(soldier, NativeUnitAi.ChooseDefender(ctx, soldier, t.Brave));
    }

    [Fact]
    public void TribeTurnRunsTheMoveLoopWhenGivenServices()
    {
        var t = BraveWorld();
        var r = NativeTurn.TribeTurn(t.W.Ctx, Sioux, t.Services);
        Assert.NotNull(r.Braves);
        Assert.Contains(r.Braves!, d => d.Direction >= 0);
    }
}
