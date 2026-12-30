using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Screens.Europe;
using Colonization.Game.Ui.Screens.Pedia;

namespace Colonization.Game.Tests;

public class EuropeScreenTests
{
    private const int N = 0;
    private const int Dock = EuropeTiles.Docks + N;

    private static readonly Lazy<GameRules> RealRules = new(() => GameRules.Load(UiData.Assets));
    private static readonly Lazy<GameLabels> RealLabels = new(() => GameLabels.Load(UiData.Assets));

    private static GameRules MakeRules()
    {
        var cargo = new CargoType[GameRules.CargoCount];
        for (int g = 0; g < cargo.Length; g++)
        {
            CargoMarket? m = g < GameRules.MarketCargoCount ? new CargoMarket(3, 5, 1, 19, 2, 10, 10, 0, 0) : null;
            cargo[g] = new CargoType(g, $"Goods{g}", m);
        }
        var units = new UnitTypeInfo[GameRules.UnitCount];
        for (int t = 0; t < units.Length; t++)
        {
            sbyte holds = t switch { 13 => 2, 14 => 4, 15 => 6, 16 => 2, 17 => 4, 18 => 6, _ => 0 };
            sbyte size = t is >= 13 and <= 18 ? (sbyte)6 : (sbyte)1;
            units[t] = new UnitTypeInfo(t, $"Unit{t}", 0, 3, 0, 1, holds, size, 0, 0, 0, 0, 0);
        }
        var jobs = new JobType[GameRules.JobCount];
        for (int j = 0; j < jobs.Length; j++) jobs[j] = new JobType(j, $"Job{j}", $"Expert{j}", 1, 0);
        return new GameRules
        {
            Seasons = [], Terrain = [], OtherNames = [], Resources = [], Nations = [], Difficulties = [],
            Classes = [], Buildings = [], EuropeOffers = [], Scenario = new ScenarioStart("", []), Jobs = jobs,
            Cargo = cargo, Units = units, Orders = [], Actions = [], Values = [], Attitudes = [], Attitudinals = [],
            Levels = [], Tribes = [], ExtraTribeNames = [], FoundingTypes = [], Fathers = [], Colors = UiColors.Defaults,
        };
    }

    private static EuropeActions MakeWorld(GameRules? rules = null, int gold = 5000)
    {
        var state = new GameState();
        state.Players[0].Control = PlayerControl.Human;
        for (int i = 1; i < 4; i++) state.Players[i].Control = PlayerControl.Computer;
        for (int n = 0; n < 4; n++)
            for (int g = 0; g < 16; g++) state.Nations[n].MarketBytes[g] = 10;
        state.Nations[N].Gold = gold;
        state.Header.HintFlags |= 0x20; // TUTORIAL17 already seen
        return new EuropeActions(state, rules ?? MakeRules(), new GameRandom(7), N);
    }

    private static int Add(EuropeActions a, UnitType type, int tile = Dock, Job spec = Job.Colonist)
    {
        int i = a.Stacks.Create(a.Rules, type, N, tile, tile);
        a.Unit(i).Specialty = spec;
        a.Unit(i).Orders = UnitOrders.None;
        return i;
    }

    // ---------------------------------------------------------------- ARMOPTIONS (FUN_0007024e)

    [Fact]
    public void ArmingAColonistBuysFiftyMusketsAtTheAsk()
    {
        var a = MakeWorld();
        int c = Add(a, UnitType.Colonist);
        var choices = a.ArmChoices(c);
        Assert.Equal([ArmOption.Board, ArmOption.ArmMuskets, ArmOption.EquipTools, ArmOption.EquipHorses, ArmOption.Bless, ArmOption.NoChanges],
            choices.Select(x => x.Option));
        // ask = bid 10 + spread 2.
        Assert.Equal(600, choices.Single(x => x.Option == ArmOption.ArmMuskets).Cost);
        Assert.Equal(EuropeActions.SfxArm, a.ApplyArm(c, ArmOption.ArmMuskets));
        Assert.Equal(UnitType.Soldier, a.Unit(c).Type);
        Assert.Equal(4400, a.NationState.Gold);
    }

