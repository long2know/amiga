using Colonization.Game.Logic.Colonies;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.ColonyView;

/// <summary>
/// The data FUN_000689b4 ("Select a Profession for …") gathers before listing the jobs: the colonist's equipment
/// returned to the warehouse while the popup is open, the equipment each job takes, the estimates (computed by
/// really moving the colonist through every job, as the original does) and the paging state.
/// </summary>
public sealed class ColonyJobMenu
{
    public const int ChoiceClear = 0x61, ChoiceMore = 0x62;

    private readonly ColonyActions _actions;
    private readonly bool _stockade;
    private bool _closed;

    /// <summary>Colonist index (0x826BC); it changes while the estimates move the colonist.</summary>
    public int Worker { get; private set; }
    public int Occupation { get; }
    public int Specialty { get; }
    /// <summary>Parameter 1 (or a unit when the colony has 32 colonists): only the unit jobs 0x13..0x18.</summary>
    public bool UnitsOnly { get; }
    /// <summary>$c8: the colony is full, so no estimates are made.</summary>
    public bool Full { get; }
    /// <summary>hunk84_start(specialty): "(CLEAR SPECIALTY)" is offered.</summary>
    public bool ClearAvailable { get; }
    public int First { get; }
    public int End { get; }
    /// <summary>$c6 / FUN_0004e79a: the colonist works cell (A, B).</summary>
    public bool OnTile { get; }
    public int A { get; }
    public int B { get; }
    /// <summary>$cc: a Continental soldier or dragoon, restored after the change.</summary>
    public bool Veteran { get; }
    /// <summary>$118: equipment returned to the warehouse while the popup is open.</summary>
    public int[] AddStock { get; } = new int[16];
    /// <summary>$138: equipment each unit job takes (tools 20..100 by the warehouse, 50 horses, 50 muskets).</summary>
    public int[] Amount { get; } = new int[16];
    /// <summary>$ae: yield of the current cell for each tile job.</summary>
    public int[] Current { get; } = new int[9];
    /// <summary>$e6: estimated production for jobs 0..0x12.</summary>
    public int[] Value { get; } = new int[0x13];
    /// <summary>$7c: goods of each estimate.</summary>
    public int[] Goods { get; } = new int[0x13];
    /// <summary>$dc: jobs listed (FUN_00050684 ≠ 0, or the current one).</summary>
    public int Count { get; }
    public int Pages => Count > 16 ? 2 : 1;
    public int PerPage => Pages == 2 ? 16 : 25;
    public int Page { get; set; }
    /// <summary>$d8: specialty seen by the previous listing (0 at first); checks the units-only current job item.</summary>
    public int LastSpecialty { get; set; }

