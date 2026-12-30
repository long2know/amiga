using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Turn;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Xunit.Abstractions;
using static Colonization.Game.Tests.PlaytestWarCombat;
using WarGame = Colonization.Game.Tests.PlaytestWarCombat.Game;

namespace Colonization.Game.Tests;

/// <summary>
/// War of independence playtests on a real America game (England, real AI, real combat): reach 50% rebels, declare,
/// the REF lands and fights; won and lost wars, save/load in the middle of the war, retirement.
/// </summary>
public class PlaytestWarIndependence
{
    private readonly ITestOutputHelper _out;

    public PlaytestWarIndependence(ITestOutputHelper output) => _out = output;

    /// <summary>Three coastal colonies, each defended by <paramref name="artillery"/> artillery and
    /// <paramref name="soldiers"/> veteran soldiers (fortified), with a fortress when <paramref name="fortress"/>.</summary>
    private static List<int> Colonies(WarGame g, int artillery, int soldiers, bool fortress)
    {
        var list = new List<int>();
        for (int i = 0; i < 3; i++)
        {
            int c = FoundCoastalColony(g, g.Human, out int cx, out int cy);
            list.Add(c);
            var col = g.St.Colonies[c];
            if (fortress)
                foreach (var b in new[] { Building.Stockade, Building.Fort, Building.Fortress }) col.SetBuilding(b, true);
            for (int k = 0; k < artillery; k++) Fortify(g, g.Create(UnitType.Artillery, g.Human, cx, cy));
            for (int k = 0; k < soldiers; k++)
            {
                int u = g.Create(UnitType.Soldier, g.Human, cx, cy);
                g.St.Units[u].Specialty = Job.Soldier;
                Fortify(g, u);
            }
        }
        return list;
    }

    private static void Fortify(WarGame g, int u) => g.St.Units[u].Orders = UnitOrders.Fortified;

    /// <summary>The human's dragoons, continental cavalry and artillery strike REF land units standing next to their
    /// colony (the open-field counter-attack that wins the real war). Mounted units first step out of the colony
    /// onto a free tile next to the target, since FUN_00055dda (0x55F7A) only grants the attacker the terrain as
    /// an ambush bonus when neither unit stands in a colony, then ride back. Returns the attacks made.</summary>
    private static Action<string>? Log;

    private static int CounterAttack(WarGame g)
    {
        int attacks = 0, refn = g.S.Politics.RefNation;
        int RefCount() => g.St.Units.Count(v => (v.NationByte & 0x0F) == refn && v.X < g.S.Map.Width);
        bool Go(int unit, int dx, int dy)
        {
            g.S.Activate(unit);
            g.Drain();
            if (g.S.ActiveUnit != unit) return false;
            g.S.Move(dx, dy);
            g.Drain();
            return true;
        }
        for (int i = 0; i < g.St.Units.Count && g.S.Phase != TurnPhase.GameOver; i++)
        {
            var u = g.St.Units[i];
            if ((u.NationByte & 0x0F) != g.Human || u.Type is not (UnitType.Dragoon or UnitType.ContinentalCavalry or UnitType.Artillery)
                || u.X >= g.S.Map.Width || g.S.EuropeStacks.ColonyAt(u.X, u.Y) < 0) continue;
            int cx = u.X, cy = u.Y;
            bool mounted = u.Type != UnitType.Artillery;
            foreach (var (dx, dy) in Around)
            {
                int x = cx + dx, y = cy + dy;
                if (!g.S.Map.InBounds(x, y) || g.S.Map.IsWater(x, y) || g.S.EuropeStacks.ColonyAt(x, y) >= 0) continue;
                int t = g.S.MapStacks.At(x, y);
                if (t < 0 || (g.St.Units[t].NationByte & 0x0F) != refn) continue;
                int sx = cx, sy = cy;
                if (mounted)
                    foreach (var (ex, ey) in Around)
                    {
                        int fx = cx + ex, fy = cy + ey;
                        if (Math.Max(Math.Abs(fx - x), Math.Abs(fy - y)) == 1 && g.FreeLand(fx, fy)) { sx = fx; sy = fy; break; }
                    }
                if ((sx, sy) != (cx, cy) && (!Go(i, sx - cx, sy - cy) || (u.X, u.Y) != (sx, sy))) break;
                var defType = g.St.Units[t].Type;
                var atkType = u.Type;
                int before = RefCount();
                if (!Go(i, x - u.X, y - u.Y)) break;
                Log?.Invoke($"  strike {atkType} vs {defType} from {((sx, sy) == (cx, cy) ? "colony" : "open")} terrain {g.S.Map.Raw(x, y) & 0x1F}: REF {before}->{RefCount()}");
                attacks++;
                if (i < g.St.Units.Count && (u.NationByte & 0x0F) == g.Human && (u.X, u.Y) == (sx, sy) && (sx, sy) != (cx, cy))
                    Go(i, cx - sx, cy - sy);
                break;
            }
        }
        return attacks;
    }

