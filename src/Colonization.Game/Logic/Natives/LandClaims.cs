using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Natives;

/// <summary>Native land claims, land purchase and land seizure (hunk15 FUN_0001e704/0001e914, FUN_0005bbe4, hunk84).</summary>
public static class LandClaims
{
    /// <summary>
    /// hunk15 FUN_0001e704: the settlement claiming (x, y) against <paramref name="nation"/>, or −1. A tile is claimed when
    /// it holds no colony, has not been bought (map flag 0x10), the nearest dwelling in the same land area is within the
    /// tribe's claim radius (FUN_00050c72), and the nation has met that tribe (relation bit 0x40).
    /// </summary>
    public static int ClaimingSettlement(NativeContext ctx, int nation, int x, int y)
    {
        var map = ctx.Map;
        if (!map.InBounds(x, y) || map.IsWater(x, y)) return -1;
        if (ctx.Stacks.ColonyAt(x, y) >= 0) return -1;
        if ((map.FlagsAt(x, y) & TerrainCodes.FlagWorked) != 0) return -1;
        int idx = ctx.NearestSettlement(x, y, -1, map.LandArea(x, y), out int dist);
        if (idx < 0) return -1;
        var s = ctx.State.Settlements[idx];
        if (dist > ctx.ClaimRadius(ctx.TribeOf(s))) return -1;
        if ((ctx.Relation(nation, (int)s.Owner) & 0x40) == 0) return -1;
        return idx;
    }

    /// <summary>
    /// FUN_0005bbe4(settlement, nation, pos): the price asked for a claimed tile. Grows with past sales, difficulty,
    /// tribe level, proximity, a resource and (for humans) tension; a capital asks half again; Peter Minuit pays nothing.
    /// </summary>
    public static int LandPrice(NativeContext ctx, int settlement, int nation, int x, int y)
    {
        var s = ctx.State.Settlements[settlement];
        int tribe = ctx.TribeOf(s);
        var tr = ctx.State.Tribes[tribe];
        int d = NativeContext.Distance(x - s.X, y - s.Y);
        int diff = ctx.Difficulty;
        int sales = tr.Bytes00[5];
        int level = tr.Level;
        bool human = ctx.IsHuman(nation);
        short v, mult;
        if (human)
        {
            v = (short)(sales + diff * 2 + level - d + 6);
            mult = 65;
        }
        else
        {
            v = (short)(sales + level - d - diff + 12);
            mult = 50;
        }
        if (ctx.Map.ResourceAt(x, y) != MapResource.None) v = (short)(v * 2);
        short p = (short)(Math.Max((int)v, 1) * mult);
        if (human) p = (short)(p * (NativeContext.Attitude(ctx.Tension(tribe, nation)) + 1));
        if (s.IsCapital) p = (short)(p + (p >> 1));
        if (ctx.HasFather(nation, FoundingFather.PeterMinuit)) p = 0;
        return p >> 1;
    }

    /// <summary>
    /// hunk15 FUN_0001e914 "INDIANBRIBE" accepted: pays the price, counts the sale and marks the tile as bought.
    /// Returns false (nothing changes) when the treasury cannot cover it.
    /// </summary>
    public static bool BuyLand(NativeContext ctx, int settlement, int nation, int x, int y)
    {
        int price = LandPrice(ctx, settlement, nation, x, y);
        var n = ctx.State.Nations[nation];
        if (n.Gold < price) return false;
        var tr = ctx.State.Tribes[ctx.TribeOf(ctx.State.Settlements[settlement])];
        tr.Bytes00[5]++;
        n.Gold -= price;
        ctx.Map.SetFlags(x, y, (byte)(ctx.Map.FlagsAt(x, y) | TerrainCodes.FlagWorked));
        return true;
    }

    /// <summary>
    /// hunk84 / FUN_00036f4a: a computer player buys land when it keeps at least half the price after paying (it then
    /// pays via <see cref="BuyLand"/>).
    /// </summary>
    public static bool AiShouldBuy(NativeContext ctx, int settlement, int nation, int x, int y)
    {
        int price = LandPrice(ctx, settlement, nation, x, y);
        return ctx.State.Nations[nation].Gold - price >= price >> 1;
    }

    /// <summary>
    /// hunk84 (take land): the tension raised by seizing a claimed tile: difficulty+5, doubled within 2 tiles, plus another
    /// difficulty+5 adjacent, doubled again for a resource. Applies it and returns the delta requested. As in the original the
    /// tile is not marked as bought; the caller drops the colony's pending claim (0x826DF).
    /// </summary>
    public static int TakeLand(NativeContext ctx, int settlement, int nation, int x, int y)
    {
        var s = ctx.State.Settlements[settlement];
        int d = NativeContext.Distance(x - s.X, y - s.Y);
        int diff = ctx.Difficulty;
        int delta = diff + 5;
        if (d < 3) delta *= 2;
        if (d < 2) delta += diff + 5;
        if (ctx.Map.ResourceAt(x, y) != MapResource.None) delta *= 2;
        NativeAlarm.AddTension(ctx, ctx.TribeOf(s), nation, delta);
        return delta;
    }
}
