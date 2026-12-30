using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Logic.Politics;
using Colonization.Game.Logic.Units;
using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.Game;

/// <summary>
/// The cross-module hooks of the original, wired to the ported modules in one place: unit movement callbacks
/// (<see cref="IUnitServices"/>), the politics UI and host, the native contact and trade questions. Every popup is
/// raised as a <see cref="GameMessage"/> in the session's queue; questions are answered through
/// <see cref="IGameDecisions"/>.
/// </summary>
public sealed class SessionServices : IUnitServices, IPoliticsUi, IPoliticsHost, IContactDecisions, ITradeDecisions
{
    private readonly GameSession _s;

    internal SessionServices(GameSession session) => _s = session;

    private GameState State => _s.State;
    private GameHeader H => _s.State.Header;
    private NativeContext Natives => _s.Natives;

    private int OwnerOf(int unit) => unit >= 0 && unit < State.Units.Count ? State.Units[unit].NationByte & 0x0F : -1;

    // ---------------------------------------------------------------- IUnitServices: popups

    public long Ticks => _s.Ticks();

    public void Message(string key, int unit) =>
        _s.Post(new GameMessage(GameMessageKind.Info, key, OwnerOf(unit)) { Unit = unit });

    public void TreasureFleet(int nation, int unit, int amount) =>
        _s.Post(new GameMessage(GameMessageKind.Info, "LOOTFOREIGN", nation) { Unit = unit }
            .S(0, _s.Politics.NationAdjective(nation)).S(1, _s.Rules.Nations[nation].HomePort).N(0, amount));

    public int Choose(string key, int unit) =>
        _s.Ask(new GameMessage(GameMessageKind.Question, key, OwnerOf(unit)) { Unit = unit });

    // ---------------------------------------------------------------- IUnitServices: movement hooks

    /// <summary>
    /// FUN_0005abde(unit, x, y): a European unit enters a native settlement. Ships need contact and calm natives
    /// (MADATSHIPS); a human picks from the village menu (VILLAGEHAPPY/SAVAGE/MEDIUM/BAD/WAR headline and the
    /// entries of <see cref="VillageActions.AvailableActions"/>), a computer player's choice follows
    /// <see cref="VillageActions.ChooseAiAction"/>. Ends with FUN_000250e4 (moves end) when the unit still exists.
    /// An attack returns false so the unit mover runs the ordinary attack (diplomacy and combat).
    /// </summary>
    public bool EnterVillage(int unit, int x, int y)
    {
        int settlement = SettlementAt(x, y);
        if (settlement < 0) return false;
        var ctx = Natives;
        var u = State.Units[unit];
        int n = u.NationByte & 0x0F;
        bool human = ctx.IsHuman(n);
        var s = State.Settlements[settlement];
        int tribe = ctx.TribeOf(s);
        int count = State.Units.Count;
        int level = State.Tribes[tribe].Level;
        // 0x5AC30: the tribe's music for a human visitor (FUN_000394fa, 7/6/5 by tribe level) unless music is off.
        if (human) _s.Post(new GameMessage(GameMessageKind.Sound, null, n) { Music = level == 0 ? 7 : level == 1 ? 6 : 5 });

        string? refusal = VillageActions.ShipRefusal(ctx, unit, settlement);
        VillageAction action;
        if (refusal != null)
        {
            if (refusal.Length > 0 && human)
                _s.Post(new GameMessage(GameMessageKind.Info, refusal, n) { Unit = unit }
                    .S(0, _s.Politics.NationAdjective((int)s.Owner)));   // 0x5ACFC: FUN_0003da50
            action = VillageAction.None;
        }
        else if (human)
        {
            var actions = VillageActions.AvailableActions(ctx, unit, settlement);
            var menu = new GameMessage(GameMessageKind.Question, VillageActions.GreetingKey(ctx, unit, settlement), n)
            {
                Unit = unit, X = x, Y = y, Payload = actions,
            };
            // 0x5AEA6..0x5AEC6: %STRING0 = 0x7F852[level*6+2] (Camp/Village/City), %STRING1 = FUN_0003d9ee(tribe).
            menu.S(0, level < _s.Rules.Levels.Count ? _s.Rules.Levels[level].Settlement : "").S(1, _s.Politics.NationPlural((int)s.Owner));
            foreach (var a in actions) menu.Options.Add(a.ToString());
            int answer = _s.Ask(menu);
            action = answer >= 1 && answer <= actions.Count ? actions[answer - 1] : VillageAction.Cancel;
        }
        else action = VillageActions.ChooseAiAction(ctx, unit, settlement);

        if (action == VillageAction.Attack)
        {
            // 0x5B322 (menu entry 9): FUN_0003d8a6(nation, tribe, 4) marks the attack as already confirmed (so no
            // WHACKINDIANS) and FUN_0005abde returns 0 without ending the moves: hunk47 then falls through to the
            // ordinary attack, whose diplomacy (tension, alarm +0x100) and combat the unit mover runs.
            ctx.SetRelation(n, (int)s.Owner, ctx.Relation(n, (int)s.Owner) | 4);
            ctx.SetRelation((int)s.Owner, n, ctx.Relation((int)s.Owner, n) | 4);
            return false;
        }
        RunVillageAction(action, unit, settlement, n, human);
        DrainNatives();
        // LAB_0005b338: FUN_000250e4 ends the unit's moves when no unit was created or deleted meanwhile.
        if (State.Units.Count == count && unit < State.Units.Count && State.Units[unit] == u) _s.MapStacks.EndMoves(unit);
        return true;
    }

