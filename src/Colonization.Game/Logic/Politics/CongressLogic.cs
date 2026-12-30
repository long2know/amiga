using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Politics;

/// <summary>
/// Continental Congress (hunk49): liberty bells, founding-father candidates, election costs and the effects of
/// each father applied on election. Fathers that act later (Adam Smith, Cortes, Washington, Paine, …) are queried
/// by the owning modules through <see cref="NationState.HasFather"/>; <see cref="Effects"/> lists where.
/// </summary>
public sealed class CongressLogic
{
    /// <summary>Number of father categories (@FOUNDING: trade, exploration, military, political, religious).</summary>
    public const int TypeCount = 5;

    private readonly PoliticsContext _c;

    public CongressLogic(PoliticsContext context) => _c = context;

    /// <summary>
    /// FUN_0002ef64(n, type): fathers of <paramref name="type"/> that <paramref name="nation"/> does not own and
    /// whose weight for the current era (FUN_0002ef46) is not zero.
    /// </summary>
    public int Count(int nation, int type)
    {
        int year = _c.Header.Year, n = 0;
        foreach (var f in _c.Rules.Fathers)
            if (!_c.HasFather(nation, (FoundingFather)f.Index) && f.Type == type && f.WeightForYear(year) != 0) n++;
        return n;
    }

    /// <summary>
    /// FUN_0002f028: category the computer picks: the one with most available fathers (ties go to the later
    /// category). With all 25 fathers elected the original returns 5, which <see cref="ChooseCandidates"/> uses
    /// as an index one past its five candidates.
    /// </summary>
    public int AiPick(int nation)
    {
        if (_c.Nation(nation).FatherCount >= 25) return 5;
        int best = -1, pick = -1;
        for (int t = 0; t < TypeCount; t++)
        {
            int n = Count(nation, t);
            if (best <= n)
            {
                best = n;
                pick = t;
            }
        }
        return pick;
    }

    /// <summary>
    /// FUN_0002f674 (first half): one candidate per category: Random(1, Σ era weights of the not-owned fathers of
    /// that category), then the first father (in @FATHERS order) at which the running subtraction reaches ≤ 0.
    /// Categories without available fathers (<see cref="Count"/> = 0) get -1 and draw no number.
    /// </summary>
    public int[] Candidates(int nation)
    {
        int era = Rules.FoundingFatherInfo.Era(_c.Header.Year);
        var fathers = _c.Rules.Fathers;
        var result = new int[TypeCount];
        for (int t = 0; t < TypeCount; t++)
        {
            result[t] = -1;
            if (Count(nation, t) == 0) continue;
            int sum = 0;
            foreach (var f in fathers)
                if (!_c.HasFather(nation, (FoundingFather)f.Index) && f.Type == t) sum += (byte)f.Weights[era];
            int r = (short)_c.Random.Next(1, sum);
            int pick = -1;
            for (int i = 0; i < fathers.Count && pick < 0; i++)
            {
                var f = fathers[i];
                if (_c.HasFather(nation, (FoundingFather)i) || f.Type != t) continue;
                r = (short)(r - (byte)f.Weights[era]);
                if (r <= 0) pick = i;
            }
            result[t] = pick;
        }
        return result;
    }

    /// <summary>
    /// FUN_0002f674: chooses the next father to be elected and stores it in nation +0x12 (Words0C[3]). Computer
    /// players take the candidate of <see cref="AiPick"/>'s category; the human player is asked with WHICHFREEDOM
    /// (only categories with candidates are listed; nothing is stored if there are none or the menu is
    /// cancelled). Quirk kept: when all fathers are owned the computer's pick 5 reads the loop counter that
    /// follows the candidate array on the stack, i.e. father 5 (Magellan).
    /// </summary>
    public void ChooseCandidates(int nation)
    {
        var cand = Candidates(nation);
        int available = 0;
        for (int t = 0; t < TypeCount; t++)
            if (Count(nation, t) != 0) available++;
        int pick = AiPick(nation);
        var n = _c.Nation(nation);
        if (!_c.IsHuman(nation))
        {
            n.Words0C[3] = (short)(pick < TypeCount ? cand[pick] : TypeCount);
            return;
        }
        if (available == 0) return;
        var e = new PoliticsEvent("WHICHFREEDOM", nation);
        var types = new List<int>();
        for (int t = 0; t < TypeCount; t++)
        {
            if (Count(nation, t) == 0) continue;
            int f = cand[t];
            types.Add(t);
            e.Options.Add(f >= 0 ? $"{_c.Rules.Fathers[f].Name} ({_c.Rules.FoundingTypes[t]})" : _c.Rules.FoundingTypes[t]);
            e.D("father" + (types.Count - 1), f).D("type" + (types.Count - 1), t);
        }
        int answer = _c.Ask(e);
        if (answer > 0 && answer <= types.Count) n.Words0C[3] = (short)cand[types[answer - 1]];
    }

