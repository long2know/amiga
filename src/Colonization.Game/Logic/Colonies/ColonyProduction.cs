using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Colonies;

/// <summary>
/// A colony's production for one turn (FUN_0004f0a8): per-goods production (0x825BE), consumption (0x82608),
/// deficit = consumption not covered by production (0x82630) and shortage = consumption not covered by production
/// plus stock (0x82658). Also the tile (FUN_0004ea36) and building (FUN_0004ee5a) yield formulas.
/// </summary>
public sealed class ColonyProduction
{
    private readonly ColonyContext _c;
    private readonly Colony _colony;

    public int[] Production { get; } = new int[ColonyTables.GoodsSlots];
    public int[] Consumption { get; } = new int[ColonyTables.GoodsSlots];
    public int[] Deficit { get; } = new int[ColonyTables.GoodsSlots];
    public int[] Shortage { get; } = new int[ColonyTables.GoodsSlots];

    /// <summary>0x825FF: food from the colony tile itself.</summary>
    public int CenterFood { get; private set; }
    /// <summary>0x82601: secondary goods from the colony tile (-1 none).</summary>
    public int CenterGoods { get; private set; } = -1;
    /// <summary>0x82602: amount of <see cref="CenterGoods"/>.</summary>
    public int CenterAmount { get; private set; }
    /// <summary>0x82603: food landed by fishermen.</summary>
    public int FishFood { get; private set; }
    /// <summary>0x82604: resource-depletion pressure accumulated by miners on ore/silver resources.</summary>
    public int DepletionCounter { get; private set; }

    private ColonyProduction(ColonyContext context, Colony colony)
    {
        _c = context;
        _colony = colony;
    }

    /// <summary>FUN_0004f0a8: computes the totals for the colony.</summary>
    public static ColonyProduction Compute(ColonyContext context, Colony colony)
    {
        var p = new ColonyProduction(context, colony);
        p.Run();
        return p;
    }

    /// <summary>FUN_0004dc6e: net change = production - consumption - shortage of its raw material.</summary>
    public int Net(int goods)
    {
        int v = Production[goods] - Consumption[goods];
        int input = ColonyTables.InputOf(goods);
        if (input >= 0) v -= Shortage[input];
        return v;
    }

    public int Net(Goods goods) => Net((int)goods);

