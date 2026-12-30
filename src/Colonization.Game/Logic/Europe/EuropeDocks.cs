using Colonization.Game.Rules;
using Colonization.Game.State;
using FoundingFather = Colonization.Game.State.FoundingFather;
using UnitType = Colonization.Game.State.UnitType;

namespace Colonization.Game.Logic.Europe;

/// <summary>
/// The docks in Europe (hunk96): the three-colonist recruit pool (nation +0x02..+0x04), crosses-driven
/// immigration, recruiting, training experts (@JOB prices) and purchasing artillery and ships (@EUROPE offers).
/// </summary>
public sealed class EuropeDocks
{
    /// <summary>FUN_00071580: recruit price floor.</summary>
    public const int MinRecruitPrice = 10;
    /// <summary>FUN_00071580: cap of the recruit counter (nation +0x06).</summary>
    public const int MaxRecruitCounter = 0xB4;
    /// <summary>FUN_000726bc: cap of the doubled population count.</summary>
    public const int MaxThresholdCount = 4000;
    /// <summary>FUN_00071392: abort after this many LFSR steps.</summary>
    public const int GeneratorSteps = 100;

    /// <summary>
    /// Table 0x78362 used by FUN_000726bc, indexed by unit type: the job a unit type stands for (-1 = none). A unit
    /// waiting on the docks with an entry here counts against immigration while nation flag 0x40 is set.
    /// </summary>
    public static readonly sbyte[] DockJobByType = [19, 21, 20, 24, 23, 22, -1, 23, -1, 21, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1, -1];

    private readonly EuropeMarket _market;
    private readonly UnitStacks _stacks;
    private readonly GameRandom _random;

    public EuropeDocks(EuropeMarket market, UnitStacks stacks, GameRandom random)
    {
        _market = market;
        _stacks = stacks;
        _random = random;
    }

    private GameState State => _market.State;
    private GameRules Rules => _market.Rules;
    private int Difficulty => (int)State.Header.Difficulty;

    /// <summary>hunk84_start (0x4D110): true for expert specialties (not free colonist, servant, criminal, convert, n/a).</summary>
    public static bool IsExpert(Job job) =>
        job is not (Job.NotApplicable or Job.Colonist or Job.IndenturedServant or Job.Criminal or Job.Convert);

    /// <summary>hunk59_start: the 5-bit Galois LFSR (taps 0x14) behind the recruit generator.</summary>
    public static int Lfsr(int x) => (x & 1) != 0 ? x >> 1 : (x >> 1) ^ 0x14;

    /// <summary>
    /// FUN_00071392: generates the next colonist for the recruit pool. Unless <paramref name="expertOnly"/> the
    /// first rolls may give a criminal (1-15), a servant (1-10) or a free colonist (1-8), each with probability
    /// k/range, k = (difficulty + 3) / 2 (difficulty 1 for computer players); with Brewster criminals and servants
    /// become free colonists. Otherwise an expert is drawn from the nation's LFSR (+0x44 state, +0x45 offset),
    /// skipping experts already in the pool (100-step limit, which may return job 0, Farmer).
    /// </summary>
    public Job GenerateRecruit(int nation, bool expertOnly)
    {
        var n = State.Nations[nation];
        int counter = 0;
        if (!expertOnly)
        {
            int d = _market.IsHuman(nation) ? Difficulty : 1;
            int k = (d + 3) >> 1;
            bool brewster = n.HasFather(FoundingFather.WilliamBrewster);
            if (_random.Next(1, 15) <= k) return brewster ? Job.NotApplicable : Job.Criminal;
            if (_random.Next(1, 10) <= k) return brewster ? Job.NotApplicable : Job.IndenturedServant;
            if (_random.Next(1, 8) <= k) return Job.NotApplicable;
        }
        while (true)
        {
            bool nonExpertInPool = false;
            for (int i = 0; i < 3; i++)
                if (!IsExpert((Job)n.Bytes02[i])) nonExpertInPool = true;
            if (!nonExpertInPool) return Job.NotApplicable;

            int job;
            int c0;
            do
            {
                c0 = counter;
                n.Bytes40[4] = (byte)Lfsr(n.Bytes40[4]);
                job = (n.Bytes40[5] + n.Bytes40[4]) & 0x1F;
                counter = c0 + 1;
                if (counter > GeneratorSteps) return 0;
            } while (job > 0x18);
            job = job switch
            {
                0x12 => 0x0D,
                0x13 => 0x16,
                1 => 8,
                2 => 5,
                3 => 0,
                4 => 6,
                0x17 => 0x0D,
                _ => job,
            };
            counter = c0 + 2;
            if (counter > GeneratorSteps) return 0;
            if (n.Bytes02[0] != job && n.Bytes02[1] != job && n.Bytes02[2] != job) return (Job)job;
        }
    }