    /// <summary>Every human colony at 100% Sons of Liberty.</summary>
    private static void Rebels(WarGame g)
    {
        foreach (var c in g.St.Colonies)
            if ((int)c.Owner == g.Human) c.Bells = c.LongC6;
    }

    private void Declare(WarGame g)
    {
        g.D.Answers["DECLARE"] = 2;
        for (int t = 0; t < 3 && g.St.Header.Word4AC < 50; t++)
        {
            Rebels(g);
            g.NextTurn();
        }
        Assert.True(g.St.Header.Word4AC >= 50, $"rebels {g.St.Header.Word4AC}%");
        Assert.True(g.S.Independence.DeclareMenu());
        g.Drain();
        Assert.Contains("INDEPENDENCE", g.Events);
        Assert.True(g.S.Politics.Declared);
        _out.WriteLine($"declared in {g.St.Header.Year}; REF {(Nation)g.S.Politics.RefNation} force {string.Join(",", g.St.Header.RoyalForce)}");
    }

    /// <summary>Plays war turns until the game ends or <paramref name="turns"/> pass; returns the turns played.</summary>
    private int War(WarGame g, int turns, Action? perTurn = null)
    {
        int t = 0;
        for (; t < turns && g.S.Phase != TurnPhase.GameOver; t++)
        {
            perTurn?.Invoke();
            int colonies = g.St.Colonies.Count(c => (int)c.Owner == g.Human);
            g.NextTurn();
            int refUnits = g.St.Units.Count(u => (u.NationByte & 0x0F) == g.S.Politics.RefNation && u.X < g.S.Map.Width);
            var army = g.St.Units.Where(u => (u.NationByte & 0x0F) == g.Human && u.X < g.S.Map.Width && g.S.Rules.Units[(int)u.Type].Attack > 0
                && !g.S.Map.IsWater(u.X, u.Y)).GroupBy(u => u.Type).Select(k => $"{k.Key}:{k.Count()}");
            _out.WriteLine($"{g.St.Header.Year} {g.St.Header.Season}: colonies {colonies}, army {string.Join(" ", army)}, REF on map {refUnits}, force {string.Join(",", g.St.Header.RoyalForce)}, phase {g.S.Phase}");
        }
        int refn = g.S.Politics.RefNation;
        foreach (var c in g.St.Colonies.Where(c => (int)c.Owner == g.Human)) _out.WriteLine($"colony {c.Name} at {c.X},{c.Y}");
        for (int i = 0; i < g.St.Units.Count; i++)
        {
            var u = g.St.Units[i];
            if ((u.NationByte & 0x0F) != refn) continue;
            int d = g.St.Colonies.Where(c => (int)c.Owner == g.Human).Select(c => Math.Max(Math.Abs(c.X - u.X), Math.Abs(c.Y - u.Y))).DefaultIfEmpty(-1).Min();
            _out.WriteLine($"REF unit {i} {u.Type} at {u.X},{u.Y} orders {u.Orders} b7 {(char)u.Byte07} dest {u.DestX},{u.DestY} dist {d}");
        }
        _out.WriteLine($"asked {string.Join(",", g.D.Asked.Distinct())}");
        _out.WriteLine($"events {string.Join(",", g.Events.Distinct())}");
        return t;
    }

    [UiDataFact]
    public void UndefendedColoniesLoseTheWarOfIndependence()
    {
        var g = NewGame();
        Colonies(g, 0, 0, false);
        Declare(g);
        War(g, 80);
        Assert.Equal(TurnPhase.GameOver, g.S.Phase);
        Assert.Contains(g.Events, k => k.StartsWith("LOSING"));
        Assert.DoesNotContain("WINNING", g.Events);
    }

