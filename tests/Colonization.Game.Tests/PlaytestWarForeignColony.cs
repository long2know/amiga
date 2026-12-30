using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Politics;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Xunit.Abstractions;
using static Colonization.Game.Tests.PlaytestWarCombat;

namespace Colonization.Game.Tests;

/// <summary>
/// A human scout or carrier entering a computer power's colony (FUN_00039dc2): the SCOUTCOLONY menu
/// (hunk69_start, 0x396E0) and trade with the colony (FUN_00039932).
/// </summary>
public class PlaytestWarForeignColony
{
    private readonly ITestOutputHelper _out;

    public PlaytestWarForeignColony(ITestOutputHelper output) => _out = output;

    private sealed record Setup(PlaytestWarCombat.Game G, int Human, int Foe, int Colony, int Ax, int Ay, int Cx, int Cy);

    /// <summary>A French colony on a free land tile with another free land tile next to it; England and France at peace.</summary>
    private static Setup NewSetup()
    {
        long tick = 0;
        var g = NewGame(ticks: () => tick += 7919);   // FUN_00040402 reseeds from the timer before each roll
        int human = g.Human, foe = (int)Nation.France;
        for (int y = 10; y < g.S.Map.Height - 10; y++)
        for (int x = 10; x < g.S.Map.Width - 10; x++)
        {
            if (!g.FreeLand(x, y) || !Adjacent(g, x, y, out int ax, out int ay)) continue;
            if (g.St.Settlements.Any(v => Math.Max(Math.Abs(v.X - x), Math.Abs(v.Y - y)) < 6)) continue;
            int c = g.S.Founding.Found(foe, x, y);
            Assert.True(c >= 0);
            g.S.Map.SetOwner(x, y, foe);   // set by the founding unit standing on the tile (FUN_00023908)
            g.St.Nations[human].Relations[foe] |= 0x60;
            g.St.Nations[foe].Relations[human] |= 0x60;
            return new Setup(g, human, foe, c, ax, ay, x, y);
        }
        throw new InvalidOperationException("no site");
    }

    private static int Enter(Setup s, UnitType type)
    {
        int u = s.G.Create(type, s.Human, s.Ax, s.Ay);
        s.G.Strike(u, s.Cx - s.Ax, s.Cy - s.Ay);
        return u;
    }

    [UiDataFact]
    public void AScoutDoingNothingStaysOutsideWithItsMovesSpent()
    {
        var s = NewSetup();
        s.G.D.Answers["SCOUTCOLONY"] = 4;
        int u = Enter(s, UnitType.Scout);
        _out.WriteLine($"asked {string.Join(",", s.G.D.Asked)} events {string.Join(",", s.G.Events)} unit {s.G.St.Units[u].X},{s.G.St.Units[u].Y} active {s.G.S.ActiveUnit} {s.G.S.Phase}");
        Assert.Contains("SCOUTCOLONY", s.G.D.Asked);
        var unit = s.G.St.Units[u];
        Assert.Equal((s.Ax, s.Ay), (unit.X, unit.Y));
        Assert.Equal(s.Foe, (int)s.G.St.Colonies[s.Colony].Owner);
        Assert.Equal(s.G.S.MapStacks.MovesThirds(u), unit.Byte05);
    }

    [UiDataFact]
    public void TheMayorIsRefusedOnceIndependenceIsDeclared()
    {
        var s = NewSetup();
        s.G.D.Answers["SCOUTCOLONY"] = 1;
        Enter(s, UnitType.Scout);
        Assert.DoesNotContain("NOMAYORSDURINGREV", s.G.Events);

        s.G.St.Header.GameFlags |= GameFlagBits.Declared;
        int u = Enter(s, UnitType.Scout);
        Assert.Contains("NOMAYORSDURINGREV", s.G.Events);
        Assert.Equal((s.Ax, s.Ay), (s.G.St.Units[u].X, s.G.St.Units[u].Y));
    }

    [UiDataFact]
    public void InfiltrationEitherShowsTheColonyOrLosesTheScoutsForHorses()
    {
        var s = NewSetup();
        s.G.D.Answers["SCOUTCOLONY"] = 2;
        var colony = s.G.St.Colonies[s.Colony];
        int shown = 0, lost = 0;
        for (int i = 0; i < 60 && (shown == 0 || lost == 0); i++)
        {
            int units = s.G.St.Units.Count;
            int horses = colony.Stock[(int)Goods.Horses];
            int events = s.G.Events.Count;
            Enter(s, UnitType.Scout);
            var added = s.G.Events.Skip(events).ToList();
            if (added.Contains("LOSTOURSCOUTS"))
            {
                lost++;
                Assert.Equal(units, s.G.St.Units.Count);   // created then captured
                Assert.Equal(horses + 100, (int)colony.Stock[(int)Goods.Horses]);
            }
            else
            {
                Assert.Contains("Screen", added);
                Assert.Equal(units + 1, s.G.St.Units.Count);
                Assert.Equal(horses, (int)colony.Stock[(int)Goods.Horses]);
                shown++;
            }
        }
        _out.WriteLine($"shown {shown}, lost {lost}");
        Assert.True(shown > 0 && lost > 0);
    }

