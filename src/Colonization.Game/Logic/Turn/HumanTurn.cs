using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Units;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Turn;

/// <summary>
/// The human player's turn FUN_00020c3e (hunk15) split at its input points. The original loops while the game
/// runs (Words49E[0]) and the turn lasts (Words49E[1]): it selects the next movable unit (FUN_00025034 →
/// FUN_000242a2), executes its standing orders (FUN_00020b9a), and otherwise waits for a key (FUN_0002090e).
/// When no unit can move it enters the "end of turn" state (Words49E[2] = 1, 0x7A46C = 1); unless the
/// "end of turn" option (GameFlags 0x800) is set the turn ends by itself once the player gave any order.
/// </summary>
public sealed class HumanTurn
{
    /// <summary>Standing-order executions of a single unit before it is forced to wait (loop guard).</summary>
    public const int MaxExecutions = 256;

    private readonly GameSession _s;
    private bool _hadControl;
    private int _executions;
    private int _executedUnit = -1;

    internal HumanTurn(GameSession session) => _s = session;

    private GameHeader H => _s.State.Header;

    /// <summary>True while the human loop runs (Words49E[1]).</summary>
    public bool Active => H.Words49E[1] != 0;

    /// <summary>The "end of turn" state: no unit can move (Words49E[2]).</summary>
    public bool EndOfTurn => H.Words49E[2] != 0;

    /// <summary>FUN_00020c3e entry: the loop starts with no active unit and selects the first one.</summary>
    public void Begin()
    {
        H.Words49E[1] = 1;
        H.ActiveUnit = -1;
        _hadControl = false;
        _executedUnit = -1;
        _executions = 0;
        SelectNext(true);
    }

    /// <summary>
    /// Runs the loop until it needs the player. Returns true when waiting for input (unit command or end of
    /// turn), false when the turn is over.
    /// </summary>
    public bool Step()
    {
        while (H.Words49E[0] != 0 && H.Words49E[1] != 0)
        {
            if (H.Word46C == 0 && !_s.Commands.Selectable(H.ActiveUnit)) SelectNext(false);
            if (H.Words49E[1] == 0) break;
            if (H.Word46C != 0) return true;
            int unit = H.ActiveUnit;
            if (unit != _executedUnit)
            {
                _executedUnit = unit;
                _executions = 0;
            }
            if (_s.Commands.Execute(unit))
            {
                _s.DrainModuleEvents();
                // DEVIATION: the original relies on every standing order consuming moves; a unit whose orders
                // keep failing without moving would loop forever, so it is made to wait after many steps.
                if (++_executions >= MaxExecutions && unit < _s.State.Units.Count && _s.Commands.Selectable(unit))
                    _s.MapStacks.EndMoves(unit);
                continue;
            }
            _s.DrainModuleEvents();
            TutorialHints.Check(_s);   // FUN_00020c3e: FUN_0001d3d6 while waiting for a key
            return true;
        }
        H.Words49E[1] = 0;
        return false;
    }

    /// <summary>The player acted (any command except End Turn); this enables the automatic end of turn.</summary>
    internal void PlayerActed()
    {
        _hadControl = true;
        _executedUnit = -1;
    }

    /// <summary>
    /// FUN_00020c3e selection: a new unit is chosen when the active one cannot move (or when forced); with none
    /// left the end-of-turn state starts, and the turn ends at once if the player has acted and the "end of turn"
    /// option (0x800) is off.
    /// </summary>
    internal void SelectNext(bool force)
    {
        if (force || !_s.Commands.Selectable(H.ActiveUnit))
            _s.Mover.Activate(_s.Commands.NextUnit(H.ActiveUnit));
        if (H.ActiveUnit < 0)
        {
            H.Words49E[2] = 1;
            H.Word46C = 1;
            if (_hadControl && (H.GameFlags & 0x800) == 0) H.Words49E[1] = 0;
        }
        else
        {
            H.Word46C = 0;
            H.Words49E[2] = 0;
        }
        _s.DrainModuleEvents();
        TutorialHints.Check(_s);       // end of FUN_0001e278: FUN_0001d3d6 for the selected unit
    }

    /// <summary>End Turn (Enter / 'E' in the end-of-turn state): the loop finishes.</summary>
    internal void End() => H.Words49E[1] = 0;

    /// <summary>A unit was clicked: it becomes active and the end-of-turn state is left.</summary>
    internal void Activate(int unit)
    {
        _s.Mover.Activate(unit);
        H.Word46C = 0;
        H.Words49E[2] = 0;
        PlayerActed();
    }
}
