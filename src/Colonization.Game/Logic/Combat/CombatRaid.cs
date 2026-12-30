using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Natives;
using Colonization.Game.State;

namespace Colonization.Game.Logic.Combat;

public sealed partial class CombatEngine
{
    /// <summary>
    /// FUN_00051d84(attN, colony, home, bounce, attType): braves that lost a fight next to (or in) a colony raid it
    /// anyway. The colony's stockade level can repel the raid (unless the attack bounced); otherwise one of stores,
    /// a building, a ship in port or the treasury is hit (RAIDSTORES / RAIDBURN / RAIDSHIP / RAIDGOLD, or
    /// RAIDNOTHING), foreign owners get the RAIDWREAK spy report, the tribe's tension towards the owner drops and the
    /// home dwelling's alarm towards it is cleared.
    /// </summary>
    private void Raid(int attN, int colony, int home, bool bounce, int attType)
    {
        _ = attType; // pushed by the caller but never read (original)
        int tribeIndex = attN - 4;
        var tribe = St.Tribes[tribeIndex];                                     // FUN_00050be0
        var c = St.Colonies[colony];                                           // FUN_0004d13e
        int owner = (int)c.Owner;
        bool human = IsHuman(owner);
        var cc = _s.Colonies;
        string s0 = Plural(attN), s1 = c.Name;                                 // FUN_0003d9ee, FUN_0001a50c

        int guard = ColonyContextLevel(c, (int)Building.Stockade) * 3 + 1;     // FUN_0004d4d4
        Natives.Randomize();                                                   // FUN_00040402
        int roll = Rnd.Next(0, 12) - 1;                                        // FUN_00040406
        if (human) roll += Diff - 2;
        int kind = 0, goods = 0, building = 0, ship = -1, gold = 0;
        if (roll >= guard || bounce)
        {
            kind = Rnd.Next(1, 4);
            // 0x51e5a: early in the game on the easy levels harbour and buildings are spared.
            if (H.Turn < 40 * (2 - Diff) && Diff <= 1 && kind is 2 or 3) kind = 0;
            if (kind == 2)
            {
                if (Rnd.Next(0, 8) > (human ? Diff : 1) + 2) kind = 1;
                if (ColonyContext.Has(c, (int)Building.Fort)) kind = 1;        // FUN_0004d4c6
            }
            if (kind == 4 && ColonyContext.Has(c, (int)Building.Stockade)) kind = 1;
            if (kind == 3 && ColonyContext.Has(c, (int)Building.Fortress)) kind = 0;
            if (kind == 1 && ColonyContext.Has(c, (int)Building.Stockade) && Rnd.Next(0, 8) > Diff) kind = 0;

            switch (kind)
            {
                case 1: // 0x51f68: a store of at least 10 (braves without horses favour a big horse stock)
                {
                    int tries = 0;
                    do
                    {
                        tries++;
                        goods = Rnd.Next(0, 15);
                        if (tribe.Bytes00[8] == 0 && tries == 1 && c.Stock[goods] > 52 && Rnd.Next(0, 1) == 0)
                            goods = (int)Goods.Horses;
                        if (goods == 15) Rnd.Next(0, 200);                     // result unused (original)
                    } while (tries < 100 && c.Stock[goods] < 10);
                    if (tries >= 100) kind = 0;
                    break;
                }
                case 2: // 0x51ff0: a building that is not a stockade line, town hall, carpenter or basic house
                {
                    int tries = 0;
                    var buildKind = ColonyBuild.Decode((sbyte)c.Production, out int target);   // FUN_00050536
                    bool ok;
                    do
                    {
                        ok = true;
                        tries++;
                        building = Rnd.Next(0, 41);
                        if (building == (int)Building.CarpentersShop) ok = false;
                        int root = ColonyLots.Root(Rules, building);                    // FUN_0004e5ec
                        if (root == (int)Building.TownHall1) ok = false;
                        if (buildKind == BuildKind.Building && root == ColonyLots.Root(Rules, target)) ok = false;
                        if (building is (int)Building.BlacksmithsHouse or (int)Building.WeaversHouse
                            or (int)Building.TobacconistsHouse or (int)Building.RumDistillersHouse
                            or (int)Building.Stockade or (int)Building.Fort or (int)Building.Fortress
                            or (int)Building.FurTradersHouse) ok = false;
                    } while (tries < 100 && (!ColonyContext.Has(c, building) || !ok));
                    if (tries >= 100 || !ok)
                    {
                        kind = 0;
                        break;
                    }
                    // 0x520d2: the highest level of the chain the colony owns.
                    for (bool climbed = true; climbed;)
                    {
                        climbed = false;
                        int next = Rules.Buildings[building].Next;
                        if (next >= 0 && ColonyContext.Has(c, next))
                        {
                            building = next;
                            climbed = true;
                        }
                    }
                    break;
                }
                case 3: // 0x52106: a ship in port
                {
                    int top = Shared.Top(c.X, c.Y);                            // FUN_00023908
                    if (!Stacks.StackHasShip(top))                                  // FUN_00024db8
                    {
                        kind = 0;
                        break;
                    }
                    ship = top;
                    while (!IsShip(U(ship).Type)) ship = Shared.Next(ship);    // FUN_000238ec
                    break;
                }
                case 4: // 0x5215a: the treasury, in proportion to the colony's share of the population
                {
                    var n = St.Nations[owner];
                    long cap = n.Gold * c.Population / (St.Reports.PerNation806AC[2][owner] + 1) + 10;
                    gold = Rnd.Next(50, (int)Math.Min(cap, 0x7FFF));
                    if (gold > n.Gold || gold < 50) kind = 0;
                    break;
                }
            }
        }
        else kind = 0;
        string s3 = Adj(owner);                                                // FUN_0003da50
        if (!human && kind != 0) Show(Info("RAIDWREAK", owner).S(0, s0).S(1, s1).S(3, s3));
        if (human)                                                             // 0x5224e
        {
            if (kind == 0) Cue(CombatCueKind.NextMood, 2, owner);              // FUN_000394ea(2)
            else Cue(CombatCueKind.Track, 0x32, owner);                        // FUN_000394b6(0x32)
        }

        _result.Raid = (RaidKind)kind;
        _result.Colony = colony;
        int delta = 0;
        switch (kind)
        {
            case 1: // 0x52290
            {
                if (c.Stock[goods] == 0) break;
                int half = c.Stock[goods] >> 1;
                int amount = Math.Max(1, Math.Min(Rnd.Next(Math.Min(half, 10), half), c.Stock[goods]));
                c.Stock[goods] -= (short)amount;
                if (human) Cue(CombatCueKind.Effect, 0x4F, owner);            // 0x52326
                if (human) Show(Info("RAIDSTORES", owner).S(0, s0).S(1, s1).S(2, GoodsName(goods)).S(3, s3));
                if (goods == (int)Goods.Horses)
                {
                    tribe.Bytes00[8]++;
                    tribe.Words0A[0] += 25;
                }
                if (goods == (int)Goods.Muskets)
                {
                    tribe.Bytes00[7]++;
                    if (amount >= 50) tribe.Bytes00[7]++;
                }
                _result.RaidGoods = goods;
                _result.RaidAmount = amount;
                delta = -4;
                break;
            }
            case 2: // 0x523a0
            {
                string name = Rules.Buildings[building].Name;
                if (building == (int)Building.Warehouse)
                {
                    if (--c.Bytes95[0] == 0) c.SetBuilding(Building.Warehouse, false);   // FUN_0004e186
                    else name = Rules.Buildings[(int)Building.WarehouseExpansion].Name;
                }
                else if (building == (int)Building.Capitol)
                {
                    if (--c.Bytes95[1] == 0) c.SetBuilding(Building.Capitol, false);
                    name = Rules.Buildings[(int)Building.CapitolExpansion].Name;
                }
                else
                {
                    if (Rules.Buildings[building].Previous < 0)
                    {
                        int job = ColonyLots.JobOf(building);                  // FUN_0004e620
                        if (job >= 0)
                            for (int w = 0; w < c.Population; w++)
                                if (cc.Occupation(c, w) == job) _jobs.SetJob(c, w, 13);   // FUN_0004df74, FUN_0004e1b6
                    }
                    c.SetBuilding((Building)building, false);
                }
                if (human) Cue(CombatCueKind.Effect, 0x53, owner);            // 0x5248a
                if (human) Show(Info("RAIDBURN", owner).S(0, s0).S(1, s1).S(2, name).S(3, s3));
                _result.RaidBuilding = building;
                delta = -12;
                break;
            }
            case 3: // 0x524d0
            {
                if (human)
                {
                    Cue(CombatCueKind.Effect, 0x4B, owner);                    // 0x52524
                    Cue(CombatCueKind.Effect, 0x4D, owner);
                }
                if (human) Show(Info("RAIDSHIP", owner).S(0, s0).S(1, s1).S(2, NameOf((int)U(ship).Type)).S(3, s3));
                LoseUnit(ship, -1, true);                                      // FUN_0005104a(ship, -1, 1)
                delta = -16;
                break;
            }
            case 4: // 0x52586
            {
                RaidGold = gold;                                               // 0x7A432
                St.Nations[owner].Gold -= gold;
                if (human) Cue(CombatCueKind.Effect, 0x4E, owner);            // 0x525c6
                if (human) Show(Info("RAIDGOLD", owner).S(0, s0).S(1, s1).S(3, s3).N(0, gold));
                _result.RaidAmount = gold;
                delta = -8;
                break;
            }
            default: // 0x52608
                if (human) Cue(CombatCueKind.Effect, 0x5B, owner);            // 0x5262a
                if (human) Show(Info("RAIDNOTHING", owner).S(0, s0).S(1, s1).S(3, s3));
                break;
        }
        if (delta != 0 && (Natives.Relation(attN, owner) & 2) == 0)          // hunk74_start
            NativeAlarm.AddTension(Natives, tribeIndex, owner, delta);         // FUN_0005b4ae
        if (home >= 0 && home < St.Settlements.Count && owner < 4) St.Settlements[home].Alarm[owner] = 0;
    }

    /// <summary>FUN_0004d4d4: levels of the building chain starting at <paramref name="building"/> the colony owns.</summary>
    private int ColonyContextLevel(Colony c, int building) => _s.Colonies.LevelCount(c, building);
}
