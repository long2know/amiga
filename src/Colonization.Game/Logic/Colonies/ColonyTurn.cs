using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Colonies;

/// <summary>
/// FUN_0005f834 (hunk93): the end-of-turn update of one colony — stock changes, custom house, liberty bells and Sons
/// of Liberty, Tory penalty, teaching and on-the-job training, growth and starvation, the build queue, warehouse
/// overflow and resource depletion. Messages become <see cref="ColonyEvent"/>s.
/// </summary>
public sealed class ColonyTurn
{
    private readonly ColonyContext _c;

    public ColonyTurn(ColonyContext context) => _c = context;

    /// <summary>
    /// Runs the colony turn of every colony of <paramref name="nation"/> in index order, after refreshing the
    /// specialist counts (0x80724). Colonies that starve out are removed.
    /// </summary>
    public void ProcessNation(int nation)
    {
        _c.RefreshSpecialistCounts(nation);
        for (int i = 0; i < _c.State.Colonies.Count;)
        {
            if ((int)_c.State.Colonies[i].Owner != nation || Process(i)) i++;
        }
    }

    /// <summary>FUN_0005f834(i). Returns false when the colony starved out and was removed.</summary>
    public bool Process(int index)
    {
        var c = _c.Colony(index);
        int owner = (int)c.Owner;
        bool ai = owner >= GameState.PlayerCount || !_c.IsHuman(owner);
        bool human = !ai;
        var hooks = _c.Hooks;
        var nation = owner < GameState.PlayerCount ? _c.State.Nations[owner] : null;

        hooks.BeforeColonyTurn(_c, index);
        hooks.FortFire(_c, index);
        hooks.NativeLandClaim(_c, index);
        var p = ColonyProduction.Compute(_c, c);

        // FUN_0002f9f4: the colony's bells count for the nation (Words0C[0], [1]) and drive politics.
        int bells = p.Net(18);
        if (nation != null)
        {
            nation.Words0C[0] += (short)bells;
            nation.Words0C[1] += (short)bells;
        }
        hooks.BellsProduced(_c, c.Owner, bells);

        int cap = ColonyContext.Capacity(c);
        int initialFood = c.Stock[0];
        c.Word90 = 0;
        var start = new int[16];
        var excess = new int[16];
        bool customHouse = ColonyContext.Has(c, (int)Building.CustomHouse);
        for (int g = 0; g < 16; g++)
        {
            start[g] = c.Stock[g];
            int d = ai ? p.Production[g] - p.Consumption[g] : p.Net(g);
            if (ai && g == 0) d += _c.Difficulty >> 1;
            c.Stock[g] = (short)Math.Max((short)(c.Stock[g] + d), (short)0);

            if (customHouse && !((c.Byte1B & 3) != 0 && human) && c.Stock[g] >= 100
                && (human ? Exports(c, g) : AiExports(c, g)))
            {
                int sold = (short)(c.Stock[g] - 50);
                c.Stock[g] -= (short)sold;
                d = (short)(d - sold);
                int gross = hooks.SalePrice(_c, c.Owner, g) * sold;
                int tax, net;
                if ((_c.State.Header.GameFlags & 1) == 0 && nation != null)
                {
                    tax = (short)((sbyte)nation.TaxRate * (short)gross / 100);
                    net = (short)(gross - tax);
                }
                else
                {
                    tax = 0;
                    net = (short)gross;
                }
                _c.AddGold(owner, net);
                hooks.GoodsSold(_c, c.Owner, g, sold);
                if (nation != null)
                {
                    nation.Long22 += tax;
                    nation.Long26 += net;
                }
                _c.Raise(ColonyEventKind.CustomHouseSale, index, g, sold);
            }

            // hunk30_start: overflow caused by this turn's change, clamp(stock - cap, 0, change).
            excess[g] = g == 0 ? 0 : Math.Min(Math.Max(c.Stock[g] - cap, 0), d);
            if (p.Production[g] != 0 && (d > 0 || (d == 0 && excess[g] != 0)))
                c.Word90 |= (short)(1 << g);
        }

        UpdateLiberty(index, c, bells, human);

        for (int g = 1; g < 16; g++)
        {
            int e = Math.Min(excess[g], c.Stock[g] - cap);
            excess[g] = e < 0 ? 0 : e;
        }

        Teach(index, c);
        Train(index, c);

        // Growth: 200 food become a free colonist on the colony tile.
        if (c.Stock[0] >= ColonyTables.FoodForColonist)
        {
            c.Stock[0] -= ColonyTables.FoodForColonist;
            int u = _c.Stacks.Create(_c.Rules, UnitType.Colonist, owner, c.X, c.Y);
            if (u >= 0) hooks.UnitCreated(_c, u);
            _c.Raise(ColonyEventKind.NewColonist, index, 0, u);
        }

        if (ai && p.Shortage[0] < 3) p.Shortage[0] = 0;
        if (p.Shortage[0] != 0)
        {
            hooks.Reseed(_c);
            int die = initialFood == 0 ? 1 : 0;
            if (_c.Difficulty <= 1)
            {
                if (_c.State.Header.Year < 1520) die = 0;
                else if (_c.Random.Next(0, 2 - _c.Difficulty) != 0) die = 0;
            }
            if (die == 0) _c.Raise(ColonyEventKind.Famine, index, 0);
            else if (die == c.Population) _c.Raise(ColonyEventKind.ColonyStarvedOut, index, 0);
            else _c.Raise(ColonyEventKind.ColonistStarved, index, 0);
            for (int k = 0; k < die; k++)
                ColonyJobs.RemoveColonist(c, _c.Random.Next(0, c.Population - 1));
            if (c.Population == 0)
            {
                new ColonyFounding(_c).Remove(index);
                return false;
            }
        }
        else if (p.Deficit[0] != 0 && c.Stock[0] < 4 * p.Deficit[0])
        {
            _c.Raise(ColonyEventKind.FoodWarning, index, 0, c.Stock[0]);
        }

        // Raw-material shortages that stopped a factory (input, product).
        if (p.Shortage[5] != 0 && p.Net(16) == 0) _c.Raise(ColonyEventKind.InputShortage, index, 5);
        if (p.Shortage[3] != 0 && p.Net(11) == 0) _c.Raise(ColonyEventKind.InputShortage, index, 3);
        if (p.Shortage[2] != 0 && p.Net(10) == 0) _c.Raise(ColonyEventKind.InputShortage, index, 2);
        if (p.Shortage[1] != 0 && p.Net(9) == 0) _c.Raise(ColonyEventKind.InputShortage, index, 1);
        if (p.Shortage[4] != 0 && p.Net(12) == 0) _c.Raise(ColonyEventKind.InputShortage, index, 4);
        if (p.Shortage[6] != 0 && p.Net(14) == p.Net(15)) _c.Raise(ColonyEventKind.InputShortage, index, 6);
        if (p.Shortage[14] != 0 && p.Net(15) == 0) _c.Raise(ColonyEventKind.InputShortage, index, 14);

        if (Build(index, c, p, human)) cap = ColonyContext.Capacity(c);

        if (nation != null) nation.Word2E += (short)p.Production[17];

        Overflow(index, c, excess, cap, ai, human, start);

        for (int n = p.DepletionCounter; n > 0; n--)
        {
            if (_c.Random.Next(0, _c.Difficulty + 1) == 0) continue;
            c.Bytes95[2]++;
            if (c.Bytes95[2] >= 50)
            {
                c.Bytes95[2] -= 50;
                Deplete(index);
            }
        }
        return true;
    }

