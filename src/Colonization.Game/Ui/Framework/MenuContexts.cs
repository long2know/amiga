namespace Colonization.Game.Ui.Framework;

/// <summary>Facts about the active unit that select the Orders menu items (gathered by FUN_0001df04).</summary>
/// <param name="Terrain">Terrain byte of the unit's tile (FUN_0002513a).</param>
/// <param name="UnitType">Unit type byte (+2 of the 0x1c-byte unit record); 0x0d..0x12 are ships.</param>
/// <param name="CanBuildColony">FUN_0001dec4 first result: the unit may found or join a colony.</param>
/// <param name="CanImproveTerrain">FUN_0001dec4 second result: the unit can clear, plow and build roads.</param>
/// <param name="ColonyAtTile">FUN_0004dbe0 finds a colony at the tile.</param>
/// <param name="BuildColonyBlocked">Unit byte +0x17 is 0x1b: Build Colony is shown but disabled.</param>
/// <param name="HasCargoHold">The unit type's hold size (DAT_0007a7a9 + type·0xe) is not 0.</param>
/// <param name="CanLoadUnload">FUN_0002114c ≥ 0 (a colony/port to load from or unload to).</param>
/// <param name="CarriesCargo">Cargo count (+0xc) is not 0.</param>
public sealed record UnitMenuFacts(
    int Terrain,
    int UnitType,
    bool CanBuildColony,
    bool CanImproveTerrain,
    bool ColonyAtTile,
    bool BuildColonyBlocked,
    bool HasCargoHold,
    bool CanLoadUnload,
    bool CarriesCargo)
{
    public bool IsShip => UnitType is >= 0x0d and <= 0x12;
}

/// <summary>
/// Per-screen menu states of the original. Each starts from the full strip (FUN_00019d3e re-enables,
/// FUN_00019cda relinks) and then disables (FUN_00019e16) or unlinks (FUN_00019ea4) items.
/// </summary>
public static class MenuContexts
{
    public const int ActivateUnit = 0x300, Wait = 0x301, Fortify = 0x302, Fish = 0x303, Sentry = 0x304;
    public const int BuildColony = 0x310, JoinColony = 0x311, ClearForest = 0x312, PlowFields = 0x313, BuildRoad = 0x314;
    public const int LoadCargo = 0x315, UnloadCargo = 0x316, Pillage = 0x317;
    public const int GoToPort = 0x320, GoToPlace = 0x321, BeginTradeRoute = 0x322, ReturnToEurope = 0x323;
    public const int NoOrders = 0x330, DumpCargo = 0x331, Disband = 0x332;

    /// <summary>All items available (screens other than the map, before any context is applied).</summary>
    public static void Reset(MenuBar bar)
    {
        bar.ResetDisabled();
        bar.ResetHidden();
    }

    /// <summary>FUN_0001dcbe: "View Pieces" mode (DAT_0007a46c = 1) — no unit orders.</summary>
    public static void ViewMode(MenuBar bar)
    {
        Reset(bar);
        foreach (int id in (int[])[Wait, NoOrders, Fortify, Sentry, BuildColony]) bar.SetDisabled(id);
        // 0xff and 0x100 are also unlinked there; no strip item carries those ids.
        foreach (int id in (int[])[DumpCargo, Fish, BuildColony, JoinColony, ClearForest, PlowFields, BuildRoad,
                     LoadCargo, UnloadCargo, Pillage, ReturnToEurope, GoToPort, GoToPlace, BeginTradeRoute, 0xff, 0x100])
            bar.SetHidden(id);
    }

    /// <summary>FUN_0001df04: Orders menu for the active unit in "Move Pieces" mode.</summary>
    public static void UnitOrders(MenuBar bar, UnitMenuFacts u)
    {
        Reset(bar);
        bar.SetHidden(Pillage);
        if (!u.CanBuildColony)
        {
            bar.SetHidden(BuildColony);
            bar.SetHidden(JoinColony);
        }
        else if (!u.ColonyAtTile)
        {
            bar.SetHidden(JoinColony);
            if (u.BuildColonyBlocked) bar.SetDisabled(BuildColony);
        }
        else bar.SetHidden(BuildColony);

        if (!u.CanImproveTerrain)
        {
            bar.SetDisabled(ClearForest);
            bar.SetDisabled(PlowFields);
            bar.SetDisabled(BuildRoad);
        }
        // Forest terrain (0x08..0x17) can be cleared, the rest plowed; 0x1b/0x1c neither.
        bool forest = u.Terrain is >= 0x08 and <= 0x17;
        bar.SetHidden(forest ? PlowFields : ClearForest);
        if (u.Terrain is 0x1b or 0x1c)
        {
            bar.SetHidden(PlowFields);
            bar.SetHidden(ClearForest);
        }

        if (!u.IsShip)
        {
            bar.SetHidden(ReturnToEurope);
            bar.SetHidden(GoToPort);
            bar.SetHidden(Fish);
        }
        else
        {
            if (u.Terrain != 0x1a) bar.SetDisabled(ReturnToEurope);
            bar.SetHidden(GoToPlace);
            bar.SetHidden(Fortify);
        }

        if (!u.HasCargoHold)
        {
            bar.SetHidden(LoadCargo);
            bar.SetHidden(UnloadCargo);
            bar.SetHidden(BeginTradeRoute);
            bar.SetHidden(DumpCargo);
        }
        else
        {
            if (!u.CanLoadUnload)
            {
                bar.SetDisabled(LoadCargo);
                bar.SetDisabled(UnloadCargo);
            }
            if (!u.CarriesCargo) bar.SetDisabled(DumpCargo);
        }
    }
}
