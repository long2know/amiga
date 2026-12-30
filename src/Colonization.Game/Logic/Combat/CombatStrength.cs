using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Units;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Combat;

public sealed partial class CombatEngine
{
    /// <summary>
    /// FUN_00055cb4(unit, attack): basic strength × 8. Base attack/defence from the type (damaged artillery −2, stored
    /// at 0x82710/0x82712); veteran soldier/dragoon ×1.5 (flag 0x0002); privateer with Drake ×1.5 (flag 0x4000); a
    /// ship loses 1 per hold in use (flag 0x0004). The attack sets flag 0x0001 of 0x82708; the defence uses 0x8270A.
    /// </summary>
    public int Strength(int unit, bool attack)
    {
        var u = U(unit);
        int type = (int)u.Type;
        ushort flags = attack ? (ushort)1 : (ushort)0;
        int b = attack ? AttackOf(type) : DefenseOf(type);
        if (u.Type == UnitType.Artillery && (u.Byte04 & 0x80) != 0) b -= 2;
        if (attack) AttackBase = b;
        else DefenceBase = b;
        short s = (short)(b * 8);
        if ((u.Type == UnitType.Soldier || u.Type == UnitType.Dragoon) && u.Specialty == Job.Soldier)
        {
            s = (short)((s >> 1) + s);
            flags |= 0x0002;
        }
        if (u.Type == UnitType.Privateer && Natives.HasFather(OwnerOf(u), FoundingFather.FrancisDrake))
        {
            s = (short)((s >> 1) + s);
            flags |= 0x4000;
        }
        if (IsShip(type))
        {
            s -= u.HoldCount;
            if (u.HoldCount != 0) flags |= 0x0004;
        }
        if (attack) AttackFlags |= flags;
        else DefenceFlags |= flags;
        return s;
    }

    /// <summary>
    /// FUN_00055dda(defender, attacker): defence strength with the tile bonus in 25 % steps. A dwelling gives 2 (4 from
    /// tribe level 2, doubled for a capital); a colony 2 + 2 per stockade/fort/fortress; open terrain its @TERRAIN
    /// defence bonus, which becomes the attacker's ambush bonus (0x82714) instead when a native attacks a European in
    /// the open (unless fortified), or after independence when a human attacks outside colonies. Fortified non-ships
    /// get +2 while the bonus is below 5.
    /// </summary>
    public int Defence(int def, int att)
    {
        var d = U(def);
        var a = U(att);
        int defN = OwnerOf(d), attN = OwnerOf(a);
        int s = Strength(def, false);
        int bonus = 0;
        Ambush = 0;
        int settlement = Map.SettlementTribe(d.X, d.Y) >= 0 ? SettlementAt(d.X, d.Y) : -1;
        if (Map.SettlementTribe(d.X, d.Y) >= 0)
        {
            bonus = 2;
            if (settlement >= 0)
            {
                var st = St.Settlements[settlement];
                int tribe = (int)st.Owner - 4;
                if (tribe >= 0 && tribe < St.Tribes.Length && St.Tribes[tribe].Level > 1)
                {
                    bonus = 4;
                    DefenceFlags |= 0x0010;
                }
                if ((st.Flags & 4) != 0)
                {
                    bonus *= 2;
                    DefenceFlags |= 0x0020;
                }
            }
            DefenceFlags |= 0x0008;
        }
        else if (TileOwners.ColonyOwner(Map, d.X, d.Y) >= 0)
        {
            int c = Shared.ColonyAt(d.X, d.Y);
            int forts = 0;
            if (c >= 0)
            {
                var col = St.Colonies[c];
                for (int b = 0; b < 3; b++)
                    if (ColonyContext.Has(col, b)) forts++;
            }
            bonus = forts * 2 + 2;
            DefenceFlags |= 0x0040;
        }
        else
        {
            int terrain = TerrainDefense(d.X, d.Y);
            bool ambush;
            if (defN > 3 || (attN < 4 && (!Declared || !IsHuman(attN))))
            {
                DefenceFlags |= 0x0080;
                bonus = terrain;
                ambush = false;
            }
            else if (attN < 4)
            {
                ambush = true;
                if (TileOwners.ColonyOwner(Map, d.X, d.Y) >= 0 || TileOwners.ColonyOwner(Map, a.X, a.Y) >= 0)
                {
                    ambush = false;
                    DefenceFlags |= 0x0080;
                    bonus = terrain;
                }
            }
            else ambush = d.Orders != UnitOrders.Fortified;
            if (ambush)
            {
                Ambush = terrain;
                AttackFlags |= 0x0080;
            }
        }
        if (d.Orders == UnitOrders.Fortified && !IsShip(d.Type) && (short)bonus < 5)
        {
            bonus += 2;
            DefenceFlags |= 0x2000;
        }
        return (short)(s * (bonus + 4)) >> 2;
    }

    /// <summary>FUN_0002513a + @TERRAIN column 2: defence bonus of the tile's terrain.</summary>
    private int TerrainDefense(int x, int y)
    {
        int t = Map.EffectiveType(x, y);
        return t >= 0 && t < Rules.Terrain.Count ? (byte)Rules.Terrain[t].DefenseBonus : 0;
    }

    /// <summary>
    /// FUN_0006490a: a ship's evasion value: moves + 3, doubled for a privateer, +3 for a galleon, −4 per hold in
    /// use, at least 1.
    /// </summary>
    public int EvadeValue(int unit)
    {
        var u = U(unit);
        int e = MovesThirds(unit) + 3;
        if (u.Type == UnitType.Privateer) e *= 2;
        if (u.Type == UnitType.Galleon) e += 3;
        e -= u.HoldCount * 4;
        return Math.Max(e, 1);
    }
}