    /// <summary>FUN_0004d42c: the human player's custom-house export flag.</summary>
    private static bool Exports(Colony c, int g) => (c.CustomHouseExports[g >> 3] & (1 << (g & 7))) != 0;

    /// <summary>FUN_0005f7e0: what a computer player's custom house sells.</summary>
    public static bool AiExports(Colony c, int g)
    {
        if (g is 0 or 5 or 8 or 14 or 15) return false;
        if (g == 6)
            return !ColonyContext.Has(c, (int)Building.Armory) && c.Stock[14] == 0 && c.Stock[15] == 0;
        return true;
    }

    /// <summary>Bells decay, rebel weight, Sons of Liberty flags (4 = 50%, 2 = 100%) and the Tory penalty (8).</summary>
    private void UpdateLiberty(int index, Colony c, int bells, bool human)
    {
        int before = _c.SonsOfLiberty(c);
        int add = bells;
        var h = _c.State.Header;
        if ((h.GameFlags & 1) != 0 && h.Words4AE[0] == (int)c.Owner) add = -(add >> 1);
        else if (add < c.Population) add -= before / 20;

        c.Bells -= c.Bells >> 6;
        int weight = c.LongC6 - (c.LongC6 >> 6);
        if (weight < 1) weight = 1;
        c.Bells += add;
        c.LongC6 = weight + 2 * (sbyte)c.Population;
        if (c.Bells < 0) c.Bells = 0;
        if (c.Bells > c.LongC6) c.Bells = c.LongC6;

        int sol = _c.SonsOfLiberty(c);
        if (sol >= 50 && (c.Flags & 4) == 0)
        {
            c.Flags |= 4;
            _c.Raise(ColonyEventKind.SolBonusGained, index, value: sol, extra: 4);
        }
        else if (sol >= 100 && (c.Flags & 2) == 0)
        {
            c.Flags |= 2;
            _c.Raise(ColonyEventKind.SolBonusGained, index, value: sol, extra: 2);
        }
        else if (sol < 95 && (c.Flags & 2) != 0)
        {
            c.Flags &= unchecked((byte)~2);
            _c.Raise(ColonyEventKind.SolBonusLost, index, value: sol, extra: 2);
        }
        else if (sol < 50 && (c.Flags & 4) != 0)
        {
            c.Flags &= unchecked((byte)~4);
            _c.Raise(ColonyEventKind.SolBonusLost, index, value: sol, extra: 4);
        }
        else if (sol / 10 > before / 10 || (sol + 4) / 10 < before / 10)
        {
            _c.Raise(ColonyEventKind.SolChanged, index, value: sol, extra: sol / 10 > before / 10 ? 1 : -1);
        }

        int tories = (100 - sol) * (sbyte)c.Population / 100;
        if (tories >= 10 - _c.Difficulty)
        {
            if ((c.Flags & 8) == 0) _c.Raise(ColonyEventKind.ToryPenalty, index, value: tories);
            c.Flags |= 8;
        }
        else
        {
            if ((c.Flags & 8) != 0) _c.Raise(ColonyEventKind.ToryPenaltyLifted, index, value: tories);
            c.Flags &= unchecked((byte)~8);
        }
    }