    private void Run()
    {
        var c = _colony;
        var map = _c.Map;
        int diff = _c.Difficulty;
        DepletionCounter = 0;
        FishFood = 0;

        // Colony tile: food by terrain class.
        int type = map.EffectiveType(c.X, c.Y);
        int food;
        if (type == 0x18) food = 0;
        else if (type is 1 or 0x11 or 9) food = 1;
        else if (type is 0x1B or 0x1C || (type >= 8 && type < 0x18)) food = 2;
        else food = 3;
        if (diff == 0) food += 2;
        if (diff == 1) food += 1;
        if ((map.FlagsAt(c.X, c.Y) & TerrainCodes.FlagPlowed) != 0) food++;
        int res = (int)map.ResourceAt(c.X, c.Y);
        int raw = map.Raw(c.X, c.Y);
        int river = (raw & TerrainCodes.River) != 0 ? ((raw & TerrainCodes.Major) != 0 ? 2 : 1) : 0;
        if (res is 1 or 9 or 2) food += 2;
        if ((c.Flags & 4) != 0) food++;
        if ((c.Flags & 2) != 0) food++;
        CenterFood = (byte)food;

        // Colony tile: the best of goods 1..7 (lumber excluded).
        int best = -1, bestValue = 0;
        var yields = _c.Rules.Terrain[type].Yields;
        for (int g = 1; g < 8; g++)
        {
            if (g == 5) continue;
            int v = (byte)yields[g];
            int bonus = ResourceBonus(res, g);
            v = bonus < 0 ? v * 2 : v + bonus;
            if (v > bestValue)
            {
                best = g;
                bestValue = v;
            }
        }
        if (best >= 0)
        {
            if (diff == 0) bestValue++;
            bestValue += river;
            if ((c.Flags & 4) != 0) bestValue++;
            if ((c.Flags & 2) != 0) bestValue++;
        }
        CenterGoods = best;
        CenterAmount = (sbyte)bestValue;

        Array.Clear(Production);
        Production[0] += CenterFood;
        if (best >= 0) Production[best] += CenterAmount;

        // Worked tiles (fish counted as food).
        for (int b = 0; b < 5; b++)
        for (int a = 0; a < 5; a++)
        {
            int amount = TileYield(a, b, out int goods, true);
            if (goods < 0) continue;
            int w = ColonyContext.TileWorker(c, a, b);
            if (w >= 0 && w < 32 && c.Occupations[w] == (int)Job.Fisherman) FishFood += amount;
            Production[goods] += amount;
        }

        // Buildings.
        for (int w = 0; w < c.Population; w++)
        {
            int amount = IndoorYield(w, out int goods);
            if (goods >= 0) Production[goods] += amount;
        }

        // Crosses: 1, +1 church, +1 cathedral.
        Production[17]++;
        if (ColonyContext.Has(c, (int)Building.Church)) Production[17]++;
        if (ColonyContext.Has(c, (int)Building.Cathedral)) Production[17]++;

        // Liberty bells.
        int owner = (int)c.Owner;
        Production[18]++;
        if (_c.HasFather(owner, (int)FoundingFather.ThomasJefferson)) Production[18] += (ushort)Production[18] >> 1;
        if (_c.HasFather(owner, (int)FoundingFather.ThomasPaine))
            Production[18] += (ushort)((ushort)(sbyte)_c.State.Nations[owner].TaxRate * (ushort)Production[18]) / 100;
        if (_c.HasFather(owner, (int)FoundingFather.SimonBolivar) && !_c.IsHuman(owner))
            Production[18] += ((sbyte)c.Population + 3) / 5;
        if (ColonyContext.Has(c, (int)Building.Newspaper)) Production[18] *= 2;
        else if (ColonyContext.Has(c, (int)Building.PrintingPress)) Production[18] += (ushort)Production[18] >> 1;

        // Horses breed from the food surplus, limited by the herd size and the warehouse.
        int horses = c.Stock[8];
        int maxBreed = 0;
        if (horses >= 2)
        {
            int per = ColonyContext.Has(c, (int)Building.Stable) ? 25 : 50;
            maxBreed = (horses + per - 1) / per * 2;
        }
        int foodNeed = (sbyte)c.Population * 2;
        int breed = Math.Min(maxBreed, (Math.Max(Production[0] - foodNeed, 0) + 1) >> 1);
        int room = Math.Max(ColonyContext.Capacity(c) - horses, 0);
        int gain = Math.Min(breed, room);
        Production[8] += maxBreed;

        Consume(0, foodNeed + gain);
        Shortage[8] = maxBreed - gain;
        Consume(5, Production[16]);
        Convert(6, 14);
        Convert(2, 10);
        Convert(3, 11);
        Convert(4, 12);
        Convert(1, 9);
        Consume(14, Production[15]);
    }

    /// <summary>FUN_0004dd12 / FUN_0004dcbe.</summary>
    private void Consume(int goods, int need)
    {
        int avail = Production[goods];
        if (goods == 14 && Shortage[6] != 0) avail -= Shortage[6];
        int stock = _colony.Stock[goods];
        Consumption[goods] = need;
        Deficit[goods] = need > avail ? need - avail : 0;
        Shortage[goods] = need > avail + stock ? need - avail - stock : 0;
    }

    /// <summary>
    /// FUN_0004dd54: the factory level (third building of the chain) makes 3 goods from 2 raw; a shortage of raw
    /// material is scaled back to finished goods.
    /// </summary>
    private void Convert(int rawGoods, int made)
    {
        int p = Production[made];
        int need = p;
        if (_c.LevelCount(_colony, ColonyTables.BaseBuilding(made)) > 2) need = 2 * p / 3;
        Consume(rawGoods, need);
        int s = Shortage[rawGoods];
        if (s == 0 || need == p) return;
        Shortage[rawGoods] = s == need ? p : 3 * s / 2;
    }