    private void RunVillageAction(VillageAction action, int unit, int settlement, int n, bool human)
    {
        var ctx = Natives;
        var s = State.Settlements[settlement];
        VillageResult? r = null;
        switch (action)
        {
            case VillageAction.Trade:
            case VillageAction.Gift:
                if (State.Units[unit].Type == UnitType.WagonTrain && ctx.Tension(ctx.TribeOf(s), n) >= 75)
                {
                    // FUN_00059a32: an angry village may destroy the wagon train before trading.
                    r = VillageActions.ApproachWithWagon(ctx, unit, settlement);
                    ShowVillageResult(r, n, unit, human, settlement);
                    if (r.UnitLost || r.MessageKey != "GRUDGEWAGONS") return;
                }
                var trade = NativeTrade.Trade(ctx, unit, settlement, n, this);
                if (human)
                    foreach (var m in trade.Messages)
                        _s.Post(new GameMessage(GameMessageKind.Info, m.Key, n) { Unit = unit, Payload = m }
                            .N(0, m.Numbers.Count > 0 ? m.Numbers[0] : 0).N(1, m.Numbers.Count > 1 ? m.Numbers[1] : 0));
                return;
            case VillageAction.EstablishMission:
                r = VillageActions.EstablishMission(ctx, unit, settlement);
                break;
            case VillageAction.DenounceMission:
                r = VillageActions.DenounceMission(ctx, unit, settlement);
                break;
            case VillageAction.LiveAmongNatives:
            {
                // DEVIATION: the original asks LEARNSTAY after FUN_00059ae6 has checked the colonist; the question is put
                // before VillageActions.LiveAmongNatives, with the skill (0x59D00: %STRING1 = 0x802F0[k]) picked first.
                int k = VillageActions.TaughtSkill(ctx, unit, settlement);
                bool accept = !human || _s.Ask(new GameMessage(GameMessageKind.Question, "LEARNSTAY", n) { Unit = unit }
                    .S(0, _s.Politics.NationPlural((int)s.Owner)).S(1, JobName(k))) == 1;
                r = VillageActions.LiveAmongNatives(ctx, unit, settlement, accept, k);
                break;
            }
            case VillageAction.SpeakWithChief:
                r = VillageActions.SpeakWithChief(ctx, unit, settlement);
                break;
            case VillageAction.InciteNatives:
            {
                int target = H.HumanNation;
                bool confirm = true;
                if (human)
                {
                    var q = new GameMessage(GameMessageKind.Question, "INDIANWARPATH", n) { Unit = unit }
                        .S(0, _s.Politics.NationAdjective((int)s.Owner));   // 0x5A97C: FUN_0003da50(tribe)
                    var targets = new List<int>();
                    for (int o = 0; o < GameState.PlayerCount; o++)
                        if (o != n && State.Players[o].Control != PlayerControl.Withdrawn)
                        {
                            targets.Add(o);
                            q.Options.Add(_s.Politics.NationPlural(o));
                        }
                    int a = _s.Ask(q);
                    if (a < 1 || a > targets.Count) return;
                    target = targets[a - 1];
                    // 0x5AA12: NOCONTACT is reported before the price question.
                    if ((ctx.Relation((int)s.Owner, target) & 0x20) != 0)
                        confirm = _s.Ask(new GameMessage(GameMessageKind.Question, "INDIANWARPATH2", n) { Unit = unit }
                            .S(0, _s.Politics.NationPlural(target)).N(0, VillageActions.InciteCost(ctx, unit, settlement))) == 1;
                }
                r = VillageActions.InciteNatives(ctx, unit, settlement, target, confirm);
                break;
            }
            case VillageAction.DemandTribute:
                r = VillageActions.DemandTribute(ctx, unit, settlement);
                break;
            default:
                return;
        }
        ShowVillageResult(r, n, unit, human, settlement);
    }

    private string JobName(int job) => job >= 0 && job < _s.Rules.Jobs.Count ? _s.Rules.Jobs[job].Name : "";
    private string CargoName(int g) => g >= 0 && g < _s.Rules.Cargo.Count ? _s.Rules.Cargo[g].Name : "";

    /// <summary>
    /// Posts a village outcome with the %STRINGn arguments of hunk89 (FUN_00059a32 wagons, FUN_00059ae6 learning,
    /// FUN_00059ede chief, FUN_0005a3f0 tribute, FUN_0005a7f6 incitement). CHIEFHOWDY comes before the chief's
    /// answer (0x5A0A2) and WELLSEASONED after CHIEFGUIDES.
    /// </summary>
    private void ShowVillageResult(VillageResult r, int n, int unit, bool human, int settlement)
    {
        if (r.RevealArea) _s.Sight.Explore(State.Units.Count > unit ? State.Units[unit].X : -1, State.Units.Count > unit ? State.Units[unit].Y : -1, n, 3, false);
        if (!human) return;
        int owner = (int)State.Settlements[settlement].Owner;
        int level = State.Tribes[Natives.TribeOf(State.Settlements[settlement])].Level;
        var pol = _s.Politics;
        string tribeAdj = pol.NationAdjective(owner), tribePlural = pol.NationPlural(owner);

        if (r.FollowUps.Contains("CHIEFHOWDY"))
        {
            // 0x5A032..0x5A0A2: %STRING0 = 0x802F0[skill*8+2] (expert name), %STRING1..3 = the wanted goods.
            var howdy = new GameMessage(GameMessageKind.Info, "CHIEFHOWDY", n) { Unit = unit, Payload = r }
                .S(0, r.Skill >= 0 && r.Skill < _s.Rules.Jobs.Count ? _s.Rules.Jobs[r.Skill].ExpertName : "");
            for (int i = 0; i < 3; i++) howdy.S(1 + i, i < r.WantedGoods.Count ? CargoName(r.WantedGoods[i]) : "");
            _s.Post(howdy);
        }
        if (r.MessageKey.Length > 0)
        {
            var m = new GameMessage(GameMessageKind.Info, r.MessageKey, n) { Unit = unit, Colony = r.Colony, Payload = r }
                .N(0, Math.Abs(r.Gold) != 0 ? Math.Abs(r.Gold) : r.Amount);
            switch (r.MessageKey)
            {
                case "KILLWAGONS": case "MADATWAGONS": case "GRUDGEWAGONS":   // 0x59A60: FUN_0003da50(tribe)
                case "CHIEFAREA": case "CHIEFKILL": case "EXTORTLAUGH":          // 0x5A0B6, 0x5A33C, 0x5A574
                    m.S(0, tribeAdj);
                    break;
                case "CHIEFGUIDES":   // 0x5A12A: %STRING1 = 0x7F852[level*6+2] (settlement word)
                    m.S(0, tribeAdj).S(1, level < _s.Rules.Levels.Count ? _s.Rules.Levels[level].Settlement : "");
                    break;
                case "CHIEFGIFT":     // 0x5A240: %STRING1 = FUN_0003da50(player)
                case "CHIEFBORED":    // 0x5A39C
                    m.S(0, tribeAdj).S(1, pol.NationAdjective(n));
                    break;
                case "LEARNALREADY": case "LEARNCRIMINAL":   // 0x59CE6: FUN_0003d9ee(tribe)
                    m.S(0, tribePlural);
                    break;
                case "LEARNDONE":     // 0x59D00: %STRING1 = 0x802F0[skill*8]
                    m.S(0, tribePlural).S(1, JobName(r.Skill));
                    break;
                case "LEARNMASTER":   // 0x59DB0: %STRING1 = the colonist's own specialty
                    m.S(0, tribePlural).S(1, unit < State.Units.Count ? JobName((int)State.Units[unit].Specialty) : "");
                    break;
                case "EXTORTNO":      // 0x5A5DC: title, leader name, FUN_0003d9ee(tribe)
                    m.S(0, pol.DifficultyTitle).S(1, n < State.Players.Length ? State.Players[n].LeaderName : "").S(2, tribePlural);
                    break;
                case "EXTORTPOOR":    // 0x5A65E
                    m.S(0, pol.DifficultyTitle).S(1, tribePlural);
                    break;
                case "EXTORTSTUFF":   // 0x5A740..0x5A790: title, tribe, amount, goods, colony name
                    m.S(0, pol.DifficultyTitle).S(1, tribePlural).S(2, CargoName(r.Goods))
                        .S(3, r.Colony >= 0 && r.Colony < State.Colonies.Count ? State.Colonies[r.Colony].Name : "")
                        .N(0, r.Amount);
                    break;
                case "NOCONTACT": case "ALREADYSMITE": case "INDIANWARPATH2":   // 0x5AA1C, 0x5AAD0, 0x5AA4A
                    m.S(0, pol.NationPlural(r.Target)).N(0, r.Amount);
                    break;
                case "MISSION0": case "MISSION1": case "MISSION2": case "MISSION3":
                    // FUN_00057f58 0x580C0..0x58154: 0x8057C[n] (church prefix), the nearest colony (else the home
                    // port 0x80574[n]), season 0x80584[0x7A468], year, FUN_0003da50(tribe).
                    m.S(0, n < _s.Rules.Nations.Count ? _s.Rules.Nations[n].MissionPrefix : "")
                        .S(1, r.Colony >= 0 && r.Colony < State.Colonies.Count ? State.Colonies[r.Colony].Name
                            : n < _s.Rules.Nations.Count ? _s.Rules.Nations[n].HomePort : "")
                        .S(2, (int)State.Header.Season < _s.Rules.Seasons.Count ? _s.Rules.Seasons[(int)State.Header.Season] : "")
                        .S(3, tribeAdj).N(0, State.Header.Year);
                    break;
                case "INDIANWARFARE": // 0x5AB52..0x5ABA2
                    m.S(0, tribeAdj).S(1, pol.NationAdjective(n)).S(2, tribePlural).S(3, pol.NationAdjective(r.Target));
                    break;
            }
            _s.Post(m);
        }
        foreach (var k in r.FollowUps)
            if (k != "CHIEFHOWDY")
                _s.Post(new GameMessage(GameMessageKind.Info, k, n) { Unit = unit, Payload = r });
    }

