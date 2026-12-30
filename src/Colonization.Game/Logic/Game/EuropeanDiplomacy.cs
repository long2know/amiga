using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Politics;
using Colonization.Game.Logic.Units;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Game;

/// <summary>Payload of the diplomacy popups: <see cref="Foreign"/> is the European nation speaking to <see cref="Nation"/>.</summary>
public sealed record DiplomacyMeeting(int Nation, int Foreign);

/// <summary>
/// European diplomacy of hunk94: the meeting screen between a human player and a foreign European power
/// (FUN_00062c54), the computer–computer treaties (FUN_00062a6e with its war test FUN_00062738) and the waking of
/// fortified units next to the colonies of a new treaty partner (FUN_00062982). Random calls follow the original order.
/// </summary>
public sealed class EuropeanDiplomacy
{
    /// <summary>GameENG.txt @GREATKINGS (line 1913).</summary>
    public static readonly IReadOnlyList<string> GreatKings =
    [
        "our Queen and the Church of England", "His Most Christian Majesty, King Louis",
        "the Pope and the Spanish Crown", "the Stadtholder of the United Provinces of the Netherlands",
    ];

    /// <summary>GameENG.txt @GREATDEEDS (line 1919).</summary>
    public static readonly IReadOnlyList<string> GreatDeeds =
    [
        "seek a life of {religious freedom} and service to the Crown", "promote the greater {glory} of France",
        "{convert the heathen} and enrich our Sovereign", "build a mighty overseas {trading empire}",
    ];

    /// <summary>GameENG.txt @GREATLEADER (line 1925).</summary>
    public static readonly IReadOnlyList<string> GreatLeader = ["Our Queen", "Our King", "The Pope", "Our Stadtholder"];

    /// <summary>GameENG.txt @GREATLEADER2 (line 1931).</summary>
    public static readonly IReadOnlyList<string> GreatLeader2 = ["the Queen", "the King", "the Pope", "the Stadtholder"];

    /// <summary>GameENG.txt @MEEKNESS (line 1985).</summary>
    public static readonly IReadOnlyList<string> Meekness = ["request", "demand"];

    private readonly GameSession _s;

    // FUN_0001a50c / FUN_0001a55a / FUN_0001a59e: the string and number slots keep their values between popups.
    private readonly string?[] _str = new string?[5];
    private readonly TextListRef?[] _ref = new TextListRef?[5];
    private readonly int[] _num = new int[4];

    internal EuropeanDiplomacy(GameSession session) => _s = session;

    private GameState State => _s.State;
    private GameHeader H => _s.State.Header;
    private ReportState Rep => _s.State.Reports;
    private int Rel(int x, int y) => _s.Natives.Relation(x, y);
    private int Gold(int n) => State.Nations[n].Gold;
    private bool Franklin(int n) => _s.Natives.HasFather(n, FoundingFather.BenjaminFranklin);
    private bool Extinct(int tribe) => (State.Tribes[tribe].Bytes00[3] & 0x80) != 0;

    /// <summary>FUN_0003d8a6: sets relation bits in both directions.</summary>
    private void SetBoth(int x, int y, int bits)
    {
        _s.Natives.SetRelation(x, y, Rel(x, y) | bits);
        _s.Natives.SetRelation(y, x, Rel(y, x) | bits);
    }

    private static short Clamp(int v, int lo, int hi) => (short)Math.Max(lo, Math.Min(hi, (short)v));

    // ------------------------------------------------------------------------------------------- FUN_00062c54