    /// <summary>
    /// FUN_00071580: recruit price. base = 20 × (recruit counter + difficulty + 7);
    /// price = base - crosses × (base - max(base / 5, 100)) / (threshold + 1), at least 10.
    /// </summary>
    public int RecruitPrice(int nation)
    {
        var n = State.Nations[nation];
        int b = (short)(20 * (n.Bytes02[4] + Difficulty + 7));
        int floor = Math.Max(b / 5, 100);
        int discount = n.Word2E * (b - floor) / (n.Word30 + 1);
        int price = (short)(b - discount);
        return price < MinRecruitPrice ? MinRecruitPrice : price;
    }

    /// <summary>
    /// FUN_0006cf48: creates a unit with specialty <paramref name="job"/> on the nation's docks (sentried).
    /// Pioneers, missionaries and scouts get their unit types; a veteran soldier becomes a dragoon with
    /// probability 1/(difficulty + 5). Returns the unit index or -1.
    /// </summary>
    public int CreateEuropeUnit(int nation, Job job)
    {
        var type = job switch
        {
            Job.Pioneer => UnitType.Pioneer,
            Job.Missionary => UnitType.Missionary,
            Job.Scout => UnitType.Scout,
            Job.Soldier => _random.Next(0, Difficulty + 4) == 0 ? UnitType.Dragoon : UnitType.Soldier,
            _ => UnitType.Colonist,
        };
        int dock = EuropeTiles.Docks + nation;
        int idx = _stacks.Create(Rules, type, nation, dock, dock);
        if (idx < 0) return -1;
        var u = State.Units[idx];
        u.Orders = UnitOrders.Sentry;
        u.Specialty = job;
        if (type == UnitType.Pioneer) u.Tools = 100;
        return idx;
    }

    /// <summary>
    /// FUN_00071580 (RECRUIT / RECRUITCHOOSE / LOSTCITY0): takes colonist <paramref name="slot"/> (0..2) from the
    /// pool. A paid recruit (<paramref name="free"/> and <paramref name="choose"/> false) costs
    /// <see cref="RecruitPrice"/> (unavailable when the treasury is short, as the dialogue disables it), resets
    /// the crosses and increments the recruit counter. <paramref name="free"/> = Fountain of Youth/Lost City
    /// pick (crosses are kept); <paramref name="choose"/> = Brewster immigration pick (free, resets crosses).
    /// The slot is refilled by <see cref="GenerateRecruit"/>. Returns the new unit or -1.
    /// </summary>
    public int Recruit(int nation, int slot, bool free = false, bool choose = false)
    {
        var n = State.Nations[nation];
        int price = free || choose ? 0 : RecruitPrice(nation);
        if (n.Gold < price) return -1;
        if (!free) n.Word2E = 0;
        int idx = CreateEuropeUnit(nation, (Job)n.Bytes02[slot]);
        if (idx < 0) return -1;
        n.Gold -= price;
        n.Bytes02[slot] = (byte)GenerateRecruit(nation, false);
        if (!free && !choose && n.Bytes02[4] < MaxRecruitCounter) n.Bytes02[4]++;
        return idx;
    }

