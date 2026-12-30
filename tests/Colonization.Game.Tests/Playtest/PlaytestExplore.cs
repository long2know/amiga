using Colonization.Game.State;
using Colonization.Game.Tests.Ui;

namespace Colonization.Game.Tests.Playtest;

public class PlaytestExplore
{
    [UiDataFact]
    public void Start()
    {
        using var d = new PlaytestDriver("explore");
        var b = new PlaytestBot(d);
        int ship = b.MyUnits().First(u => PlaytestBot.IsShip(d.St.Units[u].Type));
        var landing = b.FindLanding(d.St.Units[ship].X, d.St.Units[ship].Y)!.Value;
        d.W($"landing {landing}");
        b.UnitHandler = u =>
        {
            var unit = d.St.Units[u];
            if (u == ship)
            {
                if ((unit.X, unit.Y) == landing.Water)
                {
                    var cargo = b.MyUnits().Where(o => o != ship && d.St.Units[o].X == unit.X && d.St.Units[o].Y == unit.Y).ToList();
                    if (cargo.Count == 0) return false;
                    d.Do(s => s.Activate(cargo[0]));
                    return true;
                }
                d.Do(s => s.GoToTile(landing.Water.X, landing.Water.Y));
                return true;
            }
            if (!b.OnLand(unit))
            {
                int dir = PlaytestBot.DirTo(unit.X, unit.Y, landing.Site.X, landing.Site.Y);
                d.Do(s => s.Move((Colonization.Game.Logic.Game.Direction)dir));
                return true;
            }
            if ((unit.X, unit.Y) == landing.Site && b.ColonyAt(unit.X, unit.Y) < 0 && unit.Type == UnitType.Soldier)
            {
                d.Do(s => s.BuildColony());
                return true;
            }
            return false;
        };
        for (int t = 0; t < 8; t++)
        {
            b.PlayTurn();
            d.W($"turn done; units: " + string.Join(", ", b.MyUnits().Select(u => $"{u}:{d.St.Units[u].Type}@{d.St.Units[u].X},{d.St.Units[u].Y}/{d.St.Units[u].Orders}")));
            d.Shot($"turn{t}");
        }
    }
}