    /// <summary>
    /// FUN_0002f928: liberty bells needed for the next father. base = (human ? 2·difficulty + 6 : 14 - difficulty)
    /// × 8, raised by half (base += base &gt;&gt; 1) after 1599, 1649, 1699 and 1749; cost = (fathers + 1) × base + 1,
    /// halved for the first father. After the declaration it is the intervention threshold
    /// 1500 × difficulty + 2000. 16-bit arithmetic.
    /// </summary>
    public int Cost(int nation)
    {
        int diff = _c.Difficulty;
        if (_c.Declared) return (short)(diff * 1500 + 2000);
        int b = _c.IsHuman(nation) ? diff * 2 + 6 : 14 - diff;
        b = (short)(b * 8);
        int year = _c.Header.Year;
        if (year > 1599) b = (short)(b + (b >> 1));
        if (year > 1649) b = (short)(b + (b >> 1));
        if (year > 1699) b = (short)(b + (b >> 1));
        if (year > 1749) b = (short)(b + (b >> 1));
        int count = _c.Nation(nation).FatherCount;
        int cost = (short)((count + 1) * b + 1);
        if (count == 0) cost = (short)(cost >> 1);
        return cost;
    }

    /// <summary>FUN_0002f9f4: adds liberty bells to the nation (+0x0C and +0x0E) and runs <see cref="BellsAdded"/>.</summary>
    public void AddBells(int nation, int bells)
    {
        var n = _c.Nation(nation);
        n.Words0C[0] = (short)(n.Words0C[0] + bells);
        n.Words0C[1] = (short)(n.Words0C[1] + bells);
        BellsAdded(nation, bells);
    }

    /// <summary>
    /// FUN_0002f9f4 after the bells were added: picks candidates when there is none (before the declaration),
    /// shows AMBUSHHINT + CONSIDER once after the declaration (when the bells exceed this turn's addition),
    /// then, when the bells reach <see cref="Cost"/>, either announces the intervention (declared) or elects the
    /// candidate; in both cases the bells restart at 0.
    /// </summary>
    public void BellsAdded(int nation, int bells)
    {
        var n = _c.Nation(nation);
        bool declared = _c.Declared;
        if (!declared && n.Words0C[3] < 0) ChooseCandidates(nation);
        if (declared && !_c.HasFlag(GameFlagBits.InterventionArrived) && !_c.HasFlag(GameFlagBits.InterventionHinted)
            && bells < n.Words0C[0])
        {
            _c.Show(new PoliticsEvent("AMBUSHHINT", nation));
            _c.Show(new PoliticsEvent("CONSIDER", nation).S(0, _c.NationCountry(_c.InterventionNation, 0)).N(0, Cost(nation)));
            _c.SetFlag(GameFlagBits.InterventionHinted);
        }
        if (Cost(nation) > n.Words0C[0]) return;
        if (declared)
        {
            if (_c.HasFlag(GameFlagBits.InterventionArrived)) return;
            new IndependenceLogic(_c).AnnounceIntervention();
            n.Words0C[0] = 0;
        }
        else if (n.Words0C[3] >= 0)
        {
            Elect(nation, n.Words0C[3]);
            n.Words0C[0] = 0;
        }
    }