    /// <summary>
    /// FUN_00039dc2(unit, colony): a European unit moves into another European colony. A scout (type 5) runs the
    /// SCOUTCOLONY menu (<see cref="ScoutColony"/>, hunk69_start), a unit with holds offers a trade
    /// (<see cref="TradeWithColony"/>, FUN_00039932); anything else goes on to the attack. During the war of
    /// independence (0x39E2C) a human unit that would attack a colony of a computer power other than the REF is
    /// stopped (NOWARSDURINGREV); the REF and the rebels fight each other normally. When the unit still exists
    /// and the move was handled, its moves end (FUN_000250e4). Returns false when the move goes on to the attack.
    /// </summary>
    public bool EnterForeignColony(int unit, int colony)
    {
        int count = State.Units.Count;   // 0x7A478
        var u = State.Units[unit];
        int n = OwnerOf(unit);
        bool handled = false;
        if (u.Type == UnitType.Scout) handled = ScoutColony(unit, colony);
        else if ((int)u.Type < _s.Rules.Units.Count && _s.Rules.Units[(int)u.Type].Holds != 0)
            handled = TradeWithColony(unit, colony);
        if (State.Units.Count != count) return handled;
        int owner = (int)State.Colonies[colony].Owner;
        if (_s.Politics.Declared && !handled && (owner > 3 || !_s.Politics.IsHuman(owner))
            && owner != _s.Politics.RefNation && n < 4 && _s.Politics.IsHuman(n))
        {
            _s.Post(new GameMessage(GameMessageKind.Info, "NOWARSDURINGREV", n) { Unit = unit, Colony = colony });
            handled = true;
        }
        if (handled) _s.MapStacks.EndMoves(unit);
        return handled;
    }

    /// <summary>
    /// hunk69_start(unit) (0x396E0): a scout reaches a foreign colony. A human answers SCOUTCOLONY (STRING0 = the
    /// colony): 1 meet with the mayor (FUN_00062c54 with force, NOMAYORSDURINGREV once independence is declared),
    /// 2 infiltrate, 3 attack, 4 nothing; a computer scout always attacks (0x39752: d4 = 3).
    /// Infiltration fails when Random(1, 36) &lt;= 12 + 2 × fortification levels (FUN_0004d4d4(0)), halved for a
    /// seasoned scout (+0x17 = 0x16), plus difficulty − 2 when the current player is human: LOSTOURSCOUTS /
    /// LOSTTHEIRSCOUTS (STRING0 = the other side's adjective, STRING1 = colony, NUMBER0 = 100), the colony gains
    /// 100 horses (+0xAA) and the scout is deleted (FUN_000241ba). Otherwise the colony screen is shown read-only
    /// with the units panel (0x78C9C = 1, 0x78389 = 1, FUN_0006c44a). Returns false only for the attack.
    /// </summary>
    private bool ScoutColony(int unit, int colony)
    {
        var u = State.Units[unit];
        int n = OwnerOf(unit);
        var c = State.Colonies[colony];
        int owner = (int)c.Owner;
        var pol = _s.Politics;
        int answer = 3;
        if (n < 4 && pol.IsHuman(n))
            answer = _s.Ask(new GameMessage(GameMessageKind.Question, "SCOUTCOLONY", n) { Unit = unit, Colony = colony }
                .S(0, c.Name));
        if (answer >= 3) return answer != 3;
        if (answer == 1)
        {
            if (pol.Declared)
                _s.Post(new GameMessage(GameMessageKind.Info, "NOMAYORSDURINGREV", n) { Unit = unit, Colony = colony });
            else
                _s.Diplomacy.Meet(n, owner, unit, PathFinder.DirectionOf(c.X - u.X, c.Y - u.Y), true);
            return true;
        }
        int risk = _s.Colonies.LevelCount(c, (int)Building.Stockade) * 2 + 12;
        if (u.Specialty == Job.Scout) risk >>= 1;
        int current = H.CurrentPlayer;
        if (current < 4 && pol.IsHuman(current)) risk += (int)H.Difficulty - 2;
        Natives.Randomize();
        if (Natives.Random.Next(1, 36) > risk)
        {
            _s.Post(new GameMessage(GameMessageKind.Screen, null, n)
                { Unit = unit, Colony = colony, Screen = GameScreen.Colony, Payload = InfiltratedColony });
            return true;
        }
        string? key = null;
        string? adjective = null;
        if (n < 4 && pol.IsHuman(n)) { key = "LOSTOURSCOUTS"; adjective = pol.NationAdjective(owner); }
        else if (owner < 4 && pol.IsHuman(owner)) { key = "LOSTTHEIRSCOUTS"; adjective = pol.NationAdjective(n); }
        if (key != null)
            _s.Post(new GameMessage(GameMessageKind.Info, key, n < 4 && pol.IsHuman(n) ? n : owner) { Colony = colony }
                .S(0, adjective).S(1, c.Name).N(0, 100));
        c.Stock[(int)Goods.Horses] += 100;
        _s.EuropeStacks.Delete(unit);
        return true;
    }

    /// <summary>Payload of the read-only colony screen of an infiltrated colony (0x78C9C).</summary>
    public const string InfiltratedColony = "Infiltrate";

