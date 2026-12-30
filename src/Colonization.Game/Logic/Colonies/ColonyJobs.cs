using Colonization.Game.State;

namespace Colonization.Game.Logic.Colonies;

/// <summary>
/// Colonist jobs (hunk81): moving colonists between buildings, tiles and the colony square, joining units to the
/// colony and turning colonists back into units. Colonist index w &lt; pop is a colony resident; w ≥ pop is the
/// (w - pop)-th unit on the colony tile that can work (<see cref="ColonyContext.TileUnits"/>).
/// </summary>
public sealed class ColonyJobs
{
    private readonly ColonyContext _c;

    public ColonyJobs(ColonyContext context) => _c = context;

    /// <summary>FUN_0004df1c: goods a unit job carries: pioneer tools, soldier muskets, scout horses, dragoon both.</summary>
    public static int[] Equipment(int job) => job switch
    {
        20 => [14],
        21 => [15],
        22 => [8],
        23 => [15, 8],
        _ => [],
    };

    /// <summary>
    /// FUN_0004e14e: 0 = resident keeps working inside (job &lt; 19), 2 = resident leaves as a unit, 1 = unit changes
    /// type, 3 = unit joins the colony.
    /// </summary>
    public static int Mode(Colony c, int w, int job) =>
        w < c.Population ? (job < 19 ? 0 : 2) : (job >= 19 ? 1 : 3);

    /// <summary>
    /// FUN_0004e1b6(w, job): gives colonist <paramref name="w"/> a new job and returns its new colonist index (-1 on
    /// failure). The old job's equipment goes back to the warehouse; the new job's equipment (tools in multiples of
    /// 20 up to 100, 50 muskets, 50 horses) is taken from it, never below zero.
    /// </summary>
    public int SetJob(Colony c, int w, int job)
    {
        int oldJob = _c.Occupation(c, w);
        int oldUnit = _c.TileUnit(c, w);
        foreach (int g in Equipment(oldJob))
        {
            int amount = g switch
            {
                0 => 0,
                14 => oldUnit >= 0 ? _c.State.Units[oldUnit].Tools : 0,
                _ => 50,
            };
            c.Stock[g] = (short)(c.Stock[g] + amount);
        }

        var needs = new int[16];
        needs[14] = Math.Min(c.Stock[14] / 20 * 20, 100);
        needs[15] = 50;
        needs[8] = 50;

        if (oldJob != job) ColonyContext.SetTimer(c, w, 0);

        int result = -1;
        switch (Mode(c, w, job))
        {
            case 0:
                c.Occupations[w] = (byte)job;
                result = w;
                break;
            case 2:
            {
                int u = _c.Stacks.Create(_c.Rules, (UnitType)ColonyTables.JobBuilding[job], (int)c.Owner, c.X, c.Y);
                if (u < 0) break;
                _c.Hooks.UnitCreated(_c, u);
                EndMoves(u);
                var unit = _c.State.Units[u];
                unit.Specialty = (Job)_c.Specialty(c, w);
                if (job == (int)Job.Pioneer) unit.Tools = (byte)needs[14];
                RemoveColonist(c, w);
                result = c.Population;
                break;
            }
            case 1:
            {
                int u = _c.TileUnit(c, w);
                if (u < 0) break;
                var unit = _c.State.Units[u];
                unit.Type = (UnitType)ColonyTables.JobBuilding[job];
                unit.Orders = UnitOrders.None;
                if (job == (int)Job.Pioneer) unit.Tools = (byte)needs[14];
                EndMoves(u);
                result = w;
                break;
            }
            case 3:
            {
                // (When the colony is full the original returns the tools figure left in d4; -1 here.)
                if (c.Population >= Colony.MaxColonists) break;
                int u = _c.TileUnit(c, w);
                if (u < 0) break;
                c.LongC6 += ColonyTables.RebelWeightPerColonist;
                int slot = c.Population++;
                SetJob(c, slot, job);
                _c.SetSpecialty(c, slot, (int)_c.State.Units[u].Specialty);
                _c.Stacks.Delete(u);
                result = slot;
                // 0x783AE (a UI "suppress" flag) is always 0 headless.
                if (c.Population >= 3 && _c.HasFather(c, FoundingFather.SieurDeLaSalle))
                    c.SetBuilding(Building.Stockade, true);
                break;
            }
        }

        foreach (int g in Equipment(job))
            c.Stock[g] = (short)Math.Max(c.Stock[g] - needs[g], 0);
        return result;
    }

