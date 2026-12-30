using Colonization.Game.State;
using Colonization.Game.Tests.Ui;

namespace Colonization.Game.Tests.Playtest;

/// <summary>Long human-like games (set PLAYTEST_TURNS to play more turns).</summary>
public class PlaytestLongGame
{
    [UiDataFact]
    public void EconomyGame()
    {
        int turns = int.TryParse(Environment.GetEnvironmentVariable("PLAYTEST_TURNS"), out int t) ? t : 30;
        using var d = new PlaytestDriver(Environment.GetEnvironmentVariable("PLAYTEST_DIR") ?? "economy");
        d.ShotEveryPopup = Environment.GetEnvironmentVariable("PLAYTEST_SHOTS") == "1";
        var h = new HumanStrategy(d);
        for (int turn = 0; turn < turns; turn++)
        {
            h.EuropePhase();
            h.ManageColonies(shots: turn % 10 == 0);
            h.TryDeclare();
            if (!h.Bot.PlayTurn()) break;
            var n = d.Nation;
            d.W($"== turn {turn}: gold {n.Gold} tax {n.TaxRate} rebels {n.RebelPercent}% colonies {h.Bot.MyColonies().Count()} pop {h.Bot.MyColonies().Sum(c => d.St.Colonies[c].Population)} units {h.Bot.MyUnits().Count()} fathers {n.FatherCount}");
            if (turn % 10 == 0) d.Shot($"map-{turn}");
            if (turn % 50 == 49)
                foreach (int u in h.Bot.MyUnits())
                {
                    var unit = d.St.Units[u];
                    d.W($"   unit {u} {unit.Type} {unit.Specialty} at {unit.X},{unit.Y} orders {unit.Orders} colony {h.Bot.ColonyAt(unit.X, unit.Y)}");
                }
        }
        File.WriteAllLines(Path.Combine(d.Dir, "notes.txt"), h.Notes);
        // PLAYTEST_SAVE=path keeps the final state as a save game (e.g. a game with colonies for the web e2e).
        if (Environment.GetEnvironmentVariable("PLAYTEST_SAVE") is { Length: > 0 } save) SaveGame.Write(d.St, save);
    }
}
