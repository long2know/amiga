using System.Diagnostics;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Ai;
using Colonization.Game.Logic.Combat;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.NewGame;
using Colonization.Game.Logic.Turn;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.World;

namespace Colonization.Game.Tests;

/// <summary>The AI player with the wall-clock time of every computer nation turn recorded.</summary>
public sealed class TimedComputer : IComputerPlayer
{
    private readonly IComputerPlayer _inner = new AiComputerPlayer();

    public List<(int Turn, int Nation, double Ms)> Samples { get; } = new();

    public void NationTurn(GameSession session, int nation)
    {
        var sw = Stopwatch.StartNew();
        _inner.NationTurn(session, nation);
        Samples.Add((session.Header.Turn, nation, sw.Elapsed.TotalMilliseconds));
    }
}

/// <summary>Decisions that record every question/notice key asked, answering 1 or a per-key override.</summary>
public sealed class RecordingDecisions : IGameDecisions
{
    public Dictionary<string, int> Answers { get; } = new(StringComparer.Ordinal);
    public List<string> Asked { get; } = new();
    public int Default { get; set; } = 1;

    public int Ask(GameMessage message)
    {
        Asked.Add(message.Key ?? message.Kind.ToString());
        return message.Key != null && Answers.TryGetValue(message.Key, out int a) ? a : Default;
    }

    public string Enter(GameMessage message, string proposed) => proposed;
}

/// <summary>Shared set-up for the war / AI / endgame playtests: real rules, real combat, real AI.</summary>
public static class PlaytestWar
{
    public static (GameState State, GameRules Rules, ColonyNames Names) NewGame(bool america, Nation nation,
        ushort seed, Difficulty difficulty = Difficulty.Conquistador)
    {
        var assets = UiData.Assets;
        assets.Language = "ENG";
        var rules = GameRules.Load(assets);
        var options = new NewGameOptions(america, difficulty, nation, "Tester",
            new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 1, Climate = 1, Erosion = 1 });
        var state = new NewGameSetup(assets, rules, new GameRandom(seed), () => 99).Create(options);
        return (state, rules, ColonyNames.Load(assets));
    }

    public static GameSession Session(GameState state, GameRules rules, ColonyNames names, IGameDecisions? decisions = null,
        IComputerPlayer? computer = null, bool resumed = false, AiState? ai = null, ushort seed = 7, Func<long>? ticks = null)
    {
        var s = new GameSession(state, rules, new GameRandom(seed), new GameSessionOptions
        {
            Decisions = decisions ?? new RecordingDecisions { Answers = { ["SAILHOME"] = 2, ["LANDFALL"] = 2, ["LANDFALL2"] = 2 } },
            Computer = computer ?? new TimedComputer(),
            Combat = GameCombat.Instance,
            Ticks = ticks ?? (() => 1234),
            ColonyNames = names,
            Resumed = resumed,
            AiState = ai,
        });
        s.Ai.Combat = new CombatOdds(s);
        return s;
    }

    public static void CheckInvariants(GameState st)
    {
        if (st.Units.Count != st.Header.UnitCount) throw new Exception("unit count mismatch");
        if (st.Colonies.Count != st.Header.ColonyCount) throw new Exception("colony count mismatch");
        foreach (var c in st.Colonies)
        {
            if ((int)c.Owner is < 0 or > 3) throw new Exception($"colony {c.Name} owner {c.Owner}");
            if (c.Population < 1 || c.Population > Colony.MaxColonists) throw new Exception($"colony {c.Name} pop {c.Population}");
        }
        foreach (var u in st.Units)
            if ((u.NationByte & 0x0F) > 11) throw new Exception($"unit owner {u.NationByte}");
    }

    /// <summary>
    /// A passive human: the first land unit founds a colony as soon as it can; afterwards every unit skips.
    /// Returns the turns played.
    /// </summary>
    public static int PlayPassive(GameSession s, int turns, Random rnd, Action? perTurn = null)
    {
        int start = s.Turn.TurnsCompleted;
        int lastTurn = s.Turn.TurnsCompleted;
        var phase = s.Run();
        int commands = 0;
        while (phase != TurnPhase.GameOver && s.Turn.TurnsCompleted - start < turns)
        {
            if (++commands > 400_000) throw new Exception("the game does not progress");
            int human = s.Header.HumanNation;
            if (phase == TurnPhase.EndOfTurn || s.ActiveUnit < 0) phase = s.EndTurn();
            else if (s.State.Colonies.Any(c => (int)c.Owner == human)) phase = s.Skip();
            else
            {
                var u = s.State.Units[s.ActiveUnit];
                if (!s.Map.IsWater(u.X, u.Y) && rnd.Next(3) == 0) s.BuildColony();
                else if (rnd.Next(30) == 0) phase = s.Skip();
                else phase = s.Move((Direction)rnd.Next(8));
            }
            phase = s.Phase;
            s.DrainEvents();
            CheckInvariants(s.State);
            if (s.Turn.TurnsCompleted != lastTurn)
            {
                lastTurn = s.Turn.TurnsCompleted;
                perTurn?.Invoke();
            }
        }
        return s.Turn.TurnsCompleted - start;
    }
}
