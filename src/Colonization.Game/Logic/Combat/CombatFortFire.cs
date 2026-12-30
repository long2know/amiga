using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Natives;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Combat;

public sealed partial class CombatEngine
{
    /// <summary>
    /// FUN_0005f542 (colony selected in 0x825B8): a colony with a fort (1) and/or fortress (+1) fires on each
    /// adjacent ship of a nation it has no peace treaty with (relation bit 0x40; privateers are always fired on).
    /// The guns are a temporary type-23 unit with attack = pursuit = (1 + artillery in the colony) × level × 4 and 8
    /// moves (record 0x7A8E4), resolved by FUN_00052b26 as a full attack (FORTFIRE is shown when the target is
    /// visible to the viewing nation). Returns the result of each shot.
    /// </summary>
    public List<CombatResult> FortFire(int colony)
    {
        var shots = new List<CombatResult>();
        var c = St.Colonies[colony];
        int level = 0;
        string fortName = "";
        if (ColonyContext.Has(c, (int)Building.Fort))                         // FUN_0004d4c6(1)
        {
            level = 1;
            fortName = Rules.Buildings[(int)Building.Fort].Name;               // 0x80104
        }
        if (ColonyContext.Has(c, (int)Building.Fortress))
        {
            level++;
            fortName = Rules.Buildings[(int)Building.Fortress].Name;           // 0x80110
        }
        int x = c.X, y = c.Y, owner = (int)c.Owner;
        int guns = 1;
        for (int u = Shared.Top(x, y); u >= 0; u = Shared.Next(u))            // FUN_00023908 / FUN_000238ec
            if (U(u).Type == UnitType.Artillery) guns++;
        int strength = (short)(guns * level * 4);
        if (strength == 0) return shots;

        for (int d = 0; d < 8; d++)
        {
            int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
            // DEVIATION: the original reads past the map edge (FUN_00025176 has no bounds check).
            if (!Map.InBounds(nx, ny) || !Map.IsWater(nx, ny)) continue;      // FUN_00025176
            int ship = Shared.Top(nx, ny);
            while (ship >= 0 && !IsShip(U(ship).Type)) ship = Shared.Next(ship);
            if (ship < 0) continue;
            var s = U(ship);
            int shipOwner = OwnerOf(s);
            if (shipOwner == owner) continue;
            if ((Natives.Relation(owner, shipOwner) & 0x40) != 0 && s.Type != UnitType.Privateer) continue;   // hunk74_start

            string shipName = NameOf((int)s.Type);                             // string slot 3
            int view = H.ViewNation;                                           // 0x7A472
            bool visible = _s.Sight.NextToNation(x, y, view)                   // FUN_00024608
                           || (s.NationByte & (0x10 << view)) != 0;
            int temp = CreateTemp(Rules.Units[(int)UnitType.Artillery].Icon, x, y, owner, strength, fortName);   // FUN_00029dc2, 0x7A83E
            Temp.Pursuit = strength;                                           // 0x7A8EF
            Temp.MovesThirds = 8;                                              // 0x7A8E8
            U(temp).Byte05 = 0;
            if (visible)
            {
                // DEVIATION: the cannon animation FUN_000361ea is not reproduced.
                _s.Post(Info("FORTFIRE", owner).S(0, fortName).S(1, c.Name).S(2, Adj(shipOwner)).S(3, shipName));
            }
            var r = Resolve(temp, nx, ny, visible, true);                      // FUN_00052b26(temp, nx, ny, visible, 1)
            if (visible) r.Messages.Insert(0, "FORTFIRE");
            DeleteTemp();                                                      // FUN_00029e82
            shots.Add(r);
        }
        return shots;
    }
}