    /// <summary>
    /// FUN_00062c54(a, b, unit, dir, force): nation <paramref name="a"/> meets the European nation <paramref name="b"/>
    /// (<paramref name="unit"/> moved, <paramref name="dir"/> points at the other side). A computer player
    /// <paramref name="a"/> only runs <see cref="AiAiTreaty"/>. For a human the foreign power greets (HELLO…),
    /// may raise grievances (APOSTATES/HEATHEN, PIRACY, SIEGES), ask for tribute or goods (TRIBUTE, WANTSTUFF),
    /// declare war (RID, WARMANLY, PROVOKE) or offer peace (WORTHY, GIVECASH), and finally the human answers the
    /// PEACE menu (withdraw, threaten, alliance). Returns whether the meeting took place (contact is made).
    /// </summary>
    public bool Meet(int a, int b, int unit, int dir, bool force)
    {
        var st = State;
        var h = H;
        var rep = Rep;
        int diff = (int)h.Difficulty;
        bool result = false;
        ushort tribute = 0;                                   // local_1c
        short s = 0;                                          // sVar12 / local_1e
        bool hostile = false;                                 // local_20
        bool local22 = false;
        bool demand = false;                                  // local_24
        bool local26 = false;
        int goods = -1;                                       // local_36
        bool local42 = false;

        _s.Turn.UpdateRanking();                              // FUN_00061514
        if (a >= 4 || !_s.Politics.IsHuman(a))
        {
            AiAiTreaty(a, b);
            result = true;
            goto End;
        }
        if ((h.GameFlags & 1) != 0) goto End;

        bool proceed = force;
        if ((Rel(a, b) & 0x20) == 0)
        {
            proceed = true;
            _s.Post(new GameMessage(GameMessageKind.Sound, null, a) { Music = 10 });   // FUN_0003f4fe(10)
        }
        if ((short)(h.Words4A4[b] + 16) <= h.Turn)
        {
            proceed = true;
            _s.Natives.ClearRelationBits(a, b, 0x10);
        }
        bool relWar = (Rel(a, b) & 0x10) != 0;               // uVar9
        if (!proceed) goto End;
        if ((h.OptionFlags & 4) != 0 && b is >= 0 and < 4)   // 0x77DC4: hunk66_start, the nation's anthem sample
            _s.Post(new GameMessage(GameMessageKind.Sound, null, a) { Sound = 0x8020 + b });

        bool usa = (st.Nations[b].Flags & 4) != 0;            // local_44
        short local28 = h.Words4A4[b];
        h.Words4A4[b] = h.Turn;
        result = true;

        // Land balance per region (0x807C2 colonies, 0x80782 colonists, 0x808C2 soldiers, 0x80802 artillery).
        int ib = b * 16, ia = a * 16;
        for (int r = 1; r < 15; r++)
        {
            byte cb = rep.Data807C2[ib + r];
            if (cb > (rep.ColoniesPerNation[b] > 1 ? 1 : 0) && rep.Data808C2[ia + r] > rep.Data80782[ib + r])
            {
                tribute = (ushort)(tribute + (short)((short)(rep.Data808C2[ia + r] / (rep.Data80782[ib + r] + 1))
                                                     << (diff == 0 ? 2 : 1)));
                continue;
            }
            byte sa = rep.Data808C2[ia + r], sb = rep.Data808C2[ib + r];
            if (sa != 0 && sb != 0) hostile = true;
            if (sb != 0 && rep.Data80802[ia + r] > 4) hostile = true;
            if (rep.Data807C2[ia + r] == 0) s = (short)(((short)(sb - sa) >> (cb == 0 ? 2 : 1)) + s);
            else if (cb < 2) s = (short)(sb + s);
            else s = (short)(sb + s - sa);
        }

        // Forces of b around the colonies of a and b (hunk94_start).
        short local3c = 0, local3e = 0;
        bool local40 = false;
        for (int c = 0; c < st.Colonies.Count; c++)
        {
            var col = st.Colonies[c];
            int owner = (int)col.Owner;
            if (owner != a && owner != b) continue;
            short str = NeighbourForces(col, b, out int near, out int garrison, out int landSum);
            if (near == b)
            {
                s = (short)(str * 2 + s);
                if (garrison == 0 || landSum > 1)
                {
                    if (tribute != 0) tribute--;
                    hostile = true;
                }
                int area = _s.Map.LandArea(col.X, col.Y);
                int idx = ib + area;
                if (idx >= 0 && rep.Data807C2[idx] == 0) str = (short)(str * 2);
                local3e = (short)(str + local3e);
                local40 = true;
            }
            if (near == a)
            {
                // Never true: only stacks of b are counted. Kept as in the original.
                local3c = (short)(str + local3c);
                s = (short)(s - landSum * 2);
            }
        }

        int strongest = Array.IndexOf(_s.Natives.Ranking, (byte)3);   // 0x8276F
        if (strongest == a && h.Turn >= 80 && rep.ColoniesPerNation[a] > 3 && rep.ColoniesPerNation[b] > 1)
            local22 = true;
        bool bVar2 = (st.Nations[b].Relations[a] & 2) != 0;
        if (local22 || (bVar2 && rep.Data806D4[a] < (byte)(rep.Data806D4[b] * 3)))
        {
            hostile = true;
            tribute = 0;
            s = Clamp(s, diff * 200 + 100, 9900);             // hunk30_start
        }
        if (relWar) hostile = true;
        if (tribute != 0)
        {
            hostile = false;
            demand = false;
        }
        if (Franklin(a))
        {
            local22 = false;
            hostile = false;
            if (local28 < 0) local28 = 0;
        }
        if (!bVar2 && h.Turn < 100 - diff * 10)
        {
            local22 = false;
            hostile = false;
            if (local28 < 0) local28 = 0;
        }
        s = (short)((short)(s * (diff * 10 + 80)) / 100);
        short t;
        if (!bVar2)
        {
            t = (short)(s >> 2);
            if (local28 >= 0)
            {
                if (h.Turn < 50) s = (short)(s >> 1);
                else if (h.Turn < 100) s = (short)(s - t);
                t = s;
                if (rep.ColoniesPerNation[a] < 3 && rep.PerNation806AC[2][a] < 8) t = (short)(t >> 1);
            }
        }
        else t = (short)(s * 2);
        s = (short)(Clamp((short)(t * (diff + 1)) >> 3, 0, 400) * 50);
        if (relWar) s = (short)((diff + 1) * 500 + s);
        int gold = Gold(a);
        if (gold < s && s < gold * 2 && gold > 299) s = (short)(gold / 50 * 50);   // FUN_00011404
        if (Franklin(a)) s = (short)(s >> 1);
        if (s == 0 || (byte)(rep.Data806D4[b] * 3) < rep.Data806D4[a]) hostile = false;
        bool hostileSnap = hostile;                           // sVar10
        if (hostile) demand = true;

        // Goods the foreign colony next to the unit could take from ours (WANTSTUFF).
        var mu = st.Units[unit];
        int nearest = -1, adjacent = -1;                      // local_3a, local_38
        if ((mu.NationByte & 0x0F) == b)
        {
            nearest = _s.Natives.NearestColony(mu.X, mu.Y, b, -1, out _);   // FUN_0004d25c
            adjacent = _s.Colonies.ColonyAt(mu.X + Directions.Dx8(dir), mu.Y + Directions.Dy8(dir));
            if (adjacent >= 0 && nearest >= 0)
            {
                var cn = st.Colonies[nearest];
                var ca = st.Colonies[adjacent];
                int cap = ColonyContext.Capacity(cn);             // FUN_0004dbb6
                short best = 0;
                for (int g = 0; g < 16; g++)
                {
                    short amt = (short)(cap - cn.Stock[g]);
                    if (ca.Stock[g] <= amt) amt = ca.Stock[g];
                    short val = (short)((byte)_s.Market.SellPrice(b, g) * amt);   // 0x827A8
                    if ((short)(s / 10 * (diff - 2) + (s >> 1)) <= val && best <= val)
                    {
                        goods = g;
                        best = val;
                        local28 = amt;
                    }
                }
            }
        }

        // Enemies b would like a to fight (tribes it is angry with, Europeans at war with b).
        int count = bVar2 ? -2 : 0;
        int enemy = -1;                                       // local_2c
        for (int tr = 0; tr < 8; tr++)
        {
            if (Extinct(tr)) continue;
            if (_s.Natives.Tension(tr, b) < 75 && (Rel(a, tr + 4) & 2) == 0) continue;
            if (rep.Words806C4[b] < rep.Data80912[tr]) count++;
            count++;
            if (_s.Natives.Tension(tr, a) < 75 && (Rel(a, tr + 4) & 2) == 0) enemy = tr + 4;
        }
        int e;                                                // local_2e: 4 after the loop (WANTSTUFF quirk)
        for (e = 0; e < 4; e++)
        {
            if (a == e || b == e || h.Words4AE[0] == e || (Rel(b, e) & 0x60) != 0x20) continue;
            if (rep.Words806C4[b] < (short)(rep.Words806C4[e] * 4)) count++;
            if ((ushort)rep.Words806C4[b] < (ushort)rep.Words806C4[e]) count++;
            if ((Rel(a, e) & 0x40) != 0) enemy = e;
        }
        int score = (short)(count - (sbyte)rep.Data7A8F2[b * 3]);
        if ((ushort)rep.Words806C4[a] < (ushort)rep.Words806C4[b]) score--;
        if (!local22 && ((Rel(a, b) & 0x40) == 0 ? 1 : 0) < score)
        {
            hostile = false;
            if (_s.Random.Next(0, 1) != 0) s = 0;
        }

        if (!force && !hostile && tribute != 0 && (Rel(a, b) & 0x40) != 0) goto End;
        if (hostile && (Rel(a, b) & 0x40) != 0
            && (bVar2 || (ushort)rep.Words806C4[b] < (ushort)rep.Words806C4[a]))
        {
            local26 = true;
            hostile = false;
            demand = false;
        }
        string suffix = demand ? "MANLY" : "MEEK";           // acStack_18

        // Greeting.
        Set(0, $"{_s.Politics.DifficultyTitle} {_s.Politics.LeaderName(a)}");
        Set(1, _s.Politics.CountryName(b));
        Great(2, "GREATKINGS", GreatKings, b);
        Great(3, "GREATDEEDS", GreatDeeds, b);
        string key = (Rel(a, b) & 0x20) == 0
            ? "HELLO" + (UnitContext.IsShip(mu.Type) ? "AHOY" : "FIRST")
            : "HELLO" + suffix;
        if (usa) key = "HELLOUSA";
        Show(key, a, b, unit);

        // APOSTATES / HEATHEN: join b against its enemy.
        if (enemy >= 0 && !relWar && (Rel(a, enemy) & 0x20) != 0)
        {
            Set(0, _s.Politics.NationAdjective(enemy));
            if (enemy < 4)
            {
                key = "APOSTATES";
                Meek(1, demand ? 0 : 1);
                if (usa) key = "APOSTATESUSA";
            }
            else
            {
                key = "HEATHEN";
                Set(1, _s.Politics.NationAdjective(enemy));
                if (!usa) Set(0, _s.Politics.NationPlural(enemy));
                else
                {
                    key = "HEATHENUSA";
                    Set(0, _s.Politics.CountryName(b));
                }
            }
            if (Ask(key, a, b, unit) == 2)
            {
                hostile = false;
                if (_s.Random.Next(0, 1) != 0) s = 0;
                if (enemy < 4)
                {
                    _s.Natives.ClearRelationBits(a, enemy, 0x40);
                    st.Nations[enemy].Relations[a] |= 2;
                }
                else Natives.NativeAlarm.AddTension(_s.Natives, enemy - 4, a, 100);   // FUN_0005b4ae
            }
        }

        // PIRACY: b complains about a's privateers.
        if ((Rel(b, a) & 0x80) != 0 && !relWar && rep.Data806D8[a * 0x13 + 0x10] != 0)   // 0x806E8
        {
            Great(0, "GREATLEADER", GreatLeader, b);
            Set(1, _s.Politics.NationAdjective(a));
            Set(2, _s.Politics.CountryName(b));
            Meek(3, demand ? 1 : 0);                          // original passes local_24 itself: "request" when demanding
            key = "PIRACY";
            if (usa)
            {
                key = "PIRACYUSA";
                Set(0, _s.Politics.CountryName(b));
            }
            if (Ask(key, a, b, unit) == 2)
            {
                int cnt = 0;
                for (int u = 0; u < st.Units.Count; u++)
                {
                    var pu = st.Units[u];
                    if ((pu.NationByte & 0x0F) != a || pu.Type != UnitType.Privateer) continue;
                    int park = a + 0x78;
                    if (pu.X != (byte)park) cnt++;
                    _s.MapStacks.GatherShip(u);                   // FUN_00024be0
                    _s.MapStacks.MoveStack(u, park, park);        // FUN_00023d10
                    pu.DestX = st.Nations[a].EntryX;
                    pu.DestY = st.Nations[a].EntryY;
                }
                st.Nations[b].Relations[a] &= 0x7F;
                if (cnt != 0 && _s.Random.Next(0, cnt) != 0) hostile = false;
                s = (short)(s / (short)(cnt + 1));
            }
        }

        // SIEGES: a's soldiers next to b's colonies.
        if (!relWar && ((rep.PerNation806AC[1][b] >> 2) <= local3c || (local3c > 12 && _s.Random.Next(0, 4) == 0)))
        {
            Great(0, "GREATLEADER", GreatLeader, b);
            Set(1, _s.Politics.NationAdjective(a));
            Set(2, _s.Politics.NationAdjective(b));
            Meek(3, demand ? 1 : 0);
            key = "SIEGES";
            if (usa)
            {
                key = "SIEGESUSA";
                Set(0, _s.Politics.CountryName(b));
            }
            if (Ask(key, a, b, unit) == 2)
            {
                hostile = false;
                local42 = true;
                s = 0;
                for (int u = 0; u < st.Units.Count; u++)
                {
                    var su = st.Units[u];
                    if ((su.NationByte & 0x0F) != a || UnitContext.IsShip(su.Type)) continue;
                    if ((byte)_s.Rules.Units[(int)su.Type].Attack <= 1) continue;
                    if (!NextToColonyOf(su.X, su.Y, b)) continue;
                    _s.MapStacks.Move(u, a + 0x78, a + 0x78);  // FUN_00023c46
                    su.DestX = st.Nations[a].EntryX;
                    su.DestY = st.Nations[a].EntryY;
                }
            }
        }

        // TRIBUTE.
        if (s != 0 && demand && s < Gold(a))
        {
            Great(0, "GREATLEADER", GreatLeader, b);
            Set(1, _s.Politics.NationAdjective(a));
            Set(2, _s.Politics.CountryName(b));
            _num[0] = s;
            key = "TRIBUTE";
            if (usa)
            {
                key = "TRIBUTEUSA";
                Set(0, _s.Politics.CountryName(b));
            }
            if (Ask(key, a, b, unit) == 2)
            {
                st.Nations[a].Gold -= s;
                st.Nations[b].Gold += s;
                hostile = false;
            }
            s = 999;
        }

        // WANTSTUFF.
        if (demand && s != 999 && goods >= 0)
        {
            Great(0, "GREATLEADER2", GreatLeader2, b);
            _num[0] = local28;
            Set(1, goods < _s.Rules.Cargo.Count ? _s.Rules.Cargo[goods].Name : null);   // 0x80534
            Set(2, _s.Politics.NationAdjective(b));
            key = "WANTSTUFF";
            if (usa)
            {
                key = "WANTSTUFFUSA";
                Set(0, _s.Politics.CountryName(b));
            }
            if (Ask(key, a, b, unit) == 2)
            {
                // Original bug: the goods index used is local_2e, left at 4 by the European loop above.
                st.Colonies[adjacent].Stock[e] -= local28;
                st.Colonies[nearest].Stock[e] += local28;
                hostile = false;
            }
        }

        // War.
        if (hostile && (Rel(a, b) & 0x40) != 0 && s >= 101)
        {
            Show("PROVOKE", a, b, unit);
            _s.Natives.ClearRelationBits(a, b, 0x40);
        }
        else if (hostile && s == 999)
        {
            Great(0, "GREATLEADER2", GreatLeader2, b);
            Set(1, _s.Politics.CountryName(b));
            Sound(a, 4);
            Show("WARMANLY", a, b, unit);
            _s.Natives.ClearRelationBits(a, b, 0x40);
        }
        else if (hostile)
        {
            Great(0, "GREATLEADER2", GreatLeader2, b);
            Set(1, _s.Politics.CountryName(b));
            Show(usa ? "RIDUSA" : "RID", a, b, unit);
        }

        bool oldPeace = false;                                // local_2a
        bool staleKey = false;
        key = "";
        if (!hostile && (Rel(a, b) & 0x40) == 0)
        {
            Great(0, "GREATLEADER2", GreatLeader2, b);
            Set(1, _s.Politics.NationAdjective(a));
            Set(2, _s.Politics.NationAdjective(b));
            int answer = usa ? 1 : Ask("WORTHY", a, b, unit);
            if (answer == 1)
            {
                SetBoth(a, b, 0x40);
                h.Words4A4[b] = (short)(h.Turn + 16);
                key = "PEACE";
            }
            else
            {
                if (!bVar2)
                {
                    short cash = (short)(Clamp((short)((short)(tribute - 2) * 2), 0, Gold(b) / 100) * 100);
                    if (cash != 0)
                    {
                        suffix = "MEEK";
                        _num[0] = cash;
                        if (Ask("GIVECASH", a, b, unit) == 1)
                        {
                            SetBoth(a, b, 0x40);
                            st.Nations[b].Gold -= cash;
                            st.Nations[a].Gold += cash;
                            // DEVIATION: the original then asks the PEACE menu with its key buffer still holding the
                            // last grievance/greeting key plus "MEEK" (a section that does not exist); it is skipped.
                            staleKey = true;
                        }
                    }
                }
                if ((Rel(a, b) & 0x40) == 0)
                {
                    Great(0, "GREATLEADER2", GreatLeader2, b);
                    Set(1, _s.Politics.CountryName(b));
                    Sound(a, 4);
                    Show("WAR" + suffix, a, b, unit);
                }
            }
        }
        else if (!hostile)
        {
            key = "OLDPEACE";
            oldPeace = true;
        }
        if ((Rel(a, b) & 0x40) != 0)
        {
            WakeFortified(a, b);
            WakeFortified(b, a);
        }

        if (!hostile && (Rel(a, b) & 0x40) != 0 && !staleKey)
        {
            Set(0, _s.Politics.NationAdjective(a));
            Set(1, _s.Politics.NationAdjective(b));
            key += suffix;
            if (oldPeace)
            {
                Set(2, _s.Politics.DifficultyTitle);
                Set(3, _s.Politics.LeaderName(a));
            }
            if (usa)
            {
                key = "PEACEUSA";
                Set(0, _s.Politics.CountryName(b));
                Set(1, _s.Politics.NationPlural(a));
            }
            int answer = Ask(key, a, b, unit);
            if (answer == 2) Withdraw(a, b, unit, usa, suffix, bVar2, hostileSnap, tribute, local26, local40,
                local42, local3c, local3e, diff);
            else if (answer == 3) Threaten(a, b, unit, tribute, hostileSnap);
            else if (answer == 4 && !Alliance(a, b, unit)) goto End;
        }
        if (local26) st.Nations[b].Relations[a] |= 8;

    End:
        if ((Rel(a, b) & 0x40) != 0)
        {
            int v = (4 - diff) * 2 + 4;
            if (Franklin(a)) v >>= 1;
            st.Nations[b].Bytes40[a] = (byte)v;
        }
        return result;
    }

