using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Politics;

/// <summary>
/// The War of Independence (hunk70, 0x39f30..0x3c36c): rebel sentiment, the declaration, the War of the Spanish
/// Succession, the Royal Expeditionary Force's invasions and Tory uprisings, Continental Army mobilisation,
/// foreign intervention and mercenaries.
/// </summary>
public sealed class IndependenceLogic
{
    /// <summary>Royal force kinds (index into <see cref="GameHeader.RoyalForce"/> and the merc counts).</summary>
    public const int Regulars = 0, Cavalry = 1, ManOWars = 2, Artillery = 3;

    /// <summary>Off-map parking tile used while units are created before being moved (0x66, 0x66).</summary>
    public const int ParkTile = 0x66;

    private readonly PoliticsContext _c;

    public IndependenceLogic(PoliticsContext context) => _c = context;

    private GameState G => _c.Game;
    private WorldMap Map => _c.Map;
    private int Human => _c.HumanNation;
    private short[] Rf => _c.Header.RoyalForce;

    /// <summary>
    /// FUN_00039f30(kind, n): unit type of a force kind. Cavalry: a human nation gets Dragoons before the
    /// declaration and Continental Cavalry after it, others Cavalry; ships are Men-of-War; artillery Artillery;
    /// regulars: human Dragoons (sic, type 4) before / Continental Army after, others Regulars.
    /// </summary>
    public static UnitType UnitForForceKind(PoliticsContext c, int kind, int nation)
    {
        bool human = nation is >= 0 and < 4 && c.Game.Players[nation].Control == PlayerControl.Human;
        return kind switch
        {
            Cavalry => human ? (c.Declared ? UnitType.ContinentalCavalry : UnitType.Dragoon) : UnitType.Cavalry,
            ManOWars => UnitType.ManOWar,
            Artillery => UnitType.Artillery,
            _ => human ? (c.Declared ? UnitType.ContinentalArmy : UnitType.Dragoon) : UnitType.Regular,
        };
    }

    /// <summary>
    /// FUN_000136dc(count, bytes, keys): the original's insertion "sort" by unsigned word key. An element larger
    /// than its successor is removed and re-inserted just after the first larger key (or at the end), then the
    /// scan restarts; the result is ascending.
    /// </summary>
    public static void SortByKey(byte[] items, ushort[] keys, int count)
    {
        bool changed = true;
        while (changed)
        {
            changed = false;
            for (int i = 0; i < count - 1 && !changed; i++)
            {
                if (keys[i] <= keys[i + 1]) continue;
                ushort key = keys[i];
                byte item = items[i];
                for (int k = i; k < count - 1; k++)
                {
                    keys[k] = keys[k + 1];
                    items[k] = items[k + 1];
                }
                int j = 0;
                bool found = false;
                while (j < count - 1 && !found)
                {
                    found = key < keys[j];
                    j++;
                }
                for (int k = count - 1; k > j; k--)
                {
                    keys[k] = keys[k - 1];
                    items[k] = items[k - 1];
                }
                keys[j] = key;
                items[j] = item;
                changed = true;
            }
        }
    }

    /// <summary>
    /// FUN_0003a120 / FUN_0003b68a: the four nations ordered by 3 × 0x806C0 + 2 × colonies (0x806A8) + 0x806B4,
    /// weakest first.
    /// </summary>
    public byte[] NationsByStrength()
    {
        var r = G.Reports;
        var items = new byte[4];
        var keys = new ushort[4];
        for (int i = 0; i < 4; i++)
        {
            items[i] = (byte)i;
            keys[i] = (ushort)(r.PerNation806AC[5][i] * 3 + r.ColoniesPerNation[i] * 2 + r.PerNation806AC[2][i]);
        }
        SortByKey(items, keys, 4);
        return items;
    }

    /// <summary>
    /// FUN_0003c178(n): per-nation political step. After the declaration the human (and the REF) run
    /// <see cref="WarTurn"/>. Before it the human's REF grows (<see cref="KingLogic.GrowRoyalForce"/>), the
    /// nation's rebel percentage (hunk70_start) is stored at +0x19 and, for the human, at 0x7A4AC; reaching 50%
    /// triggers the <see cref="Succession"/> when no nation has withdrawn yet, and once 0x806B4[n] ≥ 4 a change
    /// of the tens digit (0x7A4B4) is reported with REBELUP / REBELUP50 / REBELDOWN (4 points of hysteresis).
    /// </summary>
    public void PoliticalTurn(int nation)
    {
        bool main = nation == Human || (_c.Declared && nation == _c.RefNation);
        if (_c.Declared)
        {
            if (main) WarTurn(nation);
            return;
        }
        if (main) new KingLogic(_c).GrowRoyalForce(nation);
        int pct = new CongressLogic(_c).NationSonsOfLiberty(nation);
        _c.Nation(nation).RebelPercent = (byte)pct;
        if (!main) return;
        var h = _c.Header;
        h.Word4AC = (short)pct;
        if (pct >= 50 && _c.RefNation < 0) Succession();
        if (_c.Report(2, nation) < 4) return;
        if (pct / 10 > h.Word4B4)
        {
            _c.Show(new PoliticsEvent(pct >= 50 ? "REBELUP50" : "REBELUP", nation).N(0, pct).S(0, _c.NationCountry(Human, 0)));
            h.Word4B4 = (short)(pct / 10);
        }
        else if ((pct + 4) / 10 < h.Word4B4)
        {
            _c.Show(new PoliticsEvent("REBELDOWN", nation).N(0, pct).S(0, _c.NationCountry(Human, 0)));
            h.Word4B4 = (short)(pct / 10);
        }
    }

