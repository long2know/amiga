using Colonization.Game.Logic.Politics;
using Colonization.Game.Logic.Game;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Screens.Map;

namespace Colonization.Game.Tests.Playtest;

/// <summary>
/// The Declaration of Independence through the UI: TOOTORY below 50%, then (after the colonies' bells are raised to
/// stand in for decades of statesmen) REBELUP50 from the political turn, the DECLARE question, the woodcut and the
/// INDEPENDENCE message. The war itself is covered by the combat playtests.
/// </summary>
public class PlaytestDeclaration
{
    [UiDataFact]
    public void DeclaringIndependenceRunsTheWholeFlow()
    {
        using var d = new PlaytestDriver(Environment.GetEnvironmentVariable("PLAYTEST_DIR") is { } dir ? dir + "-declare" : "declare");
        var h = new HumanStrategy(d) { WantIndependence = true };
        for (int turn = 0; turn < 40 && h.Bot.MyColonies().Count() < 2; turn++)
        {
            h.EuropePhase();
            h.ManageColonies(shots: false);
            Assert.True(h.Bot.PlayTurn());
        }
        Assert.NotEmpty(h.Bot.MyColonies());

        // Below 50%: TOOTORY (FUN_0003b68a's caller at 0x3b6e0 checks 0x7A4AC first).
        int before = d.Popups.Count;
        d.Game.Execute(MapCommand.DeclareIndependence, d.Game.ActiveUnit);
        d.Settle();
        Assert.Contains(d.Popups.Skip(before), p => p.Section == "TOOTORY");
        Assert.Equal(0, d.St.Header.GameFlags & GameFlagBits.Declared);

        foreach (int c in h.Bot.MyColonies())
        {
            var col = d.St.Colonies[c];
            col.Bells = Math.Max(col.Bells, col.LongC6 * 3);
        }
        d.ShotEveryPopup = true;
        before = d.Popups.Count;
        Assert.True(h.Bot.PlayTurn());
        d.W($"rebels {d.Nation.RebelPercent}% (0x7A4AC = {d.St.Header.Word4AC})");
        Assert.True(d.St.Header.Word4AC >= 50, $"rebels {d.St.Header.Word4AC}%");
        Assert.Contains(d.Popups.Skip(before), p => p.Section == "REBELUP50");

        before = d.Popups.Count;
        int year = d.St.Header.Year;
        h.TryDeclare();
        var shown = d.Popups.Skip(before).Select(p => p.Section).ToList();
        d.W("declaration popups: " + string.Join(", ", shown));
        Assert.True(h.Declared, string.Join(", ", h.Notes));
        Assert.Contains("DECLARE", shown);
        // The woodcut and INDEPENDENCE come before the turn ends (FUN_0003b68a), still in the declaration year.
        Assert.Equal(year, d.Popups.Skip(before).First(p => p.Section == "INDEPENDENCE").Year);
        Assert.Contains("WoodcutScene", d.Scenes);
        Assert.NotEqual(0, d.St.Header.GameFlags & GameFlagBits.Declared);
        d.Shot("declared");

        // The game goes on after the declaration (the war turn starts).
        Assert.True(h.Bot.PlayTurn());
        d.Shot("war-turn");
        File.WriteAllLines(Path.Combine(d.Dir, "notes.txt"), h.Notes);
    }
}
