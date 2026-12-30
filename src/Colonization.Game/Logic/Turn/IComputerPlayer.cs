using Colonization.Game.Logic.Game;

namespace Colonization.Game.Logic.Turn;

/// <summary>
/// FUN_0004cc12(n): a computer player's unit turn, called by the main loop FUN_00038e1e for every nation under
/// computer control (and for the human's nation while it is on auto-play). The AI module plugs its implementation
/// in through <see cref="GameSession"/>.
/// </summary>
public interface IComputerPlayer
{
    void NationTurn(GameSession session, int nation);
}

/// <summary>
/// Fallback computer player used until the AI unit turn (FUN_0004cc12) is plugged in: every unit of the nation
/// carries out its standing orders (trade route, go-to, fortify, build colony, plow, road) through the same
/// <see cref="Units.UnitCommands.Execute"/> the human loop uses, and units without orders keep their moves.
/// </summary>
public sealed class StandingOrdersPlayer : IComputerPlayer
{
    public static readonly StandingOrdersPlayer Instance = new();

    /// <summary>Executions per unit after which a unit that keeps its moves is stopped.</summary>
    public const int MaxStepsPerUnit = 64;

    public void NationTurn(GameSession session, int nation)
    {
        // DEVIATION: FUN_0004cc12 (the AI's per-unit decisions) is not part of this module; only standing orders run.
        var state = session.State;
        for (int i = 0; i < state.Units.Count; i++)
        {
            var u = state.Units[i];
            if ((u.NationByte & 0x0F) != nation) continue;
            int steps = 0;
            int count = state.Units.Count;
            while (i < state.Units.Count && state.Units[i] == u && session.Commands.Selectable(i)
                   && session.Commands.Execute(i))
            {
                if (state.Units.Count != count || ++steps >= MaxStepsPerUnit) break;
            }
            if (i < state.Units.Count && state.Units[i] == u && steps >= MaxStepsPerUnit) session.MapStacks.EndMoves(i);
        }
        session.DrainModuleEvents();
    }
}