    /// <summary>PEACE menu answer 2: a asks b to withdraw its forces from a's colonies (0x641E8..0x6447C).</summary>
    private void Withdraw(int a, int b, int unit, bool usa, string suffix, bool bVar2, bool hostileSnap,
        ushort tribute, bool local26, bool local40, bool local42, short local3c, short local3e, int diff)
    {
        var st = State;
        bool withdraw = false;
        if (!local40) Show("NOTHINGWITHDRAW", a, b, unit);
        else if (tribute == 0 || local26)
        {
            short cost = (short)(local3e * (diff * 25 + 50));
            if (bVar2) cost = (short)(cost * 2);
            if (hostileSnap) cost = (short)((cost >> 1) + cost);
            if (local42) cost = (short)(cost - local3c * 50);
            if (Franklin(a)) cost = (short)(cost >> 1);
            if (cost < 100) cost = 100;
            Set(0, _s.Politics.NationAdjective(b));
            if (Gold(a) < cost || local26) Show("NOTWITHDRAW", a, b, unit);
            else
            {
                _num[0] = cost;
                int answer = Ask("MAYBEWITHDRAW", a, b, unit);
                if (answer == 1)
                {
                    st.Nations[a].Gold -= cost;
                    st.Nations[b].Gold += cost;
                    withdraw = true;
                }
                if (answer == 2)
                {
                    int range = (ushort)(Rep.Data806D4[b] + Rep.Data806D4[a]);
                    if (bVar2) range = (ushort)(range * 2);
                    if (Rep.Data806D4[a] < _s.Random.Next(0, range))
                    {
                        Great(0, "GREATLEADER2", GreatLeader2, b);
                        Set(1, _s.Politics.CountryName(b));
                        Sound(a, 4);
                        Show("WAR" + (usa ? "MANLY" : suffix), a, b, unit);
                        _s.Natives.ClearRelationBits(a, b, 0x40);
                    }
                    else
                    {
                        Show("WITHDRAW", a, b, unit);
                        withdraw = true;
                    }
                }
            }
        }
        else
        {
            Show("WITHDRAW", a, b, unit);
            withdraw = true;
        }
        if (!withdraw) return;
        _s.Ai.Ai.Withdrawn = true;                            // 0x781D8 = 1: no AI landings for the rest of the turn
        for (int u = 0; u < st.Units.Count; u++)
        {
            var wu = st.Units[u];
            if ((wu.NationByte & 0x0F) != b || UnitContext.IsShip(wu.Type)) continue;
            if (!NextToColonyOf(wu.X, wu.Y, a)) continue;
            _s.MapStacks.Move(u, b + 0x78, b + 0x78);
            wu.DestX = st.Nations[b].EntryX;
            wu.DestY = st.Nations[b].EntryY;
        }
    }

