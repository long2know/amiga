using Colonization.Game.Logic;
using Colonization.Game.Logic.Combat;
using Colonization.Game.Logic.Game;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Rules;
using Colonization.Game.Tests.Ui;
using Colonization.Game.World;

namespace Colonization.Game.Tests;

public class CombatLogicTests
{
    private static readonly Lazy<GameRules> RealRules = new(() => GameRules.Load(RulesData.Assets("ENG")));

    private sealed class Fixture
    {
        public readonly GameSession S;
        public readonly CombatEngine E;
        public readonly AutoDecisions Answers = new();

        public Fixture(ushort seed = 1, Difficulty diff = Difficulty.Conquistador, byte terrain = TerrainCodes.Grassland)
        {
            var st = new GameState();
            st.Players[0].Control = PlayerControl.Human;
            for (int i = 1; i < 4; i++) st.Players[i].Control = PlayerControl.Computer;
            st.Header.Difficulty = diff;
            st.Header.ViewNation = 0;
            st.Header.HumanNation = 0;
            st.Header.CurrentPlayer = 0;
            st.Header.GameFlags = 0;
            st.Header.Turn = 100;
            var map = new WorldMap(st.Map);
            for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                map.SetRaw(x, y, x >= 30 ? (byte)TerrainCodes.Ocean : terrain);
            S = new GameSession(st, RealRules.Value, new GameRandom(seed), new GameSessionOptions
            {
                Decisions = Answers, Combat = new GameCombat(),
                Ticks = () => seed * 7919L,   // FUN_00040402 reseeds from the timer
            });
            E = ((GameCombat)S.Combat).EngineFor(S);
        }

        public GameState St => S.State;

        public int Unit(UnitType type, int nation, int x, int y) => S.EuropeStacks.Create(S.Rules, type, nation, x, y);

        public int Village(Tribe tribe, int x, int y)
        {
            int s = S.Natives.CreateSettlement((int)tribe + 4, x, y);
            St.Reports.Data80922[(int)tribe]++;
            return s;
        }

        public int Colony(int nation, int x, int y) => S.Founding.Found(nation, x, y, -1, "Testville");
    }

    /// <summary>Tries seeds until <paramref name="ok"/> holds for a fresh fixture's fight.</summary>
    private static (Fixture F, CombatResult R, T Ctx) Find<T>(Func<Fixture, T> setup, Func<Fixture, T, CombatResult> fight,
        Func<Fixture, T, CombatResult, bool> ok, Difficulty diff = Difficulty.Conquistador)
    {
        for (ushort seed = 1; seed < 500; seed++)
        {
            var f = new Fixture(seed, diff);
            var ctx = setup(f);
            var r = fight(f, ctx);
            if (ok(f, ctx, r)) return (f, r, ctx);
        }
        throw new InvalidOperationException("no seed produced the requested outcome");
    }

    // ---------------------------------------------------------------- strength

    [RulesDataFact]
    public void VeteranSoldierStrengthIsOneAndAHalfTimes()
    {
        var f = new Fixture();
        int u = f.Unit(UnitType.Soldier, 1, 10, 10);
        Assert.Equal(16, f.E.Strength(u, true));
        f.St.Units[u].Specialty = Job.Soldier;
        Assert.Equal(24, f.E.Strength(u, true));
        Assert.Equal(0x0003, f.E.AttackFlags & 0x0003);
    }

    [RulesDataFact]
    public void DamagedArtilleryLosesTwoAndShipsLoseOnePerHold()
    {
        var f = new Fixture();
        int art = f.Unit(UnitType.Artillery, 1, 10, 10);
        Assert.Equal(f.E.AttackOf((int)UnitType.Artillery) * 8, f.E.Strength(art, true));
        f.St.Units[art].Byte04 |= 0x80;
        Assert.Equal((f.E.AttackOf((int)UnitType.Artillery) - 2) * 8, f.E.Strength(art, true));

        int ship = f.Unit(UnitType.Frigate, 1, 31, 10);
        int full = f.E.Strength(ship, false);
        f.St.Units[ship].HoldCount = 2;
        Assert.Equal(full - 2, f.E.Strength(ship, false));
        Assert.Equal(0x0004, f.E.DefenceFlags & 0x0004);
    }

