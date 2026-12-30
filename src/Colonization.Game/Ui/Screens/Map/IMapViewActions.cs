using Colonization.Game.Engine;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.Map;

/// <summary>
/// Menu item codes of the main-screen strip (hunk21_start builds it from Menu{LANG}.txt; FUN_0001fd9e
/// dispatches them). The values are the original item codes.
/// </summary>
public enum MapCommand
{
    GameOptions = 0x01, ColonyReportOptions = 0x02, SoundOptions = 0x03, PickMusic = 0x04,
    SaveGame = 0x1a, LoadGame = 0x1b, DeclareIndependence = 0x1c, Retire = 0x1e, ExitToDos = 0x1f,

    MovePieces = 0x20, ViewPieces = 0x21, EuropeanStatus = 0x22, FindColony = 0x23,
    ZoomIn = 0x24, ZoomOut = 0x25, Zoom0 = 0x26, Zoom1 = 0x27, Zoom2 = 0x28, Zoom3 = 0x29,
    ShowHiddenTerrain = 0x2a, CenterView = 0x2b,

    TerrainInformation = 0x40, ReligiousAdviser = 0x41, ContinentalCongress = 0x42, LaborAdviser = 0x43,
    EconomicAdviser = 0x44, ColonyAdviser = 0x45, NavalAdviser = 0x46, ForeignAffairs = 0x47,
    IndianAdviser = 0x48, ColonizationScore = 0x49,

    EditTradeRoute = 0x50, CreateTradeRoute = 0x51, DeleteTradeRoute = 0x52,

    // The strip has six Colonizopedia items (hunk14 ids 0x70..0x75); Menu{LANG}.txt lists eight labels.
    PediaCargo = 0x70, PediaUnits = 0x71, PediaTerrain = 0x72, PediaSkills = 0x73, PediaBuildings = 0x74,
    PediaFathers = 0x75,

    Activate = 0x300, Wait = 0x301, Fortify = 0x302, FortifyAlt = 0x303, Sentry = 0x304,
    BuildColony = 0x310, JoinColony = 0x311, ClearForest = 0x312, PlowFields = 0x313, BuildRoad = 0x314,
    LoadCargo = 0x315, UnloadCargo = 0x316, Pillage = 0x317,
    GoToPort = 0x320, GoToPlace = 0x321, TradeRoute = 0x322, ReturnToEurope = 0x323,
    NoOrders = 0x330, DumpOverboard = 0x331, DisbandUnit = 0x332,
}

/// <summary>Menu item state chosen by FUN_0001df04.</summary>
public enum CommandState { Enabled, Disabled, Hidden }

/// <summary>Outcome of a unit move request.</summary>
public enum MoveResult
{
    /// <summary>The unit did not move (blocked, no movement points, off map…).</summary>
    Refused,
    /// <summary>The unit moved; it may have movement points left.</summary>
    Moved,
    /// <summary>The move was turned into something else (attack, entering a colony or village, boarding…).</summary>
    Interacted,
}

/// <summary>
/// The game logic the main screen calls. The map scene owns view state (centre, zoom, cursor, view/move
/// mode, blinking, selection); everything that changes the game or opens another screen goes through
/// this interface, which the logic and screen owners implement (see <see cref="BasicMapViewActions"/>
/// for the built-in behaviour and the list of items still to be wired).
/// </summary>
public interface IMapViewActions
{
    /// <summary>FUN_00036be0: moves <paramref name="unit"/> one tile in direction (dx, dy).</summary>
    MoveResult MoveUnit(int unit, int dx, int dy);

    /// <summary>Sets a go-to destination (orders 3, +9/+0xA), as a map drag/click does in FUN_00020582.</summary>
    void GoTo(int unit, int x, int y);

    /// <summary>FUN_00025034: next unit of <paramref name="player"/> that still needs orders, or -1.</summary>
    int NextUnit(int player, int current);

    /// <summary>FUN_000250e4: the unit is done for this turn (Space / "No Orders").</summary>
    void FinishUnit(int unit);

    /// <summary>Ends <paramref name="player"/>'s turn (end-of-turn prompt confirmed).</summary>
    void EndTurn(int player);

    /// <summary>Menu state of the command for the active <paramref name="unit"/> (-1 = none): FUN_0001df04 hides
    /// (FUN_00019ea4) or disables (FUN_00019e16) the Orders items that do not apply.</summary>
    CommandState GetCommandState(MapCommand command, int unit);

    /// <summary>Runs a command the logic owns (orders, reports, trade routes, game menu …). Returns a scene to show
    /// on top of the map, or null when the command completed in place.</summary>
    Scene? Execute(MapCommand command, int unit);

    /// <summary>FUN_0006c44a: colony screen for colony index <paramref name="colony"/>, or null if unavailable.</summary>
    Scene? OpenColony(int colony);

    /// <summary>Raised by the logic for messages during a turn (popup section of Game{LANG}.txt).</summary>
    event Action<MapMessage>? Message;

    /// <summary>"Go to Port" with Europe picked (FUN_0002893a choice 999): the unit sails for the high seas.</summary>
    void GoToEurope(int unit) { }
}

/// <summary>
/// Map actions driven by a running game (<c>GameSession</c>): the logic owns the active unit, the view mode
/// (0x7A46C) and the end-of-turn state; the map screen mirrors them instead of choosing units itself.
/// </summary>
public interface IMapViewSession
{
    /// <summary>The logic's active unit (−1 = none).</summary>
    int ActiveUnit { get; }

    /// <summary>View mode (Word46C): no unit is moved, the cursor roams.</summary>
    bool ViewMode { get; }

    /// <summary>The end-of-turn wait ("End of Turn" blinks).</summary>
    bool EndOfTurn { get; }

    /// <summary>Move Pieces / View Pieces.</summary>
    void SetViewMode(bool view);

    /// <summary>A unit was clicked: it becomes the active unit.</summary>
    void SelectUnit(int unit);
}

/// <summary>A popup to show over the map: <see cref="Section"/> of Game{LANG}.txt with its variables set by
/// <see cref="Prepare"/>, an optional sound event and a tile to centre on first. <see cref="Answered"/> receives
/// the 1-based choice for sections with choices (the original's FUN_0001d106 return value). A section with an
/// input field is shown as a text input when <see cref="Entered"/> is set (prefilled with <see cref="DefaultText"/>).
/// </summary>
public sealed record MapMessage(string Section, Action<Colonization.Game.Ui.Framework.PopupVariables>? Prepare = null,
    int Sound = 0, int X = -1, int Y = -1, int DefaultChoice = 0, Action<int>? Answered = null,
    string? DefaultText = null, Action<string>? Entered = null);