    /// <summary>PEACE menu answer 3: threats; b pays a gift, takes offence (PROVOKE) or shrugs (THREATS).</summary>
    private void Threaten(int a, int b, int unit, ushort tribute, bool hostileSnap)
    {
        var st = State;
        int t = tribute;
        if (Franklin(a) && _s.Random.Next(0, 2) == 0) t = (ushort)(t + 1);
        short gift = (short)(Clamp((short)t, 0, Gold(b) / 100) * 100);
        if (gift > 0)
        {
            _num[0] = gift;
            Show("GIFTS", a, b, unit);
            st.Nations[b].Gold -= gift;
            st.Nations[a].Gold += gift;
        }
        else if (!hostileSnap) Show("THREATS", a, b, unit);
        else
        {
            Sound(a, 4);
            _s.Natives.ClearRelationBits(a, b, 0x40);
            Show("PROVOKE", a, b, unit);
        }
    }

    /// <summary>
    /// PEACE menu answer 4: a pays b to attack a third nation (MILITARY menu, SMITEEUROPE / SMITEINDIANS, MERCENARY).
    /// Returns false when the menu had no entry (the original then skips the end-of-meeting bookkeeping).
    /// </summary>
    private bool Alliance(int a, int b, int unit)
    {
        var st = State;
        var targets = new List<int>();
        var menu = Message(GameMessageKind.Question, "MILITARY", a, b, unit);
        for (int x = 0; x < 12; x++)
        {
            if (x < 4 ? (x == a || x == b) : Extinct(x - 4)) continue;
            if ((Rel(a, x) & 0x20) == 0) continue;
            targets.Add(x);
            menu.Options.Add(_s.Politics.NationPlural(x));
        }
        if (targets.Count == 0) return false;
        int choice = _s.Ask(menu);
        if (choice <= 0 || choice > targets.Count) return true;
        int target = targets[choice - 1];
        Set(0, _s.Politics.NationPlural(target));
        if ((Rel(b, target) & 0x20) == 0)
        {
            Show("NOCONTACT", a, b, unit);
            return true;
        }
        if ((Rel(b, target) & 0x40) == 0)
        {
            Show("ALREADYSMITE", a, b, unit);
            return true;
        }
        int strength = target < 4
            ? Rep.Data806D4[target] + Rep.Words806C4[target]
            // Original quirk: the table of tribes (0x80912) is indexed by nation, running into 0x8091A.
            : 3 * (target < 8 ? Rep.Data80912[target] : Rep.Data8091A[target - 8]);
        short price = (short)(Clamp((short)(Gold(a) / 50 * strength / 50), 10, 200) * 50);
        if (Franklin(a)) price = (short)(price >> 1);
        Set(0, _s.Politics.NationAdjective(target));
        _num[0] = price;
        if (Ask(target < 4 ? "SMITEEUROPE" : "SMITEINDIANS", a, b, unit) != 1) return true;
        if (Gold(a) < price)
        {
            Show("UNFORTUNATE", a, b, unit);
            return true;
        }
        _s.Natives.ClearRelationBits(b, target, 0x40);
        if (target < 4) st.Nations[target].Relations[b] |= 2;
        else SetBoth(b, target, 2);
        Set(0, _s.Politics.NationPlural(b));
        Set(1, _s.Politics.NationPlural(target));
        Sound(a, 4);
        Show("MERCENARY", a, b, unit);
        st.Nations[a].Gold -= price;
        st.Nations[b].Gold += price;
        return true;
    }

