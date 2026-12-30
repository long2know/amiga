using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Turn;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Xunit.Abstractions;

namespace Colonization.Game.Tests;

/// <summary>
/// Human-driven war playtests on a real America game (England, real AI, real combat): the human attacks villages,
/// computer powers and their ships, captures colonies and ships treasure home.
/// </summary>
public class PlaytestWarCombat
{
    private readonly ITestOutputHelper _out;

    public PlaytestWarCombat(ITestOutputHelper output) => _out = output;

    internal sealed class Game
    {
        public required GameSession S;
        public required RecordingDecisions D;
        public readonly List<string> Events = new();
        public GameState St => S.State;
        public int Human => S.Header.HumanNation;

        /// <summary>Runs to the first human command.</summary>
        public void Start()
        {
            var p = S.Run();
            Assert.Equal(TurnPhase.UnitCommand, p);
            Drain();
        }

        public void Drain()
        {
            foreach (var m in S.DrainEvents()) Events.Add(m.Key ?? m.Kind.ToString());
        }

        public int Create(UnitType type, int nation, int x, int y)
        {
            int u = S.EuropeStacks.Create(S.Rules, type, nation, x, y);
            Assert.True(u >= 0);
            return u;
        }

        /// <summary>Activates <paramref name="unit"/> and moves it by (dx, dy).</summary>
        public void Strike(int unit, int dx, int dy)
        {
            S.Activate(unit);
            Drain();
            Assert.Equal(unit, S.ActiveUnit);
            S.Move(dx, dy);
            Drain();
        }

        /// <summary>Ends the human turn(s) until the next human command (the computer powers and tribes move).</summary>
        public void NextTurn()
        {
            int t = S.Turn.TurnsCompleted;
            for (int i = 0; i < 500 && S.Turn.TurnsCompleted == t && S.Phase != TurnPhase.GameOver; i++)
            {
                S.EndTurn();
                Drain();
            }
            for (int i = 0; i < 500 && S.Phase == TurnPhase.EndOfTurn; i++) { S.EndTurn(); Drain(); }
            PlaytestWar.CheckInvariants(St);
        }

        public bool FreeLand(int x, int y) =>
            S.Map.InBounds(x, y) && !S.Map.IsWater(x, y) && S.MapStacks.At(x, y) < 0
            && S.Map.SettlementTribe(x, y) < 0 && S.EuropeStacks.ColonyAt(x, y) < 0 && y > 1 && y < S.Map.Height - 2;
    }

    internal static Game NewGame(Nation human = Nation.England, ushort seed = 42, Func<long>? ticks = null)
    {
        var (state, rules, names) = PlaytestWar.NewGame(true, human, seed);
        var d = new RecordingDecisions
        {
            Answers = { ["SAILHOME"] = 2, ["LANDFALL"] = 2, ["LANDFALL2"] = 2, ["HAVETREATY"] = 2 },
        };
        var g = new Game { S = PlaytestWar.Session(state, rules, names, d, ticks: ticks), D = d };
        g.Start();
        return g;
    }

    internal static readonly (int Dx, int Dy)[] Around =
        [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];

    /// <summary>A free land tile next to (x, y): the offset from it to (x, y).</summary>
    internal static bool Adjacent(Game g, int x, int y, out int ax, out int ay)
    {
        foreach (var (dx, dy) in Around)
            if (g.FreeLand(x + dx, y + dy))
            {
                ax = x + dx;
                ay = y + dy;
                return true;
            }
        ax = ay = -1;
        return false;
    }

    /// <summary>Contact and peace with the tribe, as after a normal first meeting (else the first meeting would cap the
    /// tension at 20 later on).</summary>
    internal static void MeetInPeace(Game g, int nation, int tribe)
    {
        g.St.Nations[nation].Relations[tribe + 4] |= 0x60;
        g.St.Tribes[tribe].Bytes36[4 + nation] |= 0x60;
    }