    /// <summary>
    /// FUN_0004de8c(w): removes resident <paramref name="w"/>, shifting the later residents down and renumbering the
    /// tile workers; LongC6 drops by 100.
    /// </summary>
    public static void RemoveColonist(Colony c, int w)
    {
        for (int i = w; i < c.Population - 1; i++)
        {
            c.Occupations[i] = c.Occupations[i + 1];
            c.Specialties[i] = c.Specialties[i + 1];
            ColonyContext.SetTimer(c, i, ColonyContext.Timer(c, i + 1));
        }
        for (int i = 0; i < 20; i++)
        {
            sbyte t = (sbyte)c.TileWorkers[i];
            if (t == w) c.TileWorkers[i] = 0xFF;
            else if (t > w) c.TileWorkers[i]--;
        }
        c.Population--;
        c.LongC6 -= ColonyTables.RebelWeightPerColonist;
    }

    /// <summary>
    /// Puts colonist <paramref name="w"/> on the 5×5 cell (a, b) as <paramref name="job"/> (0..8), releasing any cell it
    /// worked before. Returns false for the colony square, an invalid cell or an occupied one. (The original does
    /// this inline in the colony screen; this is the bookkeeping part of it.)
    /// </summary>
    public bool AssignTile(Colony c, int w, int a, int b, int job)
    {
        int slot = ColonyContext.TileSlot(a, b);
        if (slot < 0 || job < 0 || job > 8 || w < 0 || w >= c.Population) return false;
        int current = (sbyte)c.TileWorkers[slot];
        if (current >= 0 && current != w) return false;
        ReleaseTile(c, w);
        c.TileWorkers[slot] = (byte)w;
        SetJob(c, w, job);
        return true;
    }

    /// <summary>Moves resident <paramref name="w"/> into a building job (9..18), releasing its cell.</summary>
    public bool AssignBuilding(Colony c, int w, int job)
    {
        if (job < 9 || job > 18 || w < 0 || w >= c.Population) return false;
        ReleaseTile(c, w);
        SetJob(c, w, job);
        return true;
    }

    /// <summary>Clears every tile-worker slot held by colonist <paramref name="w"/>.</summary>
    public static void ReleaseTile(Colony c, int w)
    {
        for (int i = 0; i < 20; i++)
            if ((sbyte)c.TileWorkers[i] == w) c.TileWorkers[i] = 0xFF;
    }

    /// <summary>
    /// Takes resident <paramref name="w"/> out of the colony as a free colonist unit (FUN_0004e1b6 with job 19).
    /// Returns the unit index, or -1.
    /// </summary>
    public int LeaveColony(Colony c, int w, Job asJob = Job.Colonist)
    {
        if ((int)asJob < 19 || (int)asJob > 24) return -1;
        ReleaseTile(c, w);
        int index = SetJob(c, w, (int)asJob);
        return index < 0 ? -1 : _c.TileUnit(c, index);
    }

    /// <summary>Lets unit <paramref name="unit"/> standing on the colony tile join the colony with <paramref name="job"/>.</summary>
    public int JoinColony(Colony c, int unit, int job)
    {
        int k = _c.TileUnits(c).IndexOf(unit);
        if (k < 0 || job < 0 || job >= 19) return -1;
        return SetJob(c, c.Population + k, job);
    }

    /// <summary>FUN_000250e4 over FUN_00023fca: marks all of the unit's moves as used (+3 for ships with Magellan).</summary>
    private void EndMoves(int u)
    {
        var unit = _c.State.Units[u];
        int m = (byte)_c.Rules.Units[(int)unit.Type].MovesThirds;
        if (_c.HasFather((int)unit.Owner, (int)FoundingFather.FerdinandMagellan) && (int)unit.Type is >= 13 and <= 18)
            m += 3;
        unit.Byte05 = (byte)m;
    }
}