    /// <summary>
    /// FUN_00039932(unit) (0x39932): a ship or wagon train of a human player enters a foreign colony to trade
    /// (computer carriers do nothing). Needs peace (relation bit 0x40, else TRADEATWAR), Jan de Witt (father 4, else
    /// TRADEMERCANTILISM with STRING0 = @GREATLEADER2[owner]) and cargo (TRADENOCARGO); with several holds the player
    /// picks one (TRADEWHICH). The cargo is worth amount × the owner's Europe price (0x827A8) less the owner's tax,
    /// halved before independence when relation bit 2 is set, less Random(10, (difficulty+1)×12)% (difficulty+5 %
    /// for the intervening power once declared): the gold offered (at least 1). The colony offers the stock (at
    /// most 100, at least 50 for muskets/horses once declared, 100 from the intervening power) of the goods worth
    /// the most without exceeding the cargo's value, other than the cargo's own goods and, before independence,
    /// food, lumber, tools and muskets. TRADENOWANT when none; TRADEWITH (STRING0/NUMBER0 = their goods,
    /// STRING1/NUMBER1 = the cargo, NUMBER2 = gold): 1 swaps the hold for their goods, 2 (or 0) takes the gold,
    /// 3 refuses. The colony gains the cargo in both cases (its own stock is not reduced). Always returns true.
    /// </summary>
    private bool TradeWithColony(int unit, int colony)
    {
        var u = State.Units[unit];
        int n = OwnerOf(unit);
        var c = State.Colonies[colony];
        int owner = (int)c.Owner;
        var pol = _s.Politics;
        if (n >= 4 || !pol.IsHuman(n)) return true;
        int rel = owner < 4 ? State.Nations[n].Relations[owner] : 0;
        if ((rel & 0x40) == 0)
        {
            _s.Post(new GameMessage(GameMessageKind.Info, "TRADEATWAR", n) { Unit = unit, Colony = colony });
            return true;
        }
        var speaker = new DiplomacyMeeting(n, owner);
        if (!pol.HasFather(n, FoundingFather.JanDeWitt))
        {
            var m = new GameMessage(GameMessageKind.Info, "TRADEMERCANTILISM", n) { Unit = unit, Colony = colony, Payload = speaker }
                .S(0, owner is >= 0 and < 4 ? EuropeanDiplomacy.GreatLeader2[owner] : null);
            m.ListStrings.Add(new TextListRef(0, "GREATLEADER2", owner));
            _s.Post(m);
            return true;
        }
        if (u.HoldCount == 0)
        {
            _s.Post(new GameMessage(GameMessageKind.Info, "TRADENOCARGO", n) { Unit = unit, Colony = colony, Payload = speaker });
            return true;
        }
        int slot = 0;
        if (u.HoldCount > 1)
        {
            int pick = ChooseCargo(u);
            if (pick <= 0 || pick == 99 || pick > u.HoldCount) return true;
            slot = pick - 1;
        }
        int goods = (int)u.GetCargoType(slot);
        int amount = u.CargoAmounts[slot];
        bool declared = pol.Declared;
        int Price(int g) => (byte)_s.Market.SellPrice(owner, g);
        short value = (short)(amount * Price(goods));
        short offer = (short)(value - (short)((sbyte)State.Nations[owner].TaxRate * value) / 100);
        if (!declared && (rel & 2) != 0) offer >>= 1;
        int cut = !declared || owner != pol.InterventionNation
            ? Natives.Random.Next(10, ((int)H.Difficulty + 1) * 12)
            : (int)H.Difficulty + 5;
        offer -= (short)((short)(cut * offer) / 100);
        int gold = Math.Max(1, (int)offer);

        int bestQty = 0, bestGoods = -1, best = -1;
        for (int g = 0; g < 16; g++)
        {
            if (!declared && g is (int)Goods.Muskets or (int)Goods.Tools or (int)Goods.Food or (int)Goods.Lumber) continue;
            if (g == goods) continue;
            int qty = Math.Min((int)c.Stock[g], 100);
            if (declared && goods is (int)Goods.Muskets or (int)Goods.Horses)
                qty = owner == pol.InterventionNation ? 100 : Math.Max(qty, 50);
            int p = Price(g);
            int worth = qty * p;
            while (worth > value) { qty--; worth -= p; }
            if (qty > 0 && worth > best) { best = worth; bestQty = qty; bestGoods = g; }
        }
        if (best < 0)
        {
            _s.Post(new GameMessage(GameMessageKind.Info, "TRADENOWANT", n) { Unit = unit, Colony = colony, Payload = speaker }
                .S(0, CargoName(goods)).N(0, amount));
            return true;
        }
        int answer = _s.Ask(new GameMessage(GameMessageKind.Question, "TRADEWITH", n) { Unit = unit, Colony = colony, Payload = speaker }
            .S(0, CargoName(bestGoods)).N(0, bestQty).S(1, CargoName(goods)).N(1, amount).N(2, gold));
        if (answer > 2) return true;
        if (answer == 1)
        {
            u.SetCargoType(slot, (Goods)bestGoods);   // FUN_000502a2
            u.CargoAmounts[slot] = (byte)bestQty;     // FUN_00050282
        }
        else
        {
            UnitCargo.Unload(u, slot, out _);         // FUN_000503b4
            State.Nations[n].Gold += gold;
        }
        c.Stock[goods] += (short)amount;
        return true;
    }

    public bool ConfirmAttack(int unit, int x, int y, int defender) => _s.Combat.ConfirmAttack(_s, unit, x, y, defender);

    public void Attack(int unit, int x, int y, bool visible)
    {
        _s.Combat.Attack(_s, unit, x, y, visible);
        DrainNatives();
    }

    /// <summary>FUN_00050cec(tribe, nation): the tribe's tension toward the nation.</summary>
    public int TribeAttitude(int tribe, int nation) => Natives.Tension(tribe, nation);

    /// <summary>hunk85_start(tribe): only selects the current tribe record (0x8271C); nothing to do here.</summary>
    public void MeetTribe(int tribe) { }

    /// <summary>
    /// hunk45_start(unit, x, y) and its callers: the rumour is resolved by <see cref="LostCityRumours.Explore"/>;
    /// the Fountain of Youth then lets the player pick 8 immigrants (LOSTCITY0, FUN_00071580 free), and some
    /// outcomes reveal the surrounding area. The rumour disappears because the tile now has an owner.
    /// </summary>
    public void ExploreRumour(int unit, int x, int y)
    {
        int n = OwnerOf(unit);
        bool human = _s.Politics.IsHuman(n);
        // hunk45_start: the human is asked LOSTCITY4 (1 = "Let us search for treasure!"); computers always enter.
        var r = LostCityRumours.Explore(Natives, unit, x, y, true, human
            ? () =>
            {
                DrainNatives();
                return _s.Ask(new GameMessage(GameMessageKind.Question, "LOSTCITY4", n) { Unit = unit, X = x, Y = y }) == 1;
            }
            : null);
        DrainNatives();
        for (int i = 0; i < r.FountainImmigrants; i++)
        {
            int slot;
            if (human)
            {
                var q = new GameMessage(GameMessageKind.Question, "LOSTCITY0", n);
                var nat = State.Nations[n];
                for (int k = 0; k < 3; k++)
                {
                    int job = nat.Bytes02[k];
                    q.Options.Add(job < _s.Rules.Jobs.Count ? _s.Rules.Jobs[job].Name : job.ToString());
                }
                slot = Math.Clamp(_s.Ask(q) - 1, 0, 2);
            }
            // DEVIATION: the computer's pick at LOSTCITY0 is not decoded; it takes a random pool slot.
            else slot = _s.Random.Next(0, 2);
            _s.Docks.Recruit(n, slot, free: true);
        }
        if (r.RevealArea && !r.UnitLost) _s.Sight.Explore(x, y, n, 3, false);
    }