    [UiDataFact]
    public void DragoonsBurnANativeVillageAndCarryItsTreasureHome()
    {
        var g = NewGame();
        int human = g.Human;
        // An ordinary village (not a capital) with a free tile next to it.
        int v = -1, ax = 0, ay = 0;
        for (int i = 0; i < g.St.Settlements.Count; i++)
        {
            var s = g.St.Settlements[i];
            if ((s.Flags & 4) == 0 && Adjacent(g, s.X, s.Y, out ax, out ay)) { v = i; break; }
        }
        Assert.True(v >= 0);
        var village = g.St.Settlements[v];
        int vx = village.X, vy = village.Y, tribe = (int)village.Owner - 4;
        int settlements = g.St.Settlements.Count;
        MeetInPeace(g, human, tribe);
        _out.WriteLine($"village {v} of tribe {(Tribe)tribe} at {vx},{vy}; attack from {ax},{ay}");

        int attacks = 0;
        while (g.St.Settlements.Count == settlements && attacks < 40)
        {
            int d = g.Create(UnitType.Dragoon, human, ax, ay);
            g.St.Units[d].Specialty = Job.Soldier;   // veteran
            g.Strike(d, vx - ax, vy - ay);
            attacks++;
            _out.WriteLine($"attack {attacks}: tension {g.St.Tribes[tribe].Tension[human]} alarm {village.Alarm[human]} pop {village.Population} events {string.Join(",", g.Events.Skip(g.Events.Count - 4))}");
            if (attacks % 3 == 0) g.NextTurn();
            if (!g.FreeLand(ax, ay) && g.S.MapStacks.At(ax, ay) >= 0
                && (g.St.Units[g.S.MapStacks.At(ax, ay)].NationByte & 0x0F) != human)
                Assert.True(Adjacent(g, vx, vy, out ax, out ay));
        }
        _out.WriteLine($"{attacks} attacks; asked {string.Join(",", g.D.Asked.Distinct())}");
        _out.WriteLine($"events {string.Join(",", g.Events.Distinct())}");
        _out.WriteLine($"tension {g.St.Tribes[tribe].Tension[human]} rel {g.St.Tribes[tribe].Bytes36[4 + human]}");
        // Choosing "attack" in the village menu is the confirmation (0x5B322 sets relation bit 4): no WHACKINDIANS.
        Assert.DoesNotContain("WHACKINDIANS", g.D.Asked);
        Assert.Equal(settlements - 1, g.St.Settlements.Count);
        Assert.True(g.St.Tribes[tribe].Tension[human] > 50, "burning a village angers the tribe");
        Assert.Equal(-1, g.S.Map.SettlementTribe(vx, vy));

        // Treasure left by the village (if any) is moved into a coastal colony of ours and transported by the King.
        int treasure = g.St.Units.FindIndex(u => u.Type == UnitType.Treasure && (u.NationByte & 0x0F) == human);
        _out.WriteLine($"treasure unit {treasure}");
        Assert.True(treasure >= 0, "a burned village leaves treasure");
        int amount = (byte)g.St.Units[treasure].Specialty * 100;
        Assert.True(amount > 0);

        int colony = FoundCoastalColony(g, human, out int cx, out int cy);
        Assert.NotEqual(0, g.St.Colonies[colony].Flags & 0x40);
        Assert.True(Adjacent(g, cx, cy, out int tx, out int ty));
        g.S.MapStacks.Move(treasure, tx, ty);
        g.St.Units[treasure].Byte05 = 0;
        g.St.Units[treasure].Orders = UnitOrders.None;
        int gold = g.St.Nations[human].Gold;
        int tax = (sbyte)g.St.Nations[human].TaxRate;
        int pct = Math.Min(90, Math.Max(tax * 2, (int)g.S.Header.Difficulty * 5 + 50));
        g.Strike(treasure, cx - tx, cy - ty);
        _out.WriteLine($"treasure {amount}, gold {gold} -> {g.St.Nations[human].Gold}, pct {pct}");
        Assert.Contains("KINGGALLEON2", g.D.Asked);
        Assert.Contains("LOOTCASH", g.Events);
        Assert.Equal(gold + amount - amount * pct / 100, g.St.Nations[human].Gold);
        Assert.DoesNotContain(g.St.Units, u => u.Type == UnitType.Treasure && (u.NationByte & 0x0F) == human);
    }

    /// <summary>A free colonist founds a colony on a free coastal tile away from other settlements.</summary>
    internal static int FoundCoastalColony(Game g, int nation, out int cx, out int cy)
    {
        var m = g.S.Map;
        for (int y = 3; y < m.Height - 3; y++)
        for (int x = 3; x < m.Width - 3; x++)
        {
            if (!g.FreeLand(x, y) || !Around.Any(o => m.IsWater(x + o.Dx, y + o.Dy))) continue;
            bool clear = true;
            for (int dy = -2; dy <= 2 && clear; dy++)
            for (int dx = -2; dx <= 2 && clear; dx++)
                if (m.SettlementTribe(x + dx, y + dy) >= 0 || g.S.EuropeStacks.ColonyAt(x + dx, y + dy) >= 0
                    || g.S.MapStacks.At(x + dx, y + dy) >= 0)
                    clear = false;
            if (!clear || !Adjacent(g, x, y, out _, out _)) continue;
            int colonies = g.St.Colonies.Count;
            int u = g.Create(UnitType.Colonist, nation, x, y);
            g.S.Activate(u);
            g.Drain();
            if (!g.S.BuildColony() || g.St.Colonies.Count != colonies + 1) continue;
            g.Drain();
            cx = x;
            cy = y;
            return g.St.Colonies.Count - 1;
        }
        throw new InvalidOperationException("no coastal site");
    }

