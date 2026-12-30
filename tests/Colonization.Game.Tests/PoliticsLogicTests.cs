using Colonization.Game.Logic;
using Colonization.Game.Logic.Politics;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Rules;

namespace Colonization.Game.Tests;

public class PoliticsLogicTests
{
    private static readonly Lazy<GameRules> RealRules = new(() => GameRules.Load(RulesData.Assets("ENG")));

    private sealed class FakeUi : IPoliticsUi
    {
        public readonly List<PoliticsEvent> Events = [];
        public readonly Queue<int> Answers = new();
        public int DefaultAnswer = 1;

        public void Show(PoliticsEvent e) => Events.Add(e);

        public int Ask(PoliticsEvent e)
        {
            Events.Add(e);
            return Answers.Count > 0 ? Answers.Dequeue() : DefaultAnswer;
        }

        public IEnumerable<string> Keys => Events.Select(e => e.Key);
    }

    private sealed class Fixture
    {
        public readonly GameState State = new();
        public readonly FakeUi Ui = new();
        public readonly PoliticsContext Ctx;

        public Fixture(Difficulty difficulty = Difficulty.Conquistador, ushort seed = 1)
        {
            State.Players[0].Control = PlayerControl.Human;
            for (var i = 1; i < 4; i++) State.Players[i].Control = PlayerControl.Computer;
            for (var i = 0; i < 4; i++)
            {
                State.Players[i].LeaderName = "Leader " + i;
                State.Players[i].CountryName = "Country " + i;
            }
            State.Header.Difficulty = difficulty;
            State.Header.Year = 1600;
            State.Header.GameFlags = 0;
            State.Header.Words49E[0] = 1;
            Ctx = new PoliticsContext(State, RealRules.Value, new GameRandom(seed), Ui);
        }

        public Colony Colony(int owner = 0, bool coastal = false, int pop = 1)
        {
            var c = new Colony { X = (byte)(10 + State.Colonies.Count * 3), Y = 10, Owner = (Nation)owner, Population = (byte)pop };
            if (coastal) c.Flags |= 0x40;
            c.Name = "Colony" + State.Colonies.Count;
            State.Colonies.Add(c);
            return c;
        }
    }

    [RulesDataFact]
    public void CongressCostFollowsFatherCountDifficultyAndEra()
    {
        var f = new Fixture(Difficulty.Discoverer);
        var congress = new CongressLogic(f.Ctx);
        f.State.Header.Year = 1500;
        Assert.Equal(24, congress.Cost(0)); // (48 + 1) >> 1 for the first father

        f.State.Header.Difficulty = Difficulty.Conquistador;
        f.State.Header.Year = 1650;
        f.State.Nations[0].FatherCount = 3;
        Assert.Equal(721, congress.Cost(0)); // base 80 → 120 → 180; 4 × 180 + 1

        f.State.Header.Difficulty = Difficulty.Explorer;
        f.State.Header.Year = 1500;
        f.State.Nations[1].FatherCount = 2;
        Assert.Equal(313, congress.Cost(1)); // computer: (14 − 1) × 8 = 104; 3 × 104 + 1

        f.State.Header.Difficulty = Difficulty.Viceroy;
        f.State.Header.GameFlags = GameFlagBits.Declared;
        Assert.Equal(8000, congress.Cost(0)); // 1500 × 4 + 2000
    }

    [RulesDataFact]
    public void CandidatesAreUnownedFathersOfEachTypeAndDeterministic()
    {
        var a = new Fixture(seed: 1234);
        var b = new Fixture(seed: 1234);
        a.State.Nations[0].SetFather((FoundingFather)0, true);
        b.State.Nations[0].SetFather((FoundingFather)0, true);
        var ca = new CongressLogic(a.Ctx).Candidates(0);
        var cb = new CongressLogic(b.Ctx).Candidates(0);
        Assert.Equal(ca, cb);
        for (var t = 0; t < CongressLogic.TypeCount; t++)
        {
            if (ca[t] < 0) continue;
            var info = RealRules.Value.Fathers[ca[t]];
            Assert.Equal(t, info.Type);
            Assert.NotEqual(0, ca[t]);
            Assert.NotEqual(0, info.WeightForYear(1600));
        }
    }