    internal ColonyJobMenu(ColonyActions actions, int w, bool unitsOnly)
    {
        _actions = actions;
        var ctx = actions.Context;
        var c = actions.Colony;
        Worker = w;
        if (w >= c.Population && c.Population >= Colony.MaxColonists)
        {
            Full = true;
            unitsOnly = true;
        }
        UnitsOnly = unitsOnly;
        Specialty = ctx.Specialty(c, w);
        ClearAvailable = ColonyTables.IsExpert(Specialty);
        (First, End) = unitsOnly ? (0x13, 0x19) : (0, 0x19);
        Occupation = ctx.Occupation(c, w);
        foreach (int g in ColonyJobs.Equipment(Occupation))
        {
            if (g == 14)
            {
                int u = ctx.TileUnit(c, w);
                if (u >= 0) AddStock[14] += actions.Unit(u).Tools;
            }
            else if (g != 0) AddStock[g] += 50;
        }
        for (int g = 0; g < 16; g++) c.Stock[g] = (short)(c.Stock[g] + AddStock[g]);
        Amount[14] = Math.Clamp(c.Stock[14] / 20 * 20, 20, 100);
        Amount[8] = 50;
        Amount[15] = 50;
        for (int j = First; j < End; j++)
            if (Available(j) != JobAvailability.Hidden || j == Occupation) Count++;
        if (w >= c.Population && Occupation is 0x15 or 0x17)
        {
            int u = ctx.TileUnit(c, w);
            if (u >= 0 && actions.Unit(u).Type is UnitType.ContinentalArmy or UnitType.ContinentalCavalry) Veteran = true;
        }

        // 0x783AE: Sieur de La Salle's free stockade is not granted while colonists move for the estimates.
        _stockade = c.HasBuilding(Building.Stockade);
        if (!Full)
        {
            if (FindTile(c, Worker) is (int a, int b))
            {
                OnTile = true;
                A = a;
                B = b;
                for (int j = 0; j <= 8; j++)
                {
                    Worker = actions.Jobs.SetJob(c, Worker, j);
                    Current[j] = ColonyProduction.TileYield(ctx, c, a, b, out _, false);
                }
            }
            for (int j = 0; j < 0x13; j++)
            {
                ColonyJobs.ReleaseTile(c, Worker);
                Worker = actions.Jobs.SetJob(c, Worker, j);
                Goods[j] = j < 8 ? j : 0;
                if (j < 9)
                {
                    Value[j] = actions.BestTile(Worker, j) == 0 ? actions.BestYield : 0;
                    continue;
                }
                int v = ColonyProduction.IndoorYield(ctx, c, Worker, out int goods);
                Goods[j] = goods;
                if (j == 0x11)
                {
                    int owner = actions.Owner;
                    if (ctx.HasFather(owner, (int)FoundingFather.ThomasJefferson)) v += v >> 1;
                    if (ctx.HasFather(owner, (int)FoundingFather.ThomasPaine) && owner < GameState.PlayerCount)
                        v += (short)((sbyte)actions.State.Nations[owner].TaxRate * v) / 100;
                    if (c.HasBuilding(Building.Newspaper)) v *= 2;
                    else if (c.HasBuilding(Building.PrintingPress)) v += v >> 1;
                }
                Value[j] = v;
            }
            if (OnTile) actions.SetTileWorker(A, B, (sbyte)Worker);
        }
        if (Occupation == 0x14)
        {
            // Pioneers leave with the tools FUN_0004e1b6 hands out again; the carried tools stay returned.
            c.Stock[14] -= (short)AddStock[14];
            AddStock[14] = 0;
        }
        Worker = actions.Jobs.SetJob(c, Worker, Occupation);
        c.SetBuilding(Building.Stockade, _stockade);
        actions.Refresh();
    }

    /// <summary>FUN_0004e79a: the cell (the last in a-major scan order) recording colonist <paramref name="w"/>.</summary>
    public static (int A, int B)? FindTile(Colony c, int w)
    {
        (int, int)? found = null;
        for (int b = 0; b < 5; b++)
            for (int a = 0; a < 5; a++)
                if (ColonyContext.TileWorker(c, a, b) == (sbyte)w) found = (a, b);
        return found;
    }

    /// <summary>FUN_00050684 as listed: the current job always shows (-2).</summary>
    public JobAvailability Available(int job) =>
        job == Occupation ? JobAvailability.Available : _actions.Availability(Worker, job, new int[16]);

    /// <summary>The jobs listed on <see cref="Page"/> (after the jobs of the earlier pages).</summary>
    public List<int> PageJobs()
    {
        var list = new List<int>();
        int skip = Page * PerPage;
        for (int j = First; j < End && list.Count < PerPage; j++)
        {
            if (Available(j) == JobAvailability.Hidden && j != Occupation) continue;
            if (skip > 0)
            {
                skip--;
                continue;
            }
            list.Add(j);
        }
        return list;
    }

    /// <summary>0x692C4 / 0x6928E: takes the returned equipment out of the warehouse again.</summary>
    public void Close()
    {
        if (_closed) return;
        _closed = true;
        var c = _actions.Colony;
        for (int g = 0; g < 16; g++) c.Stock[g] = (short)(c.Stock[g] - AddStock[g]);
        _actions.Refresh();
    }
}
