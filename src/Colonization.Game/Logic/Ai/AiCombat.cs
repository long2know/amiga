using Colonization.Game.Logic.Natives;

namespace Colonization.Game.Logic.Ai;

/// <summary>
/// The evaluation mode of the combat routine FUN_00052b26 (called with mode 0 by the unit AI at 0x4AF90): the
/// attacker's odds against the tile without fighting. The combat module owns the real routine; the AI only needs
/// this number.
/// </summary>
public interface IAiCombat
{
    /// <summary>FUN_00052b26(unit, x, y, 0): (attack strength &lt;&lt; 3) / (defence + 1) (return at 0x530F0).</summary>
    int Odds(int unit, int x, int y);
}

/// <summary>
/// The arithmetic of FUN_00052b26's evaluation return (0x530F0): the defender chosen by hunk86_start, its defence
/// FUN_00055dda and the attacker's FUN_00055cb4 strength.
/// </summary>
public sealed class AiCombatEstimate : IAiCombat
{
    private readonly AiContext _c;

    public AiCombatEstimate(AiContext c) => _c = c;

    public int Odds(int unit, int x, int y)
    {
        int top = _c.Stacks.At(x, y);
        int defender = top < 0 ? -1 : NativeUnitAi.ChooseDefender(_c.Natives, top, unit);
        int att = _c.Strength(unit, true);
        int def = defender < 0 ? 0 : NativeUnitAi.DefenseStrength(_c.Natives, defender, unit);
        return (short)((short)(att << 3) / (short)(def + 1));
    }
}
