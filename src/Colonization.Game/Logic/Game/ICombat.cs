using Colonization.Game.Logic.Colonies;

namespace Colonization.Game.Logic.Game;

/// <summary>
/// The combat entry points the turn code calls (hunk86 FUN_00052b26 and its callers). Combat is a separate module;
/// <see cref="GameSession"/> takes an implementation so it can be plugged in without touching the wiring here.
/// </summary>
public interface ICombat
{
    /// <summary>
    /// The confirmation of an attack by a human (FUN_00036be0 attack branch: ATTACK / declaration of war / ambush
    /// questions). False cancels the move.
    /// </summary>
    bool ConfirmAttack(GameSession session, int unit, int x, int y, int defender);

    /// <summary>FUN_00052b26(unit, x, y, ..., visible, 1): resolves an attack on (x, y).</summary>
    void Attack(GameSession session, int unit, int x, int y, bool visible);

    /// <summary>FUN_0005abde action 9: a unit attacks a native settlement from the village menu.</summary>
    void AttackSettlement(GameSession session, int unit, int settlement);

    /// <summary>Colony turn: a fortress/fort fires on adjacent enemy ships (IColonyHooks.FortFire).</summary>
    void FortFire(GameSession session, ColonyContext context, int colony);
}

/// <summary>
/// Used while the combat module is not plugged in: no attack is confirmed, so no attack is resolved (the moving
/// unit stays where it is), and forts do not fire.
/// </summary>
public sealed class NoCombat : ICombat
{
    public static readonly NoCombat Instance = new();

    public bool ConfirmAttack(GameSession session, int unit, int x, int y, int defender) => false;
    public void Attack(GameSession session, int unit, int x, int y, bool visible) { }
    public void AttackSettlement(GameSession session, int unit, int settlement) { }
    public void FortFire(GameSession session, ColonyContext context, int colony) { }
}