    /// <summary>Schoolhouse: up to three teachers finishing this turn each teach one random student.</summary>
    private void Teach(int index, Colony c)
    {
        var students = new List<int>();
        var lessons = new List<(int Teacher, int Specialty)>();
        for (int w = 0; w < c.Population; w++)
        {
            int t = ColonyContext.Timer(c, w) + 1;
            int occ = _c.Occupation(c, w);
            int spec = _c.Specialty(c, w);
            if (spec is (int)Job.Criminal or (int)Job.IndenturedServant or (int)Job.NotApplicable or (int)Job.Colonist)
                students.Add(w);
            if (occ == (int)Job.Teacher && lessons.Count < 3)
            {
                if (spec == (int)Job.NotApplicable) spec = (int)Job.IndenturedServant;
                int level = spec < _c.Rules.Jobs.Count ? _c.Rules.Jobs[spec].SkillLevel : 4;
                if (level < 4)
                {
                    int need = level switch { 1 => 4, 2 => 6, _ => 8 };
                    if (t >= need)
                    {
                        lessons.Add((w, spec));
                        t = 0;
                    }
                }
            }
            ColonyContext.SetTimer(c, w, t);
        }

        foreach (var (teacher, specialty) in lessons)
        {
            if (students.Count == 0)
            {
                _c.Raise(ColonyEventKind.NoStudents, index, value: teacher);
                break;
            }
            int r = _c.Random.Next(0, students.Count - 1);
            int w = students[r];
            int former = _c.Specialty(c, w);
            int learned = former switch
            {
                (int)Job.Criminal => (int)Job.IndenturedServant,
                (int)Job.IndenturedServant => (int)Job.NotApplicable,
                _ => specialty,
            };
            _c.SetSpecialty(c, w, learned);
            _c.Raise(ColonyEventKind.ColonistTaught, index, value: learned, colonist: w, extra: former);
            students.RemoveAt(r);
        }
    }

    /// <summary>On-the-job training of non-experts working fields 1..4, at most one per job and nation per turn.</summary>
    private void Train(int index, Colony c)
    {
        for (int w = 0; w < c.Population; w++)
        {
            int occ = _c.Occupation(c, w);
            int spec = _c.Specialty(c, w);
            if (spec == (int)Job.Convert || ColonyTables.IsExpert(spec)) continue;
            if (occ < 1 || occ > 4 || _c.SpecialistCounts[occ] != 0) continue;
            int range = 99;
            if (spec == (int)Job.IndenturedServant) range = 199;
            if (spec == (int)Job.Criminal) range += 200;
            if (_c.Random.Next(0, range) != 0) continue;
            _c.SpecialistCounts[occ]++;
            _c.SetSpecialty(c, w, occ);
            _c.Raise(ColonyEventKind.ColonistTrained, index, value: occ, colonist: w);
        }
    }