    /// <summary>
    /// hunk94_start: the stacks of <paramref name="nation"/> on the 8 tiles around a colony. Returns Σ (attack
    /// strength on water, FUN_00024790 mode 11) &gt;&gt; 3; <paramref name="owner"/> = nation when any such stack exists,
    /// <paramref name="garrison"/> = armed land units in the colony, <paramref name="landSum"/> = armed land units around.
    /// </summary>
    private short NeighbourForces(Colony col, int nation, out int owner, out int garrison, out int landSum)
    {
        var ai = _s.Ai;
        int head = _s.MapStacks.At(col.X, col.Y);
        garrison = head < 0 ? 0 : ai.StackCount(head, 10);
        owner = -1;
        landSum = 0;
        short str = 0;
        for (int d = 0; d < 8; d++)
        {
            int h = _s.MapStacks.At(col.X + Directions.Dx8(d), col.Y + Directions.Dy8(d));
            if (h < 0 || (State.Units[h].NationByte & 0x0F) != nation) continue;
            str = (short)(((short)ai.StackCount(h, 11) >> 3) + str);
            landSum += (short)ai.StackCount(h, 10);
            owner = nation;
        }
        return str;
    }

    private bool NextToColonyOf(int x, int y, int nation)
    {
        if (!_s.Map.InBounds(x, y)) return false;           // hunk18_start
        for (int d = 0; d < 8; d++)
            if (TileOwners.ColonyOwner(_s.Map, x + Directions.Dx8(d), y + Directions.Dy8(d)) == nation)
                return true;
        return false;
    }

