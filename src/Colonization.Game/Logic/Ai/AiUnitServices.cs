using Colonization.Game.Logic.Units;

namespace Colonization.Game.Logic.Ai;

/// <summary>
/// Headless <see cref="IUnitServices"/> for computer players when no game shell supplies one: no dialogs (a
/// computer player never sees them), colonies founded through <see cref="Colonies.ColonyFounding"/>
/// (FUN_000376a2's AI path), treasure credited by the caller. Combat (FUN_00052b26) is not part of the AI
/// port: <see cref="AttackHandler"/> is called when set, otherwise the attack only ends the attacker's moves.
/// </summary>
public class AiUnitServices : IUnitServices
{
    private readonly AiContext _c;

    public AiUnitServices(AiContext context) => _c = context;

    /// <summary>FUN_00052b26(unit, x, y, 0, 0): set by the shell once Logic/Combat exists.</summary>
    public Action<int, int, int, bool>? AttackHandler { get; set; }

    public long Ticks => _c.Ticks();
    public virtual void Message(string key, int unit) { }
    public virtual int Choose(string key, int unit) => 1;
    public virtual bool EnterVillage(int unit, int x, int y) => true;
    public virtual bool EnterForeignColony(int unit, int colony) => true;
    public virtual bool ConfirmAttack(int unit, int x, int y, int defender) => true;

    public virtual void Attack(int unit, int x, int y, bool visible)
    {
        if (AttackHandler != null) AttackHandler(unit, x, y, visible);
        else _c.Stacks.EndMoves(unit);
    }

    public virtual int TribeAttitude(int tribe, int nation) => _c.Natives.Tension(tribe, nation);
    public virtual void MeetTribe(int tribe) { }
    public virtual void ExploreRumour(int unit, int x, int y) { }
    public virtual void MeetForeign(int unit, int x, int y, int nation) { }
    public virtual void TreasureArrived(int nation, int unit) { }
    public virtual void OpenColony(int colony) { }
    public virtual void ArrivedInColony(int unit, int colony) { }
    public virtual void Hint(int id) { }
    public virtual void ColonySeen(int colony, int nation) { }
    public virtual void PacificSighted() { }
    public virtual void LandHo() { }

    /// <summary>FUN_00038470: the ship leaves for Europe (headless: straight into the transit lane).</summary>
    public virtual void SailToEurope(int unit, bool announce) => _c.Transit.SailToEurope(unit);

    public virtual void AnimateMove(int unit, int fromX, int fromY, int x, int y) { }
    public virtual void Redraw(int x, int y, int w, int h) { }
    public virtual void ShowUnit(int unit) { }
    public virtual void PioneerColonyBonus(int unit, int x, int y, bool road) { }
    public virtual void WorkOnNativeLand(int unit, int x, int y, bool road) { }

    /// <summary>
    /// FUN_000376a2 for a computer player: clears +0x16 and the orders, ends the unit's moves, stamps the turn
    /// into the nation's +0x46 and founds the colony (FUN_00060f62) under the next name of the nation's list
    /// (hunk62_start, counter at player +0x32).
    /// </summary>
    public virtual bool FoundColony(int unit)
    {
        var u = _c.Unit(unit);
        int n = (int)u.Owner;
        u.Byte16 = 0;
        u.Orders = State.UnitOrders.None;
        _c.Stacks.EndMoves(unit);
        if (n < 4) _c.Nation(n).Word46 = _c.Header.Turn;
        string? name = null;
        if (_c.ColonyNames != null && n < 4)
        {
            short counter = _c.State.Players[n].Word32;
            name = _c.ColonyNames.Next(n, ref counter);
            _c.State.Players[n].Word32 = counter;
        }
        return _c.Founding.Found(n, u.X, u.Y, unit, name) >= 0;
    }
}