    /// <summary>
    /// FUN_0002f290: father <paramref name="father"/> joins the nation's Congress: ownership bit, first owner
    /// (0x7A485), FREEDOM message for the human, father count +1, no candidate, then the immediate effects:
    /// Fugger lifts boycotts; La Salle gives stockades to colonies of 3+; Jones brings a frigate; Pocahontas ends
    /// tension and alarm; Bolivar +20% rebels; Brébeuf makes missions expert; Las Casas frees converts (0x1B →
    /// free colonist 0x1C); Coronado reveals every colony's surroundings; Brewster cleans the docks pool.
    /// </summary>
    public void Elect(int nation, int father)
    {
        var n = _c.Nation(nation);
        var f = (FoundingFather)father;
        n.SetFather(f, true);
        if ((sbyte)_c.Header.FatherOwners[father] < 0) _c.Header.FatherOwners[father] = (byte)nation;
        if (_c.IsHuman(nation))
            _c.Show(new PoliticsEvent("FREEDOM", nation).S(0, _c.Rules.Fathers[father].Name).S(1, _c.NationAdjective(nation))
                .D("father", father));
        n.FatherCount++;
        n.Words0C[3] = -1;
        var g = _c.Game;
        switch (f)
        {
            case FoundingFather.JakobFugger:
                n.Words1E[1] = 0;
                break;
            case FoundingFather.SieurDeLaSalle:
                foreach (var col in g.Colonies)
                    if ((int)col.Owner == nation && col.Population >= 3) col.SetBuilding(Building.Stockade, true);
                break;
            case FoundingFather.JohnPaulJones:
            {
                int u = _c.Stacks.Create(_c.Rules, UnitType.Frigate, nation, nation + 0x7C, nation + 0x7C);
                if (u >= 0)
                {
                    var unit = g.Units[u];
                    unit.Orders = 0;
                    unit.DestX = n.EntryX;
                    unit.DestY = n.EntryY;
                    unit.Byte16 = 0;
                }
                break;
            }
            case FoundingFather.Pocahontas:
                for (int t = 0; t < GameState.TribeCount; t++)
                {
                    int tension = g.Tribes[t].Tension[nation];
                    if (tension > 0) _c.Host.ChangeTension(_c, t, nation, -tension);
                }
                foreach (var s in g.Settlements) s.Alarm[nation] = 0;
                break;
            case FoundingFather.SimonBolivar:
                if (_c.IsHuman(nation)) _c.Header.Word4AC = (short)Math.Min(_c.Header.Word4AC + 20, 100);
                break;
            case FoundingFather.JeanDeBrebeuf:
                foreach (var s in g.Settlements)
                    if ((sbyte)s.Mission >= 0 && (s.Mission & 0x0F) == nation) s.Mission |= 0x10;
                break;
            case FoundingFather.BartolomeDeLasCasas:
                foreach (var u in g.Units)
                    if (PoliticsContext.Owner(u) == nation && u.Type == UnitType.Colonist && u.Specialty == Job.Convert)
                        u.Specialty = Job.NotApplicable;
                foreach (var col in g.Colonies)
                {
                    if ((int)col.Owner != nation) continue;
                    for (int i = 0; i < col.Specialties.Length; i++)
                        if (col.Specialties[i] == (byte)Job.Convert) col.Specialties[i] = (byte)Job.NotApplicable;
                }
                break;
            case FoundingFather.FranciscoCoronado:
                for (int i = 0; i < g.Colonies.Count; i++) RevealAround(i, nation);
                break;
            case FoundingFather.WilliamBrewster:
                for (int i = 0; i < 3; i++)
                    if (n.Bytes02[i] is (byte)Job.IndenturedServant or (byte)Job.Criminal) n.Bytes02[i] = (byte)Job.NotApplicable;
                break;
        }
    }

    /// <summary>
    /// FUN_0002760e(colony, n): the 11×11 square around the colony becomes explored by n (visibility bit
    /// 0x10 &lt;&lt; n) and every colony in it that n had not seen gets its seen flag with value 0.
    /// </summary>
    public void RevealAround(int colony, int nation)
    {
        var col = _c.Game.Colonies[colony];
        var map = _c.Map;
        for (int dy = -5; dy <= 5; dy++)
        for (int dx = -5; dx <= 5; dx++)
        {
            int x = col.X + dx, y = col.Y + dy;
            if (!map.InBounds(x, y)) continue;
            map.Visibility[map.Index(x, y)] |= (byte)(0x10 << nation);
            int other = _c.ColonyAt(x, y);
            if (other < 0) continue;
            var oc = _c.Game.Colonies[other];
            if (oc.NationFlags[nation] == 0)
            {
                oc.NationFlags[nation] = 1;
                oc.NationValues[nation] = 0;
            }
        }
    }

