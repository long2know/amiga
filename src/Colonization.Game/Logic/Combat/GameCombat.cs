using System.Runtime.CompilerServices;
using Colonization.Game.Logic.Ai;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Game;

namespace Colonization.Game.Logic.Combat;

/// <summary>
/// The <see cref="ICombat"/> implementation the turn code plugs in: one <see cref="CombatEngine"/> per session.
/// </summary>
public sealed class GameCombat : ICombat
{
    public static readonly GameCombat Instance = new();

    // Shared by every instance so that the session's adapter and CombatOdds use the same engine (globals, Last).
    private static readonly ConditionalWeakTable<GameSession, CombatEngine> Engines = new();

    /// <summary>The combat engine of <paramref name="session"/> (its globals and last result).</summary>
    public CombatEngine EngineFor(GameSession session) => Engines.GetValue(session, s => new CombatEngine(s));

    /// <summary>The result of the last combat resolved in <paramref name="session"/>.</summary>
    public CombatResult Last(GameSession session) => EngineFor(session).Last;

    public bool ConfirmAttack(GameSession session, int unit, int x, int y, int defender) =>
        EngineFor(session).ConfirmAttack(unit, x, y, defender);

    /// <summary>Raised after every attack resolved through <see cref="Attack"/> (human, computer powers and braves).</summary>
    public static event Action<GameSession, CombatResult>? Resolved;

    public void Attack(GameSession session, int unit, int x, int y, bool visible)
    {
        var r = EngineFor(session).Resolve(unit, x, y, visible, true);
        Resolved?.Invoke(session, r);
    }

    /// <summary>FUN_0005abde action 9: FUN_00052b26(unit, dwelling x, dwelling y, 1, 1).</summary>
    public void AttackSettlement(GameSession session, int unit, int settlement)
    {
        var s = session.State.Settlements[settlement];
        EngineFor(session).Resolve(unit, s.X, s.Y, true, true);
    }

    public void FortFire(GameSession session, ColonyContext context, int colony) =>
        EngineFor(session).FortFire(colony);
}

/// <summary>The AI's odds query (FUN_00052b26 with mode 0) answered by the combat engine.</summary>
public sealed class CombatOdds : IAiCombat
{
    private readonly CombatEngine _engine;

    public CombatOdds(GameSession session) => _engine = GameCombat.Instance.EngineFor(session);

    public int Odds(int unit, int x, int y) => _engine.Odds(unit, x, y);
}