    [RulesDataFact]
    public void FortifiedDefenderGetsFiftyPercent()
    {
        var f = new Fixture();
        int def = f.Unit(UnitType.Soldier, 2, 10, 10);
        int att = f.Unit(UnitType.Soldier, 1, 11, 10);
        Assert.Equal(16, f.E.Defence(def, att));
        f.St.Units[def].Orders = UnitOrders.Fortified;
        Assert.Equal(24, f.E.Defence(def, att));
        Assert.NotEqual(0, f.E.DefenceFlags & 0x2000);
    }

    [RulesDataFact]
    public void ColonyStockadeAddsFiftyPercentPerLevel()
    {
        var f = new Fixture();
        int c = f.Colony(2, 10, 10);
        int def = f.Unit(UnitType.Soldier, 2, 10, 10);
        int att = f.Unit(UnitType.Soldier, 1, 11, 10);
        Assert.Equal(24, f.E.Defence(def, att));              // colony: +50 %
        f.St.Colonies[c].SetBuilding(Building.Stockade, true);
        Assert.Equal(32, f.E.Defence(def, att));              // stockade: +100 %
        Assert.NotEqual(0, f.E.DefenceFlags & 0x0040);
    }

    [RulesDataFact]
    public void NativeAttackInRoughTerrainGetsAmbushBonus()
    {
        var f = new Fixture();
        int forest = Enumerable.Range(0, f.S.Rules.Terrain.Count).First(t => f.S.Rules.Terrain[t].DefenseBonus > 0 && t < 24);
        f.S.Map.SetRaw(10, 10, (byte)forest);
        int bonus = f.S.Rules.Terrain[forest].DefenseBonus;
        int def = f.Unit(UnitType.Colonist, 1, 10, 10);
        int brave = f.Unit(UnitType.Braves, (int)Tribe.Sioux + 4, 11, 10);
        f.E.Defence(def, brave);
        Assert.Equal(bonus, f.E.Ambush);
        Assert.NotEqual(0, f.E.AttackFlags & 0x0080);

        // A European attacker instead faces the terrain bonus.
        int sol = f.Unit(UnitType.Soldier, 2, 11, 10);
        Assert.Equal(8 * (bonus + 4) >> 2, f.E.Defence(def, sol));
        Assert.Equal(0, f.E.Ambush);
    }

    [RulesDataFact]
    public void OddsFollowTheOriginalFormula()
    {
        var f = new Fixture();
        int def = f.Unit(UnitType.Colonist, 2, 10, 10);
        int att = f.Unit(UnitType.Soldier, 1, 11, 10);
        var r = f.E.Resolve(att, 10, 10, false, false);
        Assert.Equal(CombatOutcome.Odds, r.Outcome);
        Assert.Equal(def, r.Defender);
        // 16 × 1.5 = 24 against 8 halved (armed vs. unarmed) = 4: (24 × 8) / 5.
        Assert.Equal(24, r.AttackStrength);
        Assert.Equal(4, r.DefenceStrength);
        Assert.Equal(38, r.Odds);
        Assert.Equal(0, f.St.Units[att].Byte05);                // odds do not spend moves
    }

    [RulesDataFact]
    public void HumanGetsDifficultyBonus()
    {
        var f = new Fixture(diff: Difficulty.Discoverer);
        f.Unit(UnitType.Colonist, 2, 10, 10);
        int att = f.Unit(UnitType.Soldier, 0, 11, 10);
        Assert.Equal(24 + 4, f.E.Resolve(att, 10, 10, false, false).AttackStrength);
    }

    [RulesDataFact]
    public void SelectDefenderPrefersTheSoldier()
    {
        var f = new Fixture();
        f.Unit(UnitType.Colonist, 2, 10, 10);
        int sol = f.Unit(UnitType.Soldier, 2, 10, 10);
        f.Unit(UnitType.Colonist, 2, 10, 10);
        int att = f.Unit(UnitType.Soldier, 1, 11, 10);
        Assert.Equal(sol, f.E.SelectDefender(f.S.MapStacks.At(10, 10), att));
    }

    // ---------------------------------------------------------------- outcomes

    [RulesDataFact]
    public void BeatenColonistIsCaptured()
    {
        var (f, r, ctx) = Find(f => (Def: f.Unit(UnitType.Colonist, 2, 10, 10), Att: f.Unit(UnitType.Soldier, 1, 11, 10)),
            (f, c) => f.E.Resolve(c.Att, 10, 10, false, true), (f, c, r) => r.Outcome == CombatOutcome.AttackerWon);
        var u = f.St.Units[ctx.Def];
        Assert.Equal(Nation.France, u.Owner);
        Assert.Equal((11, 10), (u.X, u.Y));
        Assert.True(r.Roll <= r.AttackStrength);
        Assert.Equal(3, f.St.Units[ctx.Att].Byte05);
    }

