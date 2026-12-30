using Colonization.Game.Logic;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.NewGame;
using Colonization.Game.Logic.Turn;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.World;
using Xunit;

namespace Colonization.Game.Tests;

public class TurnTests
{
    private static (GameState State, GameRules Rules, ColonyNames Names) NewGame(ushort seed = 42)
    {
        var assets = UiData.Assets;
        assets.Language = "ENG";
        var rules = GameRules.Load(assets);
        var options = new NewGameOptions(false, Difficulty.Conquistador, Nation.France, "Tester",
            new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 1, Climate = 1, Erosion = 1 });
        var state = new NewGameSetup(assets, rules, new GameRandom(seed), () => 99).Create(options);
        return (state, rules, ColonyNames.Load(assets));
    }

    private static GameSession Session(GameState state, GameRules rules, ColonyNames names, bool resumed = false) =>
        new(state, rules, new GameRandom(7), new GameSessionOptions
        {
            // Stay in the New World and land colonists, so that the human keeps acting.
            Decisions = new AutoDecisions { Answers = { ["SAILHOME"] = 2, ["LANDFALL"] = 2, ["LANDFALL2"] = 2 } },
            Ticks = () => 1234, ColonyNames = names, Resumed = resumed,
        });

    /// <summary>
    /// Plays the human turns: random moves, occasionally building a colony or skipping, End Turn in the
    /// end-of-turn state. Returns the number of completed game turns.
    /// </summary>
    private static int Play(GameSession s, int turns, Random rnd)
    {
        int start = s.Turn.TurnsCompleted;
        var phase = s.Run();
        int commands = 0;
        while (phase != TurnPhase.GameOver && s.Turn.TurnsCompleted - start < turns)
        {
            Assert.True(++commands < 200_000, "the game does not progress");
            CheckInvariants(s.State);
            if (phase == TurnPhase.EndOfTurn)
            {
                phase = s.EndTurn();
                continue;
            }
            Assert.True(s.ActiveUnit >= 0);
            Assert.Equal(s.Header.HumanNation, s.Header.CurrentPlayer);
            var u = s.State.Units[s.ActiveUnit];
            Assert.Equal(s.Header.HumanNation, u.NationByte & 0x0F);
            int r = rnd.Next(20);
            if (r == 0 && !s.Map.IsWater(u.X, u.Y)) s.BuildColony();
            else if (r == 1) phase = s.Skip();
            else if (r == 2) phase = s.EndTurn();
            else phase = s.Move((Direction)rnd.Next(8));
            phase = s.Phase;
            s.DrainEvents();
        }
        return s.Turn.TurnsCompleted - start;
    }

    private static void CheckInvariants(GameState st)
    {
        Assert.Equal(st.Units.Count, st.Header.UnitCount);
        Assert.Equal(st.Colonies.Count, st.Header.ColonyCount);
        Assert.InRange(st.Units.Count, 1, 1000);
        Assert.InRange(st.Colonies.Count, 0, 0x30);
        foreach (var c in st.Colonies) Assert.InRange((int)c.Owner, 0, 3);
    }

    [UiDataFact]
    public void FiftyFiveTurnsWithSaveLoadRoundTrip()
    {
        var (state, rules, names) = NewGame();
        var s = Session(state, rules, names);
        int year0 = state.Header.Year;
        var rnd = new Random(1);

        Assert.Equal(30, Play(s, 30, rnd));
        Assert.True(state.Header.Year > year0);

        // Mid-game save → load round trip (during the human turn).
        byte[] saved = s.Save();
        Assert.Equal(SaveLoadResult.Ok, SaveGame.TryRead(saved, out var loaded));
        Assert.Equal(saved, SaveGame.Write(loaded!));
        Assert.Equal(state.Units.Count, loaded!.Units.Count);
        Assert.Equal(state.Colonies.Count, loaded.Colonies.Count);

        Assert.Equal(25, Play(s, 25, rnd));
        Assert.True(state.Header.Turn >= 55);
        CheckInvariants(state);
        Assert.Contains(state.Units, u => (u.NationByte & 0x0F) == state.Header.HumanNation);

        // The loaded game continues from the interrupted human turn.
        var resumed = Session(loaded, rules, names, resumed: true);
        Assert.Equal(5, Play(resumed, 5, new Random(2)));
        Assert.True(loaded.Header.Year > year0);
    }

    [UiDataFact]
    public void HumanTurnStopsForUnitsAndEndsAfterEndTurn()
    {
        var (state, rules, names) = NewGame(5);
        var s = Session(state, rules, names);
        Assert.Equal(TurnPhase.UnitCommand, s.Run());
        Assert.Equal(state.Header.HumanNation, state.Header.CurrentPlayer);
        Assert.True(s.Commands.Selectable(s.ActiveUnit));
        // The autosave of the human turn (GameFlags 0x400) is announced before the first unit.
        if ((state.Header.GameFlags & 0x400) != 0)
            Assert.Contains(s.DrainEvents(), m => m.Kind == GameMessageKind.Autosave && m.Slot == 9);
        short turn = state.Header.Turn;
        s.EndTurn();
        Assert.Equal(turn + 1, state.Header.Turn);
        Assert.Equal(1, s.Turn.TurnsCompleted);
    }

    [UiDataFact]
    public void RankingSortsNationsByStrength()
    {
        var (state, rules, names) = NewGame();
        var s = Session(state, rules, names);
        for (int n = 0; n < 4; n++) state.Nations[n].Gold = n == 2 ? 50_000 : n == 0 ? 0 : 1000 * n;
        s.Turn.UpdateRanking();
        Assert.Equal(3, s.Natives.Ranking[2]);
        Assert.Equal(s.Natives.Ranking, s.Ai.Natives.Ranking);
    }

    /// <summary>Two free land tiles side by side (x, y) and (x + 1, y) with no units or settlements around.</summary>
    private static (int X, int Y) FreeLandPair(GameSession s)
    {
        var map = s.Map;
        for (int y = 3; y < map.Height - 3; y++)
        for (int x = 3; x < map.Width - 4; x++)
        {
            bool ok = true;
            for (int dy = -1; dy <= 1 && ok; dy++)
            for (int dx = -1; dx <= 2 && ok; dx++)
            {
                int tx = x + dx, ty = y + dy;
                ok = !map.IsWater(tx, ty) && s.MapStacks.At(tx, ty) < 0 && TileOwners.Occupant(map, tx, ty) < 0;
            }
            if (ok) return (x, y);
        }
        throw new InvalidOperationException("no free land");
    }

    [UiDataFact]
    public void FirstContactBetweenEuropeansRunsTheDiplomacyScreen()
    {
        var (state, rules, names) = NewGame();
        var s = Session(state, rules, names);
        int a = state.Header.HumanNation, b = a == 0 ? 1 : 0;
        var (x, y) = FreeLandPair(s);
        int mine = s.EuropeStacks.Create(rules, UnitType.Colonist, a, x, y);
        s.EuropeStacks.Create(rules, UnitType.Soldier, b, x + 1, y);
        Assert.Equal(0, s.Natives.Relation(a, b) & 0x60);
        s.DrainEvents();

        s.Services.MeetForeign(mine, x, y, a);

        var keys = s.DrainEvents().Where(m => m.Key != null).Select(m => m.Key).ToList();
        Assert.Equal("HELLOFIRST", keys[0]);
        // Early in the game the foreign power offers peace; answer 1 accepts it, then the PEACE menu follows.
        Assert.Contains("WORTHY", keys);
        Assert.Contains(keys, k => k!.StartsWith("PEACE"));
        Assert.Equal(0x60, s.Natives.Relation(a, b) & 0x60);
        Assert.Equal(0x60, s.Natives.Relation(b, a) & 0x60);
        Assert.Equal(state.Header.Turn + 16, state.Header.Words4A4[b]);

        // A second meeting within 16 turns shows nothing.
        s.Services.MeetForeign(mine, x, y, a);
        Assert.DoesNotContain(s.DrainEvents(), m => m.Key != null && m.Key.StartsWith("HELLO"));
    }

    [UiDataFact]
    public void ComputerPowersSignTreatiesEarlyAndMayDeclareWarLater()
    {
        var (state, rules, names) = NewGame();
        var s = Session(state, rules, names);
        int human = state.Header.HumanNation;
        int[] ai = Enumerable.Range(0, 4).Where(n => n != human).Take(2).ToArray();
        int a = ai[0], b = ai[1];
        state.Header.Turn = (short)(3 - (a + b) % 3);   // (a + b + turn) % 3 == 0
        s.DrainEvents();
        s.Diplomacy.AiAiTreaty(a, b);
        Assert.Contains(s.DrainEvents(), m => m.Key == "SIGNTREATY");
        Assert.Equal(0x40, s.Natives.Relation(a, b) & 0x40);
        Assert.Equal(1, state.Nations[a].Bytes40[b]);

        // Signed already: nothing more happens while neither wants war (before turn 40).
        s.Diplomacy.AiAiTreaty(a, b);
        Assert.DoesNotContain(s.DrainEvents(), m => m.Key is "SIGNTREATY" or "CANCELTREATY");
        Assert.False(s.Diplomacy.WantsWar(a, b));
    }

    [UiDataFact]
    public void ColonistJoinsAnExistingColony()
    {
        var (state, rules, names) = NewGame();
        var s = Session(state, rules, names);
        int a = state.Header.HumanNation;
        var (x, y) = FreeLandPair(s);
        int founder = s.EuropeStacks.Create(rules, UnitType.Colonist, a, x, y);
        Assert.True(s.Services.FoundColony(founder));
        int colony = s.Colonies.ColonyAt(x, y);
        Assert.True(colony >= 0);
        int pop = state.Colonies[colony].Population;
        int joiner = s.EuropeStacks.Create(rules, UnitType.Colonist, a, x, y);
        int units = state.Units.Count;
        Assert.True(s.JoinColony(colony, joiner));
        Assert.Equal(pop + 1, state.Colonies[colony].Population);
        Assert.Equal(units - 1, state.Units.Count);
    }

    [UiDataFact]
    public void TutorialGamesGreetTheFirstShipWhenTheTurnStarts()
    {
        // FUN_0001e278 → FUN_0001d3d6: on turn 0 at difficulty 0 the selected ship gets TUTORIAL1 (picture MSS0).
        var (state, rules, names) = NewGame();
        state.Header.Difficulty = Difficulty.Discoverer;
        state.Header.GameFlags |= 0x80;
        var s = Session(state, rules, names);
        s.Run();
        var hint = Assert.Single(s.DrainEvents(), m => m.Key == "TUTORIAL1");
        Assert.Equal(rules.Units[(int)state.Units[s.ActiveUnit].Type].Name, hint.Strings[0]);
        Assert.Equal(new TutorialPicture(0), hint.Payload);
        Assert.NotEqual(0, state.Header.OptionFlags & 0x10);
    }

    [UiDataFact]
    public void TutorialHintsShowTheFirstMatchingHintOnlyOnce()
    {
        var (state, rules, names) = NewGame();
        var s = Session(state, rules, names);
        var h = state.Header;
        h.GameFlags |= 0x80;
        h.Turn = 5;
        h.OptionFlags |= 0x10 | 0x4000;
        var map = new WorldMap(state.Map);
        int human = h.HumanNation;
        int unit = Enumerable.Range(0, state.Units.Count).First(i => state.Units[i].Owner == (Nation)human && state.Units[i].Type == UnitType.Soldier);
        var u = state.Units[unit];
        var land = Enumerable.Range(0, map.Width * map.Height).Select(i => (X: i % map.Width, Y: i / map.Width))
            .First(p => map.InBounds(p.X, p.Y) && !map.IsWater(p.X, p.Y) && s.Colonies.ColonyAt(p.X, p.Y) < 0);
        (u.X, u.Y) = ((byte)land.X, (byte)land.Y);
        u.Orders = UnitOrders.None;
        h.ActiveUnit = (short)unit;
        Assert.Equal("TUTORIAL14", TutorialHints.Check(s));
        Assert.NotEqual(0, h.HintFlags & 2);
        Assert.Null(TutorialHints.Check(s));
        // A convert gets TUTORIAL19 (MSS4); a unit with orders gets nothing.
        u.Type = UnitType.Colonist;
        u.Specialty = Job.Convert;
        u.Orders = UnitOrders.Fortify;
        Assert.Null(TutorialHints.Check(s));
        u.Orders = UnitOrders.None;
        s.DrainEvents();
        Assert.Equal("TUTORIAL19", TutorialHints.Check(s));
        Assert.Equal(new TutorialPicture(4), Assert.Single(s.DrainEvents()).Payload);
        h.GameFlags &= unchecked((ushort)~0x80);
        h.HintFlags = 0;
        Assert.Null(TutorialHints.Check(s));
    }
}