    /// <summary>
    /// FUN_0004e972: resource bonus for goods. Negative means "double the base" (cotton/tobacco/sugar specials).
    /// </summary>
    public static int ResourceBonus(int resource, int goods)
    {
        int bonus = 0;
        if (resource == 9 && goods == 0) bonus = 2;
        if (resource == 1 && goods == 0) bonus += 2;
        if (resource == 2 && goods == 0) bonus += 2;
        if (resource == 9 && goods == 4) bonus += 2;
        if (resource == 8 && goods == 4) bonus += 3;
        if (resource == 3 && goods == 3) bonus = -1;
        if (resource == 4 && goods == 2) bonus = -1;
        if (resource == 5 && goods == 1) bonus = -1;
        if (resource == 10 && goods == 5) bonus += 2;
        if (resource == 6 && goods == 6) bonus += 3;
        if (resource == 13 && goods == 6) bonus += 2;
        if (resource == 6 && goods == 7) bonus += 1;
        if (resource == 12 && goods == 7) bonus += 2;
        if (resource == 7 && goods == 8) bonus += 3;
        return bonus;
    }

    /// <summary>
    /// FUN_0004ea36(a, b, &amp;goods, foodForFish): yield of the colonist working 5×5 cell (a, b); goods is -1 when
    /// nobody works it. With <paramref name="fishAsFood"/> fish (8) is reported as food (0).
    /// </summary>
    public int TileYield(int a, int b, out int goods, bool fishAsFood)
    {
        int depletion = DepletionCounter;
        int r = TileYield(_c, _colony, a, b, out goods, fishAsFood, ref depletion);
        DepletionCounter = depletion;
        return r;
    }

    /// <inheritdoc cref="TileYield(int, int, out int, bool)"/>
    public static int TileYield(ColonyContext ctx, Colony c, int a, int b, out int goods, bool fishAsFood)
    {
        int depletion = 0;
        return TileYield(ctx, c, a, b, out goods, fishAsFood, ref depletion);
    }