    // ------------------------------------------------------------------------------------------- FUN_00062a6e

    /// <summary>
    /// FUN_00062a6e(a, b): two computer powers meet. Every third turn (or at first contact), unless either has
    /// promised the other an alliance (bit 2), they sign a treaty (SIGNTREATY) when neither wants war
    /// (<see cref="WantsWar"/>), else declare war (DECLAREWAR) or cancel their treaty (CANCELTREATY).
    /// </summary>
    public void AiAiTreaty(int a, int b)
    {
        var st = State;
        if ((H.GameFlags & 1) != 0) return;
        if ((short)(a + b + H.Turn) % 3 != 0 && (Rel(a, b) & 0x20) != 0) return;
        if ((Rel(a, b) & 2) != 0 || (Rel(b, a) & 2) != 0) return;
        Set(0, _s.Politics.NationAdjective(a));
        Set(1, _s.Politics.NationAdjective(b));
        if (!WantsWar(a, b) && !WantsWar(b, a))
        {
            if ((Rel(a, b) & 0x40) != 0) return;
            _s.Post(Message(GameMessageKind.Info, "SIGNTREATY", -1, b, -1));
            SetBoth(a, b, 0x40);
            WakeFortified(a, b);
            WakeFortified(b, a);
            st.Nations[a].Bytes40[b] = 1;
            st.Nations[b].Bytes40[a] = 1;
            return;
        }
        if ((Rel(a, b) & 0x40) == 0 && (Rel(a, b) & 0x20) != 0) return;
        _s.Post(Message(GameMessageKind.Info, (Rel(a, b) & 0x40) != 0 ? "CANCELTREATY" : "DECLAREWAR", -1, b, -1));
        st.Nations[a].Bytes40[b] = 0;
        st.Nations[b].Bytes40[a] = 0;
        _s.Natives.ClearRelationBits(a, b, 0x40);
    }