    /// <summary>
    /// FUN_0003c2f2: the "Declare independence" command. ALREADYREVOLUTION after the declaration; TOOTORY
    /// (NUMBER0 = rebel %) below 50%; otherwise DECLARE (STRING0 = the mother country), answer 2 declares.
    /// Returns true when independence was declared.
    /// </summary>
    public bool DeclareMenu()
    {
        if (_c.Declared)
        {
            _c.Show(new PoliticsEvent("ALREADYREVOLUTION", Human));
            return false;
        }
        if (_c.Header.Word4AC < 50)
        {
            _c.Show(new PoliticsEvent("TOOTORY", Human).N(0, _c.Header.Word4AC));
            return false;
        }
        if (_c.Ask(new PoliticsEvent("DECLARE", Human).S(0, _c.NationCountry(Human, 0))) != 2) return false;
        Declare();
        return true;
    }

    /// <summary>
    /// FUN_0003b68a: declaration of independence. Remembers the year (0x7A483/4), clears the human's bells,
    /// ensures a withdrawn "REF" nation (<see cref="Succession"/>), picks the intervening (0x7A4B0) and the
    /// mercenary (0x7A4B2) nations as the weakest others, sizes the intervention force from the intervening
    /// nation's reports (a = 4 − difficulty): regulars (0x806B4/10 + a + 5)/2, dragoons ((0x806D4 + 1) &gt;&gt; 4 +
    /// a/2 + 2)/2, men-of-war (0x806E8 + 0x806E9 + a/2 + 4)/2, artillery min(((0x806C4 + 1) &gt;&gt; 5 + a/2 + 4)/2,
    /// 2 × ships). Every other nation withdraws, the human's units outside the map are seized, the REF nation
    /// becomes a computer player at war with the human and sees what the human sees, INDEPENDENCE is shown
    /// (STRING0 = leader) and the human's units lose their moves.
    /// </summary>
    public void Declare()
    {
        var h = _c.Header;
        int human = Human;
        h.Byte484 = (byte)(h.Year % 100);
        h.Byte483 = (byte)(h.Year / 100);
        _c.Nation(human).Words0C[0] = 0;
        if (_c.RefNation < 0) Succession();

        var order = NationsByStrength();
        _c.MercenaryNation = -1;
        int i = 0;
        do
        {
            int t = order[i];
            if (t != human && t != _c.RefNation)
            {
                if (_c.InterventionNation < 0) _c.InterventionNation = t;
                else _c.MercenaryNation = t;
            }
            i++;
        } while (_c.MercenaryNation < 0 && i < 4);

        int iv = _c.InterventionNation;
        int a = 4 - _c.Difficulty, half = (short)a >> 1;
        var r = G.Reports;
        Rf[4] = (short)((short)(a + r.PerNation806AC[2][iv] / 10 + 5) / 2);
        Rf[5] = (short)((short)(half + ((short)(r.Data806D4[iv] + 1) >> 4) + 2) / 2);
        int art = (short)((short)(((ushort)(r.Words806C4[iv] + 1) >> 5) + half) + 4) / 2;
        Rf[6] = (short)((short)(_c.Report806D8(0x11, iv) + _c.Report806D8(0x10, iv) + half + 4) / 2);
        Rf[7] = (short)art;
        if ((short)(Rf[6] * 2) <= art) Rf[7] = (short)(Rf[6] * 2);

        for (int m = 0; m < 4; m++)
            if (m != human && m != _c.RefNation) Withdraw(m);
        Seizure(human);
        _c.SetFlag(GameFlagBits.Declared);

        int refn = _c.RefNation;
        var vis = Map.Visibility;
        for (int k = 0; k < vis.Length; k++)
        {
            // 0x3b7d4: the original masks with ~REF (not ~(0x10 << REF)).
            vis[k] &= (byte)~(byte)refn;
            if ((vis[k] & (0x10 << (human & 0x3F))) != 0) vis[k] |= (byte)(0x10 << (refn & 0x3F));
        }
        G.Players[refn].Control = PlayerControl.Computer;
        var king = new KingLogic(_c);
        king.SetRelationBits(refn, human, 0x22);
        king.ClearRelationBits(refn, human, RelationBits.Peace);
        _c.Show(new PoliticsEvent("INDEPENDENCE", human).S(0, _c.LeaderName(human)));
        for (int u = G.Units.Count - 1; u >= 0; u--)
            if (PoliticsContext.Owner(G.Units[u]) == human) _c.EndMoves(u);
        _c.Nation(human).Word16 = 0;
        _c.Nation(refn).Word16 = 0;
        _c.Nation(refn).Flags &= 0xFB;
    }

