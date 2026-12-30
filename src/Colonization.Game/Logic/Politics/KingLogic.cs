using Colonization.Game.Logic.Europe;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Politics;

/// <summary>
/// The King (hunk96 tax events, hunk70 Royal Expeditionary Force, hunk79 frigate offer): tax raises/cuts,
/// the King's European wars, REF growth and the free frigate. Tax refusal (tea party, boycott) is done by
/// <see cref="EuropeTax.ChangeTax"/> through <see cref="PoliticsContext.ChangeTax"/>.
/// </summary>
public sealed class KingLogic
{
    /// <summary>FUN_0003b9f4: REF points needed for one more unit.</summary>
    public const int RoyalForceUnitCost = 1800;

    /// <summary>GameENG keys of the tax events in FUN_00072afe order.</summary>
    public static readonly IReadOnlyList<string> TaxEventKeys = ["KINGVICTORY", "KINGWIFE", "KINGWAR", "KINGNAVACT", "KINGSTAMPACT"];

    private readonly PoliticsContext _c;

    public KingLogic(PoliticsContext context) => _c = context;

    /// <summary>
    /// FUN_00072afe(n): the King's tax event, tried once per turn for every nation. Needs a colony and turn ≥ 30.
    /// It happens when turn % period == 0 where period = 18 (15 after 1600, -3 after 1700 and after 1750) minus
    /// 2·(difficulty - 2) for a human, and the tax rate is at most 85. Then v = Random(1, 1000) + 10 × rebel % +
    /// turn/30 + gold/100 + report 0x806B4[n] − 5 × tax:
    /// v &lt; 100 KINGVICTORY lowers the tax by min(Random(2, 5), tax) (no event at 0%); v &lt; 650 (fewer than 30
    /// marriages) KINGWIFE +1; v &lt; 950 KINGWAR +2 (a new war, Random(1, 8) ≠ last); v &lt; 1100 KINGNAVACT
    /// +Random(3, 4); else KINGSTAMPACT +Random(5, 8). The delta goes to nation +0x10 and through FUN_00070a34.
    /// Returns true when an event took place (FUN_00072e0a then skips <see cref="KingNewWar"/>).
    /// </summary>
    public bool TaxEvent(int nation)
    {
        var g = _c.Game;
        var h = _c.Header;
        var n = _c.Nation(nation);
        if (g.Reports.ColoniesPerNation[nation] == 0 || h.Turn < 30) return false;
        int period = 18;
        if (h.Year > 1600) period = 15;
        if (h.Year > 1700) period -= 3;
        if (h.Year > 1750) period -= 3;
        int adj = _c.IsHuman(nation) ? (_c.Difficulty - 2) * 2 : 0;
        int divisor = (short)(period - adj);
        if (h.Turn % divisor != 0) return false;
        if ((sbyte)n.TaxRate > 85) return false;

        int r = _c.Random.Next(1, 1000);
        int v = (short)(r + h.Word4AC * 10 + h.Turn / 30 + (short)(n.Gold / 100) + _c.Report(2, nation) - (sbyte)n.TaxRate * 5);
        string key;
        int delta;
        var e = new PoliticsEvent("", nation);
        if (v < 100)
        {
            int cut = _c.Random.Next(2, 5);
            if (cut >= (sbyte)n.TaxRate) cut = (sbyte)n.TaxRate;
            if (cut <= 0) return false;
            delta = -cut;
            key = "KINGVICTORY";
            e.L(2, "COUNTRIES", (sbyte)h.Byte484 - 1);
        }
        else if (v < 650 && (sbyte)h.Byte483 < 30)
        {
            delta = 1;
            int wives = Math.Max((sbyte)h.Byte483 + 1, 1);
            h.Byte483 = (byte)wives;
            key = "KINGWIFE";
            e.L(2, "ORDINAL", wives - 1);
        }
        else if (v < 950)
        {
            delta = 2;
            int war;
            do war = _c.Random.Next(1, 8);
            while (war == (sbyte)h.Byte484);
            h.Byte484 = (byte)war;
            key = "KINGWAR";
            e.L(2, "COUNTRIES", war - 1);
        }
        else if (v < 1100)
        {
            delta = _c.Random.Next(3, 4);
            key = "KINGNAVACT";
        }
        else
        {
            delta = _c.Random.Next(5, 8);
            key = "KINGSTAMPACT";
            e.S(2, _c.CountryName(nation));
        }
        var ev = new PoliticsEvent(key, nation).S(0, _c.DifficultyTitle).S(1, _c.LeaderName(nation)).S(2, e.Strings[2]);
        ev.ListStrings.AddRange(e.ListStrings);
        n.Words0C[2] = (short)delta;
        _c.ChangeTax(nation, delta, ev);
        return true;
    }

