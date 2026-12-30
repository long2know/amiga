using Colonization.Game.Logic;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using RulesUnitType = Colonization.Game.Rules.UnitTypeInfo;
using UnitType = Colonization.Game.State.UnitType;

namespace Colonization.Game.Tests;

public class UnitLogicTests
{
    private const byte Plains = 2, Forest = 10, Ocean = 0x19, Hills = 0x1C;

    private sealed class FakeServices : IUnitServices
    {
        public readonly List<string> Messages = [];
        public int Answer = 1;
        public int SailedToEurope = -1;
        public long Ticks => 1;
        public void Message(string key, int unit) => Messages.Add(key);
        public int Choose(string key, int unit)
        {
            Messages.Add(key);
            return Answer;
        }
        public bool EnterVillage(int unit, int x, int y) => false;
        public bool EnterForeignColony(int unit, int colony) => false;
        public bool ConfirmAttack(int unit, int x, int y, int defender) => false;
        public void Attack(int unit, int x, int y, bool visible) { }
        public int TribeAttitude(int tribe, int nation) => 100;
        public void MeetTribe(int tribe) { }
        public void ExploreRumour(int unit, int x, int y) { }
        public void MeetForeign(int unit, int x, int y, int nation) { }
        public void TreasureArrived(int nation, int unit) { }
        public void OpenColony(int colony) { }
        public void ArrivedInColony(int unit, int colony) { }
        public void Hint(int id) { }
        public void ColonySeen(int colony, int nation) { }
        public void PacificSighted() { }
        public void LandHo() { }
        public void SailToEurope(int unit, bool announce) => SailedToEurope = unit;
        public void AnimateMove(int unit, int fromX, int fromY, int x, int y) { }
        public void Redraw(int x, int y, int w, int h) { }
        public void ShowUnit(int unit) { }
        public void PioneerColonyBonus(int unit, int x, int y, bool road) { }
        public void WorkOnNativeLand(int unit, int x, int y, bool road) { }
    }

    private sealed class World
    {
        public readonly GameState State = new();
        public readonly WorldMap Map = new(16, 16);
        public readonly FakeServices Services = new();
        public readonly UnitContext Context;
        public readonly UnitStacks Stacks;
        public readonly PathFinder Path;
        public readonly UnitSight Sight;
        public readonly UnitMover Mover;
        public readonly GoTo GoTo;
        public readonly PioneerWork Pioneer;
        public readonly UnitCommands Commands;

        public World()
        {
            var units = new RulesUnitType[GameRules.UnitCount];
            for (int t = 0; t < units.Length; t++)
            {
                bool ship = t is >= 13 and <= 18;
                sbyte holds = t switch { 12 => 2, 13 => 2, 14 => 4, 15 => 6, 16 => 2, 17 => 4, 18 => 6, _ => 0 };
                units[t] = new RulesUnitType(t, $"Unit{t}", 0, ship ? (sbyte)12 : (sbyte)3, t == 1 ? (sbyte)2 : (sbyte)0,
                    ship ? (sbyte)2 : (sbyte)1, holds, ship ? (sbyte)6 : (sbyte)1, 0, 0, 0, 0, 0);
            }
            var terrain = new TerrainType[0x1D];
            for (int t = 0; t < terrain.Length; t++)
            {
                sbyte cost = t is >= 8 and < 24 || t == Hills ? (sbyte)2 : (sbyte)1;
                terrain[t] = new TerrainType(t, $"T{t}", cost, 0, 3, 0, 0, new sbyte[9]);
            }
            for (int i = 0; i < Map.Areas.Length; i++) Map.Areas[i] = 0xF1;
            for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++) Map.SetRaw(x, y, Plains);
            State.Players[0].Control = PlayerControl.Human;
            for (int n = 1; n < 4; n++) State.Players[n].Control = PlayerControl.Computer;
            State.Header.ViewNation = 0;
            Context = new UnitContext(State, Map, units, terrain, new GameRandom(42));
            Stacks = new UnitStacks(Context);
            Path = new PathFinder(Context);
            Sight = new UnitSight(Context, Stacks, Services);
            Mover = new UnitMover(Context, Stacks, Sight, Services);
            GoTo = new GoTo(Context, Stacks, Path, Mover, Services);
            Pioneer = new PioneerWork(Context, Stacks, Services);
            Commands = new UnitCommands(Context, Stacks, Mover, GoTo, Pioneer, Services);
        }