    /// <summary>Hammers toward the current production; completes it when hammers and tools suffice.</summary>
    /// <returns>True when the completion path ran (capacity is then re-read).</returns>
    private bool Build(int index, Colony c, ColonyProduction p, bool human)
    {
        c.Hammers = (short)Math.Max((short)(c.Hammers + p.Net(16)), (short)0);
        var build = new ColonyBuild(_c);
        int code = (sbyte)c.Production;
        if (code < 0) return true;
        var (hammers, tools) = build.Cost(code);
        if (c.Hammers < hammers) return true;
        if (ColonyBuild.Decode(code, out int item) == BuildKind.Building && ColonyContext.Has(c, item))
        {
            c.Flags |= 0x80;
            if (human) _c.Raise(ColonyEventKind.AlreadyBuilt, index, value: code);
            return false;
        }
        if (c.Stock[14] < tools)
        {
            if (human) _c.Raise(ColonyEventKind.NeedTools, index, 14, tools, extra: c.Stock[14]);
            else c.Stock[14] = (short)tools;
        }
        if (c.Stock[14] >= tools)
        {
            c.Stock[14] -= (short)tools;
            build.Complete(index);
        }
        return true;
    }

    /// <summary>Goods above the warehouse capacity: computer players sell them, the rest spoils.</summary>
    private void Overflow(int index, Colony c, int[] excess, int cap, bool ai, bool human, int[] start)
    {
        int owner = (int)c.Owner;
        var nation = owner < GameState.PlayerCount ? _c.State.Nations[owner] : null;
        int spoiled = 0, lastGoods = 0, lastLost = 0;
        for (int g = 1; g < 16; g++)
        {
            int over = c.Stock[g] - cap;
            if (over <= 0) continue;
            if (ai)
            {
                int sell = over;
                if (g == 15)
                    for (; sell >= 50; sell -= 50)
                        if (nation != null) nation.Byte49++;
                if (g == 8)
                {
                    if (nation != null) nation.Word4A += (short)sell;
                    sell = 0;
                }
                _c.Hooks.GoodsSold(_c, c.Owner, g, sell);
                int price = _c.Hooks.SalePrice(_c, c.Owner, g);
                if (nation != null)
                {
                    nation.TradeTotals[16 + g] += g;
                    int value = (short)(sell * price);
                    nation.TradeTotals[g] += value;
                    nation.Gold += value;
                }
                if (sell != 0) _c.Raise(ColonyEventKind.ExcessSold, index, g, sell);
            }
            if (over <= excess[g])
            {
                c.Stock[g] = (short)cap;
                continue;
            }
            c.Stock[g] -= (short)excess[g];
            int lost = Math.Min(over - excess[g], (int)c.Stock[g]);
            if (lost < 2) lost = 0;
            c.Stock[g] -= (short)lost;
            if (lost != 0)
            {
                spoiled++;
                lastGoods = g;
                lastLost = lost;
            }
        }
        // 0x60BC6: one notice for the turn's losses (the last goods and amount; SPOIL2/4 when several were lost).
        if (spoiled != 0) _c.Raise(ColonyEventKind.GoodsSpoiled, index, lastGoods, lastLost, extra: spoiled);

        if (!human) return;
        for (int g = 1; g < 16; g++)
            if (start[g] / 100 < c.Stock[g] / 100)
                _c.Raise(ColonyEventKind.StockThreshold, index, g, c.Stock[g], extra: cap);
    }

    /// <summary>
    /// FUN_0005f486: ore and silver deposits (resources 6 and 12) worked by miners (jobs 6, 7) are exhausted: the
    /// tile gets flag 4.
    /// </summary>
    public void Deplete(int index)
    {
        var c = _c.Colony(index);
        for (int b = 0; b < 5; b++)
        for (int a = 0; a < 5; a++)
        {
            int w = ColonyContext.TileWorker(c, a, b);
            if (w < 0) continue;
            int occ = _c.Occupation(c, w);
            if (occ != (int)Job.SilverMiner && occ != (int)Job.OreMiner) continue;
            int x = c.X + a - 2, y = c.Y + b - 2;
            if (!_c.Map.InBounds(x, y)) continue;
            int res = (int)_c.Map.ResourceAt(x, y);
            if (res != 12 && res != 6) continue;
            _c.Map.SetFlags(x, y, (byte)(_c.Map.FlagsAt(x, y) | TerrainCodes.FlagResourceGone));
            _c.Raise(ColonyEventKind.ResourceDepleted, index, value: res);
        }
    }
}