    [RulesDataFact]
    public void OnlyRemainingFatherOfATypeIsAlwaysOffered()
    {
        var f = new Fixture(seed: 77);
        var fathers = RealRules.Value.Fathers;
        var ofType = fathers.Where(x => x.Type == 0 && x.WeightForYear(1600) != 0).Select(x => x.Index).ToList();
        foreach (var i in ofType.Skip(1)) f.State.Nations[0].SetFather((FoundingFather)i, true);
        Assert.Equal(ofType[0], new CongressLogic(f.Ctx).Candidates(0)[0]);
    }

    [RulesDataFact]
    public void ComputerPicksFiveWhenAllFathersOwned()
    {
        var f = new Fixture();
        f.State.Nations[1].FatherCount = 25;
        Assert.Equal(5, new CongressLogic(f.Ctx).AiPick(1));
    }

    [Fact]
    public void SortByKeyIsAscending()
    {
        byte[] items = [0, 1, 2, 3];
        ushort[] keys = [30, 10, 40, 20];
        IndependenceLogic.SortByKey(items, keys, 4);
        Assert.Equal(new byte[] { 1, 3, 0, 2 }, items);
        Assert.Equal(new ushort[] { 10, 20, 30, 40 }, keys);
    }

    [RulesDataFact]
    public void ForceKindUnitTypesFollowDeclarationAndControl()
    {
        var f = new Fixture();
        Assert.Equal(UnitType.Dragoon, IndependenceLogic.UnitForForceKind(f.Ctx, IndependenceLogic.Regulars, 0));
        Assert.Equal(UnitType.Regular, IndependenceLogic.UnitForForceKind(f.Ctx, IndependenceLogic.Regulars, 1));
        Assert.Equal(UnitType.Cavalry, IndependenceLogic.UnitForForceKind(f.Ctx, IndependenceLogic.Cavalry, 1));
        Assert.Equal(UnitType.ManOWar, IndependenceLogic.UnitForForceKind(f.Ctx, IndependenceLogic.ManOWars, 0));
        f.State.Header.GameFlags = GameFlagBits.Declared;
        Assert.Equal(UnitType.ContinentalArmy, IndependenceLogic.UnitForForceKind(f.Ctx, IndependenceLogic.Regulars, 0));
        Assert.Equal(UnitType.ContinentalCavalry, IndependenceLogic.UnitForForceKind(f.Ctx, IndependenceLogic.Cavalry, 0));
    }

    [RulesDataFact]
    public void RoyalForceGrowsByTheMissingKind()
    {
        var f = new Fixture(Difficulty.Discoverer);
        var king = new KingLogic(f.Ctx);
        f.State.Header.Year = 1500;
        f.State.Nations[0].Long22 = 1700;
        Assert.Equal(-1, king.GrowRoyalForce(0));
        Assert.Equal(1710, f.State.Nations[0].Long22);

        f.State.Nations[0].Long22 = 1795;
        f.State.Header.RoyalForce[0] = 10;
        Assert.Equal(IndependenceLogic.ManOWars, king.GrowRoyalForce(0)); // ships < (10 + 5)/10 wins over the rest
        Assert.Equal(1, f.State.Header.RoyalForce[2]);
        Assert.Equal(5, f.State.Nations[0].Long22);
        Assert.Contains("KINGBUY", f.Ui.Keys);

        short[] balanced = [10, 4, 2, 2];
        balanced.CopyTo(f.State.Header.RoyalForce, 0);
        f.State.Nations[0].Long22 = 1800;
        Assert.Equal(IndependenceLogic.Regulars, king.GrowRoyalForce(0));
        Assert.Equal(11, f.State.Header.RoyalForce[0]);

        f.State.Header.GameFlags = GameFlagBits.Declared;
        Assert.Equal(-1, king.GrowRoyalForce(0));
    }

    [RulesDataFact]
    public void TaxEventsOnlyOnTheirTurnsAndRecordTheChange()
    {
        var f = new Fixture(seed: 4242);
        var king = new KingLogic(f.Ctx);
        f.Colony();
        f.State.Reports.ColoniesPerNation[0] = 1;
        f.State.Header.Year = 1500;
        f.State.Header.Turn = 35;
        Assert.False(king.TaxEvent(0));
        f.State.Header.Turn = 36; // period 18 at Conquistador before 1600
        f.State.Nations[0].TaxRate = 10;
        f.State.Nations[0].Gold = 5000;
        var before = f.State.Nations[0].TaxRate;
        Assert.True(king.TaxEvent(0));
        var e = Assert.Single(f.Ui.Events);
        Assert.Contains(e.Key, KingLogic.TaxEventKeys);
        Assert.Equal(before + f.State.Nations[0].Words0C[2], f.State.Nations[0].TaxRate);
    }