    [RulesDataFact]
    public void BeatenSoldierIsDemotedAndBeatenDragoonLosesHorses()
    {
        var (f, r, ctx) = Find(f => (Def: f.Unit(UnitType.Soldier, 2, 10, 10), Att: f.Unit(UnitType.Soldier, 1, 11, 10)),
            (f, c) => f.E.Resolve(c.Att, 10, 10, false, true), (f, c, r) => r.Outcome == CombatOutcome.AttackerWon);
        Assert.Equal(UnitType.Colonist, f.St.Units[ctx.Def].Type);
        Assert.Equal((Nation)2, f.St.Units[ctx.Def].Owner);

        var (g, r2, c2) = Find(f => (Def: f.Unit(UnitType.Soldier, 2, 10, 10), Att: f.Unit(UnitType.Dragoon, 1, 11, 10)),
            (f, c) => f.E.Resolve(c.Att, 10, 10, false, true), (f, c, r) => r.Outcome == CombatOutcome.DefenderWon);
        Assert.Equal(UnitType.Soldier, g.St.Units[c2.Att].Type);
        Assert.True(r2.Roll > r2.AttackStrength);
    }

    [RulesDataFact]
    public void ArtilleryIsDamagedThenDestroyed()
    {
        var (f, _, ctx) = Find(f => (Def: f.Unit(UnitType.Artillery, 2, 10, 10), Att: f.Unit(UnitType.Dragoon, 1, 11, 10)),
            (f, c) => f.E.Resolve(c.Att, 10, 10, false, true), (f, c, r) => r.Outcome == CombatOutcome.AttackerWon);
        Assert.NotEqual(0, f.St.Units[ctx.Def].Byte04 & 0x80);
        int before = f.St.Units.Count;
        Assert.True(f.E.LoseUnit(ctx.Def, ctx.Att, false));
        Assert.Equal(before - 1, f.St.Units.Count);
    }

    [RulesDataFact]
    public void WinnerCanBePromotedToVeteran()
    {
        var (f, r, ctx) = Find(f => (Def: f.Unit(UnitType.Soldier, 2, 10, 10), Att: f.Unit(UnitType.Soldier, 1, 11, 10)),
            (f, c) => f.E.Resolve(c.Att, 10, 10, false, true),
            (f, c, r) => r.Outcome == CombatOutcome.AttackerWon && r.AttackerPromoted);
        Assert.Equal(Job.Soldier, f.St.Units[ctx.Att].Specialty);
    }

    [RulesDataFact]
    public void FasterWarshipTargetCanEvade()
    {
        var (f, r, ctx) = Find(f => (Def: f.Unit(UnitType.Merchantman, 2, 31, 10), Att: f.Unit(UnitType.Privateer, 1, 32, 10)),
            (f, c) => f.E.Resolve(c.Att, 31, 10, false, true), (f, c, r) => r.Outcome == CombatOutcome.Evaded);
        Assert.Equal((32, 10), (f.St.Units[ctx.Att].X, f.St.Units[ctx.Att].Y));
        Assert.Equal(UnitType.Merchantman, f.St.Units[ctx.Def].Type);
        Assert.Equal((Nation)2, f.St.Units[ctx.Def].Owner);
    }

    [RulesDataFact]
    public void BeatenShipIsDamagedOrSunk()
    {
        var (f, r, ctx) = Find(f => (Def: f.Unit(UnitType.Caravel, 2, 31, 10), Att: f.Unit(UnitType.Frigate, 1, 32, 10)),
            (f, c) => f.E.Resolve(c.Att, 31, 10, false, true), (f, c, r) => r.Outcome == CombatOutcome.AttackerWon);
        Assert.True(r.ShipDamaged || r.UnitsLost > 0);
    }

