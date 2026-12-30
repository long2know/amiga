using Colonization.Game.State;
using Colonization.Game.Tests.Ui;

namespace Colonization.Game.Tests.Playtest;

public class PlaytestLandfall
{
    [UiDataFact]
    public void MakeLandfallPutsTheColonistsAshore()
    {
        using var d = new PlaytestDriver("landfall");
        d.Policy = p => p.Section is "LANDFALL" or "LANDFALL2" ? 2 : null;
        var b = new PlaytestBot(d);
        int ship = b.MyUnits().First(u => PlaytestBot.IsShip(d.St.Units[u].Type));
        var landing = b.FindLanding(d.St.Units[ship].X, d.St.Units[ship].Y)!.Value;
        bool landed = false;
        for (int step = 0; step < 300 && !landed; step++)
        {
            var s = d.St.Units[ship];
            int a = d.St.Header.ActiveUnit;
            d.W($"active {d.DescribeActive()}");
            if (a != ship) { d.Do(g => g.EndTurn()); continue; }
            int tx = (s.X, s.Y) == landing.Water ? landing.Site.X : landing.Water.X;
            int ty = (s.X, s.Y) == landing.Water ? landing.Site.Y : landing.Water.Y;
            int dir = PlaytestBot.DirTo(s.X, s.Y, tx, ty);
            int before = d.Popups.Count;
            d.Do(g => g.Move((Colonization.Game.Logic.Game.Direction)dir));
            landed = d.Popups.Skip(before).Any(p => p.Section.StartsWith("LANDFALL"));
        }
        Assert.True(landed);
        d.Shot("after-landfall");
        var ashore = b.MyUnits().Where(u => (d.St.Units[u].X, d.St.Units[u].Y) == landing.Site).ToList();
        d.W("units: " + string.Join(", ", b.MyUnits().Select(u => $"{u}:{d.St.Units[u].Type}@{d.St.Units[u].X},{d.St.Units[u].Y}")));
        // 0x36C9C: only the landing unit (the first land unit of the ship's stack, FUN_00036858 0x36A58) goes
        // ashore; the others lose their sentry orders and stay aboard, so the next one becomes active on the ship
        // and is moved ashore by the player (Build Colony from aboard is SEACOLONY, as in the original).
        Assert.Single(ashore);
        int soldier = b.MyUnits().First(u => d.St.Units[u].Type == UnitType.Soldier);
        Assert.Equal(soldier, d.St.Header.ActiveUnit);
        var su = d.St.Units[soldier];
        d.Do(g => g.Move((Colonization.Game.Logic.Game.Direction)PlaytestBot.DirTo(su.X, su.Y, landing.Site.X, landing.Site.Y)));
        Assert.Equal(landing.Site, (d.St.Units[soldier].X, d.St.Units[soldier].Y));
    }

}