    [RulesDataFact]
    public void TaxRefusalHoldsATeaParty()
    {
        var f = new Fixture(seed: 9);
        var king = new KingLogic(f.Ctx);
        var c = f.Colony(coastal: true);
        c.Stock[(int)Goods.Furs] = 80;
        f.State.Nations[0].TradeTotals[16 + (int)Goods.Furs] = 10000;
        f.State.Reports.ColoniesPerNation[0] = 1;
        f.State.Header.Year = 1500;
        f.State.Header.Turn = 36;
        f.State.Nations[0].TaxRate = 20;
        f.Ui.DefaultAnswer = 2;
        for (ushort s = 1; s < 500; s++)
        {
            f.Ctx.Random.Seed = s;
            f.Ui.Events.Clear();
            c.Stock[(int)Goods.Furs] = 80;
            var rate = f.State.Nations[0].TaxRate;
            if (!king.TaxEvent(0) || f.State.Nations[0].Words0C[2] <= 0 || !f.Ui.Keys.Contains("TEAPARTY")) continue;
            Assert.Equal(rate, f.State.Nations[0].TaxRate);
            Assert.Equal("TAXOPTIONS", f.Ui.Events[0].OptionsKey);
            return;
        }
        Assert.Fail("no tax raise found");
    }

    [RulesDataFact]
    public void DeclareMenuNeedsHalfTheColonistsAndOnlyOnce()
    {
        var f = new Fixture();
        var ind = new IndependenceLogic(f.Ctx);
        f.State.Header.Word4AC = 49;
        Assert.False(ind.DeclareMenu());
        var e = Assert.Single(f.Ui.Events);
        Assert.Equal("TOOTORY", e.Key);
        Assert.Equal(49, e.Numbers[0]);

        f.State.Header.Word4AC = 50;
        f.Ui.DefaultAnswer = 1;
        Assert.False(ind.DeclareMenu());
        Assert.Equal("DECLARE", f.Ui.Events[^1].Key);
        Assert.False(f.Ctx.Declared);

        f.State.Header.GameFlags = GameFlagBits.Declared;
        Assert.False(ind.DeclareMenu());
        Assert.Equal("ALREADYREVOLUTION", f.Ui.Events[^1].Key);
    }

    [RulesDataFact]
    public void ColonyDefenseCountsMusketsAndFortifications()
    {
        var f = new Fixture();
        var c = f.Colony();
        c.Stock[(int)Goods.Muskets] = 150;
        var ind = new IndependenceLogic(f.Ctx);
        Assert.Equal(3, ind.ColonyDefense(0));
        c.SetBuilding(Building.Fort, true);
        Assert.Equal(4, ind.ColonyDefense(0));
        c.SetBuilding(Building.Fortress, true);
        Assert.Equal(6, ind.ColonyDefense(0));
    }

    [RulesDataFact]
    public void CalendarSwitchesToTwoSeasonsIn1600()
    {
        var f = new Fixture();
        var cal = new CalendarLogic(f.Ctx);
        var h = f.State.Header;
        h.Year = 1599;
        Assert.True(cal.AdvanceTurn());
        Assert.Equal((1600, Season.Spring, 1), (h.Year, h.Season, (int)h.Turn));
        Assert.Empty(f.Ui.Events);

        Assert.False(cal.AdvanceTurn());
        Assert.Equal((1600, Season.Autumn), (h.Year, h.Season));
        Assert.Equal(CalendarLogic.TimeChangeKey, Assert.Single(f.Ui.Events).Key);

        Assert.True(cal.AdvanceTurn());
        Assert.Equal((1601, Season.Spring), (h.Year, h.Season));
        Assert.Single(f.Ui.Events);

        h.Words49E[0] = 0;
        Assert.False(cal.AdvanceTurn());
        Assert.Equal(3, h.Turn);
    }

