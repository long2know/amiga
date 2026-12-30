using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Colonies;

/// <summary>Founding (FUN_00060f62) and removing (FUN_000612ae) colonies.</summary>
public sealed class ColonyFounding
{
    /// <summary>FUN_00060f62: goods the custom house exports by default (sugar..furs, ore, silver, rum..coats).</summary>
    public static ReadOnlySpan<byte> DefaultExports => [1, 2, 3, 4, 6, 7, 9, 10, 11, 12];

    private readonly ColonyContext _c;

    public ColonyFounding(ColonyContext context) => _c = context;

    /// <summary>
    /// FUN_00060f62(nation, x, y, unit): founds a colony at (x, y) and returns its index (-1 when 48 colonies exist).
    /// The colony starts with a carpenter's shop and town hall; the founding unit (if it stands on the tile and can
    /// work) joins as a farmer, otherwise a free colonist farmer is created. The name is left to the caller
    /// (the original asks for it before calling).
    /// </summary>
    public int Found(int nation, int x, int y, int unit = -1, string? name = null)
    {
        var s = _c.State;
        if (s.Colonies.Count >= GameState.MaxColonies)
        {
            if (_c.IsHuman(nation)) _c.Raise(ColonyEventKind.TooManyColonies, -1);
            return -1;
        }
        if (nation >= 0 && nation < GameState.PlayerCount) s.Reports.ColoniesPerNation[nation]++;
        _c.Map.SetFlags(x, y, (byte)(_c.Map.FlagsAt(x, y) | TerrainCodes.FlagSettlement));

        var c = new Colony
        {
            Owner = (Nation)nation,
            X = (byte)x,
            Y = (byte)y,
            Byte1B = 0, Flags = 0, Byte1D = 0, Population = 0,
            Hammers = 0, Word98 = 0, Word90 = 0, Byte8C = 0, Byte8D = 0xFF, Byte8E = 0, Byte8F = 0,
            Bells = 0, LongC6 = 100,
        };
        if (name != null) c.Name = name;
        foreach (int g in DefaultExports) c.CustomHouseExports[g >> 3] |= (byte)(1 << (g & 7));
        c.SetBuilding(Building.CarpentersShop, true);
        c.SetBuilding(Building.TownHall1, true);
        for (int i = 0; i < 20; i++) c.TileWorkers[i] = 0xFF;
        s.Colonies.Add(c);
        s.Header.ColonyCount = (short)s.Colonies.Count;
        int index = s.Colonies.Count - 1;

        int k = unit >= 0 ? _c.TileUnits(c).IndexOf(unit) : -1;
        if (k >= 0) new ColonyJobs(_c).SetJob(c, c.Population + k, (int)Job.Farmer);
        else
        {
            c.Population = 1;
            c.Occupations[0] = (byte)Job.Farmer;
            c.Specialties[0] = (byte)Job.NotApplicable;
        }

        _c.Hooks.NativeLandClaim(_c, index);
        for (int n = 0; n < 4; n++)
        {
            c.NationFlags[n] = 1;
            c.NationValues[n] = 0;
        }
        if (TileQueries.TouchesWater(_c.Map, x, y, out int wx, out int wy) && _c.Map.Area(wx, wy) == 1)
            c.Flags |= 0x40;
        c.Production = (byte)((c.Flags & 0x40) != 0 ? (int)Building.Docks : (int)Building.Warehouse);
        for (int n = 0; n < GameState.PlayerCount; n++)
            if (_c.HasFather(n, (int)FoundingFather.FranciscoCoronado)) _c.Hooks.RevealColony(_c, n, index);
        _c.Raise(ColonyEventKind.ColonyFounded, index);
        return index;
    }

    /// <summary>
    /// FUN_000612ae(i): deletes colony <paramref name="index"/>: clears the tile's settlement flag, drops it from
    /// trade routes (carriers bound for later stops are renumbered) and renumbers unit homes.
    /// </summary>
    public void Remove(int index)
    {
        var s = _c.State;
        var c = s.Colonies[index];
        int owner = (int)c.Owner;
        if (owner >= 0 && owner < GameState.PlayerCount && s.Reports.ColoniesPerNation[owner] > 0)
            s.Reports.ColoniesPerNation[owner]--;
        _c.Map.SetFlags(c.X, c.Y, (byte)(_c.Map.FlagsAt(c.X, c.Y) & ~TerrainCodes.FlagSettlement));
        s.Colonies.RemoveAt(index);
        s.Header.ColonyCount = (short)s.Colonies.Count;

        int routes = Math.Min((int)s.Header.TradeRouteCount, s.TradeRoutes.Length);
        for (int r = 0; r < routes; r++)
        {
            var route = s.TradeRoutes[r];
            for (int stop = route.StopsUsed - 1; stop >= 0; stop--)
            {
                int col = route.Stops[stop].Colony;
                if (col == 999) continue;
                if (col == index)
                {
                    // FUN_00028d94: carriers on this route heading for a later stop move one stop back.
                    foreach (var u in s.Units)
                    {
                        if ((u.NationByte & 0x0F) != s.Header.CurrentPlayer) continue;
                        if ((byte)_c.Rules.Units[(int)u.Type].Holds == 0) continue;
                        int spec = (byte)u.Specialty;
                        int target = (sbyte)spec >> 4;
                        if ((spec & 0x0F) != r || target < stop) continue;
                        u.Specialty = (Job)((spec & 0x0F) | (Math.Max(target - 1, 0) << 4));
                    }
                    for (int j = stop; j < route.StopsUsed - 1; j++)
                    {
                        var from = route.Stops[j + 1];
                        route.Stops[j].Colony = from.Colony;
                        Array.Copy(from.Data, route.Stops[j].Data, from.Data.Length);
                    }
                    route.StopsUsed--;
                }
                else if (col > index) route.Stops[stop].Colony = (short)(col - 1);
            }
        }

        foreach (var u in s.Units)
        {
            if ((u.NationByte & 0x0F) >= 4) continue;
            sbyte home = (sbyte)u.Home;
            if (home == index) u.Home = 0xFF;
            else if (home > index) u.Home = (byte)(home - 1);
        }
    }
}