    [Fact]
    public void SellingHorsesAndToolsPaysTheBid()
    {
        var a = MakeWorld();
        int d = Add(a, UnitType.Dragoon);
        int p = Add(a, UnitType.Pioneer);
        Assert.Equal((450, 1200, 450), a.ArmPrices(d));
        a.ApplyArm(d, ArmOption.SellHorses);
        Assert.Equal(UnitType.Soldier, a.Unit(d).Type);
        Assert.Equal(5450, a.NationState.Gold);
        Assert.Equal(900, a.ArmPrices(p).Tools);
        a.ApplyArm(p, ArmOption.SellTools);
        Assert.Equal(UnitType.Colonist, a.Unit(p).Type);
        Assert.Equal(6350, a.NationState.Gold);
    }

    [Fact]
    public void BoycottsHideEquipmentAndConvertsCannotBeEquipped()
    {
        var a = MakeWorld(gold: 100);
        int c = Add(a, UnitType.Colonist);
        Add(a, UnitType.Colonist); // pushed on top: c is now second on the dock
        a.Market.SetBoycott(N, (int)Goods.Muskets, true);
        var choices = a.ArmChoices(c);
        Assert.DoesNotContain(choices, x => x.Option == ArmOption.ArmMuskets);
        Assert.Contains(choices, x => x.Option == ArmOption.MoveToFront);
        Assert.False(choices.Single(x => x.Option == ArmOption.EquipTools).Affordable);

        int convert = Add(a, UnitType.Colonist, spec: Job.Convert);
        Assert.Equal([ArmOption.Board, ArmOption.NoChanges], a.ArmChoices(convert).Select(x => x.Option));
    }

    [Fact]
    public void BlessingMakesAMissionaryThatCanBeCancelled()
    {
        var a = MakeWorld();
        int c = Add(a, UnitType.Colonist);
        Assert.Equal(EuropeActions.SfxBless, a.ApplyArm(c, ArmOption.Bless));
        Assert.Equal(UnitType.Missionary, a.Unit(c).Type);
        Assert.Contains(a.ArmChoices(c), x => x.Option == ArmOption.CancelMissionary);
        a.ApplyArm(c, ArmOption.CancelMissionary);
        Assert.Equal(UnitType.Colonist, a.Unit(c).Type);
    }

    // ---------------------------------------------------------------- ships

    [Fact]
    public void TransferMovesUpToTheRequestedAmount()
    {
        var a = MakeWorld();
        int from = Add(a, UnitType.Caravel);
        int to = Add(a, UnitType.Caravel);
        UnitCargo.Load(a.Rules, a.Unit(from), Goods.Furs, 100);
        Assert.Equal(60, a.Transfer(from, 0, to, 60));
        Assert.Equal(40, UnitCargo.Amount(a.Unit(from), Goods.Furs));
        Assert.Equal(60, UnitCargo.Amount(a.Unit(to), Goods.Furs));
        UnitCargo.Load(a.Rules, a.Unit(to), Goods.Ore, 100);
        UnitCargo.Load(a.Rules, a.Unit(from), Goods.Ore, 100);
        // The target's holds are used: only the 40 that top up its fur slot fit.
        Assert.Equal(40, a.Transfer(from, 0, to));
        Assert.Equal(0, a.Transfer(from, 0, to));
    }

    [Fact]
    public void ShipDraggedBetweenSailingListsTurnsBackWithItsPassengers()
    {
        var a = MakeWorld();
        int ship = Add(a, UnitType.Caravel, EuropeTiles.ToEurope + N);
        int passenger = Add(a, UnitType.Colonist, EuropeTiles.ToEurope + N);
        Assert.Equal([passenger, ship], a.ExpectedSoon());
        a.TurnBack(ship);
        Assert.Empty(a.ExpectedSoon());
        Assert.Equal(EuropeTiles.ToAmerica + N, a.Unit(ship).X);
        Assert.Equal(EuropeTiles.ToAmerica + N, a.Unit(passenger).X);
    }