    /// <summary>
    /// FUN_00064962(unit, x, y): the unit ended its move at (x, y). For each of the 8 neighbours held by another
    /// nation: a ship next to enemy ships may be slowed (SHIPSLOW) unless it gets away (SHIPRUN, FUN_0006490a);
    /// a ship next to an unfriendly colony with a fort/fortress loses moves; sentried units there wake up; on land,
    /// first contact runs the native meeting (FUN_0006167e) or the European diplomacy screen (FUN_00062c54), the
    /// human (or European) side being the first party, and sets the contact bit (0x20) both ways.
    /// </summary>
    public void MeetForeign(int unit, int x, int y, int nation)
    {
        int own = OwnerOf(unit);
        if (own < 0) return;
        var map = _s.Map;
        var units = State.Units;
        var mu = units[unit];
        var met = new bool[12];
        int moves = Natives.MovesOf(mu);                     // FUN_00023fca
        bool unitWater = map.IsWater(x, y);                   // FUN_00025176
        bool colHere = TileOwners.ColonyOwner(map, x, y) >= 0;
        bool ship = UnitContext.IsShip(mu.Type);
        for (int d = 0; d < 8; d++)
        {
            int nx = x + Directions.Dx8(d), ny = y + Directions.Dy8(d);
            // DEVIATION: the original reads the map arrays unchecked at the edges; off-map neighbours are skipped.
            if (nx < 0 || ny < 0 || nx >= map.Width || ny >= map.Height) continue;
            int colOwn = TileOwners.SettlementOwner(map, nx, ny);   // FUN_000211d6
            int head = _s.MapStacks.At(nx, ny);
            int other = head >= 0 ? units[head].NationByte & 0x0F : colOwn;
            if (other < 0 || other == own) continue;
            bool water = map.IsWater(nx, ny);
            bool friendly = (Natives.Relation(own, other) & 0x40) != 0;

            if (ship && unitWater && water && head >= 0 && (!friendly || mu.Type == UnitType.Privateer))
            {
                for (int h = head; h >= 0 && mu.Byte05 < moves; h = _s.MapStacks.Next(h))
                {
                    var hu = units[h];
                    int slow = hu.Type switch { UnitType.Privateer => 4, UnitType.Frigate => 6, UnitType.ManOWar => 8, _ => 0 };
                    if (slow == 0) continue;
                    int e1 = Evade(mu), e2 = Evade(hu);
                    int r = _s.Random.Next(1, e1 + e2 + 2);
                    if (r < e1) slow = 0;
                    else if (r == e1) slow >>= 1;
                    if (slow == 0)
                    {
                        if (_s.Politics.IsHuman(own) || _s.Politics.IsHuman(other))
                            _s.Post(new GameMessage(GameMessageKind.Info, "SHIPRUN", own) { Unit = unit }
                                .S(0, _s.Rules.Units[(int)mu.Type].Name).S(1, _s.Politics.NationAdjective(other))
                                .S(2, _s.Politics.NationAdjective(own)).S(3, _s.Rules.Units[(int)hu.Type].Name));
                    }
                    else
                    {
                        mu.Byte05 = (byte)(mu.Byte05 + slow);
                        if (_s.Politics.IsHuman(own))
                            _s.Post(new GameMessage(GameMessageKind.Info, "SHIPSLOW", own) { Unit = unit }
                                .S(0, _s.Rules.Units[(int)mu.Type].Name).S(1, _s.Politics.NationAdjective(other))
                                .S(2, _s.Rules.Units[(int)hu.Type].Name));
                    }
                }
            }

            if (ship && colOwn >= 0 && mu.Byte05 < moves && (!friendly || mu.Type == UnitType.Privateer))
            {
                int c = _s.Colonies.ColonyAt(nx, ny);
                string? fort = null;
                if (c >= 0 && ColonyContext.Has(State.Colonies[c], (int)Building.Fortress))
                {
                    mu.Byte05 = (byte)(mu.Byte05 + 50);
                    fort = _s.Rules.Buildings[(int)Building.Fortress].Name;   // 0x80110
                }
                else if (c >= 0 && ColonyContext.Has(State.Colonies[c], (int)Building.Fort))
                {
                    mu.Byte05 = (byte)(mu.Byte05 + 2);
                    fort = _s.Rules.Buildings[(int)Building.Fort].Name;       // 0x80104
                }
                if (fort != null && _s.Politics.IsHuman(own))
                    _s.Post(new GameMessage(GameMessageKind.Info, "SHIPSLOW", own) { Unit = unit }
                        .S(0, _s.Rules.Units[(int)mu.Type].Name).S(1, _s.Politics.NationAdjective(other)).S(2, fort));
            }

            if ((colHere || colOwn >= 0 || water == unitWater) && head >= 0)
                for (int h = head; h >= 0; h = _s.MapStacks.Next(h))
                {
                    var hu = units[h];
                    if (hu.Orders == UnitOrders.Sentry && (UnitContext.IsShip(hu.Type) || !map.IsWater(hu.X, hu.Y)))
                        hu.Orders = UnitOrders.None;
                }

            if (unitWater || water || met[other]) continue;
            if (head >= 0) units[head].Byte0B = (byte)d;
            if (own >= 4 && other >= 4)
            {
                var t1 = State.Tribes[own - 4].Bytes00;
                var t2 = State.Tribes[other - 4].Bytes00;
                byte v = Math.Max(t1[8], t2[8]);
                t1[8] = v;
                t2[8] = v;
                met[other] = true;
                continue;
            }
            int first = own, second = other;
            if ((own >= 4 || !_s.Politics.IsHuman(own))
                && ((other < 4 && _s.Politics.IsHuman(other)) || (own >= 4 && other < 4)))
                (first, second) = (other, own);
            bool contact;
            if (second >= 4) contact = Meet(first, second, unit, d);
            else contact = (State.Header.GameFlags & 1) == 0 && _s.Diplomacy.Meet(first, second, unit, d, false);
            met[other] = contact;
            if (contact)
            {
                Natives.SetRelation(own, other, Natives.Relation(own, other) | 0x20);   // FUN_0003d8a6
                Natives.SetRelation(other, own, Natives.Relation(other, own) | 0x20);
            }
            if (unit >= units.Count || OwnerOf(unit) != own) break;
        }
    }

    /// <summary>FUN_0006490a: a ship's chance to get away: moves + 3, doubled for a privateer, +3 for a galleon,
    /// −4 per hold in use, at least 1.</summary>
    private int Evade(Unit u)
    {
        int e = Natives.MovesOf(u) + 3;
        if (u.Type == UnitType.Privateer) e *= 2;
        if (u.Type == UnitType.Galleon) e += 3;
        e -= u.HoldCount * 4;
        return Math.Max(e, 1);
    }

    private bool Meet(int nation, int tribeNation, int unit, int dir)
    {
        var res = NativeContact.Meet(Natives, nation, tribeNation, unit, dir, this);
        if (_s.Politics.IsHuman(nation))
            foreach (var m in res.Messages)
                if (!_answered.Remove(m))
                    _s.Post(ContactToMessage(GameMessageKind.Info, m));
        DrainNatives();
        return res.Returned;
    }

    private readonly HashSet<ContactMessage> _answered = new(ReferenceEqualityComparer.Instance);