    [UiDataFact]
    public void FortifiedColoniesWinTheWarOfIndependence()
    {
        var g = StrongRebellion();
        int attacks = 0;
        War(g, 150, () => { Rebels(g); attacks += CounterAttack(g); });
        _out.WriteLine($"counter-attacks {attacks}");
        Won(g);
    }

    /// <summary>An early declaration at Discoverer (the royal force is still the new-game one, NewGameSetup with
    /// d = 0) by three fortress colonies with 6 artillery, 8 veteran soldiers and 6 veteran dragoons each.</summary>
    private WarGame StrongRebellion()
    {
        var g = NewGame();
        g.St.Header.Difficulty = 0;
        short[] start = [15, 5, 2, 2];
        start.CopyTo(g.St.Header.RoyalForce, 0);
        foreach (int c in Colonies(g, 6, 8, true))
            for (int k = 0; k < 6; k++)
            {
                int d = g.Create(UnitType.Dragoon, g.Human, g.St.Colonies[c].X, g.St.Colonies[c].Y);
                g.St.Units[d].Specialty = Job.Soldier;
            }
        Declare(g);
        Log = _out.WriteLine;
        return g;
    }

    private static void Won(WarGame g)
    {
        Assert.Contains("WINNING", g.Events);
        Assert.DoesNotContain(g.Events, k => k.StartsWith("LOSING"));
        Assert.Contains("SCORED", g.D.Asked);
        Assert.Equal(TurnPhase.GameOver, g.S.Phase);
        var hof = g.S.Politics.HallOfFame;
        Assert.True(hof.Inserted >= 0, "no Hall of Fame entry");
        Assert.Equal(g.Human, hof.Entries[hof.Inserted].Nation);
    }

    [UiDataFact]
    public void TheWarCanBeSavedAndResumedMidway()
    {
        var g = StrongRebellion();
        War(g, 1, () => Rebels(g));
        Assert.NotEqual(TurnPhase.GameOver, g.S.Phase);
        var rf = g.St.Header.RoyalForce.ToArray();
        int refUnits = g.St.Units.Count(u => (u.NationByte & 0x0F) == g.S.Politics.RefNation);

        var bytes = g.S.Save();
        // COLWAR_SAVES=dir: keep the mid-war save (slot 0) for a headless App run (artifacts/playtest-war).
        if (Environment.GetEnvironmentVariable("COLWAR_SAVES") is { Length: > 0 } dir)
        {
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(SaveSlots.HostPath(dir, 0), bytes);
        }
        var state = SaveGame.Read(bytes);
        var (_, rules, names) = PlaytestWar.NewGame(true, Nation.England, 42, Difficulty.Discoverer);
        var d = g.D;
        var r = new WarGame { S = PlaytestWar.Session(state, rules, names, d, resumed: true), D = d };
        r.Start();
        Assert.True(r.S.Politics.Declared);
        Assert.Equal(g.S.Politics.RefNation, r.S.Politics.RefNation);
        Assert.Equal(rf, r.St.Header.RoyalForce);
        Assert.Equal(refUnits, r.St.Units.Count(u => (u.NationByte & 0x0F) == r.S.Politics.RefNation));

        Log = _out.WriteLine;
        War(r, 150, () => { Rebels(r); CounterAttack(r); });
        Won(r);
    }