    [RulesDataFact]
    public void ScoreAddsColonistsGoldFathersRebelsAndPenalties()
    {
        var f = new Fixture(Difficulty.Explorer);
        var c = f.Colony(pop: 3);
        c.Specialties[0] = (byte)Job.NotApplicable;     // +2
        c.Specialties[1] = (byte)Job.IndenturedServant; // +1
        c.Specialties[2] = (byte)Job.Farmer;            // +4
        var n = f.State.Nations[0];
        n.Gold = 2500;
        n.SetFather((FoundingFather)3, true);
        n.SetFather((FoundingFather)7, true);
        n.Byte18 = 3;
        f.State.Header.Word4AC = 40;

        var s = new ScoreLogic(f.Ctx).Score();
        Assert.Equal((7, 2, 10, -6, 40), (s.Colonists, s.Gold, s.Fathers, s.Debt, s.Rebels));
        Assert.Equal(53, s.Total);

        f.State.Header.GameFlags = GameFlagBits.Won;
        f.State.Header.Byte483 = 17;
        f.State.Header.Byte484 = 76;
        f.State.Nations[1].Flags |= 4;
        s = new ScoreLogic(f.Ctx).Score();
        Assert.Equal(8, s.EarlyIndependence);
        Assert.Equal(1, s.IndependentNations);
        Assert.Equal(61 * 12 >> 3, s.Total);
    }

    [RulesDataFact]
    public void ScoredUnitsReuseTheLastSpecialtyUnlessTheyShowAPlainIcon()
    {
        var f = new Fixture();
        f.State.Units.Add(new Unit { Type = UnitType.Pioneer, Specialty = Job.Criminal, NationByte = 0 }); // +1
        f.State.Units.Add(new Unit { Type = UnitType.Colonist, Specialty = Job.Farmer, NationByte = 0 });  // stale: +1
        f.State.Units.Add(new Unit { Type = UnitType.Pioneer, Specialty = Job.Pioneer, NationByte = 0 });  // expert icon: stale +1
        f.State.Units.Add(new Unit { Type = UnitType.Caravel, NationByte = 0 });                          // not a person
        f.State.Units.Add(new Unit { Type = UnitType.Pioneer, Specialty = Job.Criminal, NationByte = 1 }); // other nation
        Assert.Equal(3, new ScoreLogic(f.Ctx).Score().Colonists);
    }

    [Theory]
    [InlineData(91, 1, 2, 2)]
    [InlineData(1000, 4, 50, 16)]
    [InlineData(5000, 4, -78, -1)] // 16-bit product wraps: 50000 → -15536
    [InlineData(0, 2, 0, -1)]
    public void RatingAndTitle(int score, int difficulty, int rating, int title)
    {
        var r = ScoreLogic.Rate(score, difficulty);
        Assert.Equal(rating, r.Rating);
        Assert.Equal(title, r.Title);
    }

    [RulesDataFact]
    public void FinalScoreShowsExploitsAndEntersTheHallOfFame()
    {
        var f = new Fixture(Difficulty.Viceroy);
        f.State.Players[0].LeaderName = "Peter Stuyvesant";
        f.State.Header.Word4AC = 90;
        f.State.Header.Year = 1776;
        f.State.Header.GameFlags = GameFlagBits.Declared;
        var (entry, row) = new ScoreLogic(f.Ctx).FinalScore();
        var e = Assert.Single(f.Ui.Events);
        Assert.Equal("EXPLOITS", e.Key);
        Assert.Equal("Stuyvesant", e.Strings[1]);
        Assert.Equal(ScoreLogic.Rate(90, 4).Rating, e.Numbers[0]);
        Assert.Equal(0, row);
        Assert.Equal(("Peter Stuyvesant", (short)90, (short)1, (short)0, (short)1776), (entry.Name, entry.Score, entry.Free, entry.President, entry.Year));
        Assert.Same(entry, f.Ctx.HallOfFame.Entries[0]);
    }