    [RulesDataFact]
    public void UndefendedColonyIsCaptured()
    {
        var (f, r, ctx) = Find(f =>
            {
                int c = f.Colony(2, 10, 10);
                f.Colony(2, 20, 20);   // not the nation's last colony
                return (Colony: c, Att: f.Unit(UnitType.Dragoon, 1, 11, 10));
            },
            (f, c) => f.E.Resolve(c.Att, 10, 10, false, true), (f, c, r) => r.Outcome == CombatOutcome.AttackerWon);
        Assert.True(r.TemporaryDefender);
        Assert.True(r.ColonyCaptured);
        Assert.Equal(Nation.France, f.St.Colonies[ctx.Colony].Owner);
        Assert.Equal((10, 10), (f.St.Units[ctx.Att].X, f.St.Units[ctx.Att].Y));
        Assert.DoesNotContain(f.St.Units, u => (int)u.Type == 23);
    }

    [RulesDataFact]
    public void DwellingDefendedByBravesIsBurnedWithTreasure()
    {
        var (f, r, ctx) = Find(f =>
            {
                int s = f.Village(Tribe.Arawak, 10, 10);
                f.St.Settlements[s].Population = 1;
                f.Village(Tribe.Arawak, 20, 20);
                return (Village: s, Att: f.Unit(UnitType.Dragoon, 1, 11, 10));
            },
            (f, c) => f.E.Resolve(c.Att, 10, 10, false, true),
            (f, c, r) => r.Outcome == CombatOutcome.AttackerWon && r.SettlementBurned);
        Assert.True(r.TemporaryDefender);
        Assert.Equal((int)Tribe.Arawak, r.Tribe);
        Assert.Single(f.St.Settlements);
        if (r.Treasure > 0) Assert.Contains(f.St.Units, u => u.Type == UnitType.Treasure && u.Owner == Nation.France);
    }

    [RulesDataFact]
    public void WinningAgainstALargerDwellingKillsOneInhabitant()
    {
        var (f, r, ctx) = Find(f =>
            {
                int s = f.Village(Tribe.Arawak, 10, 10);
                f.St.Settlements[s].Population = 3;
                return (Village: s, Att: f.Unit(UnitType.Dragoon, 1, 11, 10));
            },
            (f, c) => f.E.Resolve(c.Att, 10, 10, false, true), (f, c, r) => r.Outcome == CombatOutcome.AttackerWon);
        Assert.False(r.SettlementBurned);
        Assert.Equal(2, f.St.Settlements[ctx.Village].Population);
    }

    [RulesDataFact]
    public void BravesBeatenAtAColonyRaidIt()
    {
        var (f, r, ctx) = Find(f =>
            {
                int c = f.Colony(1, 10, 10);
                f.Colony(1, 20, 20);
                f.St.Colonies[c].Stock[(int)Goods.Food] = 100;
                f.St.Colonies[c].Stock[(int)Goods.Furs] = 100;
                f.St.Nations[1].Gold = 1000;
                return (Colony: c, Att: f.Unit(UnitType.Braves, (int)Tribe.Sioux + 4, 11, 10));
            },
            (f, c) => f.E.Resolve(c.Att, 10, 10, false, true),
            // 0x541fc: the raid (FUN_00051d84) follows a fight the braves lost at the colony (F_b8 = 0).
            (f, c, r) => r.Outcome == CombatOutcome.DefenderWon && r.Raid != RaidKind.Nothing);
        Assert.False(r.ColonyCaptured);
        Assert.Equal(Nation.France, f.St.Colonies[ctx.Colony].Owner);
        switch (r.Raid)
        {
            case RaidKind.Gold:
                Assert.Equal(1000 - r.RaidAmount, f.St.Nations[1].Gold);
                break;
            case RaidKind.Stores:
                Assert.Equal(100 - r.RaidAmount, f.St.Colonies[ctx.Colony].Stock[r.RaidGoods]);
                break;
        }
    }

    [RulesDataFact]
    public void PartialMovesNeedConfirmationAndScaleTheAttack()
    {
        var f = new Fixture();
        f.Unit(UnitType.Colonist, 2, 10, 10);
        int att = f.Unit(UnitType.Soldier, 0, 11, 10);
        f.St.Units[att].Byte05 = 2;
        f.Answers.Answers["HALF"] = 2;
        var r = f.E.Resolve(att, 10, 10, false, true);
        Assert.Equal(CombatOutcome.Aborted, r.Outcome);
        Assert.Contains("HALF", r.Messages);
        Assert.Equal(5, f.St.Units[att].Byte05);                // the original spends the moves before asking

        f.St.Units[att].Byte05 = 2;

        var odds = f.E.Resolve(att, 10, 10, false, false);
        Assert.Equal((24 + 4 - (int)Difficulty.Conquistador) * 1 / 3, odds.AttackStrength);
        Assert.Equal(0x0008, odds.Flags8270C);
    }