    private GameMessage ContactToMessage(GameMessageKind kind, ContactMessage m)
    {
        var g = new GameMessage(kind, m.Key, m.Nation) { Colony = m.Colony, Payload = m };
        g.S(0, _s.Politics.NationPlural(m.TribeNation));
        if (m.Colony >= 0 && m.Colony < State.Colonies.Count) g.S(1, State.Colonies[m.Colony].Name);
        if (m.Goods >= 0 && m.Goods < _s.Rules.Cargo.Count) g.S(2, _s.Rules.Cargo[m.Goods].Name);
        if (m.Numbers != null)
            for (int i = 0; i < m.Numbers.Count && i < 4; i++) g.N(i, m.Numbers[i]);
        return g;
    }

    /// <summary>
    /// FUN_000528de(nation, unit): a treasure train in a coastal colony without a galleon. The King offers transport
    /// (KINGGALLEON2, KINGGALLEON3 with Cortes: free) for a share; after the declaration the treasure is sold to
    /// foreign agents (CASHTREASURE) for its full value.
    /// </summary>
    public void TreasureArrived(int nation, int unit)
    {
        var u = State.Units[unit];
        int amount = (byte)u.Specialty * 100;
        var nat = State.Nations[nation];
        bool human = _s.Politics.IsHuman(nation);
        int net;
        if ((H.GameFlags & GameFlagBits.Declared) == 0)
        {
            bool cortes = Natives.HasFather(nation, FoundingFather.HernanCortes);
            if (human)
            {
                var q = new GameMessage(GameMessageKind.Question, cortes ? "KINGGALLEON3" : "KINGGALLEON2", nation)
                {
                    Unit = unit, Music = 0x3E,
                };
                // 0x5294A: STRING0 0x805C8[difficulty], STRING1 player +0, STRING2 FUN_0003d980 country, NUMBER0 tax.
                q.S(0, _s.Politics.DifficultyTitle).S(1, _s.Politics.LeaderName(nation))
                    .S(2, _s.Politics.NationCountry(nation, 2)).N(0, (sbyte)nat.TaxRate);
                if (_s.Ask(q) != 1) return;
            }
            int pct = (sbyte)nat.TaxRate;
            if (!cortes) pct = Math.Max(pct * 2, (int)H.Difficulty * 5 + 50);
            pct = Math.Min(pct, 90);
            int fee = amount * pct / 100;
            net = amount - fee;
            if (human)
                _s.Post(new GameMessage(GameMessageKind.Info, "LOOTCASH", nation) { Unit = unit, Sound = 2 }
                    .S(0, _s.Politics.NationAdjective(nation)).S(1, _s.Rules.Nations[nation].HomePort)
                    .N(0, amount).N(1, pct).N(2, net));
            nat.Long22 += fee;
        }
        else
        {
            if (human) _s.Post(new GameMessage(GameMessageKind.Info, "CASHTREASURE", nation) { Unit = unit }.N(0, amount));
            net = amount;
        }
        nat.Gold += net;
        nat.Long26 += net;
        _s.EuropeStacks.Delete(unit);
    }

    /// <summary>FUN_0006c44a(colony): the colony screen opens.</summary>
    public void OpenColony(int colony) =>
        _s.Post(new GameMessage(GameMessageKind.Screen, null, ColonyOwner(colony)) { Colony = colony, Screen = GameScreen.Colony });

    /// <summary>FUN_00022c52..FUN_00022de2: the arrival notice (text composed by the UI from unit and colony).</summary>
    public void ArrivedInColony(int unit, int colony) =>
        _s.Post(new GameMessage(GameMessageKind.Info, null, OwnerOf(unit)) { Unit = unit, Colony = colony, Payload = "ArrivedInColony" });

    /// <summary>hunk66_start(id): the tutorial hint number <paramref name="id"/> (Numbers[0]).</summary>
    public void Hint(int id)
    {
        if ((H.GameFlags & 0x80) == 0) return;
        _s.Post(new GameMessage(GameMessageKind.Info, null, H.CurrentPlayer) { Payload = "Hint" }.N(0, id));
    }

    /// <summary>FUN_00060ecc(colony, nation): the nation's view of the colony (size, stockade level) is refreshed.</summary>
    public void ColonySeen(int colony, int nation)
    {
        if (nation is < 0 or >= GameState.PlayerCount || colony < 0 || colony >= State.Colonies.Count) return;
        var c = State.Colonies[colony];
        c.NationFlags[nation] = c.Population;
        c.NationValues[nation] = (byte)_s.Colonies.LevelCount(c, (int)Building.Stockade);
    }

    /// <summary>The Pacific Ocean was sighted: milestone 6 of the history (FUN_0001d360).</summary>
    public void PacificSighted()
    {
        H.SetEventFlag(6, true);
        _s.Post(new GameMessage(GameMessageKind.Info, null, H.CurrentPlayer) { Payload = "PacificSighted" });
    }

    /// <summary>FUN_00036be0 land ho: milestone 1, LANDHO and (tutorial) TUTORIAL2.</summary>
    public void LandHo()
    {
        int n = H.CurrentPlayer;
        H.SetEventFlag(1, true);
        _s.Post(new GameMessage(GameMessageKind.Info, "LANDHO", n).S(0, _s.Politics.LeaderName(n)));
        if ((H.GameFlags & 0x80) != 0) _s.Post(new GameMessage(GameMessageKind.Info, "TUTORIAL2", n));
    }

    public void SailToEurope(int unit, bool announce) => _s.Transit.SailToEurope(unit);

    /// <summary>
    /// FUN_00023dd4 0x2E7xx → FUN_000268b8: a visible move slides the unit (lifted off its tile) one pixel per step
    /// to the next tile before the logic continues. Posted as a modal <see cref="GameMessageKind.Move"/>.
    /// </summary>
    public void AnimateMove(int unit, int fromX, int fromY, int x, int y)
    {
        var u = _s.State.Units[unit];
        int type = (int)u.Type;
        var p = new Combat.CombatPresentation
        {
            FromX = fromX, FromY = fromY, X = x, Y = y,
            Flags = 0xC0 | ((u.NationByte & 0x0F) != H.ViewNation ? Combat.CombatPresentation.FlagForeign : 0),
            FastSlide = (H.GameFlags & 0x1000) != 0,
            Attacker = Combat.CombatPresentation.Copy(u),
            AttackerIcon = type < _s.Rules.Units.Count ? _s.Rules.Units[type].Icon : 0,
            DefenderIcon = 0,
        };
        p.Attacker.X = (byte)fromX;
        p.Attacker.Y = (byte)fromY;
        _s.Post(new GameMessage(GameMessageKind.Move, null, H.ViewNation)
            { Unit = unit, X = x, Y = y, Payload = p }.N(0, fromX).N(1, fromY));
    }
    public void Redraw(int x, int y, int w, int h) { }
    public void ShowUnit(int unit) { }