    [UiDataFact]
    public void AttackFromTheVillageMenuRunsTheAttackDiplomacy()
    {
        var g = NewGame();
        int human = g.Human;
        int v = -1, ax = 0, ay = 0;
        for (int i = 0; i < g.St.Settlements.Count; i++)
        {
            var s = g.St.Settlements[i];
            if ((s.Flags & 4) == 0 && Adjacent(g, s.X, s.Y, out ax, out ay)) { v = i; break; }
        }
        Assert.True(v >= 0);
        var village = g.St.Settlements[v];
        int tribe = (int)village.Owner - 4;
        MeetInPeace(g, human, tribe);
        int tension = g.St.Tribes[tribe].Tension[human];
        int alarm = village.Alarm[human];
        int d = g.Create(UnitType.Dragoon, human, ax, ay);
        g.Strike(d, village.X - ax, village.Y - ay);

        Assert.Contains(g.D.Asked, k => k.StartsWith("VILLAGE"));
        _out.WriteLine($"asked {string.Join(",", g.D.Asked)}; events {string.Join(",", g.Events)}; dragoon {(d < g.St.Units.Count ? g.St.Units[d].Type + " " + g.St.Units[d].X + "," + g.St.Units[d].Y + " b5=" + g.St.Units[d].Byte05 : "gone")} rel {g.St.Tribes[tribe].Bytes36[4 + human]} tension {tension}->{g.St.Tribes[tribe].Tension[human]}");
        Assert.NotEqual(0, g.St.Tribes[tribe].Bytes36[4 + human] & 4);
        // hunk47 0x2E13E..: tension + (difficulty + 5) * 2 for a dwelling, alarm + 0x100.
        Assert.True(g.St.Tribes[tribe].Tension[human] > tension, $"tension {tension} -> {g.St.Tribes[tribe].Tension[human]}");
        if (g.St.Settlements.Count > v && g.St.Settlements[v] == village)
            Assert.True(village.Alarm[human] > alarm, $"alarm {alarm} -> {village.Alarm[human]}");
    }

    /// <summary>Ends turns until a computer power has a colony with a free tile next to it.</summary>
    private static int WaitForForeignColony(Game g, out int ax, out int ay)
    {
        for (int t = 0; t < 60; t++)
        {
            for (int c = 0; c < g.St.Colonies.Count; c++)
            {
                var col = g.St.Colonies[c];
                if ((int)col.Owner != g.Human && (int)col.Owner < 4 && Adjacent(g, col.X, col.Y, out ax, out ay)) return c;
            }
            g.NextTurn();
        }
        throw new InvalidOperationException("no computer colony after 60 turns");
    }

    [UiDataFact]
    public void DragoonsBreakTheTreatyAndCaptureAComputerColony()
    {
        var g = NewGame();
        int human = g.Human;
        int c = WaitForForeignColony(g, out int ax, out int ay);
        var colony = g.St.Colonies[c];
        int foe = (int)colony.Owner;
        int cx = colony.X, cy = colony.Y;
        g.St.Nations[human].Relations[foe] |= 0x60;
        g.St.Nations[foe].Relations[human] |= 0x60;
        g.St.Nations[human].Bytes40[foe] = 0;
        _out.WriteLine($"turn {g.S.Turn.TurnsCompleted}: colony {c} of {(Nation)foe} at {cx},{cy} pop {colony.Population}; attack from {ax},{ay}");

        int attacks = 0;
        while ((int)colony.Owner == foe && attacks < 40)
        {
            if (!g.FreeLand(ax, ay) && (g.S.MapStacks.At(ax, ay) < 0 || (g.St.Units[g.S.MapStacks.At(ax, ay)].NationByte & 0x0F) != human))
                Assert.True(Adjacent(g, cx, cy, out ax, out ay), "no free tile next to the colony");
            int d = g.Create(UnitType.Dragoon, human, ax, ay);
            g.St.Units[d].Specialty = Job.Soldier;
            g.Strike(d, cx - ax, cy - ay);
            attacks++;
            if (attacks % 4 == 0) g.NextTurn();
        }
        _out.WriteLine($"{attacks} attacks; asked {string.Join(",", g.D.Asked.Distinct())}");
        _out.WriteLine($"events {string.Join(",", g.Events.Distinct())}");
        Assert.Contains("HAVETREATY", g.D.Asked);
        Assert.Contains("CANCELPEACE", g.Events);
        Assert.Equal(0x20, g.St.Nations[human].Relations[foe] & 0x60);
        Assert.Equal(human, (int)colony.Owner);
        Assert.Equal(c, g.S.EuropeStacks.ColonyAt(cx, cy));
        Assert.All(g.S.MapStacks.Stack(g.S.MapStacks.At(cx, cy)), u => Assert.Equal(human, g.St.Units[u].NationByte & 0x0F));

        // The war goes on for a few turns with the computer counter-attacking; nothing breaks.
        for (int t = 0; t < 10 && g.S.Phase != TurnPhase.GameOver; t++) g.NextTurn();
        _out.WriteLine($"after 10 turns: colony owner {(Nation)colony.Owner}, events {string.Join(",", g.Events.Distinct())}");
    }