    /// <summary>
    /// FUN_000727c0: the King declares war on a European neighbour of the human player (current nation
    /// <paramref name="nation"/>). Needs a human without Franklin, turn × (difficulty + 2) ≥ 800, peace with at
    /// least one other active nation and war with none. After srand, Random(0, 80 − 20 × peaceful) must not exceed
    /// the difficulty; the enemy is Random(0, 3) until it is another nation at peace and not independent.
    /// Soldiers = 1 (+ (gap &gt;&gt; 3) when the enemy's 0x806D4 military is larger by gap, at most 6 − difficulty),
    /// gold = 100 × (difficulty + 1) (+25 × gap, at most 500 × (5 − difficulty)). KINGNEWWAR is shown, the gold
    /// paid and veteran soldiers created in Europe; peace (0x40) is replaced by 0x10 both ways and 0x7A4A4[enemy]
    /// remembers the turn. Returns the enemy or -1.
    /// </summary>
    public int KingNewWar(int nation)
    {
        var h = _c.Header;
        if (!_c.IsHuman(nation) || _c.HasFather(nation, FoundingFather.BenjaminFranklin)) return -1;
        if ((short)(h.Turn * (_c.Difficulty + 2)) < 800) return -1;
        int peace = 0, war = 0;
        for (int m = 0; m < 4; m++)
        {
            if (m == nation || m == _c.RefNation || (_c.Nation(m).Flags & 4) != 0) continue;
            int rel = _c.Natives.Relation(nation, m);
            if ((rel & RelationBits.Peace) != 0) peace++;
            if (RelationBits.IsWar(rel)) war++;
        }
        if (peace == 0 || war != 0) return -1;
        _c.Random.Randomize(_c.Host.Ticks());
        if (_c.Random.Next(0, 80 - 20 * peace) > _c.Difficulty) return -1;
        int t;
        do
        {
            do t = _c.Random.Next(0, 3);
            while (t == nation);
        } while ((_c.Natives.Relation(nation, t) & RelationBits.Peace) == 0 || (_c.Nation(t).Flags & 4) != 0);

        var d = _c.Game.Reports.Data806D4;
        int count = 1, gold = (_c.Difficulty + 1) * 100;
        if (d[nation] < d[t])
        {
            int gap = d[t] - d[nation];
            count = (gap >> 3) + 1;
            gold = (short)(gap * 25 + gold);
        }
        count = Math.Min(count, 6 - _c.Difficulty);
        gold = Math.Min(gold, 500 * (5 - _c.Difficulty));
        _c.Show(new PoliticsEvent("KINGNEWWAR", nation).S(0, _c.DifficultyTitle).S(1, _c.LeaderName(nation))
            .S(2, _c.NationAdjective(t)).N(0, gold).N(1, count).D("enemy", t));
        _c.Nation(nation).Gold += gold;
        for (int i = 0; i < count; i++)
        {
            int u = _c.Stacks.Create(_c.Rules, UnitType.Soldier, nation, nation + 0x78, nation + 0x78);
            if (u < 0) break;
            _c.Game.Units[u].Specialty = Job.Soldier;
        }
        _c.Natives.ClearRelationBits(nation, t, RelationBits.Peace);
        SetRelationBits(nation, t, RelationBits.KingsWar);
        h.Words4A4[t] = h.Turn;
        return t;
    }

    /// <summary>FUN_0003d8a6: sets relation bits both ways between two nations.</summary>
    public void SetRelationBits(int a, int b, int bits)
    {
        _c.Natives.SetRelation(a, b, _c.Natives.Relation(a, b) | bits);
        _c.Natives.SetRelation(b, a, _c.Natives.Relation(b, a) | bits);
    }

    /// <summary>FUN_0003d910: clears relation bits both ways.</summary>
    public void ClearRelationBits(int a, int b, int bits) => _c.Natives.ClearRelationBits(a, b, bits);

    /// <summary>
    /// FUN_00072e0a tail: the per-turn King step for the current nation: <see cref="TaxEvent"/> and, when nothing
    /// happened, <see cref="KingNewWar"/>.
    /// </summary>
    public void KingTurn(int nation)
    {
        if (!TaxEvent(nation)) KingNewWar(nation);
    }