    /// <summary>
    /// FUN_00037058 0x3716A: a cleared forest sends lumber to the nearest own colony (FUN_0004d25c, distance
    /// 0x826F8 ≤ 3): the forest's lumber yield (terrain +0xC) +1 when the colony tile has a river (flags &amp; 0x0A),
    /// 1 without a lumber mill (FUN_0004d4c6 0x24), ×20, ×2 for a hardy pioneer (+0x17 == 0x14), clamped to
    /// 0..capacity − stock (FUN_0004dbb6 − +0xA4); CLEARCUT for a human owner. FUN_0003743e 0x374F2: a finished road
    /// adds 10 to +0x98 of the nearest colony of any nation if the unit's nation owns it (no distance limit).
    /// </summary>
    public void PioneerColonyBonus(int unit, int x, int y, bool road)
    {
        var u = State.Units[unit];
        int owner = u.NationByte & 0x0F;
        if (road)
        {
            int any = Natives.NearestColony(x, y, -1, -1, out _);
            if (any >= 0 && (int)State.Colonies[any].Owner == owner) State.Colonies[any].Word98 += 10;
            return;
        }
        int col = Natives.NearestColony(x, y, owner, -1, out int dist);
        if (col < 0 || dist > 3) return;
        var c = State.Colonies[col];
        int t = _s.Map.EffectiveType(x, y);
        int bonus = t < _s.Rules.Terrain.Count ? (byte)_s.Rules.Terrain[t].Yield(Colonization.Game.Rules.TerrainYield.Lumber) : 0;
        if ((_s.Map.FlagsAt(c.X, c.Y) & 0x0A) != 0) bonus++;
        if (!c.HasBuilding(Building.LumberMill)) bonus = 1;
        bonus = (short)((bonus * 20) << ((byte)u.Specialty == 0x14 ? 1 : 0));
        bonus = Math.Max(0, Math.Min(bonus, ColonyContext.Capacity(c) - c.Stock[(int)Goods.Lumber]));
        if (bonus != 0 && (int)c.Owner < 4 && _s.Politics.IsHuman((int)c.Owner))
            _s.Post(new GameMessage(GameMessageKind.Info, "CLEARCUT", (int)c.Owner) { Colony = col }.N(0, bonus).S(0, c.Name));
        c.Stock[(int)Goods.Lumber] += (short)bonus;
    }

    /// <summary>
    /// FUN_00037058 0x37342 / FUN_0003743e: work on land within a tribe's claim radius (not bought, no colony) angers
    /// the tribe unless Peter Minuit is in congress or a computer player buys the land (FUN_00036f4a): clearing
    /// adds difficulty+5, doubled within 2 tiles and again +difficulty+5 adjacent; a road adds 3.
    /// </summary>
    public void WorkOnNativeLand(int unit, int x, int y, bool road)
    {
        var ctx = Natives;
        var map = _s.Map;
        int n = OwnerOf(unit);
        if (n is < 0 or >= 4) return;
        int s = ctx.NearestSettlement(x, y, -1, map.LandArea(x, y), out int dist);
        if (s < 0 || (map.FlagsAt(x, y) & TerrainCodes.FlagWorked) != 0) return;
        if (TileOwners.ColonyOwner(map, x, y) >= 0) return;
        int tribe = ctx.TribeOf(State.Settlements[s]);
        if (ctx.ClaimRadius(tribe) < dist || ctx.HasFather(n, FoundingFather.PeterMinuit)) return;
        if (!ctx.IsHuman(n) && LandClaims.AiShouldBuy(ctx, s, n, x, y) && LandClaims.BuyLand(ctx, s, n, x, y)) return;
        int delta;
        if (road) delta = 3;
        else
        {
            int b = ctx.Difficulty + 5;
            delta = b;
            if (dist < 3) delta = b * 2;
            if (dist < 2) delta = b + delta;
        }
        NativeAlarm.AddTension(ctx, tribe, n, delta);
        DrainNatives();
    }

    /// <summary>
    /// FUN_0001e704 / FUN_0001e914: a human pioneer about to clear forest (INDIANFOREST) or build a road (INDIANROAD)
    /// on claimed land: 1 = back off, 2 = pay the price (INDIANBRIBE), 3 = go ahead (tension, LandClaims.TakeLand).
    /// </summary>
    public bool NativeLandClaimRefused(int unit, int x, int y, bool road)
    {
        var ctx = Natives;
        int n = OwnerOf(unit);
        if (!ctx.IsHuman(n)) return false;
        int s = LandClaims.ClaimingSettlement(ctx, n, x, y);
        if (s < 0) return false;
        if (!road && (_s.Map.FlagsAt(x, y) & 0x10) != 0) return false;
        int price = LandClaims.LandPrice(ctx, s, n, x, y);
        var q = new GameMessage(GameMessageKind.Question, road ? "INDIANROAD" : "INDIANFOREST", n) { Unit = unit, X = x, Y = y }
            .S(0, _s.Politics.NationAdjective((int)State.Settlements[s].Owner)).N(1, price);
        int answer = _s.Ask(q);
        if (answer == 2)
        {
            if (!LandClaims.BuyLand(ctx, s, n, x, y)) return true;
            _s.Post(new GameMessage(GameMessageKind.Info, "INDIANBRIBE", n) { Unit = unit });
            return false;
        }
        if (answer == 3)
        {
            LandClaims.TakeLand(ctx, s, n, x, y);
            DrainNatives();
            return false;
        }
        return true;
    }

    /// <summary>
    /// FUN_0001e5ac 0x1E5AC..0x1E730: a human's land unit fortifying next to units of a nation it is at peace with
    /// (relation bit 0x40) is warned (HAVETREATY): 1 = cancel, 2 = break the treaty (relation bit 2, FUN_0003d910
    /// clears 0x40).
    /// </summary>
    public bool ConfirmFortifyNearTreaty(int unit)
    {
        var u = State.Units[unit];
        int own = u.NationByte & 0x0F;
        if (!_s.Politics.IsHuman(own)) return true;
        var map = _s.Map;
        for (int d = 0; d < 8; d++)
        {
            int nx = u.X + Directions.Dx8(d), ny = u.Y + Directions.Dy8(d);
            if (!map.InBounds(nx, ny) || map.IsWater(nx, ny) || TileOwners.ColonyOwner(map, nx, ny) >= 0) continue;
            int o = TileOwners.UnitOwner(map, nx, ny);
            if (o < 0 || o == own || (Natives.Relation(own, o) & 0x40) == 0) continue;
            int answer = _s.Ask(new GameMessage(GameMessageKind.Question, "HAVETREATY", own) { Unit = unit }
                .S(0, _s.Politics.NationPlural(o)));
            if (answer == 1) return false;
            State.Nations[own].Relations[o] |= 2;
            Natives.ClearRelationBits(own, o, 0x40);
            return true;
        }
        return true;
    }

