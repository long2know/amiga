using Colonization.Game.State;
using Colonization.Game.Tests.Ui;

namespace Colonization.Game.Tests.Playtest;

/// <summary>Through the UI: what the screen shows while the logic waits behind a message or an animation.</summary>
public class PlaytestMessageTiming
{
    [UiDataFact]
    public void ShipGoToOntoLandAndUnitSlides()
    {
        using var d = new PlaytestDriver("message-timing");
        d.Policy = p => p.Section is "LANDFALL" or "LANDFALL2" ? 2 : null;
        var b = new PlaytestBot(d);
        // Track the ship by record: computer units deleted at lower indices renumber the unit list.
        var shipUnit = d.St.Units[b.MyUnits().First(u => PlaytestBot.IsShip(d.St.Units[u].Type))];
        int Ship() => d.St.Units.IndexOf(shipUnit);
        var (water, site) = b.FindLanding(d.St.Units[Ship()].X, d.St.Units[Ship()].Y)!.Value;

        var slides = new List<(int Unit, int X, int Y)>();
        d.Animating = () =>
        {
            int hidden = d.Game.Map.Model.HiddenUnit;
            if (hidden < 0) return;
            var u = d.St.Units[hidden];
            if (slides.Count == 0 || slides[^1].Unit != hidden || (slides[^1].X, slides[^1].Y) != (u.X, u.Y))
                slides.Add((hidden, u.X, u.Y));
        };
        var landfalls = new List<(int Ship, UnitOrders Orders)>();
        d.Seen = p =>
        {
            if (p.Section.StartsWith("LANDFALL")) landfalls.Add((Ship(), d.St.Units[Ship()].Orders));
        };

        for (int turn = 0; turn < 40 && landfalls.Count == 0; turn++)
        {
            if (d.St.Header.ActiveUnit != Ship()) { d.Do(g => g.EndTurn()); continue; }
            d.Game.GoTo(Ship(), site.X, site.Y);
            d.Settle();
            d.W($"after goto: {d.DescribeActive()} ship at {d.St.Units[Ship()].X},{d.St.Units[Ship()].Y} orders {d.St.Units[Ship()].Orders}");
            if (landfalls.Count == 0 && d.St.Header.ActiveUnit == Ship()) d.Do(g => g.EndTurn());
        }
        Assert.NotEmpty(landfalls);
        d.Shot("after-goto-landfall");
        // The ship slid tile by tile (lifted off its tile while sliding).
        Assert.Contains(slides, s => s.Unit == Ship());
        Assert.Equal(-1, d.Game.Map.Model.HiddenUnit);
        Assert.Equal(water, (d.St.Units[Ship()].X, d.St.Units[Ship()].Y));
        Assert.Single(b.MyUnits(), u => (d.St.Units[u].X, d.St.Units[u].Y) == site);
        // FUN_00036be0 0x36DAA..: after Make Landfall the landing unit's move counts as the step (return 0), so
        // FUN_00037958 keeps the ship's go-to (it clears +8 only on a non-zero return) while others aboard could
        // still land: the next go-to step asks again. Once nobody aboard can land the step fails and the order ends.
        Assert.Equal(UnitOrders.GoTo, landfalls[0].Orders);
        Assert.Equal(UnitOrders.GoTo, d.St.Units[Ship()].Orders);
        for (int i = 0; i < 3; i++) d.Do(g => g.EndTurn());
        Assert.Equal(2, landfalls.Count);
        Assert.Equal(2, b.MyUnits().Count(u => (d.St.Units[u].X, d.St.Units[u].Y) == site));
        Assert.Equal(UnitOrders.None, d.St.Units[Ship()].Orders);
        Assert.Equal(water, (d.St.Units[Ship()].X, d.St.Units[Ship()].Y));
    }
}