    // ---------------------------------------------------------------- confirmation / diplomacy

    [RulesDataFact]
    public void AttackingNativesAsksOnceAndRaisesTension()
    {
        var f = new Fixture();
        int s = f.Village(Tribe.Sioux, 10, 10);
        int att = f.Unit(UnitType.Soldier, 0, 11, 10);
        int sioux = (int)Tribe.Sioux + 4;
        f.Answers.Answers["WHACKINDIANS"] = 2;
        Assert.False(f.E.ConfirmAttack(att, 10, 10, sioux));
        Assert.Equal(0, f.S.Natives.Tension((int)Tribe.Sioux, 0));

        f.Answers.Answers["WHACKINDIANS"] = 1;
        Assert.True(f.E.ConfirmAttack(att, 10, 10, sioux));
        Assert.NotEqual(0, f.S.Natives.Relation(0, sioux) & 4);
        Assert.Equal(0x100, f.St.Settlements[s].Alarm[0]);
        Assert.True(f.S.Natives.Tension((int)Tribe.Sioux, 0) > 0);

        // Already asked: no question the second time.
        f.Answers.Answers["WHACKINDIANS"] = 2;
        Assert.True(f.E.ConfirmAttack(att, 10, 10, sioux));
    }

    [RulesDataFact]
    public void BreakingAPeaceTreatyIsConfirmedAndEndsIt()
    {
        var f = new Fixture();
        f.Unit(UnitType.Soldier, 2, 10, 10);
        int att = f.Unit(UnitType.Soldier, 0, 11, 10);
        f.S.Natives.SetRelation(0, 2, 0x40 | 1);
        f.S.Natives.SetRelation(2, 0, 0x40);
        f.Answers.Answers["HAVETREATY"] = 1;
        Assert.False(f.E.ConfirmAttack(att, 10, 10, 2));
        f.Answers.Answers["HAVETREATY"] = 2;
        Assert.True(f.E.ConfirmAttack(att, 10, 10, 2));
        Assert.Equal(0, f.S.Natives.Relation(0, 2) & 0x41);
        Assert.Equal(0, f.S.Natives.Relation(2, 0) & 0x40);
        Assert.NotEqual(0, f.S.Natives.Relation(2, 0) & 2);
    }

    // ---------------------------------------------------------------- fort fire / adapter

    [RulesDataFact]
    public void FortFiresOnAdjacentEnemyShips()
    {
        var f = new Fixture();
        int c = f.Colony(1, 29, 10);
        f.St.Colonies[c].SetBuilding(Building.Stockade, true);
        f.St.Colonies[c].SetBuilding(Building.Fort, true);
        Assert.Empty(f.E.FortFire(c));                         // no ship nearby

        int ship = f.Unit(UnitType.Merchantman, 2, 30, 10);
        f.Unit(UnitType.Merchantman, 1, 30, 11);                 // own ships are ignored
        var shots = f.E.FortFire(c);
        var shot = Assert.Single(shots);
        Assert.Equal(ship, shot.Defender);
        Assert.Equal(1 * 1 * 4 * 8 * 3 / 2, shot.AttackStrength);
        Assert.DoesNotContain(f.St.Units, u => (int)u.Type == 23);

        f.S.Natives.SetRelation(1, 2, 0x40);                     // peace: no fire
        Assert.Empty(f.E.FortFire(c));
    }

    [RulesDataFact]
    public void SessionAdapterResolvesAttacks()
    {
        var f = new Fixture();
        f.Unit(UnitType.Colonist, 2, 10, 10);
        int att = f.Unit(UnitType.Soldier, 1, 11, 10);
        Assert.Equal(38, new CombatOdds(f.S).Odds(att, 10, 10));
        f.S.Combat.Attack(f.S, att, 10, 10, false);
        var last = ((GameCombat)f.S.Combat).Last(f.S);
        Assert.Contains(last.Outcome, new[] { CombatOutcome.AttackerWon, CombatOutcome.DefenderWon });
    }

    // ---------------------------------------------------------------- presentation