    /// <summary>
    /// hunk70_start(n): the nation's rebel percentage: Σ(colony SoL × population) / Σ population over its colonies
    /// (colony SoL from FUN_0004d3ae: bells × 100 / +0xC6, +20 with Bolivar for a human, at most 100).
    /// </summary>
    public int NationSonsOfLiberty(int nation)
    {
        int sum = 0, pop = 0;
        foreach (var col in _c.Game.Colonies)
        {
            if ((int)col.Owner != nation) continue;
            sum += ColonySonsOfLiberty(col) * col.Population;
            pop += col.Population;
        }
        return pop == 0 ? 0 : (short)(sum / pop);
    }

    /// <summary>FUN_0004d3ae: colony Sons of Liberty percentage.</summary>
    public int ColonySonsOfLiberty(Colony col)
    {
        int v = col.LongC6 > 0 ? (short)((long)col.Bells * 100 / col.LongC6) : 0;
        if (_c.HasFather((int)col.Owner, FoundingFather.SimonBolivar) && _c.IsHuman((int)col.Owner)) v += 20;
        return Math.Min(v, 100);
    }

    /// <summary>
    /// Where each father acts besides <see cref="Elect"/> (address of the hunk75_start test). For the UI/pedia
    /// and for modules that need to know which query applies.
    /// </summary>
    public static readonly IReadOnlyDictionary<FoundingFather, string> Effects = new Dictionary<FoundingFather, string>
    {
        [FoundingFather.AdamSmith] = "Factory-level buildings (colony production)",
        [FoundingFather.JakobFugger] = "Boycotts lifted on election (FUN_0002f290)",
        [FoundingFather.PeterMinuit] = "Native land free (land claims)",
        [FoundingFather.PeterStuyvesant] = "Custom house buildable",
        [FoundingFather.JanDeWitt] = "Foreign colony / trade reports",
        [FoundingFather.FerdinandMagellan] = "Ships +1 move (FUN_000250e4), shorter voyages (hunk63_start)",
        [FoundingFather.FranciscoCoronado] = "Colonies revealed (FUN_0002760e)",
        [FoundingFather.HernandoDeSoto] = "Rumours always positive, wider sight",
        [FoundingFather.HenryHudson] = "Fur production +100%",
        [FoundingFather.SieurDeLaSalle] = "Free stockades at 3 colonists (FUN_0002f290)",
        [FoundingFather.HernanCortes] = "Conquered settlements yield more treasure, free transport",
        [FoundingFather.GeorgeWashington] = "Promotions after wins (combat)",
        [FoundingFather.PaulRevere] = "Colonists take up stockpiled muskets (combat)",
        [FoundingFather.FrancisDrake] = "Privateers +50% (FUN_00055cb4)",
        [FoundingFather.JohnPaulJones] = "Free frigate (FUN_0002f290)",
        [FoundingFather.ThomasJefferson] = "Liberty bells +50%",
        [FoundingFather.Pocahontas] = "Tension and alarm cleared (FUN_0002f290); tension growth halved (FUN_0005b4ae)",
        [FoundingFather.ThomasPaine] = "Liberty bells + tax rate %",
        [FoundingFather.SimonBolivar] = "SoL +20% in all colonies (FUN_0004d3ae)",
        [FoundingFather.BenjaminFranklin] = "No King's wars (FUN_000727c0); AI always offers peace",
        [FoundingFather.WilliamBrewster] = "Choice of recruits, no criminals/servants (FUN_0002f290)",
        [FoundingFather.WilliamPenn] = "Crosses +50%",
        [FoundingFather.JeanDeBrebeuf] = "Missionaries act as experts (FUN_0002f290)",
        [FoundingFather.JuanDeSepulveda] = "Subjugated natives convert",
        [FoundingFather.BartolomeDeLasCasas] = "Converts become free colonists (FUN_0002f290)",
    };
}