    /// <summary>
    /// FUN_0003a120: War of the Spanish Succession. The weakest computer nation (u) cedes everything to the next
    /// weakest computer nation (v): SUCCESSION (STRING0 = u's country, STRING1 = u's player country name,
    /// STRING2 = v's people, STRING3 = u's people); v sees what u saw; tile owners, units (units outside the
    /// map are deleted), colonies (bells reset) and missions change hands; u withdraws and becomes the REF slot
    /// (0x7A4AE).
    /// </summary>
    public void Succession()
    {
        var order = NationsByStrength();
        int u = -1, v = -1;
        for (int i = 0; u < 0 && i < 4; i++)
            if (order[i] > 3 || G.Players[order[i]].Control != PlayerControl.Human) u = order[i];
        for (int i = 0; v < 0 && i < 4; i++)
            if (order[i] != u && (order[i] > 3 || G.Players[order[i]].Control != PlayerControl.Human)) v = order[i];
        if (u < 0 || v < 0) return;

        _c.Show(new PoliticsEvent("SUCCESSION", u).S(0, _c.NationCountry(u, 1)).S(1, _c.CountryName(u))
            .S(2, _c.NationPlural(v)).S(3, _c.NationPlural(u)).D("to", v));

        for (int y = 0; y < Map.Height; y++)
            for (int x = 0; x < Map.Width; x++)
            {
                int k = Map.Index(x, y);
                if ((Map.Visibility[k] & (0x10 << (u & 0x3F))) != 0) Map.Visibility[k] |= (byte)(0x10 << (v & 0x3F));
                if (Map.Areas[k] >> 4 == u) Map.Areas[k] = (byte)((v << 4) | (Map.Areas[k] & 0xF));
            }
        for (int i = G.Units.Count - 1; i >= 0; i--)
        {
            var unit = G.Units[i];
            if ((unit.NationByte & 0xF) != (byte)u) continue;
            if (!Map.InBounds(unit.X, unit.Y)) _c.Stacks.Delete(i);
            else
            {
                unit.NationByte = (byte)v;
                Map.SetOwner(unit.X, unit.Y, v);
            }
        }
        for (int i = G.Colonies.Count - 1; i >= 0; i--)
        {
            var col = G.Colonies[i];
            if ((int)col.Owner != u) continue;
            col.Owner = (Nation)v;
            col.Bells = 0;
            Map.SetOwner(col.X, col.Y, v);
        }
        foreach (var s in G.Settlements)
            if ((sbyte)(s.Mission & 0xF) == u) s.Mission = (byte)((s.Mission & 0xF0) | v);
        _c.Host.RecomputeNationStats(_c, u);
        _c.Host.RecomputeNationStats(_c, v);
        G.Players[u].Control = PlayerControl.Withdrawn;
        _c.RefNation = u;
    }

    /// <summary>
    /// FUN_00039fc4(t): nation t leaves the New World at the declaration: relation bits 0x0B are cleared and
    /// 0x60 (peace) set with the human and the REF, all its units are deleted and it is marked withdrawn.
    /// </summary>
    public void Withdraw(int t)
    {
        var king = new KingLogic(_c);
        king.ClearRelationBits(Human, t, 0x0B);
        king.ClearRelationBits(_c.RefNation, t, 0x0B);
        king.SetRelationBits(Human, t, 0x60);
        king.SetRelationBits(_c.RefNation, t, 0x60);
        for (int i = G.Units.Count - 1; i >= 0; i--)
            if (PoliticsContext.Owner(G.Units[i]) == t) _c.Stacks.Delete(i);
        G.Players[t].Control = PlayerControl.Withdrawn;
    }

    /// <summary>
    /// FUN_0003a06a(n): units of n outside the map (in Europe or at sea) are seized by the Crown; ships are
    /// announced with SEIZURE (STRING0 = unit name).
    /// </summary>
    public void Seizure(int nation)
    {
        for (int i = G.Units.Count - 1; i >= 0; i--)
        {
            var u = G.Units[i];
            if (PoliticsContext.Owner(u) != nation || Map.InBounds(u.X, u.Y)) continue;
            if (PoliticsContext.IsShip(u.Type))
                _c.Show(new PoliticsEvent("SEIZURE", nation).S(0, _c.UnitRule(u.Type).Name));
            _c.Stacks.Delete(i);
        }
    }

    /// <summary>
    /// FUN_0003a42a(x, y): every non-REF unit on the tile is destroyed; a human owner is told SEIZURELAND
    /// (land tile) or SEIZURESEA (STRING0 = unit name).
    /// </summary>
    public void SeizeTile(int x, int y)
    {
        for (int i = G.Units.Count - 1; i >= 0; i--)
        {
            var u = G.Units[i];
            if (u.X != x || u.Y != y) continue;
            int owner = PoliticsContext.Owner(u);
            if (owner == (_c.RefNation & 0xFF)) continue;
            if (owner < 4 && G.Players[owner].Control == PlayerControl.Human)
                _c.Show(new PoliticsEvent(Map.IsWater(x, y) ? "SEIZURESEA" : "SEIZURELAND", owner)
                    .S(0, _c.UnitRule(u.Type).Name));
            _c.Stacks.Delete(i);
        }
    }