    [RulesDataFact]
    public void NativeAttackOnTheHumanPlaysWarCryRaidWoodcutOnceAndTheSlide()
    {
        var f = new Fixture();
        int brave = (int)Tribe.Arawak + 4;
        f.Unit(UnitType.Soldier, 0, 10, 10);
        int a1 = f.Unit(UnitType.Braves, brave, 11, 10);
        var r = f.E.Resolve(a1, 10, 10, true, true);
        var p = r.Presentation!;
        Assert.Equal(0x3B + (int)UnitType.Braves, p.WarCry);
        Assert.True(p.ShowRaidWoodcut);
        Assert.True(f.St.Header.GetEventFlag(CombatPresentation.RaidWoodcut));
        Assert.Equal(CombatPresentation.SfxVolley, p.Sound);   // the soldier's attack value is 2
        Assert.Equal((11, 10, 10, 10), (p.FromX, p.FromY, p.X, p.Y));
        Assert.Equal(UnitType.Braves, p.Attacker.Type);
        Assert.True(p.Cloud && p.HasDefender);
        Assert.Equal(0xC0 | CombatPresentation.FlagForeign | CombatPresentation.FlagDefenderOver, p.Flags);
        Assert.Equal([CombatCueKind.Effect, CombatCueKind.Woodcut, CombatCueKind.Effect, CombatCueKind.Animation],
            r.Cues.Take(4).Select(c => c.Kind));
        Assert.Contains(f.S.PendingEvents, m => m.Kind == GameMessageKind.Sound && m.Payload is CombatCue { Animation: { } a } && a == p);

        // Second raid: the woodcut was seen, so the war cry stands for the combat sound.
        int a2 = f.Unit(UnitType.Braves, brave, 11, 10);
        var r2 = f.E.Resolve(a2, 10, 10, true, true);
        Assert.False(r2.Presentation!.ShowRaidWoodcut);
        Assert.Equal(0, r2.Presentation.Sound);
        Assert.Equal([CombatCueKind.Effect, CombatCueKind.Animation], r2.Cues.Take(2).Select(c => c.Kind));
    }

    [RulesDataFact]
    public void CombatSoundFollowsTheUnitsAndHiddenFightsPresentNothing()
    {
        var f = new Fixture();
        f.Unit(UnitType.Colonist, 2, 10, 10);
        int drag = f.Unit(UnitType.Dragoon, 0, 11, 10);
        Assert.Equal(CombatPresentation.SfxCavalry, f.E.Resolve(drag, 10, 10, true, true).Presentation!.Sound);

        var g = new Fixture();
        g.Unit(UnitType.Colonist, 2, 10, 10);
        int art = g.Unit(UnitType.Artillery, 0, 11, 10);
        var ra = g.E.Resolve(art, 10, 10, true, true);
        Assert.Equal(CombatPresentation.SfxCannon, ra.Presentation!.Sound);
        Assert.Equal(0, ra.Presentation.Flags & CombatPresentation.FlagForeign);

        var h = new Fixture();
        h.Unit(UnitType.Colonist, 2, 10, 10);
        int col = h.Unit(UnitType.Soldier, 1, 11, 10);
        var rh = h.E.Resolve(col, 10, 10, false, true);
        Assert.Null(rh.Presentation);
        Assert.Empty(rh.Cues);
    }

    [RulesDataFact]
    public void CapturedColonyPlaysTheWinnersMoveAndVictoryMood()
    {
        var (f, r, _) = Find(f =>
            {
                int c = f.Colony(2, 10, 10);
                f.Colony(2, 20, 20);
                return (Colony: c, Att: f.Unit(UnitType.Dragoon, 0, 11, 10));
            },
            (f, c) => f.E.Resolve(c.Att, 10, 10, true, true), (f, c, r) => r.Outcome == CombatOutcome.AttackerWon);
        Assert.True(r.ColonyCaptured);
        var moves = r.Cues.Where(c => c.Kind == CombatCueKind.Animation).Select(c => c.Animation!).ToList();
        Assert.Equal(2, moves.Count);
        Assert.True(moves[0].Cloud);
        Assert.False(moves[1].Cloud);
        Assert.False(moves[1].HasDefender);
        Assert.Contains(new CombatCue(CombatCueKind.Mood, 4), r.Cues);
        Assert.Contains(new CombatCue(CombatCueKind.Effect, 0x4B), r.Cues);   // the colonist is captured
    }
}