    [UiDataFact]
    public void AngryNativesRaidTheNearestColony()
    {
        var g = NewGame();
        int human = g.Human;
        int c = FoundCoastalColony(g, human, out int cx, out int cy);
        int near = -1, best = int.MaxValue;
        for (int i = 0; i < g.St.Settlements.Count; i++)
        {
            var st = g.St.Settlements[i];
            int d = Math.Max(Math.Abs(st.X - cx), Math.Abs(st.Y - cy));
            if (d < best) { best = d; near = i; }
        }
        int tribe = (int)g.St.Settlements[near].Owner - 4;
        MeetInPeace(g, human, tribe);
        _out.WriteLine($"colony at {cx},{cy}; {g.St.Tribes.Length} tribes, nearest settlement {near} of tribe {tribe} at distance {best}");

        var raids = new[] { "INDIANSURPRISE", "RAIDSTORES", "RAIDBURN", "RAIDSHIP", "RAIDGOLD", "RAIDNOTHING", "RAIDWREAK",
            "INDIANBURNCOLONY", "INDIANBURNCOLONY2", "INDIANWINCOLONY", "INDIANWINCOLONY2", "INDIANWIN0", "INDIANWIN1",
            "INDIANWIN2", "INDIANLOSE" };
        int turns = 0;
        for (; turns < 60 && !g.Events.Any(raids.Contains) && g.S.Phase != TurnPhase.GameOver; turns++)
        {
            foreach (var st in g.St.Settlements.Where(s => (int)s.Owner - 4 == tribe)) st.Alarm[human] = 0x7F00;
            g.St.Tribes[tribe].Tension[human] = 100;
            g.NextTurn();
        }
        _out.WriteLine($"{turns} turns; events {string.Join(",", g.Events.Distinct())}");
        Assert.Contains(g.Events, raids.Contains);
    }