    /// <summary>
    /// FUN_000726bc: crosses needed for the next immigrant, and the per-turn crosses adjustment
    /// (<paramref name="delta"/>: +2, or -2 per unit still waiting on the docks once flag 0x40 is set).
    /// count = colonists in colonies + units; doubled (if under 4000), +8, capped at 4000; computer players ×
    /// (8 - difficulty)/8; the English (nation 0, Brewster-like national advantage) need two thirds.
    /// </summary>
    public int CrossesThreshold(int nation, out int delta)
    {
        var n = State.Nations[nation];
        delta = 2;
        int count = 0;
        foreach (var c in State.Colonies)
            if ((int)c.Owner == nation) count += c.Population;
        int dock = EuropeTiles.Docks + nation;
        foreach (var u in State.Units)
        {
            if ((u.NationByte & 0x0F) != nation) continue;
            count++;
            if (u.X == dock && (int)u.Type < DockJobByType.Length && DockJobByType[(int)u.Type] >= 0 && (n.Flags & 0x40) != 0)
                delta = delta > 0 ? -2 : delta - 2;
        }
        if (count < MaxThresholdCount) count *= 2;
        count += 8;
        if (count > MaxThresholdCount) count = MaxThresholdCount;
        if (!_market.IsHuman(nation)) count = (short)(count * (8 - Difficulty)) >> 3;
        if (nation == 0) count = count * 2 / 3;
        return count;
    }

    /// <summary>Result of <see cref="ProcessImmigration"/>.</summary>
    public readonly record struct ImmigrationResult(bool Immigrated, int Unit, Job Job, int Threshold, int Crosses);

    /// <summary>
    /// FUN_00072e0a: the per-turn Europe step for a nation (skipped when game flag bit 0 is set). Runs the market
    /// update, recomputes the threshold (+0x30), adds the crosses delta (+0x2E, not below 0) and, once crosses
    /// exceed the threshold, an immigrant appears: without Brewster a random pool slot (Random(0, 2)) is taken and
    /// refilled (expert-only every fourth turn); with Brewster <paramref name="chooseSlot"/> picks the slot (the
    /// computer takes slot 1) through <see cref="Recruit"/>. The King's war check that follows belongs to politics.
    /// </summary>
    public ImmigrationResult ProcessImmigration(int nation, Func<int>? chooseSlot = null)
    {
        var n = State.Nations[nation];
        if ((State.Header.GameFlags & 1) != 0) return new ImmigrationResult(false, -1, 0, n.Word30, n.Word2E);
        n.Flags = (byte)(n.Flags & ~0x20);
        _market.Update(nation, setPrices: false);
        n.Word30 = (short)CrossesThreshold(nation, out int delta);
        int crosses = n.Word2E + delta;
        n.Word2E = (short)(crosses < 0 ? 0 : crosses);
        if (n.Word2E <= n.Word30) return new ImmigrationResult(false, -1, 0, n.Word30, n.Word2E);

        if (!n.HasFather(FoundingFather.WilliamBrewster))
        {
            n.Word2E = 0;
            int slot = _random.Next(0, 2);
            var job = (Job)n.Bytes02[slot];
            n.Bytes02[slot] = (byte)GenerateRecruit(nation, (State.Header.Turn & 3) == 0);
            int u = CreateEuropeUnit(nation, job);
            if (u >= 0)
            {
                _stacks.MoveToBottom(u);
                n.Flags |= 0x40;
            }
            return new ImmigrationResult(u >= 0, u, job, n.Word30, n.Word2E);
        }
        int pick = _market.IsHuman(nation) && chooseSlot != null ? chooseSlot() : 1;
        var chosen = (Job)n.Bytes02[pick];
        int unit = Recruit(nation, pick, free: false, choose: true);
        return new ImmigrationResult(unit >= 0, unit, chosen, n.Word30, n.Word2E);
    }

    /// <summary>
    /// FUN_00070e48: trains an expert for the @JOB Europe price (only jobs with a positive price). Returns the
    /// unit or -1 (also when the treasury is short - the original disables the menu entry).
    /// </summary>
    public int Train(int nation, Job job)
    {
        int price = Rules.Jobs[(int)job].EuropePrice;
        var n = State.Nations[nation];
        if (price <= 0 || n.Gold < price) return -1;
        int idx = CreateEuropeUnit(nation, job);
        if (idx >= 0) n.Gold -= price;
        return idx;
    }