    [Fact]
    public void UnloadAllSkipsBoycottedGoods()
    {
        var a = MakeWorld();
        int ship = Add(a, UnitType.Merchantman);
        UnitCargo.Load(a.Rules, a.Unit(ship), Goods.Furs, 100);
        UnitCargo.Load(a.Rules, a.Unit(ship), Goods.Sugar, 50);
        a.Market.SetBoycott(N, (int)Goods.Furs, true);
        var (sales, boycotted) = a.UnloadAll(ship);
        Assert.True(boycotted);
        Assert.Single(sales);
        Assert.Equal(Goods.Sugar, sales[0].Goods);
        Assert.Equal(100, UnitCargo.Amount(a.Unit(ship), Goods.Furs));
    }

    // ---------------------------------------------------------------- layout

    [Fact]
    public void RowLayoutShrinksAfterFourAndTwelveUnits()
    {
        Assert.Equal(new EuropeSlot(0, 0x96 + 18, 0x92, 16), EuropeLayout.HarborSlot(1));
        Assert.Equal(new EuropeSlot(1, 0x4D + 8 + 2, 0x89, 6), EuropeLayout.BoundForSlot(5));
        Assert.Equal(new EuropeSlot(2, 6 + 5 + 1, 0x84, 3), EuropeLayout.ExpectedSoonSlot(13));
        Assert.False(EuropeLayout.HarborSlot(12 + 5).Visible);
        Assert.Equal(new EuropeSlot(1, 0xE9 + 0x11, 0xA1, 16), EuropeLayout.DockSlot(4));
        Assert.False(EuropeLayout.DockSlot(8).Visible);
        Assert.Equal(EuropeArea.Docks, EuropeLayout.AreaAt(0xF0, 0x90));
        Assert.Equal(EuropeArea.Buttons, EuropeLayout.AreaAt(0x120, 0x60));
        Assert.Equal(15, EuropeLayout.GoodsAt(7 + 15 * 0x13, 0xB8));
    }

    // ---------------------------------------------------------------- scene with game data

    private static (EuropeScene Scene, SceneStack Stack, InputState Input) OpenScene(EuropeActions a, int arriving = -1)
    {
        var stack = new SceneStack();
        var scene = new EuropeScene(a, UiData.Assets, RealLabels.Value, UiData.Dialogs, arriving);
        stack.Push(scene);
        return (scene, stack, new InputState());
    }

    private static void Tick(SceneStack stack, InputState input, Action<InputState> act)
    {
        input.BeginTick();
        act(input);
        stack.Update(input);
    }

    private static void Drag(SceneStack stack, InputState input, (int X, int Y) from, (int X, int Y) to, PointerKind kind = PointerKind.Mouse)
    {
        Tick(stack, input, i => i.SetPointer(from.X, from.Y, MouseButtons.Left, true, kind));
        Tick(stack, input, i => i.SetPointer((from.X + to.X) / 2, (from.Y + to.Y) / 2, MouseButtons.Left, true, kind));
        Tick(stack, input, i => i.SetPointer(to.X, to.Y, MouseButtons.Left, true, kind));
        Tick(stack, input, i => i.SetPointer(to.X, to.Y, MouseButtons.Left, false, kind));
    }