    [UiDataFact]
    public void AComputerPowerAtWarAttacksTheHumanColonies()
    {
        var g = NewGame();
        int human = g.Human;
        int c = WaitForForeignColony(g, out _, out _);
        int foe = (int)g.St.Colonies[c].Owner;
        var mine = Enumerable.Range(0, 3).Select(_ => FoundCoastalColony(g, human, out _, out _)).ToList();
        g.St.Nations[human].Relations[foe] = (byte)((g.St.Nations[human].Relations[foe] & ~0x60) | 0x20);
        g.St.Nations[foe].Relations[human] = (byte)((g.St.Nations[foe].Relations[human] & ~0x60) | 0x20);
        // A Dutch war party (3 veteran dragoons) stands next to the first human colony.
        var first = g.St.Colonies[mine[0]];
        Assert.True(Adjacent(g, first.X, first.Y, out int px, out int py));
        for (int k = 0; k < 3; k++) g.St.Units[g.Create(UnitType.Dragoon, foe, px, py)].Specialty = Job.Soldier;
        int units = g.St.Units.Count(u => (u.NationByte & 0x0F) == human), start = g.S.Turn.TurnsCompleted;
        int lostUnits = 0, turns = 0;
        for (; turns < 60 && g.S.Phase != TurnPhase.GameOver; turns++)
        {
            g.St.Nations[human].Relations[foe] = (byte)((g.St.Nations[human].Relations[foe] & ~0x60) | 0x20);
            g.St.Nations[foe].Relations[human] = (byte)((g.St.Nations[foe].Relations[human] & ~0x60) | 0x20);
            g.NextTurn();
            if (mine.Any(m => (int)g.St.Colonies[m].Owner != human) || g.Events.Contains("EUROPEWIN") || g.Events.Contains("EUROPELOSE")) break;
        }
        lostUnits = units - g.St.Units.Count(u => (u.NationByte & 0x0F) == human);
        foreach (var m in mine) _out.WriteLine($"human colony at {g.St.Colonies[m].X},{g.St.Colonies[m].Y}");
        foreach (var fc in g.St.Colonies.Where(k => (int)k.Owner == foe)) _out.WriteLine($"foe colony {fc.Name} at {fc.X},{fc.Y}");
        foreach (var u in g.St.Units.Where(u => (u.NationByte & 0x0F) == foe && u.X < g.S.Map.Width && g.S.Rules.Units[(int)u.Type].Attack > 0))
        {
            int d = mine.Select(m => Math.Max(Math.Abs(g.St.Colonies[m].X - u.X), Math.Abs(g.St.Colonies[m].Y - u.Y))).Min();
            _out.WriteLine($"foe {u.Type} at {u.X},{u.Y} orders {u.Orders} b7 {(char)u.Byte07} dest {u.DestX},{u.DestY} dist {d}");
        }
        _out.WriteLine($"war with {(Nation)foe} for {turns} turns: human colonies {mine.Count(m => (int)g.St.Colonies[m].Owner == human)}/3, units lost {lostUnits}; events {string.Join(",", g.Events.Distinct())}");
        Assert.True(mine.Any(m => (int)g.St.Colonies[m].Owner != human) || g.Events.Contains("EUROPEWIN") || g.Events.Contains("EUROPELOSE"),
            "the computer power at war never attacked");
    }

    private static bool AdjacentWater(Game g, int x, int y, out int ax, out int ay)
    {
        foreach (var (dx, dy) in Around)
            if (g.S.Map.InBounds(x + dx, y + dy) && g.S.Map.IsWater(x + dx, y + dy) && g.S.MapStacks.At(x + dx, y + dy) < 0
                && g.S.EuropeStacks.ColonyAt(x + dx, y + dy) < 0)
            {
                ax = x + dx;
                ay = y + dy;
                return true;
            }
        ax = ay = -1;
        return false;
    }

    [UiDataFact]
    public void PrivateersAndFrigatesFightComputerShips()
    {
        var g = NewGame();
        int human = g.Human;
        var shipsBefore = new List<string>();
        int fights = 0, sunkOrDamaged = 0;
        for (int t = 0; t < 30 && fights < 6; t++)
        {
            for (int i = 0; i < g.St.Units.Count && fights < 6; i++)
            {
                var foe = g.St.Units[i];
                int o = foe.NationByte & 0x0F;
                if (o == human || o >= 4 || !g.S.Map.InBounds(foe.X, foe.Y) || !g.S.Map.IsWater(foe.X, foe.Y)) continue;
                if (foe.Type is not (UnitType.Caravel or UnitType.Merchantman or UnitType.Galleon or UnitType.Privateer)) continue;
                if (g.S.MapStacks.At(foe.X, foe.Y) != i || !AdjacentWater(g, foe.X, foe.Y, out int ax, out int ay)) continue;
                var type = fights % 2 == 0 ? UnitType.Privateer : UnitType.Frigate;
                int units = g.St.Units.Count;
                var foeType = foe.Type;
                int fx = foe.X, fy = foe.Y;
                int a = g.Create(type, human, ax, ay);
                g.Strike(a, fx - ax, fy - ay);
                fights++;
                bool changed = g.St.Units.Count != units + 1 || i >= g.St.Units.Count || g.St.Units[i].Type != foeType
                    || g.St.Units[i].X != fx || g.St.Units[i].Y != fy;
                if (changed) sunkOrDamaged++;
                _out.WriteLine($"turn {g.S.Turn.TurnsCompleted}: {type} vs {(Nation)o} {foeType} at {fx},{fy}: changed {changed}; rel80 {(g.St.Nations[o].Relations[human] & 0x80) != 0}");
                PlaytestWar.CheckInvariants(g.St);
                break;
            }
            g.NextTurn();
        }
        _out.WriteLine($"asked {string.Join(",", g.D.Asked.Distinct())}");
        _out.WriteLine($"events {string.Join(",", g.Events.Distinct())}");
        Assert.True(fights >= 2, $"only {fights} sea fights");
        Assert.True(sunkOrDamaged >= 1, "no ship was ever beaten");
    }
}