    /// <summary>FUN_00071838: price of an @EUROPE offer; artillery rises by 100 for every piece bought (+0x1E).</summary>
    public int OfferPrice(int nation, int offer)
    {
        var o = Rules.EuropeOffers[offer];
        int price = o.Price;
        if (o.UnitType == (sbyte)UnitType.Artillery) price = (short)(State.Nations[nation].Words1E[0] * 100 + price);
        return price;
    }

    /// <summary>
    /// FUN_00071838 (PURCHASE / REALLYBUY): buys an artillery piece or ship. The artillery counter is incremented
    /// and the gold paid before the unit is created (both stand even if creation fails). The new unit waits on
    /// the docks with no orders, destination = the nation's entry point, and +0x04 bit 0x40.
    /// Returns the unit, or -1 if unaffordable or the unit limit was hit.
    /// </summary>
    public int Purchase(int nation, int offer)
    {
        var n = State.Nations[nation];
        var o = Rules.EuropeOffers[offer];
        int price = OfferPrice(nation, offer);
        if (n.Gold < price) return -1;
        if (o.UnitType == (sbyte)UnitType.Artillery) n.Words1E[0]++;
        n.Gold -= price;
        int dock = EuropeTiles.Docks + nation;
        int idx = _stacks.Create(Rules, (UnitType)o.UnitType, nation, dock, dock);
        if (idx < 0) return -1;
        var u = State.Units[idx];
        u.Orders = UnitOrders.None;
        u.DestX = n.EntryX;
        u.DestY = n.EntryY;
        u.Byte04 |= 0x40;
        return idx;
    }

    /// <summary>
    /// Europe part of the new-game setup FUN_0007302a: clears each nation's Europe state, sets starting gold
    /// (humans: 1000 at difficulty 0, 300 at difficulty 1, else 0), seeds the recruit LFSR (+0x44 =
    /// Random(1, 32), +0x45 = Random(0, 31)), fills the recruit pool, then randomises the market prices.
    /// </summary>
    public void InitializeNations()
    {
        int diff = Difficulty;
        for (int i = 0; i < 4; i++)
        {
            var n = State.Nations[i];
            bool human = _market.IsHuman(i);
            n.Flags = 0;
            n.Gold = human ? diff switch { 0 => 1000, 1 => 300, _ => 0 } : 0;
            n.Word2E = 0;
            n.Word30 = 0;
            n.Words1E[0] = 0;
            n.Words1E[1] = 0;
            Array.Clear(n.Bytes40, 0, 4);
            n.Bytes40[4] = (byte)_random.Next(1, 32);
            n.Bytes40[5] = (byte)_random.Next(0, 31);
            n.Bytes02[0] = (byte)((int)Job.IndenturedServant + (diff > 3 ? 1 : 0));
            n.Bytes02[1] = 0;
            n.Bytes02[2] = 0;
            n.Bytes02[1] = (byte)GenerateRecruit(i, diff < 3);
            n.Bytes02[2] = (byte)GenerateRecruit(i, true);
            if (human && diff == 0)
            {
                n.Bytes02[0] = (byte)Job.Carpenter;
                n.Bytes02[1] = (byte)Job.Farmer;
                n.Bytes02[2] = (byte)Job.Scout;
            }
            else if (human && diff == 1)
            {
                n.Bytes02[1] = (byte)Job.Farmer;
                n.Bytes02[2] = (byte)Job.Scout;
            }
            if (i == 2) n.Bytes02[0] = (byte)Job.Missionary;
            n.TaxRate = 0;
            n.Bytes02[3] = 0;
            n.Bytes02[4] = 0;
            n.Long22 = 0;
            n.Long26 = 0;
            Array.Clear(n.MarketWords);
            Array.Clear(n.TradeTotals);
        }
        _market.InitializePrices();
    }
}