    /// <summary>
    /// FUN_000376a2(unit): founds a colony with the unit (orders 7). The name comes from Colony.txt (hunk62_start);
    /// a human may edit it (cancel = no colony). After FUN_00060f62 the five level-1 craft houses are set; a human
    /// gets milestone 2 and the colony screen.
    /// </summary>
    public bool FoundColony(int unit)
    {
        var u = State.Units[unit];
        int n = u.NationByte & 0x0F;
        int x = u.X, y = u.Y;
        u.Byte16 = 0;
        u.Orders = UnitOrders.None;
        var player = State.Players[n];
        short used = player.Word32;
        string name = _s.ColonyNames?.Next(n, ref used) ?? "";
        player.Word32 = used;
        bool human = _s.Politics.IsHuman(n);
        if (human)
        {
            // FUN_0001d172(GameENG @COLONY, 0x17 characters): an empty answer stands for the cancelled dialog.
            var input = new GameMessage(GameMessageKind.Input, "COLONY", n) { Unit = unit, X = x, Y = y }.S(0, name);
            string? entered = _s.Decisions.Enter(input, name);
            input.Text = entered;
            _s.Post(input);
            if (string.IsNullOrEmpty(entered)) return false;
            name = entered.Length > 0x17 ? entered[..0x17] : entered;
        }
        _s.MapStacks.EndMoves(unit);
        State.Nations[n].Word46 = H.Turn;
        int col = _s.Founding.Found(n, x, y, unit, name);
        _s.DrainColonyEvents();
        if (col < 0) return false;
        var c = State.Colonies[col];
        c.Name = name;
        // 0x377F8: naming a colony "Charlotte" (FUN_00010894, case-insensitive) turns on cheat mode (0x7A47E) and
        // gives the human nation 50000 gold; Debug.txt @CHEATON is shown.
        if (human && string.Equals(name, "Charlotte", StringComparison.OrdinalIgnoreCase))
        {
            H.Word47E = 1;
            State.Nations[H.HumanNation].Gold += 50000;
            _s.Post(new GameMessage(GameMessageKind.Info, "CHEATON", n) { Colony = col, Payload = "Debug" });
        }
        c.SetBuilding(Building.FurTradersHouse, true);
        c.SetBuilding(Building.TobacconistsHouse, true);
        c.SetBuilding(Building.WeaversHouse, true);
        c.SetBuilding(Building.RumDistillersHouse, true);
        c.SetBuilding(Building.BlacksmithsHouse, true);
        if (human)
        {
            H.SetEventFlag(2, true);
            OpenColony(col);
        }
        return true;
    }

    /// <summary>FUN_00037c18: a trade-route unit's stop; true when it must move on (go-to step).</summary>
    public bool RunTradeRoute(int unit) => _s.TradeRoutes.Execute(unit) == TradeRouteRunner.Outcome.MoveRequired;

    // ---------------------------------------------------------------- IPoliticsUi / IPoliticsHost

    public void Show(PoliticsEvent e) => _s.Post(FromPolitics(GameMessageKind.Info, e));

    public int Ask(PoliticsEvent e) => _s.Ask(FromPolitics(GameMessageKind.Question, e));

    private static GameMessage FromPolitics(GameMessageKind kind, PoliticsEvent e)
    {
        var g = new GameMessage(kind, e.Key, e.Nation) { Payload = e };
        for (int i = 0; i < 5; i++) g.Strings[i] = e.Strings[i];
        for (int i = 0; i < 4; i++) g.Numbers[i] = e.Numbers[i];
        g.Options.AddRange(e.Options);
        g.ListStrings.AddRange(e.ListStrings);
        return g;
    }

    public void ChangeTension(PoliticsContext ctx, int tribe, int nation, int delta) =>
        NativeAlarm.AddTension(ctx.Natives, tribe, nation, delta);

    /// <summary>FUN_00027d44: the per-nation report counters (<see cref="Ai.AiStatistics.Recompute"/>).</summary>
    public void RecomputeNationStats(PoliticsContext ctx, int nation) => Ai.AiStatistics.Recompute(_s.Ai, nation);

    long IPoliticsHost.Ticks() => _s.Ticks();

    // ---------------------------------------------------------------- IContactDecisions / ITradeDecisions

    public int Answer(ContactMessage message)
    {
        _answered.Add(message);
        return _s.Ask(ContactToMessage(GameMessageKind.Question, message));
    }

    public int ChooseCargo(Unit unit) =>
        _s.Ask(new GameMessage(GameMessageKind.Question, "TRADEWHICH", unit.NationByte & 0x0F) { Payload = unit });

    public int SellResponse(TradeOffer offer) => _s.Ask(OfferMessage(offer));

    public int ChooseBuy(IReadOnlyList<int> goods)
    {
        var q = new GameMessage(GameMessageKind.Question, "BUYWHICH", H.CurrentPlayer) { Payload = goods };
        foreach (int g in goods) q.Options.Add(g < _s.Rules.Cargo.Count ? _s.Rules.Cargo[g].Name : g.ToString());
        return _s.Ask(q);
    }

    public int BuyResponse(TradeOffer offer) => _s.Ask(OfferMessage(offer));

    private GameMessage OfferMessage(TradeOffer offer) =>
        new GameMessage(GameMessageKind.Question, offer.Key, H.CurrentPlayer) { Payload = offer }
            .S(0, offer.Goods >= 0 && offer.Goods < _s.Rules.Cargo.Count ? _s.Rules.Cargo[offer.Goods].Name : null)
            .N(0, offer.Amount).N(1, offer.Price).N(2, offer.Second);

    // ---------------------------------------------------------------- helpers

    private int SettlementAt(int x, int y)
    {
        for (int i = 0; i < State.Settlements.Count; i++)
            if (State.Settlements[i].X == x && State.Settlements[i].Y == y) return i;
        return -1;
    }

    private int ColonyOwner(int colony) =>
        colony >= 0 && colony < State.Colonies.Count ? (int)State.Colonies[colony].Owner : -1;

    /// <summary>Moves the native module's queued notifications (NativeContext.Messages) into the session queue.</summary>
    internal void DrainNatives() => _s.DrainModuleEvents();
}

/// <summary>The colony turn's calls into other modules (market, congress, sight, combat).</summary>
public sealed class SessionColonyHooks : ColonyHooks
{
    private readonly GameSession _s;

    internal SessionColonyHooks(GameSession session) => _s = session;

    /// <summary>Fort fire on adjacent enemy ships (combat module).</summary>
    public override void FortFire(ColonyContext context, int colony) => _s.Combat.FortFire(_s, context, colony);

    /// <summary>The Europe bid less one (EuropeMarket.SellPrice).</summary>
    public override int SalePrice(ColonyContext context, Nation nation, int goods) =>
        (int)nation is >= 0 and < GameState.PlayerCount ? _s.Market.SellPrice((int)nation, goods) : 0;

    /// <summary>A sale moves the market (EuropeMarket.RecordSale).</summary>
    public override void GoodsSold(ColonyContext context, Nation nation, int goods, int amount)
    {
        if ((int)nation is >= 0 and < GameState.PlayerCount) _s.Market.RecordSale((int)nation, goods, amount);
    }

    /// <summary>Bells feed the Continental Congress (CongressLogic.BellsAdded).</summary>
    public override void BellsProduced(ColonyContext context, Nation nation, int bells)
    {
        if ((int)nation is >= 0 and < GameState.PlayerCount) _s.Congress.BellsAdded((int)nation, bells);
    }

    /// <summary>A unit built in a colony explores around itself (UnitSight.Reveal).</summary>
    public override void UnitCreated(ColonyContext context, int unit) => _s.Sight.Reveal(unit);

    /// <summary>The colony's surroundings are revealed to the nation (CongressLogic.RevealAround).</summary>
    public override void RevealColony(ColonyContext context, int nation, int colony) => _s.Congress.RevealAround(colony, nation);

    /// <summary>FUN_0004f87c: native land claims around the colony (<see cref="ColonyLandClaims.Compute"/>).</summary>
    public override void NativeLandClaim(ColonyContext context, int colony) => _s.LandClaims?.Compute(colony);

    public override void Reseed(ColonyContext context) => context.Random.Randomize(_s.Ticks());
}
