using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Natives;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Combat;

public sealed partial class CombatEngine
{
    /// <summary>
    /// hunk47_start 0x2E13E..0x2E536: the diplomacy of an attack by <paramref name="unit"/> on (x, y) held by
    /// <paramref name="defender"/> (a nation). Natives: a human is asked WHACKINDIANS once per tribe (relation bit 4)
    /// while the tribe's tension is below 75, then the tribe's tension rises by (difficulty + 5), doubled when a
    /// dwelling is attacked (its alarm +256) and tripled again for a capital. Europeans: privateer attacks are
    /// remembered (relation bit 0x80, sometimes identified: bit 3/1); breaking a peace treaty is confirmed
    /// (HAVETREATY), refused while the treaty is fresh, and announced (SNEAK, CANCELPEACE / DECLAREWAR). False
    /// cancels the move (0x2EC14). The REF check before 0x2E13E is done by the unit mover.
    /// </summary>
    public bool ConfirmAttack(int unit, int x, int y, int defender)
    {
        var a = U(unit);
        int own = OwnerOf(a), def = defender;
        if (def < 0) return true;
        if (def >= 4)
        {
            int tribe = def - 4;                                               // hunk85_start
            if (Natives.Tension(tribe, own) < 75 && IsHuman(own) && (Natives.Relation(own, def) & 4) == 0)   // FUN_00050cec
            {
                if (Ask("WHACKINDIANS", own, unit, Plural(def)) != 1) return false;
                SetRelationBoth(own, def, 4);                                  // FUN_0003d8a6
            }
            int delta = Diff + 5;
            int s = SettlementAt(x, y);                                        // FUN_0005b6e0
            if (s >= 0)
            {
                var st = St.Settlements[s];                                    // FUN_00050c20
                delta *= 2;
                if (own < 4) st.Alarm[own] += 0x100;
                if ((st.Flags & 4) != 0) delta *= 3;
            }
            NativeAlarm.AddTension(Natives, tribe, own, delta);               // FUN_0005b4ae
            return true;
        }
        if (own < 4)
        {
            int top = Stacks.At(x, y);
            if (top >= 0 && U(top).Type == UnitType.Privateer) return true;
            if (a.Type == UnitType.Privateer)
            {
                var rel = St.Nations[def].Relations;
                rel[own] |= 0x80;
                if (Rnd.Next(0, 100) < Diff + 1)
                {
                    var w = St.Reports.Words806C4;
                    rel[own] |= (byte)((ushort)w[def] < (ushort)w[own] ? 2 : 8);
                }
                return true;
            }
        }
        if (own >= 4) return true;

        if (IsHuman(own) && (Natives.Relation(own, def) & 0x40) != 0 && Ask("HAVETREATY", own, unit, Plural(def)) != 2)
            return false;
        if ((Natives.Relation(own, def) & 0x40) != 0 && St.Nations[own].Bytes40[def] > 0) return false;
        if (IsHuman(def) && (Natives.Relation(def, own) & 0x40) != 0)        // FUN_0001d01a
            Show(new GameMessage(GameMessageKind.Info, "SNEAK", def) { Unit = unit }.S(0, Plural(own)));
        if ((Natives.Relation(own, def) & 0x40) != 0 || (Natives.Relation(def, own) & 0x40) != 0)
        {
            if (IsHuman(own)) Show(Info("CANCELPEACE", own, unit).S(0, Plural(def)).S(1, Plural(own)));
            else Show(Info("DECLAREWAR", own, unit).S(0, Adj(own)).S(1, Adj(def)));
            if (IsHuman(own) && (Natives.Relation(def, own) & 0x40) != 0) St.Nations[def].Relations[own] |= 2;
            Natives.ClearRelationBits(own, def, 0x40);                         // FUN_0003d910
        }
        St.Nations[own].Relations[def] &= 0xFE;
        return true;
    }

    /// <summary>FUN_0001d106 question; the answer is 1-based.</summary>
    private int Ask(string key, int nation, int unit, string s0)
    {
        var m = new GameMessage(GameMessageKind.Question, key, nation) { Unit = unit }.S(0, s0);
        _result.Messages.Add(key);
        return _s.Ask(m);
    }

    /// <summary>FUN_0003d8a6: sets relation bits in both directions.</summary>
    private void SetRelationBoth(int n1, int n2, int bits)
    {
        Natives.SetRelation(n1, n2, Natives.Relation(n1, n2) | bits);
        Natives.SetRelation(n2, n1, Natives.Relation(n2, n1) | bits);
    }
}