    /// <summary>
    /// FUN_0003b57e: the intervening power joins the war (reached its bell target). FRIEND names its general
    /// (list entry 0x7A4B0); INTERVENTION: STRING0 = its country, STRING1 = the human's, STRING2 = the general,
    /// STRING3 = the human's largest coastal colony, STRING4 = its adjective. Sets 0x7A45F bit 1.
    /// </summary>
    public void AnnounceIntervention()
    {
        int best = -1, idx = 0, human = Human, iv = _c.InterventionNation;
        for (int i = 0; i < G.Colonies.Count; i++)
        {
            var col = G.Colonies[i];
            if ((int)col.Owner == human && (col.Flags & 0x40) != 0 && (sbyte)col.Population > best)
            {
                best = (sbyte)col.Population;
                idx = i;
            }
        }
        var e = new PoliticsEvent("INTERVENTION", human).S(0, _c.NationCountry(iv, 0)).S(1, _c.NationCountry(human, 1))
            .L(2, "FRIEND", iv).S(4, _c.NationAdjective(iv)).D("colony", idx);
        if (idx < G.Colonies.Count) e.S(3, G.Colonies[idx].Name);
        _c.Show(e);
        _c.SetFlag(GameFlagBits.InterventionArrived);
    }

    /// <summary>
    /// FUN_00055cb4(unit, attacking): combat strength × 8: attack (or defence) value, −2 for damaged artillery,
    /// +50% for veteran soldiers/dragoons, +50% for privateers with Drake, minus cargo for ships.
    /// </summary>
    public int Strength(int unit, bool attack)
    {
        var u = G.Units[unit];
        var rule = _c.UnitRule(u.Type);
        int v = (byte)(attack ? rule.Attack : rule.Defense);
        if (u.Type == UnitType.Artillery && (u.Byte04 & 0x80) != 0) v = (ushort)(v - 2);
        short s = (short)(v * 8);
        if (u.Type is UnitType.Soldier or UnitType.Dragoon && u.Specialty == Job.Soldier) s = (short)((s >> 1) + s);
        if (u.Type == UnitType.Privateer && _c.HasFather(PoliticsContext.Owner(u), FoundingFather.FrancisDrake))
            s = (short)((s >> 1) + s);
        if (PoliticsContext.IsShip(u.Type)) s = (short)(s - u.HoldCount);
        return s;
    }

    /// <summary>
    /// FUN_0003a55a: a colony's resistance to the REF: (muskets + 50)/100 + 1 + Σ attack strength/16 of the land
    /// units there; ×2 with a fortress, ×1.5 with a fort; at least 1.
    /// </summary>
    public int ColonyDefense(int colony)
    {
        var col = G.Colonies[colony];
        int s = (short)(col.Stock[(int)Goods.Muskets] + 50) / 100 + 1;
        for (int u = _c.Stacks.Top(col.X, col.Y); u >= 0; u = _c.Stacks.Next(u))
            if (!PoliticsContext.IsShip(G.Units[u].Type)) s = (short)((Strength(u, true) >> 4) + s);
        if (col.HasBuilding(Building.Fortress)) s = (short)(s * 2);
        else if (col.HasBuilding(Building.Fort)) s = (short)(s * 3) >> 1;
        return Math.Max(1, s);
    }

    /// <summary>
    /// FUN_0003bd12(n): one war turn. For the REF: REF growth once the human has mobilised (a no-op after the
    /// declaration), then an <see cref="Invasion"/>, or a <see cref="ToryUprising"/> when no ships or no land
    /// units are left. For the rebels: the first turn <see cref="Mobilize"/>s; later, when the intervention
    /// force has arrived and still has ships, it lands (<see cref="Landing"/> mode 0); otherwise with
    /// probability 1/3 the mercenary nation offers Random(2, a/2 + 2) regulars plus one cavalry or artillery
    /// for (Random(0, 6) × 100 + 200 × difficulty + 600) × (units, cavalry/artillery counting double)
    /// (MERCENARIES, answer 2 pays).
    /// </summary>
    public void WarTurn(int nation)
    {
        var h = _c.Header;
        if (nation == _c.RefNation)
        {
            if ((_c.Nation(Human).Flags & 8) != 0) new KingLogic(_c).GrowRoyalForce(nation);
            if (Rf[ManOWars] == 0 || (Rf[Cavalry] > 0 ? 1 : 0) + (Rf[Artillery] > 0 ? 1 : 0) + Rf[Regulars] == 0)
                ToryUprising(Human);
            else
                Invasion();
            return;
        }
        var n = _c.Nation(nation);
        if ((n.Flags & 8) == 0)
        {
            Mobilize(nation);
            n.Flags |= 8;
            return;
        }
        if (_c.HasFlag(GameFlagBits.InterventionArrived) && Rf[6] != 0)
        {
            Landing(0);
            return;
        }
        if (_c.Random.Next(0, 2) != 0) return;
        var m = _c.Mercenaries;
        Array.Clear(m);
        m[0] = (short)_c.Random.Next(2, ((short)(4 - _c.Difficulty) >> 1) + 2);
        if (_c.Random.Next(0, 1) == 0) m[3] = 1;
        else m[1] = 1;
        int price = (short)((short)(_c.Random.Next(0, 6) * 100 + _c.Difficulty * 200 + 600) * (m[0] + (m[3] + m[1]) * 2));
        string text = m[0] + " " + _c.UnitRule(UnitForForceKind(_c, Regulars, -1)).Name;
        if (m[1] != 0) text += ", " + _c.UnitRule(UnitType.Cavalry).Name;
        if (m[3] != 0) text += ", " + _c.UnitRule(UnitType.Artillery).Name;
        OfferMercs(nation, price, text);
    }