    /// <summary>
    /// FUN_00062738(a, b): a computer power wants war with <paramref name="b"/>. Only after turn 40, when the
    /// strongest nation is not the human player's, one of them has 8+ colonists (0x806B0), neither is independent
    /// (flag 4), the human player at peace-less contact is not stronger, and a's forces (0x80882) outweigh b's in
    /// the regions both settle, weighted by the number of a's other enemies (0x7A8F2).
    /// </summary>
    public bool WantsWar(int a, int b)
    {
        var st = State;
        var rep = Rep;
        int human = H.HumanNation;
        int strongest = Array.IndexOf(_s.Natives.Ranking, (byte)3);
        if ((byte)strongest == (byte)human) return false;
        if (H.Turn < 40) return false;
        if (rep.PerNation806AC[1][a] < 8 && rep.PerNation806AC[1][b] < 8) return false;
        if ((st.Nations[a].Flags & 4) != 0 || (st.Nations[b].Flags & 4) != 0) return false;
        if ((Rel(a, human) & 0x60) == 0x20
            && ((ushort)rep.Words806C4[human] > (ushort)rep.Words806C4[a]
                || rep.PerNation806AC[2][human] > rep.PerNation806AC[2][a]))
            return false;
        // Original quirk: the colonist comparison for b uses a's count.
        if ((Rel(b, human) & 0x60) == 0x20
            && ((ushort)rep.Words806C4[human] > (ushort)rep.Words806C4[b]
                || rep.PerNation806AC[2][human] > rep.PerNation806AC[2][a]))
            return false;
        int enemies = 0;
        for (int e = 0; e < 4; e++)
            if (e != a && e != b && (Rel(a, e) & 0x60) == 0x20) enemies++;
        if ((Rel(a, b) & 0x60) != 0x20) enemies++;
        short score = (short)(enemies - (sbyte)rep.Data7A8F2[a * 3]);
        int ia = a * 16, ib = b * 16;
        short own = 0, theirs = 1, shared = 0;
        for (int r = 1; r < 15; r++)
        {
            if (rep.Data807C2[ia + r] != 0
                && rep.Data80882[ib + r] > (rep.Data80882[ia + r] >> 1) + (rep.Data80782[ia + r] >> 1))
                return false;
            byte force = rep.Data80882[ia + r];
            if (force != 0 && rep.Data80782[ib + r] != 0)
            {
                own = (short)(own + force);
                theirs = (short)(theirs + ((rep.Data80882[ib + r] + rep.Data80782[ib + r]) >> 1));
                // Original quirk: reads a's colony count of region 0, not region r.
                shared = (short)(shared + rep.Data807C2[ia]);
            }
        }
        if ((short)(own * 4) / theirs >= score + 4) return true;
        return shared == 0;
    }

