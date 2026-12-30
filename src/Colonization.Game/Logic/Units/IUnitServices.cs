namespace Colonization.Game.Logic.Units;

/// <summary>
/// The services the unit logic calls in other subsystems (natives, colonies, combat, politics, Europe, the user
/// interface). Each member names the original routine it stands for; the unit code only decides when to call it.
/// </summary>
public interface IUnitServices
{
    /// <summary>Tick counter (long at 0x79E20) used by FUN_00040402 to reseed the RNG before a partial move.</summary>
    long Ticks { get; }

    /// <summary>FUN_0001d098 / FUN_0001d01a: a plain message box (CANNOTATTACK, NODOCKS, EUROPENOTLEAVE, USEDUPTOOLS...).</summary>
    void Message(string key, int unit);

    /// <summary>FUN_0001d106(key, n): a choice box; returns the original's answer number (1-based).</summary>
    int Choose(string key, int unit);

    /// <summary>
    /// 0x4A3EC..0x4A432: the LOOTFOREIGN spy report when a computer player's treasure reaches its colony: %STRING0 =
    /// the nation's adjective (FUN_0003da50), %STRING1 = its home port (0x80574[n]), %NUMBER0 = the amount.
    /// </summary>
    void TreasureFleet(int nation, int unit, int amount) => Message("LOOTFOREIGN", unit);

    /// <summary>FUN_0005abde(unit, x, y): a European unit enters a native settlement. True ends the move.</summary>
    bool EnterVillage(int unit, int x, int y);

    /// <summary>FUN_00039dc2(unit, colony): a unit moves into a foreign European colony. True ends the move.</summary>
    bool EnterForeignColony(int unit, int colony);

    /// <summary>
    /// hunk47_start 0x2E13E..0x2E536: the diplomacy part of an attack (tribe contact/WHACKINDIANS, treaties,
    /// CANCELPEACE/DECLAREWAR/HAVETREATY/SNEAK). False abandons the move.
    /// </summary>
    bool ConfirmAttack(int unit, int x, int y, int defender);

    /// <summary>FUN_00052b26(unit, x, y, ..., visible, 1): combat resolution of an attack on (x, y).</summary>
    void Attack(int unit, int x, int y, bool visible);

    /// <summary>FUN_00050cec(tribe, nation): the tribe's attitude value compared against 0x4B by the move code.</summary>
    int TribeAttitude(int tribe, int nation);

    /// <summary>hunk85_start(tribe): meeting a tribe whose land a unit enters.</summary>
    void MeetTribe(int tribe);

    /// <summary>hunk45_start(unit, x, y): the unit enters a Lost City Rumour.</summary>
    void ExploreRumour(int unit, int x, int y);

    /// <summary>FUN_00064962(unit, x, y): the unit ended next to a foreign unit/settlement (nation in 0x810C0).</summary>
    void MeetForeign(int unit, int x, int y, int nation);

    /// <summary>FUN_000528de(nation, unit): a treasure train arrived in a colony.</summary>
    void TreasureArrived(int nation, int unit);

    /// <summary>FUN_0006c44a(colony): opens the colony screen after a ship docks.</summary>
    void OpenColony(int colony);

    /// <summary>FUN_00022c52..FUN_00022de2: the "ship/wagon train arrives in colony" notice for the viewing nation.</summary>
    void ArrivedInColony(int unit, int colony);

    /// <summary>hunk66_start(id): a tutorial hint.</summary>
    void Hint(int id);

    /// <summary>FUN_00060ecc(colony, nation): a nation sees a colony.</summary>
    void ColonySeen(int colony, int nation);

    /// <summary>FUN_0003f4fe(6): the human first sights the Pacific Ocean.</summary>
    void PacificSighted();

    /// <summary>FUN_0001d360: LANDHO, the human's first sighting of land.</summary>
    void LandHo();

    /// <summary>FUN_00038470 (+ FUN_00036464 when <paramref name="announce"/>): the active ship sails for Europe.</summary>
    void SailToEurope(int unit, bool announce);

    /// <summary>FUN_000268b8: move animation from (fx, fy) to (x, y).</summary>
    void AnimateMove(int unit, int fromX, int fromY, int x, int y);

    /// <summary>hunk26_start(x, y, w, h, 1): redraws a map window.</summary>
    void Redraw(int x, int y, int w, int h);

    /// <summary>FUN_000361ea + hunk26_start: scrolls the map so the newly activated unit is visible.</summary>
    void ShowUnit(int unit);

    /// <summary>
    /// FUN_0004d25c + follow-up, called when a forest is cleared or a road finished while colonies exist (0x7A47A):
    /// clearing (FUN_00037058) sends lumber to the nearest colony within 4 tiles (FUN_0004d4c6(0x24)); a road
    /// (FUN_0003743e) adds 10 to the nearest colony's +0x98 when it belongs to the unit's owner.
    /// </summary>
    void PioneerColonyBonus(int unit, int x, int y, bool road);

    /// <summary>
    /// FUN_0005b730 and the tension block after it: a forest cleared or road built on land claimed by a tribe
    /// (FUN_00036f4a purchase check, FUN_0005b4ae tension +difficulty+5 (clearing) or +3 (road)).
    /// </summary>
    void WorkOnNativeLand(int unit, int x, int y, bool road);

    /// <summary>
    /// FUN_0001e704 / FUN_0001e914 native land block: before a human pioneer starts clearing forest or building a
    /// road on land a tribe claims, the tribe demands payment (INDIANFOREST / INDIANROAD, INDIANBRIBE). True when
    /// the player backs off (answer 1: the order is not given and the unit's moves end).
    /// </summary>
    bool NativeLandClaimRefused(int unit, int x, int y, bool road) => false;

    /// <summary>
    /// FUN_0001e5ac 0x1E5AC..0x1E730: a land unit fortifying next to a nation it has a treaty with (HAVETREATY);
    /// false when the player cancels the order.
    /// </summary>
    bool ConfirmFortifyNearTreaty(int unit) => true;

    /// <summary>
    /// FUN_000376a2(unit): orders 7, found a colony (or join one) with the active unit. False when no colony was
    /// founded (the default when no colony service is wired); the order is then cleared.
    /// </summary>
    bool FoundColony(int unit) => false;

    /// <summary>
    /// FUN_00037c18(unit, 0): trade-route service (Logic/Europe TradeRouteRunner.Execute). True when the unit must
    /// now move towards its next stop (the original then calls the go-to step FUN_00037958).
    /// </summary>
    bool RunTradeRoute(int unit) => true;
}