    [RulesDataFact]
    public void FinalScoreRecordsTheEntryInHallFameDat()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "hof-" + Guid.NewGuid().ToString("N"));
        try
        {
            var earlier = new Logic.NewGame.HallOfFame();
            earlier.Insert(new Logic.NewGame.HallOfFameEntry { Name = "Earlier", Rating = 5000, Score = 500 });
            Assert.True(earlier.Save(dir));
            var f = new Fixture();
            f.State.Players[0].LeaderName = "Peter Stuyvesant";
            f.Ctx.HallOfFameDirectory = dir;
            var (_, row) = new ScoreLogic(f.Ctx).FinalScore();
            var saved = Logic.NewGame.HallOfFame.Load(dir);
            Assert.Equal("Earlier", saved.Entries[0].Name);
            Assert.Equal(1, row);
            Assert.Equal("Peter Stuyvesant", saved.Entries[1].Name);
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [RulesDataFact]
    public void LosingAllColoniesAfter1600EndsTheGame()
    {
        var f = new Fixture();
        var r = new EndGameLogic(f.Ctx).CheckEnd();
        Assert.Equal(EndCheckResult.Lost, r);
        Assert.Equal("LOSENOCOLONIES", f.Ui.Events[0].Key);
        Assert.Equal("Leader 0", f.Ui.Events[0].Strings[1]);
        Assert.DoesNotContain("SCORED", f.Ui.Keys);
        Assert.Equal(0, f.State.Header.Words49E[0]);
        Assert.True(f.Ctx.HasFlag(GameFlagBits.Scored));
        Assert.Equal(0, f.Ctx.HallOfFame.Entries[0].Nation);

        var g = new Fixture();
        g.State.Header.Year = 1599;
        Assert.Equal(EndCheckResult.Continue, new EndGameLogic(g.Ctx).CheckEnd());
    }

    [RulesDataFact]
    public void RetirementWarningsAndRetirement()
    {
        var f = new Fixture();
        f.Colony(pop: 2);
        f.Colony(pop: 5);
        f.State.Header.Year = 1790;
        var end = new EndGameLogic(f.Ctx);
        Assert.Equal(EndCheckResult.Continue, end.CheckEnd());
        Assert.Equal("SOONRETIRING0", Assert.Single(f.Ui.Events).Key);

        f.Ui.Events.Clear();
        f.State.Header.Year = 1800;
        f.State.Header.Season = Season.Autumn;
        f.Ui.Answers.Enqueue(2); // SCORED: keep playing
        Assert.Equal(EndCheckResult.Retired, end.CheckEnd());
        var retiring = f.Ui.Events.First(e => e.Key == "RETIRING");
        Assert.Equal("Colony1", retiring.Strings[2]);
        Assert.Equal("SCORED", f.Ui.Events[^1].Key);
        Assert.Equal(1, f.State.Header.Words49E[0]);
        Assert.True(f.Ctx.HasFlag(GameFlagBits.Scored));

        f.Ui.Events.Clear();
        Assert.Equal(EndCheckResult.Continue, end.CheckEnd()); // already scored
        Assert.Empty(f.Ui.Events);
    }

    [RulesDataFact]
    public void DeclaredPlayerRetiresIn1850WithRetiring2()
    {
        var f = new Fixture();
        f.Ctx.RefNation = 1;
        f.Colony(coastal: true);
        f.Colony(coastal: true);
        f.Colony(coastal: true);
        f.Colony(owner: 1);
        f.State.Reports.ColoniesPerNation[1] = 1;
        f.State.Header.GameFlags = GameFlagBits.Declared;
        f.State.Header.Year = 1850;
        Assert.Equal(EndCheckResult.Retired, new EndGameLogic(f.Ctx).CheckEnd());
        Assert.Contains("RETIRING2", f.Ui.Keys);
        Assert.Equal(0, f.State.Header.Words49E[0]);
    }

    [RulesDataFact]
    public void WarOfIndependenceIsWonWhenTheRefIsBeaten()
    {
        var f = new Fixture();
        f.Ctx.RefNation = 1;
        f.Colony();
        f.State.Header.GameFlags = GameFlagBits.Declared;
        f.State.Header.RoyalForce[0] = 3;
        var end = new EndGameLogic(f.Ctx);
        Assert.Equal(EndCheckResult.Won, end.CheckEnd());
        Assert.Equal("WINNING", f.Ui.Events[0].Key);
        Assert.True(f.Ctx.HasFlag(GameFlagBits.Won));
        Assert.True(f.Ctx.ScoringPending);

        f.Ui.Answers.Enqueue(1);
        Assert.False(end.RunPendingScoring());
        Assert.Equal(1, f.State.Header.Word47E);
        Assert.Equal("SCORED", f.Ui.Events[^1].Key);
        Assert.False(f.Ctx.ScoringPending);
    }

    [RulesDataFact]
    public void RefStillInTheFieldBlocksVictory()
    {
        var f = new Fixture();
        f.Ctx.RefNation = 1;
        f.Colony(coastal: true);
        f.Colony(coastal: true);
        f.Colony(coastal: true);
        f.State.Header.GameFlags = GameFlagBits.Declared;
        f.State.Header.RoyalForce[0] = 2;
        f.State.Header.RoyalForce[1] = 1;
        f.State.Header.RoyalForce[3] = 1; // 2 + 1 + 1 = 4 left in Europe
        Assert.Equal(EndCheckResult.Continue, new EndGameLogic(f.Ctx).CheckEnd());
        Assert.Empty(f.Ui.Events);
    }

    [RulesDataFact]
    public void LosingPortsWarnsThenLoses()
    {
        var f = new Fixture();
        f.Ctx.RefNation = 1;
        f.State.Reports.ColoniesPerNation[1] = 1;
        f.State.Header.GameFlags = GameFlagBits.Declared;
        f.Colony(coastal: true);
        f.Colony(coastal: true);
        f.Colony();
        var end = new EndGameLogic(f.Ctx);
        Assert.Equal(EndCheckResult.Continue, end.CheckEnd());
        var warn = Assert.Single(f.Ui.Events);
        Assert.Equal("WARN1", warn.Key);
        Assert.Equal(2, warn.Numbers[0]);
        Assert.Equal(3, warn.Numbers[1]);

        f.Ui.Events.Clear();
        f.State.Colonies[0].Flags = 0;
        f.State.Colonies[1].Flags = 0;
        Assert.Equal(EndCheckResult.Lost, end.CheckEnd());
        Assert.Equal("LOSING1", f.Ui.Events[0].Key);
        Assert.Equal(0, f.State.Header.Words49E[0]);

        var g = new Fixture();
        g.Ctx.RefNation = 1;
        g.State.Reports.ColoniesPerNation[1] = 1;
        g.State.Header.GameFlags = GameFlagBits.Declared;
        for (var i = 0; i < 3; i++) g.Colony(coastal: true);
        g.State.Reports.PerNation806AC[1][1] = 99;
        g.State.Reports.PerNation806AC[1][0] = 9; // REF share 100·100/110 = 90 %
        Assert.Equal(EndCheckResult.Lost, new EndGameLogic(g.Ctx).CheckEnd());
        Assert.Equal("LOSING3", g.Ui.Events[0].Key);
    }

    [RulesDataFact]
    public void OtherNationsGainIndependenceWhenEnoughColonistsSupportIt()
    {
        var f = new Fixture(Difficulty.Discoverer); // threshold (4 − 0)·10 + 40 = 80
        f.Colony();
        var n2 = f.State.Nations[2];
        f.State.Reports.PerNation806AC[2][2] = 100;
        n2.RebelPercent = 65;
        var end = new EndGameLogic(f.Ctx);
        end.CheckEnd();
        var might = Assert.Single(f.Ui.Events);
        Assert.Equal("OTHERMIGHT", might.Key);
        Assert.Equal((65, 100, 80), (might.Numbers[0], might.Numbers[1], might.Numbers[2]));
        Assert.Equal(65, n2.Bytes1A[0]);

        f.Ui.Events.Clear();
        n2.RebelPercent = 59;
        end.CheckEnd();
        Assert.Equal("OTHERLESS", Assert.Single(f.Ui.Events).Key);

        f.Ui.Events.Clear();
        n2.RebelPercent = 80;
        end.CheckEnd();
        var granted = Assert.Single(f.Ui.Events);
        Assert.Equal("OTHERGRANTED", granted.Key);
        Assert.Equal("Country 2", granted.Strings[1]);
        Assert.Equal(RealRules.Value.Nations[2].IndependentName, f.State.Players[2].CountryName);
        Assert.Equal(4, n2.Flags & 4);

        f.Ui.Events.Clear();
        end.CheckEnd();
        Assert.Empty(f.Ui.Events);
    }
}