    // ------------------------------------------------------------------------------------------- FUN_00062982

    /// <summary>
    /// FUN_00062982(x, y): the fortifying/fortified (orders 5/6) armed land units of <paramref name="unitNation"/> next
    /// to a colony of <paramref name="colonyNation"/> drop their orders.
    /// </summary>
    public void WakeFortified(int colonyNation, int unitNation)
    {
        var st = State;
        for (int u = 0; u < st.Units.Count; u++)
        {
            var wu = st.Units[u];
            if ((wu.NationByte & 0x0F) != unitNation || UnitContext.IsShip(wu.Type)) continue;
            if ((byte)_s.Rules.Units[(int)wu.Type].Attack <= 1) continue;
            if (!NextToColonyOf(wu.X, wu.Y, colonyNation)) continue;
            if (wu.Orders is UnitOrders.Fortify or UnitOrders.Fortified) wu.Orders = UnitOrders.None;
        }
    }

    // ------------------------------------------------------------------------------------------- popups

    private void Set(int slot, string? text)
    {
        _str[slot] = text;
        _ref[slot] = null;
    }

    /// <summary>FUN_00062668(slot, list, nation): line <paramref name="nation"/> of the GameENG @GREAT… list.</summary>
    private void Great(int slot, string list, IReadOnlyList<string> lines, int nation)
    {
        _str[slot] = nation is >= 0 and < 4 ? lines[nation] : null;
        _ref[slot] = new TextListRef(slot, list, nation);
    }

    /// <summary>FUN_000626da(slot, flag): @MEEKNESS "request" when <paramref name="flag"/> != 0, else "demand".</summary>
    private void Meek(int slot, int flag)
    {
        int line = flag != 0 ? 0 : 1;
        _str[slot] = Meekness[line];
        _ref[slot] = new TextListRef(slot, "MEEKNESS", line);
    }

    private GameMessage Message(GameMessageKind kind, string key, int nation, int foreign, int unit)
    {
        var m = new GameMessage(kind, key, nation) { Unit = unit, Payload = new DiplomacyMeeting(nation, foreign) };
        for (int i = 0; i < 5; i++)
        {
            m.Strings[i] = _str[i];
            if (_ref[i] != null) m.ListStrings.Add(_ref[i]!);
        }
        for (int i = 0; i < 4; i++) m.Numbers[i] = _num[i];
        return m;
    }

    /// <summary>FUN_0001d138(key, speaker): popup with the foreign leader's portrait; the answer is ignored.</summary>
    private void Show(string key, int a, int b, int unit) => _s.Post(Message(GameMessageKind.Info, key, a, b, unit));

    /// <summary>FUN_0001d138(key, speaker): the 1-based answer.</summary>
    private int Ask(string key, int a, int b, int unit) => _s.Ask(Message(GameMessageKind.Question, key, a, b, unit));

    /// <summary>FUN_000394fa(4): the war drum effect.</summary>
    private void Sound(int nation, int effect) =>
        _s.Post(new GameMessage(GameMessageKind.Sound, null, nation) { Sound = effect });
}
