using Colonization.Game.Logic;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Rules;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.ColonyView;

/// <summary>Constant tables of the colony screen (hunk95 data, 0x78284..0x7831f); the game-side lot tables are in
/// <see cref="ColonyLots"/>.</summary>
public static class ColonyScreenTables
{
    /// <summary>0x7828e: lot width per size class.</summary>
    public static ReadOnlySpan<byte> ClassWidth => [23, 44, 53, 73, 75];
    /// <summary>0x78293: lot height per size class.</summary>
    public static ReadOnlySpan<byte> ClassHeight => [27, 22, 37, 18, 48];
    /// <summary>0x78298 / 0x7829d: offset of the worker row inside a building.</summary>
    public static ReadOnlySpan<sbyte> WorkerDx => [3, 20, 25, 5, 0];
    public static ReadOnlySpan<sbyte> WorkerDy => [12, 8, 22, 5, 0];
    /// <summary>0x782a2: width of the worker row.</summary>
    public static ReadOnlySpan<byte> WorkerWidth => [17, 21, 25, 65, 0];
    /// <summary>0x782a7 / 0x782ac / 0x782b1: offset and width of the production icon row.</summary>
    public static ReadOnlySpan<sbyte> ProductionDx => [-5, 0, 0, 0, 0];
    public static ReadOnlySpan<sbyte> ProductionDy => [-3, 1, 1, 1, 1];
    public static ReadOnlySpan<byte> ProductionWidth => [20, 22, 30, 20, 20];
    /// <summary>0x782b6: 1-based Building.ss frame of an empty lot per size class (0 = nothing).</summary>
    public static ReadOnlySpan<byte> EmptyLotFrame => [45, 44, 43, 0, 46];

    /// <summary>0x782bc: lot positions (x, y − 8); the screen y is y + 8.</summary>
    public static ReadOnlySpan<byte> LotPositions =>
    [
        56, 5, 145, 7, 173, 10, 8, 33, 37, 37, 67, 46, 96, 45, 6, 6, 128, 45, 10, 68, 15, 94, 87, 3, 66, 79, 123, 98,
        123, 47,
    ];

    public static int LotX(int lot) => LotPositions[lot * 2];
    public static int LotY(int lot) => LotPositions[lot * 2 + 1] + 8;

    public static Engine.Rect LotRect(int lot)
    {
        int k = ColonyLots.LotClass(lot);
        return new Engine.Rect(LotX(lot), LotY(lot), ClassWidth[k], ClassHeight[k]);
    }

    /// <summary>
    /// FUN_0004e08a: Icons.ss frame of colonist <paramref name="w"/>: jobs below 20 use the specialty figure
    /// (hunk31_start), units their job figure in expert dress (+0x52) or plain (+0x36); continental soldiers and
    /// dragoons on the colony tile use their unit icon.
    /// </summary>
    public static int ColonistFrame(ColonyContext ctx, Colony c, int w)
    {
        int occ = ctx.Occupation(c, w), spec = ctx.Specialty(c, w);
        if (occ < 0x14) return SpecialtyFrame(spec);
        bool expert = occ == spec || (spec == 0x15 && occ == 0x17);
        int frame = occ + (expert ? 0x52 : 0x36);
        if (occ is 0x15 or 0x17)
        {
            int u = ctx.TileUnit(c, w);
            if (u >= 0 && ctx.State.Units[u].Type is UnitType.ContinentalArmy or UnitType.ContinentalCavalry)
                frame = ctx.Rules.Units[(int)ctx.State.Units[u].Type].Icon;
        }
        return frame;
    }

    /// <summary>hunk31_start: Icons.ss frame of a working colonist with specialty <paramref name="spec"/>.</summary>
    public static int SpecialtyFrame(int spec) => spec switch
    {
        0x13 or 0x1C => 0x65,
        0x14 => 0x3B,
        0x15 => 0x3C,
        0x16 => 0x3D,
        0x18 => 0x3E,
        0x19 => 0x6B,
        0x1A => 0x6C,
        0x1B => 0x43,
        _ => 0x52 + spec,
    };
}