    /// <summary>
    /// FUN_0003bf72: before the declaration, with probability 1/21 per turn, a random European power (any
    /// other must be at peace with the human) offers Random(1, 3) dragoons (+1, or instead 1-2 artillery) for
    /// (Random(0, 6) × 100 + 200 × difficulty + 800) × (units, artillery counting double); MERCENARIES, answer 2
    /// pays and lands them (<see cref="Landing"/> mode 1). Returns true when the force was bought.
    /// </summary>
    public bool OfferMercenaries()
    {
        if (_c.Declared || _c.Random.Next(0, 20) != 0) return false;
        int human = Human;
        _c.MercenaryNation = _c.Random.Next(0, 3);
        int mn = _c.MercenaryNation;
        if (mn != human && (_c.Natives.Relation(human, mn) & RelationBits.Peace) == 0) return false;
        var m = _c.Mercenaries;
        Array.Clear(m);
        m[0] = (short)_c.Random.Next(1, 3);
        if (_c.Random.Next(0, 1) == 0)
        {
            m[3] = 1;
            if (_c.Random.Next(0, 1) == 0) m[3]++;
        }
        else m[0]++;
        int price = (short)((short)(_c.Random.Next(0, 6) * 100 + _c.Difficulty * 200 + 800) * (m[0] + (m[3] + m[1]) * 2));
        string text = m[0] + " " + _c.UnitRule(UnitForForceKind(_c, Regulars, human)).Name;
        if (m[1] != 0) text += ", " + _c.UnitRule(UnitForForceKind(_c, Cavalry, human)).Name;
        if (m[3] != 0) text += ", " + (m[3] > 1 ? m[3] + " " : "") + _c.UnitRule(UnitType.Artillery).Name;
        return OfferMercs(human, price, text);
    }

    private bool OfferMercs(int nation, int price, string text)
    {
        var n = _c.Nation(nation);
        if (price > n.Gold) return false;
        var e = new PoliticsEvent("MERCENARIES", nation).S(0, _c.NationCountry(_c.MercenaryNation, 0)).N(0, price).S(1, text);
        if (_c.Ask(e) != 2) return false;
        n.Gold -= price;
        Landing(1);
        return true;
    }

    /// <summary>
    /// FUN_0003b0ee(mode): intervention force (0) or mercenaries (1) land next to one of the human's first ten
    /// coastal colonies (Random(1, Σ population) weighted by population). The sea tile (ocean area 1) adjacent
    /// to the colony with most free land neighbours of the colony's land mass wins (tiles where REF men-of-war
    /// lie are excluded). A man-o-war is created there (mode 0 uses one of the force's ships) and INTERVENE /
    /// MERCS is shown (STRING0 = colony, STRING1 = adjective). Mode 0 brings min(force, cap) of each land kind
    /// (caps: 2 dragoons, 2 artillery, 6 − both regulars) taken from 0x7A4BE..; mode 1 the bought units, and the
    /// mercenaries' ship then leaves. Units are veterans and move into the colony.
    /// </summary>
    public bool Landing(int mode)
    {
        int human = Human;
        var weights = new List<int>();
        var cols = new List<int>();
        int sum = 0;
        for (int i = 0; i < G.Colonies.Count; i++)
        {
            var col = G.Colonies[i];
            if ((int)col.Owner == human && (col.Flags & 0x40) != 0 && cols.Count < 10)
            {
                weights.Add((sbyte)col.Population);
                sum += (sbyte)col.Population;
                cols.Add(i);
            }
        }
        if (cols.Count == 0) return false;
        int r = (short)_c.Random.Next(1, sum);
        int target = -1;
        for (int i = 0; target < 0 && i < cols.Count; i++)
        {
            r = (short)(r - weights[i]);
            if (r <= 0) target = cols[i];
        }
        if (target < 0) return false;
        var c = G.Colonies[target];
        int area = Map.LandArea(c.X, c.Y);
        int best = 0, bx = 0, by = 0;
        for (int d = 0; d < 8; d++)
        {
            int x = Directions.Dx8(d) + c.X, y = Directions.Dy8(d) + c.Y;
            if (!Map.IsWater(x, y) || Map.Area(x, y) != 1) continue;
            int score = 1;
            int top = _c.Stacks.Top(x, y);
            if (top >= 0 && PoliticsContext.Owner(G.Units[top]) == (_c.RefNation & 0xF))
                for (int u = top; u >= 0; u = _c.Stacks.Next(u))
                    if (G.Units[u].Type == UnitType.ManOWar) score -= 999;
            if (score < 0) continue;
            int owner = _c.UnitOwnerAt(x, y);
            if (owner >= 0 && owner != human) continue;
            for (int e = 0; e < 8; e++)
            {
                int ex = Directions.Dx8(e) + x, ey = Directions.Dy8(e) + y;
                if (!Map.IsWater(ex, ey) && Map.LandArea(ex, ey) == area && _c.TownOwnerAt(ex, ey) < 0) score++;
            }
            if (best < score)
            {
                best = score;
                bx = x;
                by = y;
            }
        }
        if (best <= 0) return false;
        if (mode == 0) Rf[6]--;
        int ship = _c.Stacks.Create(_c.Rules, UnitType.ManOWar, human, bx, by);
        if (ship < 0) return false;
        _c.MarkSeen(ship, human);
        int from = mode == 0 ? _c.InterventionNation : _c.MercenaryNation;
        _c.Show(new PoliticsEvent(mode == 0 ? "INTERVENE" : "MERCS", human).S(0, c.Name).S(1, _c.NationAdjective(from))
            .D("colony", target));
        var caps = new short[4];
        caps[1] = (short)Math.Min((int)Rf[5], 2);
        caps[3] = (short)Math.Min((int)Rf[7], 2);
        caps[0] = (short)(6 - caps[3] - caps[1]);
        bool go = true;
        for (int k = 0; go && k <= 3; k++)
        {
            if (k == ManOWars) continue;
            int count = mode != 0 ? _c.Mercenaries[k] : Math.Min(caps[k], Rf[4 + k]);
            var type = UnitForForceKind(_c, k, human);
            for (int i = 0; i < count; i++)
            {
                int u = _c.Stacks.Create(_c.Rules, type, human, ParkTile, ParkTile);
                if (u < 0)
                {
                    go = false;
                    break;
                }
                G.Units[u].Specialty = Job.Soldier;
                _c.MarkSeen(u, human);
                _c.Stacks.MoveStack(u, c.X, c.Y);
                if (mode == 0) Rf[4 + k]--;
            }
        }
        if (mode != 0) _c.Stacks.Delete(ship);
        return true;
    }