    /// <summary>
    /// The intervention (FUN_0002f9f4 0x2FA44..: after the declaration the bells restart at 0; AMBUSHHINT/CONSIDER
    /// once bells accumulate, FUN_0003b57e INTERVENTION when they reach FUN_0002f928 = 1500 × difficulty + 2000),
    /// then FUN_0003bd12 lands the force each rebel war turn (FUN_0003b0ee mode 0: INTERVENE, a man-o-war and
    /// up to six veteran land units moving into a coastal colony) until its ships are used up.
    /// </summary>
    [UiDataFact]
    public void TheInterventionForceArrivesAndLands()
    {
        var g = NewGame();
        Colonies(g, 1, 2, true);
        Declare(g);
        int human = g.Human, iv = g.S.Politics.InterventionNation;
        var rf = g.St.Header.RoyalForce;
        _out.WriteLine($"intervention by {(Nation)iv}: regulars {rf[4]} dragoons {rf[5]} ships {rf[6]} artillery {rf[7]}");
        Assert.InRange(iv, 0, 3);
        Assert.NotEqual(human, iv);
        Assert.NotEqual(g.S.Politics.RefNation, iv);
        Assert.True(rf[6] > 0 && rf[4] > 0);

        // The colonies' bells accumulate towards the intervention threshold.
        int cost = g.S.Congress.Cost(human);
        Assert.Equal(1500 * (int)g.St.Header.Difficulty + 2000, cost);
        g.St.Nations[human].Words0C[0] = (short)(cost - 1);
        int ships = rf[6];
        int Ours(UnitType t) => g.St.Units.Count(u => (u.NationByte & 0x0F) == human && u.Type == t && u.X < g.S.Map.Width);
        int men = Ours(UnitType.ManOWar);
        for (int t = 0; t < 6 && (g.St.Header.GameFlags & Logic.Politics.GameFlagBits.InterventionArrived) == 0; t++)
        {
            Rebels(g);
            g.NextTurn();
        }
        Assert.Contains("INTERVENTION", g.Events);
        Assert.NotEqual(0, g.St.Header.GameFlags & Logic.Politics.GameFlagBits.InterventionArrived);

        // Each following rebel war turn lands part of the force.
        for (int t = 0; t < 12 && rf[6] > 0 && g.S.Phase != TurnPhase.GameOver; t++)
        {
            Rebels(g);
            g.NextTurn();
        }
        _out.WriteLine($"events {string.Join(",", g.Events.Distinct())}; force left {rf[4]},{rf[5]},{rf[6]},{rf[7]}");
        Assert.Contains("INTERVENE", g.Events);
        Assert.Equal(0, rf[6]);
        Assert.True(Ours(UnitType.ManOWar) >= men + 1, $"men-of-war {men} -> {Ours(UnitType.ManOWar)} of {ships}");
        Assert.Contains(g.St.Units, u => (u.NationByte & 0x0F) == human && u.Type == UnitType.ContinentalArmy
            || (u.NationByte & 0x0F) == human && u.Type == UnitType.Soldier && u.Specialty == Job.Soldier);
    }

    [UiDataFact]
    public void AManOWarBackInEuropeReturnsToTheRoyalForce()
    {
        var g = NewGame();
        Colonies(g, 0, 0, false);
        Declare(g);
        int refn = g.S.Politics.RefNation, dock = Logic.Europe.EuropeTiles.Docks + refn;
        g.Create(UnitType.ManOWar, refn, dock, dock);
        int ships = g.St.Header.RoyalForce[2], count = g.St.Units.Count;

        Logic.Ai.AiEurope.Run(g.S.Ai, refn);

        Assert.Equal(ships + 1, g.St.Header.RoyalForce[2]);
        Assert.Equal(count - 1, g.St.Units.Count);
        Assert.DoesNotContain(g.St.Units, u => u.Type == UnitType.ManOWar && u.X == dock && (u.NationByte & 0x0F) == refn);
    }

    [UiDataFact]
    public void TheGovernorRetiresIn1800WithoutDeclaring()
    {
        var g = NewGame();
        Colonies(g, 1, 1, false);
        g.St.Header.Year = 1799;
        g.St.Header.Season = Season.Spring;
        War(g, 4);
        Assert.Contains("RETIRING", g.Events);
        Assert.Contains("SCORED", g.D.Asked);
        Assert.Equal(TurnPhase.GameOver, g.S.Phase);
        Assert.True(g.S.Politics.HallOfFame.Inserted >= 0);
    }

    [UiDataFact]
    public void TheRebelGovernorRetiresIn1850()
    {
        var g = StrongRebellion();
        g.St.Header.Year = 1849;
        g.St.Header.Season = Season.Spring;
        War(g, 4, () => Rebels(g));
        Assert.Contains("RETIRING2", g.Events);
        Assert.Contains("SCORED", g.D.Asked);
        Assert.Equal(TurnPhase.GameOver, g.S.Phase);
    }
}