    /// <summary>
    /// FUN_0003b9f4: before the declaration the King adds diff × 8 + 10 points (doubled after 1599, 1699 and
    /// 1749) to nation +0x22; at 1800 a unit is added to the REF: regulars, unless cavalry (regulars + 2)/3 &gt;
    /// cavalry, artillery (regulars/4 &gt; artillery) or a man-o-war ((all + 5)/10 &gt; ships) is due (later tests
    /// win). KINGBUY names it; 1800 points are spent and nation +0x0E gains report 0x806AC[n].
    /// Returns the kind added (0 regulars, 1 cavalry, 2 man-o-war, 3 artillery) or -1.
    /// </summary>
    public int GrowRoyalForce(int nation)
    {
        if (_c.Declared) return -1;
        var h = _c.Header;
        var n = _c.Nation(nation);
        int inc = (short)(_c.Difficulty * 8 + 10);
        if (h.Year > 1599) inc = (short)(inc * 2);
        if (h.Year > 1699) inc = (short)(inc * 2);
        if (h.Year > 1749) inc = (short)(inc * 2);
        n.Long22 += inc;
        if (n.Long22 < RoyalForceUnitCost) return -1;
        var rf = h.RoyalForce;
        int kind = rf[1] < (short)(rf[0] + 2) / 3 ? 1 : 0;
        if (rf[3] < rf[0] / 4) kind = 3;
        if (rf[2] < (short)(rf[3] + rf[1] + rf[0] + 5) / 10) kind = 2;
        rf[kind]++;
        var type = IndependenceLogic.UnitForForceKind(_c, kind, _c.RefNation);
        _c.Show(new PoliticsEvent("KINGBUY", nation).S(0, _c.UnitRule(type).Name).D("kind", kind));
        n.Long22 -= RoyalForceUnitCost;
        n.Words0C[1] = (short)(n.Words0C[1] + _c.Report(0, nation));
        return kind;
    }

    /// <summary>
    /// FUN_0003f6ea (0x3f960): every 8th turn before the declaration, when enemy warships threaten the nation's
    /// colonies (<paramref name="coloniesNearFrigates"/> = 0x8259F colonies with an enemy frigate within reach,
    /// <paramref name="coloniesNearWarships"/> = 0x825A0 with other armed ships; both counted by FUN_000283f6)
    /// and report 0x806E9[n] (warships owned) is 0, the King offers a frigate (KINGFRIGATE; computer players
    /// always accept). The frigate starts in Europe sailing to the nation's entry point; a human then gets the
    /// KINGTAX +10% raise. Returns the new unit or -1.
    /// </summary>
    public int KingFrigate(int nation, int coloniesNearFrigates, int coloniesNearWarships)
    {
        var h = _c.Header;
        if (coloniesNearFrigates == 0 && coloniesNearWarships <= 3) return -1;
        if (_c.Report806D8(0x11, nation) != 0 || _c.Declared || (h.Turn & 7) != 0) return -1;
        bool human = _c.IsHuman(nation);
        if (human)
        {
            int answer = _c.Ask(new PoliticsEvent("KINGFRIGATE", nation).S(0, _c.DifficultyTitle)
                .S(1, _c.LeaderName(nation)).S(2, _c.NationAdjective(nation)));
            if (answer != 1) return -1;
        }
        int u = _c.Stacks.Create(_c.Rules, UnitType.Frigate, nation, nation + 0x7C, nation + 0x7C);
        if (u < 0) return -1;
        var n = _c.Nation(nation);
        var unit = _c.Game.Units[u];
        unit.Orders = 0;
        unit.DestX = n.EntryX;
        unit.DestY = n.EntryY;
        unit.Byte16 = (byte)new EuropeTransit(_c.Game, _c.Rules, _c.Stacks, _c.Random).SailTime(u, n.EntryX);
        unit.Byte04 |= 0x40;
        if (human)
            _c.ChangeTax(nation, 10, new PoliticsEvent("KINGTAX", nation));
        return u;
    }

    /// <summary>
    /// FUN_000710fa: the King's offer of gold for a tax raise (KINGFUND, answer 1 accepts), implemented by
    /// <see cref="EuropeTax.KingTaxOffer"/>; the raise is announced with KINGTAX.
    /// </summary>
    public bool KingFund(int nation) =>
        _c.Tax.KingTaxOffer(nation,
            (gold, _) => _c.Ask(new PoliticsEvent("KINGFUND", nation).N(0, gold)) == 1,
            offer =>
            {
                var e = new PoliticsEvent("KINGTAX", nation).N(0, offer.NewRate - offer.OldRate).N(1, offer.NewRate)
                    .S(3, _c.Game.Colonies[offer.Colony].Name + " " + _c.Rules.Cargo[offer.Goods].Name)
                    .D("goods", offer.Goods).D("colony", offer.Colony);
                e.OptionsKey = "TAXOPTIONS";
                return _c.Ask(e) != 2;
            });
}