    private static int TileYield(ColonyContext ctx, Colony c, int a, int b, out int goods, bool fishAsFood,
        ref int depletion)
    {
        goods = -1;
        int worker = ColonyContext.TileWorker(c, a, b);
        if (worker < 0) return 0;
        int g = ctx.Occupation(c, worker);
        int spec = ctx.Specialty(c, worker);
        goods = g;
        if (g < 0 || g > 8) return 0;

        var map = ctx.Map;
        int x = c.X + a - 2, y = c.Y + b - 2;
        int raw = map.Raw(x, y);
        int type = map.EffectiveType(x, y);
        int res = (int)map.ResourceAt(x, y);
        int tileFlags = map.FlagsAt(x, y);
        int v = (byte)ctx.Rules.Terrain[type].Yields[g];
        bool noBonus = false;

        if (v != 0)
        {
            if (g >= 8)
            {
                // FUN_0004e890: open-ocean neighbours make the fishing poorer.
                int n = 0;
                for (int d = 0; d < 8; d++)
                {
                    int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
                    if (!map.InBounds(nx, ny)) continue;
                    int t = map.Raw(nx, ny) & TerrainCodes.TypeMask;
                    if (t >= 0x19 && t <= 0x1A) n++;
                }
                if (n >= 8) v -= 2;
                else if (n >= 6) v -= 1;
                else v += 1;
            }
            if (g == 4)
            {
                if ((tileFlags & 0x0A) != 0) v++;
                if ((raw & TerrainCodes.River) != 0)
                {
                    v++;
                    if ((raw & TerrainCodes.Major) != 0) v++;
                }
            }
            v = Math.Max(v, 0);
        }

        bool expert = spec == g;
        bool convert = spec == (int)Job.Convert;
        bool food = g is 0 or 8;
        int mod = ctx.ProductionModifier(c);
        if (v != 0 && mod > 0) v += mod;
        if (expert && v != 0)
        {
            if (food)
            {
                v += 2;
                if (mod > 0) v += mod;
            }
            else v *= 2;
        }

        int bonus = ResourceBonus(res, g);
        if (res == 7 && v <= 0) bonus = 0;
        if (bonus < 0) v *= 2;
        else
        {
            if (expert) bonus *= 2;
            v += bonus;
        }

        if (res == 6)
        {
            if (g == 6) depletion += 1;
            if (g == 7) depletion += 2;
        }
        if (res == 12 && g == 7) depletion += 1;

        if (g == 7 && res == -1)
        {
            if ((tileFlags & TerrainCodes.FlagResourceGone) == 0)
            {
                noBonus = true;
                if (v != 0) v = (tileFlags & 0x0A) != 0 || expert ? 1 : 0;
            }
        }

        if (g == 5) v *= 2;

        if (v > 0 && !noBonus)
        {
            int u = (expert && !food) || g == 5 ? 2 : 1;
            int add = g == 0 ? u : 0;
            if ((tileFlags & 0x0A) != 0 && g > 3) add += u;
            if ((tileFlags & TerrainCodes.FlagPlowed) != 0 && g <= 3) add += u;
            if ((raw & TerrainCodes.River) != 0)
            {
                add += u;
                if ((raw & TerrainCodes.Major) != 0 && add == u) add += u;
            }
            v += add;
        }

        if (g >= 8 && !ColonyContext.Has(c, (int)Building.Docks)) v = 0;
        if (g == 4 && ctx.HasFather(c, FoundingFather.HenryHudson)) v *= 2;
        if (convert && v > 0 && (g <= 4 || g >= 8)) v++;

        int result = Math.Max(v, 0);
        if (fishAsFood && g >= 8) goods = 0;
        if (result != 0 && mod < 0) result = Math.Max(result + mod, 0);
        return (short)result;
    }

    /// <summary>
    /// FUN_0004ee5a(w, &amp;goods): production of colonist <paramref name="w"/> inside a building. Base 3 (servant 2,
    /// criminal/convert 1) plus the SoL/Tory modifier; the second level adds the base again, the third +50%;
    /// experts double. Carpenters and preachers use 6 for experts and double with lumber mill/cathedral.
    /// </summary>
    public int IndoorYield(int w, out int goods) => IndoorYield(_c, _colony, w, out goods);

    /// <inheritdoc cref="IndoorYield(int, out int)"/>
    public static int IndoorYield(ColonyContext ctx, Colony c, int w, out int goods)
    {
        int occ = ctx.Occupation(c, w);
        int spec = ctx.Specialty(c, w);
        bool expert = spec == occ;
        int mod = ctx.ProductionModifier(c);
        int building = ColonyTables.BaseBuilding(occ);
        int baseRate = spec switch { 25 => 2, 26 or 27 => 1, _ => 3 };
        goods = -1;
        int r = 0;
        switch (occ)
        {
            case 9: case 10: case 11: case 12: case 14: case 15:
            {
                goods = occ;
                r = baseRate + mod;
                int lvl = ctx.LevelCount(c, building);
                if (lvl > 1) r += baseRate;
                if (lvl > 2) r += r >> 1;
                if (expert) r *= 2;
                break;
            }
            case 13:
                goods = 16;
                r = (expert ? 6 : baseRate) + mod;
                if (ColonyContext.Has(c, (int)Building.LumberMill)) r *= 2;
                break;
            case 16:
                goods = 17;
                r = (expert ? 6 : baseRate) + mod;
                if (ColonyContext.Has(c, (int)Building.Cathedral)) r *= 2;
                if (ctx.HasFather(c, FoundingFather.WilliamPenn)) r += r >> 1;
                break;
            case 17:
                goods = 18;
                r = baseRate + mod;
                if (expert) r *= 2;
                break;
        }
        return Math.Max(r, 0);
    }
}
