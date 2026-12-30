using Colonization.Game.Logic;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.NewGame;
using Colonization.Game.Logic.Turn;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.World;
using Xunit;

namespace Colonization.Game.Tests;

/// <summary>Save at turn N, continue M turns; reload and continue M turns with the same inputs: identical games.</summary>
public class SaveDeterminismTests
{
    private static GameSession Session(GameState state, GameRules rules, GameRandom random, bool resumed, string? dir = null) =>
        new(state, rules, random, new GameSessionOptions
        {
            Decisions = new AutoDecisions { Answers = { ["SAILHOME"] = 2, ["LANDFALL"] = 2, ["LANDFALL2"] = 2 } },
            Ticks = () => 1234, ColonyNames = ColonyNames.Load(UiData.Assets), Resumed = resumed, SaveDirectory = dir,
        });

    private static void Play(GameSession s, int turns, Random rnd, bool start)
    {
        int first = s.Turn.TurnsCompleted;
        var phase = start ? s.Run() : s.Phase;
        int commands = 0;
        while (phase != TurnPhase.GameOver && s.Turn.TurnsCompleted - first < turns)
        {
            Assert.True(++commands < 200_000);
            if (phase == TurnPhase.EndOfTurn) { phase = s.EndTurn(); continue; }
            var u = s.State.Units[s.ActiveUnit];
            int r = rnd.Next(20);
            if (r == 0 && !s.Map.IsWater(u.X, u.Y)) s.BuildColony();
            else if (r == 1) s.Skip();
            else if (r == 2) s.EndTurn();
            else s.Move((Direction)rnd.Next(8));
            phase = s.Phase;
            s.DrainEvents();
        }
    }

    [UiDataTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReloadedGameContinuesExactlyLikeTheSavedSession(bool autosave)
    {
        var assets = UiData.Assets;
        assets.Language = "ENG";
        var rules = GameRules.Load(assets);
        var options = new NewGameOptions(false, Difficulty.Conquistador, Nation.France, "Tester",
            new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 1, Climate = 1, Erosion = 1 });
        var state = new NewGameSetup(assets, rules, new GameRandom(42), () => 99).Create(options);
        var dir = Path.Combine(AppContext.BaseDirectory, "determinism-saves");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        if (autosave) state.Header.GameFlags |= 0x400;   // autosave every turn (slot 9)

        var a = Session(state, rules, new GameRandom(7), false, autosave ? dir : null);
        Play(a, 40, new Random(1), true);
        // Mid-turn save, or the autosave written at the start of the human turn just reached (no input since).
        byte[] saved = autosave ? File.ReadAllBytes(SaveSlots.HostPath(dir, 9)) : a.Save();
        Assert.NotNull(SaveGame.Read(saved).Extension);

        Play(a, 30, new Random(2), false);
        byte[] expected = a.Save();

        var b = Session(SaveGame.Read(saved), rules, new GameRandom(), true);
        Play(b, 30, new Random(2), true);
        Assert.Equal(expected, b.Save());
    }

    [UiDataFact]
    public void OriginalSavesWithoutTheExtensionStillRoundTrip()
    {
        var assets = UiData.Assets;
        var rules = GameRules.Load(assets);
        var state = new NewGameSetup(assets, rules, new GameRandom(3), () => 99).Create(new NewGameOptions(false,
            Difficulty.Discoverer, Nation.England, "T", new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 1, Climate = 1, Erosion = 1 }));
        byte[] plain = SaveGame.Write(state);
        var loaded = SaveGame.Read(plain);
        Assert.Null(loaded.Extension);
        Assert.Equal(plain, SaveGame.Write(loaded));
    }
}