    /// <summary>
    /// FUN_0003bb78(n): Continental Army mobilisation the first war turn. In each colony with SoL ≥ 50%,
    /// pop × (SoL − 50)/50 (at most pop/2, at least 1) veteran soldiers/dragoons become Continental Army /
    /// Continental Cavalry; MOBILIZE (STRING0 = colony, STRING1 = unit) or MOBILIZE2 (NUMBER0 = count).
    /// </summary>
    public int Mobilize(int nation)
    {
        var congress = new CongressLogic(_c);
        int total = 0;
        foreach (var col in G.Colonies)
        {
            if ((int)col.Owner != nation) continue;
            int sol = congress.ColonySonsOfLiberty(col);
            if (sol < 50) continue;
            int pop = (sbyte)col.Population;
            int k = (short)(pop * (sol - 50)) / 50;
            k = Math.Max(1, Math.Min(k, pop >> 1));
            int count = 0;
            string unitName = "";
            for (int u = _c.Stacks.Top(col.X, col.Y); k > 0 && u >= 0; u = _c.Stacks.Next(u))
            {
                var unit = G.Units[u];
                if (unit.Type is not (UnitType.Soldier or UnitType.Dragoon) || unit.Specialty != Job.Soldier) continue;
                k--;
                unitName = _c.UnitRule(unit.Type).Name;
                unit.Type = unit.Type == UnitType.Soldier ? UnitType.ContinentalArmy : UnitType.ContinentalCavalry;
                count++;
            }
            if (count == 1) _c.Show(new PoliticsEvent("MOBILIZE", nation).S(0, col.Name).S(1, unitName));
            else if (count > 1) _c.Show(new PoliticsEvent("MOBILIZE2", nation).S(0, col.Name).S(1, unitName).N(0, count));
            total += count;
        }
        return total;
    }