/// <summary>Headless multi-turn game with real combat: the computer powers fight each other and braves attack.</summary>
public class CombatSimTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _out;

    public CombatSimTests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    [UiDataFact]
    public void ComputerPowersAndBravesFightThroughTheCombatEngine()
    {
        var (state, rules, names) = PlaytestWar.NewGame(true, Nation.England, 77);
        var s = PlaytestWar.Session(state, rules, names);
        Assert.IsType<CombatOdds>(s.Ai.Combat);
        for (int a = 1; a < 4; a++)
            for (int b = 1; b < 4; b++)
                if (a != b) state.Nations[a].Relations[b] = (byte)((state.Nations[a].Relations[b] & ~0x60) | 0x20);
        foreach (var t in state.Tribes)
            for (int n = 0; n < 4; n++) t.Tension[n] = 250;

        var fights = new List<CombatResult>();
        void Seen(GameSession g, CombatResult r) { if (g == s) lock (fights) fights.Add(r); }
        GameCombat.Resolved += Seen;
        try { PlaytestWar.PlayPassive(s, 80, new Random(3)); }
        finally { GameCombat.Resolved -= Seen; }

        int ai = fights.Count(r => r.AttackerNation is >= 1 and < 4);
        int braves = fights.Count(r => r.AttackerNation >= 4);
        _out.WriteLine($"fights {fights.Count}: computer powers {ai}, braves {braves}; outcomes " +
                       string.Join(" ", fights.GroupBy(r => r.Outcome).Select(g => $"{g.Key}={g.Count()}")));
        Assert.True(braves > 0, "no brave attacked");
        Assert.True(ai > 0, "no computer power attacked");
        Assert.Contains(fights, r => r.Outcome is CombatOutcome.AttackerWon or CombatOutcome.DefenderWon);
    }

    [UiDataFact]
    public void MapSceneSlidesTheAttackerAndPlaysTheCloud()
    {
        var assets = UiData.Assets;
        var g = new GameState();
        g.Header.HumanNation = 0;
        AmericaMap.Setup(assets, new GameRandom(9), g);
        var rules = GameRules.Load(assets);
        var act = new Colonization.Game.Ui.Screens.Map.BasicMapViewActions(g, rules, new GameRandom(3), ColonyNames.Load(assets));
        var map = act.Map;
        var site = (from y in Enumerable.Range(map.Height / 3, map.Height / 3)
                    from x in Enumerable.Range(10, map.Width - 20)
                    where !map.IsWater(x, y) && !map.IsWater(x - 1, y)
                    select (x, y)).First();
        int def = act.Units.Shared.Create(rules, UnitType.Soldier, 2, site.x - 1, site.y);
        int att = act.Units.Shared.Create(rules, UnitType.Dragoon, 0, site.x, site.y);
        act.Sight.Reveal(att, 4);
        g.Header.CurrentPlayer = 0;
        g.Header.ViewNation = 0;
        g.Header.ActiveUnit = -1;

        var session = new GameSession(g, rules, new GameRandom(5), new GameSessionOptions { Combat = new GameCombat(), Ticks = () => 1 });
        var p = GameCombat.Instance.EngineFor(session).Resolve(att, site.x - 1, site.y, true, true).Presentation!;
        Assert.True(p.Cloud);

        var scene = new Colonization.Game.Ui.Screens.Map.MapScene(g, assets, act);
        var stack = new Colonization.Game.Engine.SceneStack();
        stack.Push(scene);
        var input = new Colonization.Game.Engine.InputState();
        void Tick() { stack.Update(input); input.BeginTick(); }
        void Save(string name)
        {
            var surface = new Colonization.Game.Engine.Surface();
            stack.Render(surface);
            Colonization.Formats.Graphics.PngWriter.WriteIndexed(Path.Combine(UiData.ScreenshotDir(), name + ".png"),
                surface.Image, assets.Palettes.Viceroy.Colors);
        }
        Tick();
        bool done = false;
        scene.PlayCombat(p, () => done = true);
        int total = scene.AnimationTicks(p);
        int slide = total - CombatPresentation.CloudFrames * CombatPresentation.CloudFrameTicks;
        Assert.True(scene.Animating);
        for (int t = 0; t < slide / 2; t++) Tick();
        Save("combat_slide");
        for (int t = slide / 2; t < slide + 8; t++) Tick();
        Save("combat_cloud");
        Assert.True(scene.Animating);
        Assert.False(done);
        for (int t = slide + 8; t <= total; t++) Tick();
        Assert.False(scene.Animating);
        Assert.True(done);
        Save("combat_after");
    }
}