        public int Add(UnitType type, int nation, int x, int y)
        {
            var u = new Unit { Type = type, NationByte = (byte)nation, Byte0B = 0xFF };
            State.Units.Add(u);
            int i = State.Units.Count - 1;
            Stacks.Place(i, x, y);
            return i;
        }

        public void Water(int x, int y) => Map.SetRaw(x, y, Ocean);
    }

    // ---------------------------------------------------------------- pathfinding

    [Theory]
    [InlineData(3, 0, 3)]
    [InlineData(3, 2, 4)]
    [InlineData(-2, -2, 3)]
    [InlineData(0, -5, 5)]
    public void DistanceIsMaxPlusHalfMin(int dx, int dy, int expected) =>
        Assert.Equal(expected, PathFinder.Distance(dx, dy));

    [Fact]
    public void DirectionOfMatchesDirectionTables()
    {
        for (int d = 0; d < 8; d++)
            Assert.Equal(d, PathFinder.DirectionOf(Directions.Dx8(d) * 3, Directions.Dy8(d) * 5));
        Assert.Equal(8, PathFinder.DirectionOf(0, 0));
    }

    [Fact]
    public void PathFinderWalksAroundWaterWall()
    {
        var w = new World();
        for (int y = 1; y <= 7; y++) w.Water(5, y);
        int unit = w.Add(UnitType.Colonist, 1, 3, 4);
        w.Path.UnitType = (int)UnitType.Colonist;
        int x = 3, y0 = 4, steps = 0;
        while ((x != 8 || y0 != 4) && steps < 20)
        {
            w.Path.TargetX = 8;
            w.Path.TargetY = 4;
            int d = w.Path.FindDirection(x, y0, 999);
            Assert.InRange(d, 0, 7);
            x += Directions.Dx8(d);
            y0 += Directions.Dy8(d);
            Assert.False(w.Map.IsWater(x, y0));
            steps++;
        }
        Assert.Equal((8, 4), (x, y0));
        // Shortest detour through (5, 8): 4 steps down/across plus 4 back up/across.
        Assert.Equal(8, steps);
        Assert.Equal(0, unit);
    }

    [Fact]
    public void PathFinderFailsWhenTargetUnreachable()
    {
        var w = new World();
        for (int y = 1; y < 15; y++) w.Water(5, y);
        w.Path.UnitType = (int)UnitType.Colonist;
        w.Path.TargetX = 8;
        w.Path.TargetY = 4;
        Assert.Equal(-1, w.Path.FindDirection(3, 4, 999));
    }

    [Fact]
    public void RoadsMakePathsCheaper()
    {
        var w = new World();
        int plain = w.Path.PathCost(2, 2, 5, 2, false, 99);
        for (int x = 2; x <= 5; x++) w.Map.SetFlags(x, 2, TerrainCodes.FlagRoad);
        w.Path.ResetCache();
        int road = w.Path.PathCost(2, 2, 5, 2, false, 99);
        Assert.Equal(plain - 6, road); // three steps: 3 thirds each on plains, 1 third on a road
    }

    [Fact]
    public void RouteLengthUsesUniformCostAndRange()
    {
        var w = new World();
        for (int x = 1; x < 15; x++) w.Map.SetRaw(x, 3, Hills);
        Assert.Equal(-1, w.Path.RouteLength(1, 1, 9, 1, false));
        int across = w.Path.RouteLength(2, 2, 2, 5, false);
        w.Path.ResetCache();
        int flat = w.Path.RouteLength(6, 6, 6, 9, false);
        Assert.Equal(flat, across);
        Assert.False(w.Path.Uniform);
    }

    // ---------------------------------------------------------------- movement

    [Fact]
    public void MoveCostRoadRiverAndTerrain()
    {
        var w = new World();
        w.Map.SetRaw(4, 4, Forest);
        Assert.Equal(6, w.Mover.MoveCost(3, 4, 4, 4));
        w.Map.SetFlags(3, 4, TerrainCodes.FlagRoad);
        w.Map.SetFlags(4, 4, TerrainCodes.FlagRoad);
        Assert.Equal(1, w.Mover.MoveCost(3, 4, 4, 4));
        w.Map.SetRaw(6, 6, (byte)(Plains | TerrainCodes.River));
        w.Map.SetRaw(7, 6, (byte)(Forest | TerrainCodes.River));
        w.Map.SetRaw(7, 7, (byte)(Forest | TerrainCodes.River));
        Assert.Equal(1, w.Mover.MoveCost(6, 6, 7, 6));
        Assert.Equal(6, w.Mover.MoveCost(6, 6, 7, 7)); // rivers only help orthogonally
    }

    [Fact]
    public void MoveUsesThirdsAndPartialMoveMayFail()
    {
        var w = new World();
        w.Map.SetRaw(5, 4, Forest);
        int u = w.Add(UnitType.Colonist, 1, 4, 4);
        w.Mover.MoveUnit(u, 5, 4);
        Assert.Equal((5, 4), (w.State.Units[u].X, w.State.Units[u].Y));
        Assert.Equal(6, w.State.Units[u].Byte05);

        // 2 thirds left against a forest costing 6: the move succeeds only if Random(1, 6) <= 2.
        var w2 = new World();
        w2.Map.SetRaw(5, 4, Forest);
        int v = w2.Add(UnitType.Colonist, 1, 4, 4);
        w2.State.Units[v].Byte05 = 1;
        var probe = new GameRandom(42);
        probe.Randomize(1);
        bool expected = probe.Next(1, 6) <= 2;
        w2.Mover.MoveUnit(v, 5, 4);
        Assert.Equal(expected, w2.State.Units[v].X == 5);
    }

    [Fact]
    public void RefusedAttackClearsTheGoToOrders()
    {
        // hunk47 LAB_0002ec14: a move that ends without moving (here HAVETREATY answered "cancel") clears the
        // orders, so a go-to blocked by a treaty partner stops instead of asking again forever.
        var w = new World();
        int soldier = w.Add((UnitType)1, 0, 4, 4);
        w.Add(UnitType.Colonist, 1, 5, 4);
        var u = w.State.Units[soldier];
        u.Orders = UnitOrders.GoTo;
        w.Mover.MoveUnit(soldier, 5, 4);
        Assert.Equal((4, 4), (u.X, u.Y));
        Assert.Equal(UnitOrders.None, u.Orders);
    }

    [Fact]
    public void LandUnitBoardsOwnShipAndShipCarriesIt()
    {
        var w = new World();
        for (int y = 1; y < 15; y++)
            for (int x = 6; x < 15; x++) w.Water(x, y);
        int ship = w.Add(UnitType.Caravel, 1, 6, 4);
        int col = w.Add(UnitType.Colonist, 1, 5, 4);
        Assert.True(w.Mover.CheckMove(col, 6, 4));
        w.Mover.MoveUnit(col, 6, 4);
        Assert.Equal((6, 4), (w.State.Units[col].X, w.State.Units[col].Y));
        Assert.Equal(UnitOrders.Sentry, w.State.Units[col].Orders);
        Assert.Equal(3, w.State.Units[col].Byte05); // embarking uses all moves

        w.Mover.MoveUnit(ship, 8, 4);
        Assert.Equal((8, 4), (w.State.Units[col].X, w.State.Units[col].Y));
        Assert.Contains(col, w.Stacks.UnitsAt(8, 4));
    }

    [Fact]
    public void ShipCannotTakeMoreThanItsHolds()
    {
        var w = new World();
        w.Water(6, 4);
        w.Add(UnitType.Caravel, 1, 6, 4);
        w.Add(UnitType.Colonist, 1, 6, 4);
        w.Add(UnitType.Colonist, 1, 6, 4);
        int third = w.Add(UnitType.Colonist, 1, 5, 4);
        Assert.False(w.Mover.CheckMove(third, 6, 4));
    }

    [Fact]
    public void ShipLandingIsReportedForCargo()
    {
        var w = new World();
        w.Water(6, 4);
        int ship = w.Add(UnitType.Caravel, 1, 6, 4);
        int col = w.Add(UnitType.Colonist, 1, 6, 4);
        Assert.False(w.Mover.CheckMove(ship, 5, 4));
        Assert.Equal(MoveCheck.LandFall, w.Mover.LastCheck);
        Assert.Equal(col, w.Mover.LandingUnit);
        Assert.Equal((6, 4), (w.State.Units[ship].X, w.State.Units[ship].Y));
    }

    // ---------------------------------------------------------------- go-to

    [Fact]
    public void GoToReachesDestinationOverSeveralTurns()
    {
        var w = new World();
        for (int y = 1; y <= 6; y++) w.Water(6, y);
        int u = w.Add(UnitType.Colonist, 1, 3, 3);
        w.State.Header.CurrentPlayer = 1;
        w.Commands.GoTo(u, 9, 3);
        for (int turn = 0; turn < 10 && w.State.Units[u].Orders == UnitOrders.GoTo; turn++)
        {
            w.Commands.ResetMoves();
            while (w.State.Units[u].Orders == UnitOrders.GoTo && w.Stacks.MovesLeft(u) > 0) w.GoTo.Step(u);
        }
        Assert.Equal((9, 3), (w.State.Units[u].X, w.State.Units[u].Y));
        Assert.Equal(UnitOrders.None, w.State.Units[u].Orders);
    }

    // ---------------------------------------------------------------- pioneers

    [Fact]
    public void PlowTakesWorkTurnsPlusTwoAndUsesTools()
    {
        var w = new World();
        int u = w.Add(UnitType.Pioneer, 0, 4, 4);
        w.State.Units[u].Tools = 40;
        w.State.Units[u].Orders = UnitOrders.Plow;
        for (int turn = 1; turn < 5; turn++)
        {
            Assert.False(w.Pioneer.PlowOrClear(u));
            Assert.Equal(UnitOrders.Plow, w.State.Units[u].Orders);
        }
        Assert.True(w.Pioneer.PlowOrClear(u));
        Assert.NotEqual(0, w.Map.FlagsAt(4, 4) & TerrainCodes.FlagPlowed);
        Assert.Equal(20, w.State.Units[u].Tools);
        Assert.Equal(UnitType.Pioneer, w.State.Units[u].Type);
        Assert.Equal(UnitOrders.None, w.State.Units[u].Orders);
    }

    [Fact]
    public void HardyPioneerClearsForestInHalfTheTimeAndDropsLastTools()
    {
        var w = new World();
        w.Map.SetRaw(4, 4, Forest);
        int u = w.Add(UnitType.Pioneer, 0, 4, 4);
        w.State.Units[u].Tools = 20;
        w.State.Units[u].Specialty = Job.Pioneer;
        w.State.Units[u].Orders = UnitOrders.Plow;
        Assert.Equal(2, w.Pioneer.TurnsNeeded(u, Forest, false));
        Assert.False(w.Pioneer.PlowOrClear(u));
        Assert.True(w.Pioneer.PlowOrClear(u));
        Assert.Equal(Forest - 8, w.Map.Raw(4, 4));
        Assert.Equal(0, w.State.Units[u].Tools);
        Assert.Equal(UnitType.Colonist, w.State.Units[u].Type);
        Assert.Contains("USEDUPTOOLS", w.Services.Messages);
    }

    [Fact]
    public void RoadBuildingAndRefusalOnExistingRoad()
    {
        var w = new World();
        int u = w.Add(UnitType.Pioneer, 1, 4, 4);
        w.State.Units[u].Tools = 100;
        w.State.Units[u].Orders = UnitOrders.BuildRoad;
        Assert.False(w.Pioneer.BuildRoad(u));
        Assert.False(w.Pioneer.BuildRoad(u));
        Assert.True(w.Pioneer.BuildRoad(u));
        Assert.NotEqual(0, w.Map.FlagsAt(4, 4) & TerrainCodes.FlagRoad);
        Assert.Equal(80, w.State.Units[u].Tools);

        w.State.Units[u].Orders = UnitOrders.BuildRoad;
        Assert.False(w.Pioneer.BuildRoad(u));
        Assert.Equal(UnitOrders.None, w.State.Units[u].Orders);
    }

    // ---------------------------------------------------------------- orders and turns

    [Fact]
    public void NextUnitSkipsSentriedForeignAndExhaustedUnitsAndWraps()
    {
        var w = new World();
        w.State.Header.CurrentPlayer = 0;
        int a = w.Add(UnitType.Colonist, 0, 2, 2);
        int b = w.Add(UnitType.Colonist, 0, 3, 3);
        int c = w.Add(UnitType.Colonist, 1, 4, 4);
        int d = w.Add(UnitType.Colonist, 0, 5, 5);
        w.State.Units[b].Orders = UnitOrders.Sentry;
        w.Stacks.EndMoves(d);
        Assert.Equal(a, w.Commands.NextUnit(-1));
        Assert.Equal(a, w.Commands.NextUnit(a));
        Assert.Equal(a, w.Commands.NextUnit(c));
        w.Stacks.EndMoves(a);
        Assert.Equal(-1, w.Commands.NextUnit(a));
    }

    [Fact]
    public void FortifyingBecomesFortifiedNextTurn()
    {
        var w = new World();
        int u = w.Add(UnitType.Soldier, 0, 4, 4);
        Assert.True(w.Commands.Fortify(u));
        Assert.Equal(UnitOrders.Fortify, w.State.Units[u].Orders);
        Assert.Equal(0, w.Stacks.MovesLeft(u));
        w.Commands.ResetMoves();
        Assert.True(w.Commands.Execute(u));
        Assert.Equal(UnitOrders.Fortified, w.State.Units[u].Orders);
        Assert.False(w.Commands.Execute(w.Add(UnitType.Colonist, 0, 2, 2)));
    }

    [Fact]
    public void LoadedShipCannotBeDisbanded()
    {
        var w = new World();
        w.Water(6, 4);
        int ship = w.Add(UnitType.Caravel, 0, 6, 4);
        w.Add(UnitType.Colonist, 0, 6, 4);
        Assert.False(w.Commands.Disband(ship));
        Assert.Contains("DISBANDSHIP", w.Services.Messages);
        Assert.Equal(2, w.State.Units.Count);

        int lone = w.Add(UnitType.Colonist, 0, 2, 2);
        Assert.True(w.Commands.Disband(lone));
        Assert.Equal(2, w.State.Units.Count);
    }

    [Fact]
    public void DamagedShipRepairsTwiceAsFastInAColonyAsInEurope()
    {
        var w = new World();
        w.Water(6, 4);
        int onMap = w.Add(UnitType.Caravel, 0, 6, 4);
        var europe = new Unit { Type = UnitType.Caravel, NationByte = 0, X = 0x78, Y = 0x78, Byte04 = 0x80 };
        w.State.Units.Add(europe);
        w.State.Units[onMap].Byte04 = 0x80;
        Assert.False(w.Commands.NationTurnUpkeep(0, w.Sight));
        Assert.Equal(0, w.State.Units[onMap].Byte04 & 0x80);
        Assert.NotEqual(0, europe.Byte04 & 0x80);
        Assert.True(w.Commands.NationTurnUpkeep(0, w.Sight));
        Assert.Equal(0, europe.Byte04 & 0x80);
        Assert.Contains("REFIT", w.Services.Messages);
    }

    [Fact]
    public void LoneConvertLeavesAfterEightTurns()
    {
        var w = new World();
        int u = w.Add(UnitType.Colonist, 1, 4, 4);
        w.State.Units[u].Specialty = Job.Convert;
        for (int turn = 0; turn < 8; turn++) w.Commands.NationTurnUpkeep(1, w.Sight);
        Assert.Single(w.State.Units);
        w.Commands.NationTurnUpkeep(1, w.Sight);
        Assert.Empty(w.State.Units);
    }

    [Fact]
    public void SightRadiusRevealsTiles()
    {
        var w = new World();
        int u = w.Add(UnitType.Colonist, 0, 6, 6);
        w.Sight.Reveal(u);
        Assert.NotEqual(0, w.Map.VisibilityAt(7, 7) & TerrainCodes.VisibleBit(0));
        Assert.Equal(0, w.Map.VisibilityAt(9, 9) & TerrainCodes.VisibleBit(0));
    }
}
