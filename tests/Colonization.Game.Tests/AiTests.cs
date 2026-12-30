using Colonization.Game.Logic;
using Colonization.Game.Logic.Ai;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.NewGame;
using Colonization.Game.Logic.Turn;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.World;
using Xunit;
using Xunit.Abstractions;

namespace Colonization.Game.Tests;

public sealed class AiUiDataTheoryAttribute : TheoryAttribute
{
    public AiUiDataTheoryAttribute()
    {
        if (UiData.ArchivePath == null) Skip = "Colonization_v1.1_AGA_0452.lha not found (set COLONIZATION_LHA).";
    }
}

public class AiTests
{
    private readonly ITestOutputHelper _out;

    public AiTests(ITestOutputHelper output) => _out = output;

    private static (GameState State, GameRules Rules, ColonyNames Names) NewGame(bool america, ushort seed)
    {
        var assets = UiData.Assets;
        assets.Language = "ENG";
        var rules = GameRules.Load(assets);
        var options = new NewGameOptions(america, Difficulty.Conquistador, Nation.France, "Tester",
            new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 1, Climate = 1, Erosion = 1 });
        var state = new NewGameSetup(assets, rules, new GameRandom(seed), () => 99).Create(options);
        return (state, rules, ColonyNames.Load(assets));
    }

    private static GameSession Session(GameState state, GameRules rules, ColonyNames names) =>
        new(state, rules, new GameRandom(7), new GameSessionOptions
        {
            Decisions = new AutoDecisions { Answers = { ["SAILHOME"] = 2, ["LANDFALL"] = 2, ["LANDFALL2"] = 2 } },
            Computer = new AiComputerPlayer(),
            Ticks = () => 1234,
            ColonyNames = names,
        });

    /// <summary>
    /// Plays the human nation minimally (its units wander until one founds a colony, so that the game is not lost
    /// in 1600; afterwards every unit is skipped) so that mainly the computer players act. Returns the turns played.
    /// </summary>
    private static int Play(GameSession s, int turns, Random rnd)
    {
        int start = s.Turn.TurnsCompleted;
        var phase = s.Run();
        int commands = 0;
        while (phase != TurnPhase.GameOver && s.Turn.TurnsCompleted - start < turns)
        {
            Assert.True(++commands < 200_000, "the game does not progress");
            int human = s.Header.HumanNation;
            if (phase == TurnPhase.EndOfTurn) phase = s.EndTurn();
            else if (s.ActiveUnit < 0) phase = s.EndTurn();
            else if (s.State.Colonies.Any(c => (int)c.Owner == human)) phase = s.Skip();
            else
            {
                var u = s.State.Units[s.ActiveUnit];
                if (!s.Map.IsWater(u.X, u.Y) && rnd.Next(4) == 0) s.BuildColony();
                else if (rnd.Next(30) == 0) phase = s.Skip();
                else phase = s.Move((Direction)rnd.Next(8));
            }
            phase = s.Phase;
            s.DrainEvents();
            Assert.Equal(s.State.Units.Count, s.Header.UnitCount);
            Assert.Equal(s.State.Colonies.Count, s.Header.ColonyCount);
        }
        return s.Turn.TurnsCompleted - start;
    }

    private static int[] ComputerColonies(GameState st)
    {
        var count = new int[4];
        foreach (var c in st.Colonies)
            if (st.Players[(int)c.Owner].Control == PlayerControl.Computer) count[(int)c.Owner]++;
        return count;
    }

    [UiDataFact]
    public void ComputerPlayersSettleAndGrowOnAmericaForOneHundredTurns()
    {
        var (state, rules, names) = NewGame(true, 42);
        var s = Session(state, rules, names);
        int units0 = state.Units.Count;

        var rnd = new Random(5);
        Assert.Equal(40, Play(s, 40, rnd));
        int founded = ComputerColonies(state).Sum();
        Assert.True(founded > 0, "no computer colony after 40 turns");

        for (int i = 0; i < 80; i++)
        {
            Assert.Equal(1, Play(s, 1, rnd));
            Assert.All(state.Players.Take(4), p => Assert.NotEqual(PlayerControl.Withdrawn, p.Control));
        }
        var colonies = ComputerColonies(state);
        _out.WriteLine($"turn {state.Header.Turn} year {state.Header.Year} colonies {string.Join(",", colonies)} " +
                       $"units {state.Units.Count} (start {units0})");
        Assert.True(colonies.Sum() >= founded, "computer colonies vanished");
        int computerPop = state.Colonies.Where(c => state.Players[(int)c.Owner].Control == PlayerControl.Computer)
            .Sum(c => (int)c.Population);
        Assert.True(computerPop > colonies.Sum(), "computer colonies did not grow");
        // Ships sent to Europe (FUN_00038576, tag 'E') must actually sail: without them the computer stays at a
        // handful of colonies.
        Assert.True(colonies.Sum() >= 10, "computer players expand too little");
        Assert.True(computerPop >= 25, "computer colonies grow too little");
        Assert.Contains(state.Colonies, c => state.Players[(int)c.Owner].Control == PlayerControl.Computer
                                             && c.Population >= 3);
        // 0x4881A: sites must touch the ocean, so a colony tile is never chosen again (no stacked colonies).
        Assert.Equal(state.Colonies.Count, state.Colonies.Select(c => (c.X, c.Y)).Distinct().Count());
        foreach (var c in state.Colonies)
        {
            Assert.InRange((int)c.Population, 1, Colony.MaxColonists);
            for (int g = 0; g < 16; g++) Assert.True(c.Stock[g] >= 0, $"negative stock {g} in {c.Name}");
        }
    }

    private static AiContext Context(GameState state, GameRules rules) =>
        new(state, rules, new GameRandom(3), map: new WorldMap(state.Map));

    [Fact]
    public void GoalsAreKeptSortedByFallingPriorityWithoutWeakerDuplicates()
    {
        var s = new AiState();
        AiGoals.Rebuild(s, 0);
        AiGoals.Add(s, 0, 10, 10, 1, 3);
        AiGoals.Add(s, 0, 20, 20, 2, 7);
        AiGoals.Add(s, 0, 10, 10, 1, 2);   // weaker duplicate: ignored
        AiGoals.Add(s, 0, 10, 10, 1, 5);   // stronger duplicate: inserted ahead
        AiGoals.Add(s, 0, 30, 30, 1, 5);   // equal priority goes after the existing ones

        var g = s.Goals[0];
        Assert.Equal(new sbyte[] { 7, 5, 5, 3, 0 }, g.Take(5).Select(x => x.Priority));
        Assert.Equal((sbyte)30, g[2].X);
        Assert.Equal(-1, g[4].Kind);
        Assert.Equal(5, AiGoals.PriorityAt(s, 0, 10, 10, 1));
        Assert.Equal(0, AiGoals.PriorityAt(s, 0, 10, 10, 2));

        AiGoals.AddPersistent(s, 0, 40, 40, 4, 9);
        AiGoals.Rebuild(s, 0);
        Assert.Equal(9, AiGoals.PriorityAt(s, 0, 40, 40, 4));
        Assert.Equal(0, AiGoals.PriorityAt(s, 0, 20, 20, 2));
        AiGoals.ClearPersistentNear(s, 0, 4, 42, 41, 2);
        AiGoals.Rebuild(s, 0);
        Assert.Equal(0, AiGoals.PriorityAt(s, 0, 40, 40, 4));
    }

    [AiUiDataTheory]
    [InlineData(10, 1550, 0, 0)]       // before turn 20: nothing
    [InlineData(30, 1550, 1, 12)]      // (1 + 2 colonies) × 1 × 4
    [InlineData(30, 1600, 3, 72)]      // (2 + 2) × 3 = 12, × 1.5 = 18, × 4
    [InlineData(30, 1700, 4, 384)]     // (4 + 2) × 2 (after 1699) × 4 × 2 (difficulty 4), × 4
    public void DifficultyCheatIncomeFollowsTheOriginalFormula(int turn, int year, int difficulty, int expected)
    {
        var (state, rules, _) = NewGame(true, 1);
        var c = Context(state, rules);
        state.Header.Turn = (short)turn;
        state.Header.Year = (short)year;
        state.Header.Difficulty = (Difficulty)difficulty;
        c.Reports.ColoniesPerNation[2] = 2;
        Assert.Equal(expected, AiEurope.CheatIncome(c, 2));
    }

    [UiDataFact]
    public void RecruitPriceFallsWithCrossesAndRisesWithRecruits()
    {
        var (state, rules, _) = NewGame(true, 1);
        var c = Context(state, rules);
        var nat = state.Nations[0];
        nat.Bytes02[4] = 3;
        nat.Word2E = 0;
        nat.Word30 = 9;
        Assert.Equal((3 + 7 - 2) * 20, AiEurope.RecruitPrice(c, 0, 2));
        nat.Word2E = 5;
        Assert.Equal(160 - 160 * 5 / 10, AiEurope.RecruitPrice(c, 0, 2));
        nat.Bytes02[4] = 4;
        Assert.True(AiEurope.RecruitPrice(c, 0, 2) > 80);
    }

    [UiDataFact]
    public void BuyOfferPutsTheUnitOnTheDocksBoundForTheEntryPoint()
    {
        var (state, rules, _) = NewGame(true, 1);
        var c = Context(state, rules);
        var nat = state.Nations[2];
        int count = state.Units.Count;
        nat.Gold = 1200;
        Assert.True(AiEurope.BuyOffer(c, 2, 1));            // caravel, 1000
        Assert.Equal(200, nat.Gold);
        Assert.Equal(count + 1, state.Units.Count);
        var u = state.Units.Single(x => x.Type == UnitType.Caravel && (x.NationByte & 15) == 2
                                        && x.X == EuropeTiles.Docks + 2);
        Assert.Equal(UnitOrders.None, u.Orders);
        Assert.Equal(nat.EntryX, u.DestX);
        Assert.Equal(nat.EntryY, u.DestY);
        Assert.False(AiEurope.BuyOffer(c, 2, 0));           // artillery, 500: too expensive now
        Assert.Equal(count + 1, state.Units.Count);
    }

    [UiDataFact]
    public void ASoldierAboardLandsNextToAnAreaWhoseStanceIsFour()
    {
        // 0x49620: bit 0x10 compares the stance of the neighbouring tile's land area (a5 = 0x823AC + n*16 + area,
        // 0x4943C), not the ship's own (5 at sea); otherwise a computer's starting soldier never leaves its ship.
        var (state, rules, names) = NewGame(true, 5);
        var s = Session(state, rules, names);
        const int english = 0;
        int x = -1, y = -1;
        for (int ty = 4; ty < s.Map.Height - 4 && x < 0; ty++)
            for (int tx = 4; tx < s.Map.Width - 4 && x < 0; tx++)
            {
                if (!s.Map.IsWater(tx, ty) || s.MapStacks.At(tx, ty) >= 0) continue;
                bool ok = false;
                for (int k = 0; k < 8; k++)
                {
                    int ax = tx + Directions.Dx8(k), ay = ty + Directions.Dy8(k);
                    if (s.Map.IsWater(ax, ay)) continue;
                    if (s.MapStacks.At(ax, ay) >= 0 || s.Map.SettlementTribe(ax, ay) >= 0
                        || s.Map.LandArea(ax, ay) < 0) { ok = false; break; }
                    ok = true;
                }
                if (ok) (x, y) = (tx, ty);
            }
        Assert.True(x >= 0);
        for (int a = 0; a < 16; a++) s.Ai.Ai.AreaStance[english * 16 + a] = 4;
        s.EuropeStacks.Create(rules, UnitType.Merchantman, english, x, y);
        int soldier = s.EuropeStacks.Create(rules, UnitType.Soldier, english, x, y);
        state.Units[soldier].Orders = UnitOrders.Sentry;
        var su = state.Units[soldier];

        AiUnits.Think(s.Ai, state.Units.IndexOf(state.Units.First(u => u.Type == UnitType.Merchantman
                                                                       && u.X == x && u.Y == y)));

        Assert.False(s.Map.IsWater(su.X, su.Y), "the soldier stayed aboard");
    }

    [UiDataFact]
    public void LaterSiteTestsOverrideEarlierOnes()
    {
        // 0x48142..0x48290 assigns the flag in sequence: a European neighbour (0x481C4) vetoes an idle soldier's
        // site search, and a scout never searches after 1650 (0x48288) even when tagged '2'.
        var (state, rules, names) = NewGame(true, 5);
        var s = Session(state, rules, names);
        const int english = 0, spanish = 2;
        int x = -1, y = -1;
        for (int ty = 4; ty < s.Map.Height - 4 && x < 0; ty++)
            for (int tx = 4; tx < s.Map.Width - 4 && x < 0; tx++)
            {
                bool ok = s.Map.LandArea(tx, ty) >= 0 && !s.Map.IsWater(tx + 1, ty);
                for (int dy = -2; dy <= 2 && ok; dy++)
                    for (int dx = -2; dx <= 2 && ok; dx++)
                        if (s.MapStacks.At(tx + dx, ty + dy) >= 0 || s.Map.SettlementTribe(tx + dx, ty + dy) >= 0) ok = false;
                if (ok) (x, y) = (tx, ty);
            }
        Assert.True(x >= 0);
        var scout = state.Units[s.EuropeStacks.Create(rules, UnitType.Scout, english, x, y)];
        scout.Byte07 = (byte)'2';
        for (int a = 0; a < 16; a++) s.Ai.Ai.AreaStance[english * 16 + a] = 4;
        Assert.True(AiUnits.WantsSite(s.Ai, state.Units.IndexOf(scout)));
        state.Header.Year = 1651;
        Assert.False(AiUnits.WantsSite(s.Ai, state.Units.IndexOf(scout)));

        var soldier = state.Units[s.EuropeStacks.Create(rules, UnitType.Soldier, english, x, y)];
        soldier.Orders = UnitOrders.None;
        state.Reports.Data807C2[english * 16 + s.Map.LandArea(x, y)] = 1; // else 0x481F2 sets the flag again
        Assert.True(AiUnits.WantsSite(s.Ai, state.Units.IndexOf(soldier)));
        s.EuropeStacks.Create(rules, UnitType.Soldier, spanish, x + 1, y);
        Assert.False(AiUnits.WantsSite(s.Ai, state.Units.IndexOf(soldier)));
    }

    [UiDataFact]
    public void ComputerTreasureReachingItsColonyNamesTheFleetInTheSpyReport()
    {
        // 0x4A3EC..0x4A432: LOOTFOREIGN gets the nation's adjective, its home port and the amount.
        var (state, rules, names) = NewGame(true, 5);
        var s = Session(state, rules, names);
        const int english = 0;
        int x = -1, y = -1;
        for (int ty = 2; ty < s.Map.Height - 2 && x < 0; ty++)
            for (int tx = 2; tx < s.Map.Width - 2; tx++)
                if (!s.Map.IsWater(tx, ty) && s.Map.SettlementTribe(tx, ty) < 0 && s.MapStacks.At(tx, ty) < 0)
                {
                    (x, y) = (tx, ty);
                    break;
                }
        Assert.True(s.Founding.Found(english, x, y, -1, "Testville") >= 0);
        int unit = s.EuropeStacks.Create(rules, UnitType.Treasure, english, x, y);
        state.Units[unit].Specialty = (Job)5;
        int gold = state.Nations[english].Gold;
        s.DrainEvents();

        AiUnits.Think(s.Ai, unit);

        Assert.Equal(gold + 500, state.Nations[english].Gold);
        var m = Assert.Single(s.DrainEvents(), e => e.Key == "LOOTFOREIGN");
        Assert.Equal(s.Politics.NationAdjective(english), m.Strings[0]);
        Assert.Equal(rules.Nations[english].HomePort, m.Strings[1]);
        Assert.Equal(500, m.Numbers[0]);
    }

    [UiDataFact]
    public void TutorialImmigrationHintNamesTheJobAndHomePort()
    {
        // FUN_00072e0a: TUTORIAL5 follows UNREST and reuses its %STRING0 (home port) / %STRING1 (job) buffers.
        var (state, rules, names) = NewGame(true, 5);
        var s = Session(state, rules, names);
        int human = state.Header.HumanNation;
        state.Header.GameFlags |= 0x80;
        state.Header.OptionFlags = (ushort)(state.Header.OptionFlags & ~0x100);
        state.Nations[human].Word2E = 30000;
        var seen = new List<GameMessage>();
        var phase = s.Run();
        for (int k = 0; k < 2000 && !seen.Any(m => m.Key == "UNREST"); k++)
        {
            phase = s.ActiveUnit < 0 || phase == TurnPhase.EndOfTurn ? s.EndTurn() : s.Skip();
            seen.AddRange(s.DrainEvents());
        }
        var unrest = seen.First(m => m.Key == "UNREST");
        var hint = Assert.Single(seen, m => m.Key == "TUTORIAL5");
        Assert.Equal(rules.Nations[human].HomePort, hint.Strings[0]);
        Assert.False(string.IsNullOrEmpty(hint.Strings[1]));
        Assert.Equal(unrest.Strings[1], hint.Strings[1]);
    }

    private sealed class PickAction(string action) : IGameDecisions
    {
        public int Ask(GameMessage m) => m.Key != null && m.Key.StartsWith("VILLAGE") ? m.Options.IndexOf(action) + 1 : 1;
        public string Enter(GameMessage m, string proposed) => proposed;
    }

    [UiDataFact]
    public void SpeakingWithTheChiefFillsInTheGreetingAndTheChiefsWords()
    {
        // FUN_0005abde 0x5AEA6: VILLAGEHAPPY %STRING0 = settlement word (0x7F852[level*6+2]), %STRING1 = the tribe.
        // FUN_00059ede: CHIEFHOWDY (expert name, 3 wanted goods) comes first, then the chief's answer with the tribe.
        var (state, rules, names) = NewGame(true, 5);
        var s = Session(state, rules, names);
        s.Decisions = new PickAction(nameof(Colonization.Game.Logic.Natives.VillageAction.SpeakWithChief));
        int human = state.Header.HumanNation;
        int v = -1, x = -1, y = -1;
        for (int i = 0; i < state.Settlements.Count && v < 0; i++)
        {
            var st = state.Settlements[i];
            for (int d = 0; d < 8 && v < 0; d++)
            {
                int tx = st.X + Colonization.Game.World.Directions.Dx20(d), ty = st.Y + Colonization.Game.World.Directions.Dy20(d);
                if (!s.Map.IsWater(tx, ty) && s.Map.SettlementTribe(tx, ty) < 0 && s.MapStacks.At(tx, ty) < 0)
                    (v, x, y) = (i, tx, ty);
            }
        }
        Assert.True(v >= 0);
        var village = state.Settlements[v];
        int tribe = s.Natives.TribeOf(village);
        state.Tribes[tribe].Tension[human] = 0;
        village.Alarm[human] = 0;
        int unit = s.EuropeStacks.Create(rules, UnitType.Scout, human, x, y);
        s.DrainEvents();

        Assert.True(s.Services.EnterVillage(unit, village.X, village.Y));

        var events = s.DrainEvents().Where(e => e.Key != null && e.Kind != GameMessageKind.Sound).ToList();
        var greet = events.First(e => e.Key!.StartsWith("VILLAGE"));
        Assert.Equal(rules.Levels[state.Tribes[tribe].Level].Settlement, greet.Strings[0]);
        Assert.Equal(s.Politics.NationPlural((int)village.Owner), greet.Strings[1]);
        int howdy = events.FindIndex(e => e.Key == "CHIEFHOWDY");
        if (events.Any(e => e.Key == "CHIEFKILL")) return;
        Assert.True(howdy >= 0);
        Assert.All(events[howdy].Strings.Take(4), t => Assert.False(string.IsNullOrEmpty(t)));
        var answer = events.Skip(howdy + 1).First(e => e.Key!.StartsWith("CHIEF"));
        Assert.Equal(s.Politics.NationAdjective((int)village.Owner), answer.Strings[0]);
        if (answer.Key is "CHIEFGIFT" or "CHIEFBORED") Assert.Equal(s.Politics.NationAdjective(human), answer.Strings[1]);
    }

    [UiDataFact]
    public void NativeAndColonyReportsNameTheirSubjects()
    {
        var (state, rules, names) = NewGame(true, 5);
        var s = Session(state, rules, names);
        int human = state.Header.HumanNation;
        var village = state.Settlements[0];
        int tribe = s.Natives.TribeOf(village);
        village.Mission = (byte)human;
        int x = -1, y = -1;
        for (int ty = 2; ty < s.Map.Height - 2 && x < 0; ty++)
            for (int tx = 2; tx < s.Map.Width - 2; tx++)
                if (!s.Map.IsWater(tx, ty) && s.Map.SettlementTribe(tx, ty) < 0 && s.MapStacks.At(tx, ty) < 0)
                {
                    (x, y) = (tx, ty);
                    break;
                }
        int colony = s.Founding.Found(human, x, y, -1, "Testville");
        Assert.True(colony >= 0);
        state.Colonies[colony].Production = (byte)Building.Docks;
        s.DrainEvents();

        // hunk90_start: INDIANBURN %STRING0 = FUN_0003d9ee(tribe), %STRING1 = FUN_0003da50(nation).
        Assert.True(Colonization.Game.Logic.Natives.NativeAlarm.BurnMissions(s.Natives, tribe, human));
        // FUN_0005f1b8: BUILT %STRING0 = colony, %STRING1 = FUN_0005057a(production).
        new Colonization.Game.Logic.Colonies.ColonyBuild(s.Colonies).Complete(colony);
        s.DrainModuleEvents();
        var events = s.DrainEvents();

        var burn = Assert.Single(events, e => e.Key == "INDIANBURN");
        Assert.Equal(s.Politics.NationPlural(tribe + 4), burn.Strings[0]);
        Assert.Equal(s.Politics.NationAdjective(human), burn.Strings[1]);
        var built = Assert.Single(events, e => e.Key == "BUILT");
        Assert.Equal("Testville", built.Strings[0]);
        Assert.Equal(rules.Buildings[(int)Building.Docks].Name, built.Strings[1]);
    }

    [UiDataFact]
    public void StarvationIsReportedEvenAfterTheColonyVanished()
    {
        var (state, rules, names) = NewGame(true, 5);
        var s = Session(state, rules, names);
        int human = state.Header.HumanNation;
        s.DrainEvents();
        state.Header.Season = (Season)1;
        // FUN_0005f834 0x60440: FOOD1/2 (no death), STARVE1/2 (a colonist died), VANISH (the last one);
        // the "2" texts are the autumn ones. The colony may already be gone when the report is drained.
        s.Colonies.Events.Add(new Colonization.Game.Logic.Colonies.ColonyEvent(
            Colonization.Game.Logic.Colonies.ColonyEventKind.Famine, 0, Owner: human, Name: "Hungry"));
        s.Colonies.Events.Add(new Colonization.Game.Logic.Colonies.ColonyEvent(
            Colonization.Game.Logic.Colonies.ColonyEventKind.ColonistStarved, 0, Owner: human, Name: "Hungry"));
        s.Colonies.Events.Add(new Colonization.Game.Logic.Colonies.ColonyEvent(
            Colonization.Game.Logic.Colonies.ColonyEventKind.ColonyStarvedOut, 99, Owner: human, Name: "Gone"));
        s.DrainModuleEvents();
        var events = s.DrainEvents();
        Assert.Equal("Hungry", Assert.Single(events, e => e.Key == "FOOD2").Strings[0]);
        Assert.Equal("Hungry", Assert.Single(events, e => e.Key == "STARVE2").Strings[0]);
        Assert.Equal("Gone", Assert.Single(events, e => e.Key == "VANISH").Strings[0]);
    }
}