    [UiDataFact]
    public void ACarrierNeedsPeaceDeWittAndCargoToTrade()
    {
        var s = NewSetup();
        var g = s.G;
        g.St.Nations[s.Human].Relations[s.Foe] &= unchecked((byte)~0x40);
        Enter(s, UnitType.WagonTrain);
        Assert.Contains("TRADEATWAR", g.Events);

        g.St.Nations[s.Human].Relations[s.Foe] |= 0x40;
        g.St.Nations[s.Human].SetFather(FoundingFather.JanDeWitt, false);
        Enter(s, UnitType.WagonTrain);
        Assert.Contains("TRADEMERCANTILISM", g.Events);

        g.St.Nations[s.Human].SetFather(FoundingFather.JanDeWitt, true);
        int w = Enter(s, UnitType.WagonTrain);
        Assert.Contains("TRADENOCARGO", g.Events);
        Assert.Equal((s.Ax, s.Ay), (g.St.Units[w].X, g.St.Units[w].Y));
        Assert.DoesNotContain("TRADEWITH", g.D.Asked);
    }

    [UiDataFact]
    public void TheColonyOffersGoodsOrGoldForTheCargo()
    {
        var s = NewSetup();
        var g = s.G;
        g.St.Nations[s.Human].SetFather(FoundingFather.JanDeWitt, true);
        var colony = g.St.Colonies[s.Colony];
        Array.Clear(colony.Stock);
        colony.Stock[(int)Goods.Cloth] = 100;
        colony.Stock[(int)Goods.Food] = 100;   // food is never offered before independence

        // Take the goods: the hold now carries cloth worth no more than the furs (at the owner's prices).
        g.D.Answers["TRADEWITH"] = 1;
        int w = g.Create(UnitType.WagonTrain, s.Human, s.Ax, s.Ay);
        Assert.Equal(0, UnitCargo.Load(g.S.Rules, g.St.Units[w], Goods.Furs, 100));
        g.Strike(w, s.Cx - s.Ax, s.Cy - s.Ay);
        Assert.Contains("TRADEWITH", g.D.Asked);
        var unit = g.St.Units[w];
        Assert.Equal(Goods.Cloth, unit.GetCargoType(0));
        int qty = unit.CargoAmounts[0];
        Assert.InRange(qty, 1, 100);
        Assert.True(qty * g.S.Market.SellPrice(s.Foe, (int)Goods.Cloth) <= 100 * g.S.Market.SellPrice(s.Foe, (int)Goods.Furs));
        Assert.Equal(100, (int)colony.Stock[(int)Goods.Furs]);
        Assert.Equal(100, (int)colony.Stock[(int)Goods.Cloth]);   // FUN_00039932 does not reduce the colony's stock

        // Take the gold: the hold empties and the treasury grows.
        g.D.Answers["TRADEWITH"] = 2;
        int gold = g.St.Nations[s.Human].Gold;
        int w2 = g.Create(UnitType.WagonTrain, s.Human, s.Ax, s.Ay);
        UnitCargo.Load(g.S.Rules, g.St.Units[w2], Goods.Furs, 100);
        g.Strike(w2, s.Cx - s.Ax, s.Cy - s.Ay);
        Assert.Equal(0, g.St.Units[w2].HoldCount);
        int earned = g.St.Nations[s.Human].Gold - gold;
        _out.WriteLine($"{qty} cloth for 100 furs; or {earned} gold");
        Assert.InRange(earned, 1, 100 * g.S.Market.SellPrice(s.Foe, (int)Goods.Furs));
        Assert.Equal(200, (int)colony.Stock[(int)Goods.Furs]);

        // Nothing it has is worth offering: TRADENOWANT.
        Array.Clear(colony.Stock);
        int w3 = g.Create(UnitType.WagonTrain, s.Human, s.Ax, s.Ay);
        UnitCargo.Load(g.S.Rules, g.St.Units[w3], Goods.Furs, 100);
        g.Strike(w3, s.Cx - s.Ax, s.Cy - s.Ay);
        Assert.Contains("TRADENOWANT", g.Events);
        Assert.Equal(100, UnitCargo.Amount(g.St.Units[w3], Goods.Furs));
    }
}