    /// <summary>
    /// FUN_0003a600(human): a Tory uprising, attempted with probability difficulty/(difficulty + 1). Each human
    /// colony not yet hit gets v = difficulty + pop × (100 − SoL) × 2/100 + 1 − Σ attack of units there; colonies
    /// without a free adjacent land tile or with REF units next to them get -1. The best colony is marked, but
    /// the number of Tories is the v of the LAST colony evaluated (original quirk). Tories (soldiers; odd
    /// counts may be veterans, multiples of 3 dragoons, each with chance d/(d+1)) appear on free adjacent land.
    /// TORYUPRISING names the colony; returns it or -1.
    /// </summary>
    public int ToryUprising(int human)
    {
        int diff = _c.Difficulty;
        if (_c.Random.Next(0, diff + 1) == 0) return -1;
        int refn = _c.RefNation;
        int bestV = 0, best = -1;
        short v = 0;
        var congress = new CongressLogic(_c);
        for (int i = 0; i < G.Colonies.Count; i++)
        {
            var col = G.Colonies[i];
            if ((byte)col.Owner != (byte)human || (col.Flags & 1) != 0) continue;
            int sol = congress.ColonySonsOfLiberty(col);
            v = (short)(diff + (short)((sbyte)col.Population * (100 - sol) * 2) / 100 + 1);
            for (int u = _c.Stacks.Top(col.X, col.Y); u >= 0; u = _c.Stacks.Next(u))
                v = (short)(v - (byte)_c.UnitRule(G.Units[u].Type).Attack);
            int free = 0;
            for (int d = 0; d < 8; d++)
            {
                int x = Directions.Dx8(d) + col.X, y = Directions.Dy8(d) + col.Y;
                if (Map.IsWater(x, y) || _c.TownOwnerAt(x, y) >= 0) continue;
                int top = _c.Stacks.Top(x, y);
                if (top < 0) free++;
                else if ((G.Units[top].NationByte & 0xF) == (byte)refn) v = -1;
            }
            if (free == 0) v = -1;
            if (bestV < v)
            {
                bestV = v;
                best = i;
            }
        }
        if (best < 0) return -1;
        var target = G.Colonies[best];
        target.Flags |= 1;
        bool any = false;
        while (v > 0)
        {
            bool placed = false;
            for (int d = 0; v > 0 && d < 8; d++)
            {
                int x = Directions.Dx8(d) + target.X, y = Directions.Dy8(d) + target.Y;
                if (Map.IsWater(x, y) || _c.TownOwnerAt(x, y) >= 0) continue;
                int owner = _c.UnitOwnerAt(x, y);
                if (owner >= 0 && owner != (sbyte)refn) continue;
                int u = _c.Stacks.Create(_c.Rules, UnitType.Soldier, refn, x, y);
                if (u >= 0)
                {
                    placed = any = true;
                    if ((v & 1) != 0 && _c.Random.Next(0, diff + 1) != 0) G.Units[u].Specialty = Job.Soldier;
                    if (v % 3 == 0 && _c.Random.Next(0, diff + 1) != 0) G.Units[u].Type = UnitType.Dragoon;
                }
                v--;
            }
            if (!placed) v = 0;
        }
        if (any) _c.Show(new PoliticsEvent("TORYUPRISING", human).S(0, target.Name).D("colony", best));
        else target.Flags &= 0xFE;
        return best;
    }

    /// <summary>FUN_00024790(unit, 10): non-ship units of the stack whose attack exceeds 1.</summary>
    private int ArmedUnits(int top)
    {
        int n = 0;
        for (int u = top; u >= 0; u = _c.Stacks.Next(u))
        {
            var t = G.Units[u].Type;
            if (!PoliticsContext.IsShip(t) && (byte)_c.UnitRule(t).Attack > 1) n++;
        }
        return n;
    }