    private static void Tap(SceneStack stack, InputState input, int x, int y)
    {
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, true, PointerKind.Touch));
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, false, PointerKind.Touch));
    }

    private static (int, int) Center(Rect r) => (r.X + r.W / 2, r.Y + r.H / 2);

    [UiDataFact]
    public void LabelIndicesMatchTheEuropeTexts()
    {
        var l = RealLabels.Value;
        Assert.Equal("Expected Soon", l.Misc[9]);
        Assert.Equal("Bound For", l.Misc[10]);
        Assert.Equal("No Ships In Port", l.Misc[11]);
        Assert.Equal("Loading", l.Misc[23]);
        Assert.Equal(["Sold", "Bought", "at", "$/ton", "Price", "% Tax", "Net"], l.Misc.Skip(135).Take(7));
        Assert.Equal("moved to", l.ColonyMessage[2]);
        Assert.Equal(["RECRUIT", "PURCHASE", "TRAIN"], l.EuropeLabel);
        Assert.Equal(12, UiData.Dialogs.Text.Section("ARMOPTIONS")!.TakeWhile(s => s.Length > 0).Count());
    }

    [UiDataFact]
    public void ButtonInitialIsDrawnInTheHighlightPenBeforeTheRest()
    {
        var (_, stack, _) = OpenScene(MakeWorld(RealRules.Value));
        var s = new Surface();
        stack.Render(s);
        byte[] remap = UiData.Assets.Bytes("Remap.dat");
        byte light = remap[0x11], dark = remap[0];
        var font = UiData.Assets.Font("fonttiny", 6);
        string[] labels = ["RECRUIT", "PURCHASE", "TRAIN"];
        for (int i = 0; i < 3; i++)
        {
            var r = EuropeLayout.ButtonRect(i, font.Height);
            var lightX = new List<int>();
            var darkX = new List<int>();
            for (int y = r.Y + 1; y < r.Bottom - 1; y++)
                for (int x = r.X + 1; x < r.Right - 1; x++)
                {
                    byte p = s.GetPixel(x, y);
                    if (p == light) lightX.Add(x);
                    else if (p == dark) darkX.Add(x);
                }
            Assert.NotEmpty(lightX);
            Assert.True(lightX.Max() < darkX.Min(), labels[i]);
            Assert.InRange(lightX.Max() - lightX.Min() + 1, 2, font.Measure(labels[i][..1]));
            Assert.InRange(darkX.Max() - lightX.Min() + 1, font.Measure(labels[i]) - 2, font.Measure(labels[i]));
        }
    }

    [UiDataFact]
    public void DraggingGoodsBuysAndSells()
    {
        var a = MakeWorld(RealRules.Value);
        int ship = Add(a, UnitType.Galleon);
        var (scene, stack, input) = OpenScene(a);
        int g = (int)Goods.Tools;
        int ask = a.Market.AskPrice(N, g);

        Drag(stack, input, Center(EuropeLayout.GoodsRect(g)), Center(EuropeLayout.HoldRect(0)));
        Assert.Equal(100, UnitCargo.Amount(a.Unit(ship), Goods.Tools));
        Assert.Equal(5000 - 100 * ask, a.NationState.Gold);
        Assert.Contains(scene.View.Log, l => l.Text.StartsWith("Bought 100", StringComparison.Ordinal));
        while (stack.Top != scene) Tick(stack, input, i => i.PushKey(GameKeys.Enter)); // PRICEUP, if any
        Tick(stack, input, i => i.SetPointer(5, 5, MouseButtons.Left, true));
        Tick(stack, input, i => i.SetPointer(5, 5, MouseButtons.Left, false));
        Assert.Empty(scene.View.Log);

        int gold = a.NationState.Gold;
        Drag(stack, input, Center(EuropeLayout.HoldRect(0)), Center(EuropeLayout.GoodsRect(3)));
        Assert.Equal(0, a.Unit(ship).HoldCount);
        Assert.True(a.NationState.Gold > gold);
        Assert.Contains(scene.View.Log, l => l.Text.StartsWith("Sold 100", StringComparison.Ordinal));
    }

    [UiDataFact]
    public void TouchTapPicksGoodsAndTapOnTheShipBuysThem()
    {
        var a = MakeWorld(RealRules.Value);
        int ship = Add(a, UnitType.Caravel);
        var (scene, stack, input) = OpenScene(a);
        Tap(stack, input, Center(EuropeLayout.GoodsRect(5)).Item1, Center(EuropeLayout.GoodsRect(5)).Item2);
        Assert.NotNull(scene.View.PickedRect);
        Assert.Equal(0, a.Unit(ship).HoldCount);
        var (hx, hy) = Center(EuropeLayout.HoldRect(1));
        Tap(stack, input, hx, hy);
        Assert.Null(scene.View.PickedRect);
        Assert.Equal(100, UnitCargo.Amount(a.Unit(ship), Goods.Lumber));
    }

    [UiDataFact]
    public void DroppingAShipOnBoundForAsksAndSails()
    {
        var a = MakeWorld(RealRules.Value);
        int ship = Add(a, UnitType.Caravel);
        int colonist = Add(a, UnitType.Colonist);
        a.Unit(colonist).Orders = UnitOrders.Sentry;
        var (scene, stack, input) = OpenScene(a);
        Drag(stack, input, Center(EuropeLayout.HarborSlot(0).Bounds), Center(EuropeLayout.BoundForArea));
        var popup = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("SAILAWAY", popup.Popup.Section);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Same(scene, stack.Top);
        Assert.Equal(EuropeTiles.ToAmerica + N, a.Unit(ship).X);
        Assert.Equal(EuropeTiles.ToAmerica + N, a.Unit(colonist).X);
        Assert.Equal([ship], a.BoundFor().Where(i => EuropeTiles.IsShip(a.Unit(i).Type)));
    }

    [UiDataFact]
    public void ClickingADockUnitOffersArmOptions()
    {
        var a = MakeWorld(RealRules.Value);
        int c = Add(a, UnitType.Colonist);
        var (_, stack, input) = OpenScene(a);
        var (x, y) = Center(EuropeLayout.DockSlot(0).Bounds);
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, true));
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, false));
        var popup = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("EUROPEARM", popup.Popup.Section);
        Assert.Equal([2, 4, 6, 8, 10, 12], popup.Popup.Choices.Select(ch => ch.Index));
        Assert.Contains(a.ArmPrices(c).Muskets.ToString(), popup.Popup.Choices[1].Label);
        popup.Popup.Selected = popup.Popup.Choices[1];
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(UnitType.Soldier, a.Unit(c).Type);
    }

    [UiDataFact]
    public void ButtonsOpenRecruitPurchaseAndTrain()
    {
        var a = MakeWorld(RealRules.Value);
        a.NationState.Bytes02[0] = (byte)Job.Farmer;
        var (scene, stack, input) = OpenScene(a);
        int h = UiData.Dialogs.Theme.SmallFont.Height;
        foreach (var (button, section) in new[] { (0, "RECRUIT"), (1, "PURCHASE"), (2, "KINGRECRUIT") })
        {
            var (x, y) = Center(EuropeLayout.ButtonRect(button, h));
            Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, true));
            Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, false));
            var popup = Assert.IsType<PopupScene>(stack.Top);
            Assert.Equal(section, popup.Popup.Section);
            Tick(stack, input, i => i.PushKey(GameKeys.Escape));
            Assert.Same(scene, stack.Top);
        }
        scene.HandleKey('r');
        var recruit = Assert.IsType<PopupScene>(stack.Top);
        recruit.Popup.Selected = recruit.Popup.Choices.Single(ch => ch.Index == 1);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(Job.Farmer, a.Unit(Assert.Single(a.DockUnits())).Specialty);
        Assert.True(a.NationState.Gold < 5000);
    }

    [UiDataFact]
    public void DraggingTheSecondHoldSellsThatHold()
    {
        var a = MakeWorld(RealRules.Value);
        int ship = Add(a, UnitType.Galleon);
        UnitCargo.Load(a.Rules, a.Unit(ship), Goods.Furs, 100);
        UnitCargo.Load(a.Rules, a.Unit(ship), Goods.Furs, 30);
        var (scene, stack, input) = OpenScene(a);
        Drag(stack, input, Center(EuropeLayout.HoldRect(1)), Center(EuropeLayout.GoodsRect(3)));
        Assert.Equal(1, a.Unit(ship).HoldCount);
        Assert.Equal(100, a.Unit(ship).CargoAmounts[0]);
        Assert.StartsWith("30 Furs sold for", scene.View.TitleMessage);
    }

    [UiDataFact]
    public void UKeySellsTheLeastValuableHoldFirst()
    {
        var a = MakeWorld(RealRules.Value);
        int ship = Add(a, UnitType.Galleon);
        UnitCargo.Load(a.Rules, a.Unit(ship), Goods.Furs, 100);
        UnitCargo.Load(a.Rules, a.Unit(ship), Goods.Sugar, 50);
        UnitCargo.Load(a.Rules, a.Unit(ship), Goods.Muskets, 100);
        var (scene, stack, input) = OpenScene(a);
        Assert.Equal(2, a.UnloadOneSlot(ship)); // muskets are worth nothing (FUN_00037f94)
        Tick(stack, input, i => i.PushKey('u'));
        while (stack.Top != scene) Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(0, UnitCargo.Amount(a.Unit(ship), Goods.Muskets));
        Tick(stack, input, i => i.PushKey('U'));
        while (stack.Top != scene) Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(0, UnitCargo.Amount(a.Unit(ship), Goods.Sugar));
        Assert.Equal(100, UnitCargo.Amount(a.Unit(ship), Goods.Furs));
        Tick(stack, input, i => i.PushKey('U'));
        while (stack.Top != scene) Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Tick(stack, input, i => i.PushKey('U'));
        Assert.Equal("No cargo on board!", scene.View.TitleMessage);
        for (int t = 0; t <= EuropeScene.TitleTicks; t++) Tick(stack, input, _ => { });
        Assert.Null(scene.View.TitleMessage);
    }

    [UiDataFact]
    public void ArrivalLineAndTutorial17AreShownOnEntry()
    {
        var a = MakeWorld(RealRules.Value);
        a.State.Header.HintFlags = 0;
        a.State.Header.GameFlags |= 0x80;
        int ship = Add(a, UnitType.Caravel);
        var (scene, stack, _) = OpenScene(a, ship);
        var info = a.Rules.Nations[N];
        Assert.Equal($"{info.Nationality} Caravel Now Arriving In {info.HomePort}", scene.View.TitleMessage);
        var popup = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("TUTORIAL17", popup.Popup.Section);
        Assert.Equal(0x20, a.State.Header.HintFlags & 0x20);

        var (_, again, _) = OpenScene(a);
        Assert.IsType<EuropeScene>(again.Top);
    }

    [UiDataFact]
    public void TooExpensiveWithoutThePromptExplainsShift()
    {
        var a = MakeWorld(RealRules.Value, gold: 10);
        Add(a, UnitType.Caravel);
        var (scene, stack, input) = OpenScene(a);
        Drag(stack, input, Center(EuropeLayout.GoodsRect(1)), Center(EuropeLayout.HoldRect(0)));
        Assert.EndsWith("too expensive!", scene.View.TitleMessage);
        Assert.Equal("TUTORIAL18", Assert.IsType<PopupScene>(stack.Top).Popup.Section);
    }

    [UiDataFact]
    public void PriceChangesAreAnnouncedInTurn()
    {
        var a = MakeWorld(RealRules.Value);
        var (scene, stack, input) = OpenScene(a);
        scene.ShowPriceChanges([((int)Goods.Furs, 1), ((int)Goods.Sugar, -1)]);
        var up = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("PRICEUP", up.Popup.Section);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal("PRICEDOWN", Assert.IsType<PopupScene>(stack.Top).Popup.Section);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Same(scene, stack.Top);
    }

    [UiDataFact]
    public void RightClickAndHelpOpenTheColonizopedia()
    {
        var a = MakeWorld(RealRules.Value);
        Add(a, UnitType.Soldier, spec: Job.Soldier);
        var (scene, stack, input) = OpenScene(a);
        var (x, y) = Center(EuropeLayout.DockSlot(0).Bounds);
        Assert.Equal(PediaTopic.Unit((int)UnitType.Soldier), scene.HelpTopicAt(x, y));
        Assert.Equal(PediaTopic.Cargo(4), scene.HelpTopicAt(Center(EuropeLayout.GoodsRect(4)).Item1, Center(EuropeLayout.GoodsRect(4)).Item2));
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Right, true));
        Assert.IsType<PediaScene>(stack.Top);
        while (stack.Top != scene) Tick(stack, input, i => i.PushKey(GameKeys.Escape));

        scene.Purchase();
        var purchase = Assert.IsType<PopupScene>(stack.Top);
        purchase.Popup.Selected = purchase.Popup.Choices.Single(ch => ch.Index == 2);
        Tick(stack, input, i => i.PushKey(GameKeys.F1));
        Assert.IsType<PediaScene>(stack.Top);
        while (stack.Top is PediaScene) Tick(stack, input, i => i.PushKey(GameKeys.Escape));
        Assert.Equal("PURCHASE", Assert.IsType<PopupScene>(stack.Top).Popup.Section);
    }

    [UiDataFact]
    public void Screenshot()
    {
        var a = MakeWorld(RealRules.Value, gold: 2345);
        a.NationState.TaxRate = 7;
        a.State.Header.Year = 1520;
        int galleon = Add(a, UnitType.Galleon);
        UnitCargo.Load(a.Rules, a.Unit(galleon), Goods.Furs, 100);
        UnitCargo.Load(a.Rules, a.Unit(galleon), Goods.Muskets, 55);
        UnitCargo.Load(a.Rules, a.Unit(galleon), Goods.Tools, 100);
        Add(a, UnitType.Caravel);
        Add(a, UnitType.Soldier, spec: Job.Soldier);
        Add(a, UnitType.Pioneer, spec: Job.Pioneer);
        int boarding = Add(a, UnitType.Colonist, spec: Job.Farmer);
        a.Unit(boarding).Orders = UnitOrders.Sentry;
        Add(a, UnitType.Colonist, spec: Job.IndenturedServant);
        Add(a, UnitType.Artillery);
        Add(a, UnitType.Merchantman, EuropeTiles.ToAmerica + N);
        Add(a, UnitType.Colonist, EuropeTiles.ToAmerica + N);
        int frigate = Add(a, UnitType.Frigate, EuropeTiles.ToEurope + N);
        UnitCargo.Load(a.Rules, a.Unit(frigate), Goods.Sugar, 100);
        foreach (var t in new[] { UnitType.Caravel, UnitType.Galleon, UnitType.Privateer, UnitType.Caravel, UnitType.Merchantman })
            Add(a, t, EuropeTiles.ToEurope + N); // the fifth and sixth are drawn at half size
        a.Market.SetBoycott(N, (int)Goods.Cloth, true);

        var (scene, stack, input) = OpenScene(a);
        string dir = UiData.ScreenshotDir();
        var colors = scene.Palette!.Colors;
        void Save(string name)
        {
            var s = new Surface();
            stack.Render(s);
            PngWriter.WriteIndexed(Path.Combine(dir, name + ".png"), s.Image, colors);
        }
        scene.View.SelectedGoods = 4;
        scene.View.SelectedDock = 1;
        scene.View.SelectedShip = a.ShipsInPort().IndexOf(galleon);
        Save("europe");
        Drag(stack, input, Center(EuropeLayout.HoldRect(0)), Center(EuropeLayout.GoodsRect(4)));
        while (stack.Top != scene) Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Save("europe_sold");
        Assert.Equal(0, UnitCargo.Amount(a.Unit(galleon), Goods.Furs));
        var (x, y) = Center(EuropeLayout.DockSlot(1).Bounds);
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, true));
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, false));
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, true));
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, false));
        Assert.IsType<PopupScene>(stack.Top);
        Save("europe_arm");
    }
}