    /// <summary>
    /// FUN_0003a932: a REF landing. Candidate colonies are the human's first ten coastal colonies keyed by
    /// max(100 − SoL, (125 − SoL) × pop − 75 × armed units) (sorted ascending, attacked from the end); each gets
    /// <see cref="ColonyDefense"/> as strength. Up to three passes look for a colony the available regulars +
    /// min(cavalry/artillery, max(1, strength/8)) can match (the second pass caps the strength at a man-o-war's
    /// holds). The best adjacent sea tile (most free land neighbours, 1 if a non-REF ship is there) receives a
    /// man-o-war (anything there is seized) and INVASION (STRING0 = colony) is shown; then waves of units fill
    /// free land tiles next to both, preferring tiles with fewest defenders, up to max(3, size) units.
    /// When the REF is nearly exhausted (≤ 4 units or only ships) the remaining land force is cleared.
    /// Returns the target colony or -1.
    /// </summary>
    public int Invasion()
    {
        int human = Human, refn = _c.RefNation;
        bool lastWave = false;
        int target = -1;
        if (Rf[ManOWars] != 0)
        {
            int total = Rf[0] + Rf[1] + Rf[2] + Rf[3];
            if (total <= 4 || total == Rf[2]) lastWave = true;
            if (total == Rf[2]) goto Exit;
        }
        else if (_c.Report806D8(0x12, human) == 0) Rf[ManOWars]++;

        {
            var congress = new CongressLogic(_c);
            var list = new byte[10];
            var keys = new ushort[10];
            int count = 0, staleTop = -1;
            for (int i = 0; i < G.Colonies.Count && count < 10; i++)
            {
                var col = G.Colonies[i];
                if ((int)col.Owner != human || (col.Flags & 0x40) == 0) continue;
                int sol = congress.ColonySonsOfLiberty(col);
                staleTop = _c.Stacks.Top(col.X, col.Y);
                int armed = ArmedUnits(staleTop);
                int k = Math.Max(100 - sol, (short)((125 - sol) * (sbyte)col.Population - 75 * armed));
                list[count] = (byte)i;
                keys[count] = (ushort)k;
                count++;
            }
            if (count == 0) goto Exit;
            SortByKey(list, keys, count);

            // 0x3aa7c: the REF-presence test uses the unit index left over from the loop above (original bug);
            // an index of -1 would read the end of the colony array, taken here as "not the REF".
            bool staleRef = staleTop >= 0 && PoliticsContext.Owner(G.Units[staleTop]) == refn;
            var strength = new short[count];
            for (int i = 0; i < count; i++)
            {
                var col = G.Colonies[list[i]];
                short s = (short)ColonyDefense(list[i]);
                for (int d = 0; d < 8; d++)
                {
                    int x = Directions.Dx8(d) + col.X, y = Directions.Dy8(d) + col.Y;
                    if (Map.IsWater(x, y) || !staleRef) continue;
                    for (int u = _c.Stacks.Top(x, y); u >= 0 && s > 0; u = _c.Stacks.Next(u))
                        if (_c.UnitRule(G.Units[u].Type).Attack != 0) s--;
                }
                strength[i] = s;
            }

            int holds = (byte)_c.UnitRule(UnitType.ManOWar).Holds;
            bool moveOn = true;
            int pass = 0, idx = 0, size = 0, colStrength = 0, colony = -1;
            while (moveOn && pass < 3)
            {
                idx = 0;
                while (idx < count && moveOn)
                {
                    moveOn = false;
                    colony = list[count - 1 - idx];
                    colStrength = strength[count - 1 - idx];
                    int s = Math.Max(1, colStrength);
                    int lim = Math.Max(1, s >> 3);
                    if (Rf[0] >= Rf[1] + Rf[3]) lim = 1;
                    int cav = Math.Min(Rf[1], lim), art = Math.Min(Rf[3], lim);
                    if (pass != 0) s = Math.Min(s, holds);
                    size = s;
                    if (pass < 2 && Rf[0] + cav + art < s)
                    {
                        idx++;
                        moveOn = true;
                    }
                }
                pass++;
            }
            size = Math.Min(size, holds);
            if (idx >= count) goto Exit;

            var c = G.Colonies[colony];
            int area = Map.LandArea(c.X, c.Y);
            int best = 0, lx = 0, ly = 0;
            for (int d = 0; d < 8; d++)
            {
                int x = Directions.Dx8(d) + c.X, y = Directions.Dy8(d) + c.Y;
                if (!Map.IsWater(x, y) || Map.Area(x, y) != 1) continue;
                int n = 0;
                for (int e = 0; e < 8; e++)
                {
                    int ex = Directions.Dx8(e) + x, ey = Directions.Dy8(e) + y;
                    if (!Map.IsWater(ex, ey) && Map.LandArea(ex, ey) == area && _c.TownOwnerAt(ex, ey) < 0) n++;
                }
                if (n > 0)
                {
                    int top = _c.Stacks.Top(x, y);
                    if (top >= 0 && PoliticsContext.Owner(G.Units[top]) != refn)
                        for (int u = top; u >= 0; u = _c.Stacks.Next(u))
                            if (G.Units[u].Type == UnitType.ManOWar) n = 1;
                }
                if (best < n)
                {
                    best = n;
                    lx = x;
                    ly = y;
                }
            }
            if (best <= 0) goto Exit;

            SeizeTile(lx, ly);
            Rf[ManOWars]--;
            if (_c.Stacks.Create(_c.Rules, UnitType.ManOWar, refn, lx, ly) < 0) goto Exit;
            _c.Show(new PoliticsEvent("INVASION", human).S(0, c.Name).D("colony", colony));
            target = colony;
            lastWave = false;

            int perKind = Math.Max(1, colStrength >> 3);
            if (Rf[0] >= 2) perKind = Math.Min(perKind, 2);
            if (Rf[0] >= Rf[1] + Rf[3]) perKind = 1;
            int remaining = Math.Max(3, size);
            bool allowOcc = false, sawOcc = false;
            int minOcc = 99, cavN = 0, artN = 0;
            while (remaining > 0)
            {
                bool placed = false;
                for (int d = 0; d < 8 && remaining > 0; d++)
                {
                    int x = Directions.Dx8(d) + lx, y = Directions.Dy8(d) + ly;
                    if (Map.IsWater(x, y) || _c.TownOwnerAt(x, y) >= 0) continue;
                    if (Math.Max(Math.Abs(x - c.X), Math.Abs(y - c.Y)) > 1 || Map.LandArea(x, y) != area) continue;
                    int kind = Regulars;
                    bool clear = false;
                    if (Map.Owner(x, y) != refn)
                    {
                        int occ = _c.Stacks.UnitsAt(x, y).Count;
                        if (!allowOcc)
                        {
                            if (occ < minOcc)
                            {
                                sawOcc = true;
                                minOcc = occ;
                            }
                            continue;
                        }
                        if (occ > minOcc) continue;
                        clear = true;
                    }
                    else if (cavN < perKind && Rf[Cavalry] != 0)
                    {
                        cavN++;
                        kind = Cavalry;
                    }
                    else if (artN < perKind && Rf[Artillery] != 0)
                    {
                        artN++;
                        kind = Artillery;
                    }
                    if (Rf[kind] <= 0) continue;
                    int u = _c.Stacks.Create(_c.Rules, UnitForForceKind(_c, kind, refn), refn, ParkTile, ParkTile);
                    if (u < 0)
                    {
                        remaining = 0;
                        break;
                    }
                    _c.EndMoves(u);
                    _c.MarkSeen(u, human);
                    if (clear) SeizeTile(x, y);
                    _c.Stacks.MoveStack(u, x, y);
                    Rf[kind]--;
                    remaining--;
                    placed = true;
                }
                if (!placed)
                {
                    if (!sawOcc || allowOcc) break;
                    allowOcc = true;
                }
                else
                {
                    allowOcc = sawOcc = false;
                    minOcc = 99;
                }
            }
        }
    Exit:
        if (lastWave)
        {
            Rf[0] = Rf[1] = Rf[2] = Rf[3] = 0;
        }
        return target;
    }
}
