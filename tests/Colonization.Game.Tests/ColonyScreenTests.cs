using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.ColonyView;
using Colonization.Game.World;

namespace Colonization.Game.Tests;

public class ColonyScreenTests
{
    private const int X = 10, Y = 10;
    private static readonly Lazy<GameRules> Rules = new(() => GameRules.Load(UiData.Assets));
    private static readonly Lazy<GameLabels> Labels = new(() => GameLabels.Load(UiData.Assets));

    /// <summary>A coastal colony of six on plains/forest with ocean to the east, a caravel and units on its square.</summary>
    internal static ColonyActions MakeColony(int pop = 6)
    {
        var state = new GameState();
        state.Players[0].Control = PlayerControl.Human;
        for (int i = 1; i < 4; i++) state.Players[i].Control = PlayerControl.Computer;
        state.Header.Difficulty = Difficulty.Conquistador;
        state.Header.Year = 1620;
        state.Header.OptionFlags |= 0x8080; // TUTORIAL4 / TUTORIAL12 already seen
        state.Header.HintFlags |= 0x10;     // TUTORIAL16 already seen
        state.Nations[0].Gold = 1500;
        for (int g = 0; g < 16; g++) state.Nations[0].MarketBytes[g] = 5;
        var map = new WorldMap(state.Map);
        for (int y = 4; y < 17; y++)
            for (int x = 4; x < 17; x++)
                map.SetRaw(x, y, (byte)(x > X + 1 ? TerrainCodes.Ocean : (x + y) % 3 == 0 ? TerrainCodes.Plains + TerrainCodes.Forested : TerrainCodes.Grassland));
        map.SetRaw(X, Y, TerrainCodes.Plains);
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                map.Visibility[map.Index(x, y)] |= TerrainCodes.VisibleBit(0);
        var c = new Colony { X = X, Y = Y, Owner = Nation.England, Population = (byte)pop, Production = (byte)Building.Docks, Hammers = 20 };
        c.Name = "Jamestown";
        foreach (var b in new[] { Building.TownHall1, Building.CarpentersShop, Building.BlacksmithsHouse, Building.TobacconistsHouse,
                     Building.WeaversHouse, Building.RumDistillersHouse, Building.FurTradersHouse, Building.Stockade, Building.Warehouse,
                     Building.Church, Building.PrintingPress, Building.Schoolhouse, Building.Armory })
            c.SetBuilding(b, true);
        state.Colonies.Add(c);
        map.SetFlags(X, Y, TerrainCodes.FlagSettlement);
        var jobs = new (Job Job, Job Spec)[]
        {
            (Job.Farmer, Job.Farmer), (Job.Lumberjack, Job.Colonist), (Job.Carpenter, Job.Colonist), (Job.Statesman, Job.Statesman),
            (Job.Fisherman, Job.Colonist), (Job.Weaver, Job.IndenturedServant),
        };
        for (int w = 0; w < pop; w++)
        {
            c.Occupations[w] = (byte)jobs[w % jobs.Length].Job;
            c.Specialties[w] = (byte)jobs[w % jobs.Length].Spec;
        }
        int[] stock = [120, 40, 30, 60, 25, 80, 10, 0, 12, 0, 5, 30, 0, 0, 60, 50];
        for (int g = 0; g < 16; g++) c.Stock[g] = (short)stock[g];
        var a = new ColonyActions(state, Rules.Value, new GameRandom(3), 0, map);
        if (pop > 0) c.TileWorkers[ColonyContext.TileSlot(1, 1)] = 0;
        if (pop > 1) c.TileWorkers[ColonyContext.TileSlot(2, 1)] = 1;
        if (pop > 4) c.TileWorkers[ColonyContext.TileSlot(3, 2)] = 4;
        a.Refresh();
        return a;
    }

    /// <summary>The carpenter's slot after FUN_00065346 sorted the residents by occupation on opening.</summary>
    private static int Carpenter(ColonyActions a) =>
        Array.IndexOf(a.Colony.Occupations, (byte)Job.Carpenter, 0, a.Colony.Population);

    private static int Add(ColonyActions a, UnitType type, Job spec = Job.Colonist)
    {
        int i = a.Stacks.Create(a.Rules, type, 0, X, Y);
        a.Unit(i).Specialty = spec;
        a.Unit(i).Orders = UnitOrders.None;
        a.Refresh();
        return i;
    }

    internal static (ColonyScene Scene, SceneStack Stack, InputState Input) Open(ColonyActions a, Func<int, bool>? abandon = null)
    {
        var stack = new SceneStack();
        var scene = new ColonyScene(a, UiData.Assets, Labels.Value, UiData.Dialogs, abandon);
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

    private static void Click(SceneStack stack, InputState input, (int X, int Y) p, PointerKind kind = PointerKind.Mouse)
    {
        Tick(stack, input, i => i.SetPointer(p.X, p.Y, MouseButtons.Left, true, kind));
        Tick(stack, input, i => i.SetPointer(p.X, p.Y, MouseButtons.Left, false, kind));
    }

    private static (int, int) Center(Rect r) => (r.X + r.W / 2, r.Y + r.H / 2);

    private static int LotOf(ColonyActions a, Building b) => Array.IndexOf(a.Lots, (int)b);

    // ------------------------------------------------------------------ layout

    [Fact]
    public void AreasFollowTheOriginalHitOrder()
    {
        Assert.Equal(ColonyArea.Map, ColonyLayout.AreaAt(250, 60));
        Assert.Equal(ColonyArea.Title, ColonyLayout.AreaAt(250, 12));
        Assert.Equal(ColonyArea.Exit, ColonyLayout.AreaAt(310, 190));
        Assert.Equal(ColonyArea.Warehouse, ColonyLayout.AreaAt(20, 190));
        Assert.Equal(ColonyArea.Strip, ColonyLayout.AreaAt(30, 150));
        Assert.Equal((2, 2), ColonyLayout.CellAt(200 + 2 * 24 + 5, 8 + 2 * 24 + 5));
        Assert.Equal(3, ColonyLayout.GoodsAt(7 + 3 * 19 + 2, 190));
    }

    // ------------------------------------------------------------------ jobs

    [UiDataFact]
    public void DraggingAColonistIntoABuildingChangesItsJob()
    {
        var a = MakeColony();
        var (scene, stack, input) = Open(a);
        int cw = Carpenter(a);
        int lot = LotOf(a, Building.BlacksmithsHouse);
        Assert.True(lot >= 0);
        var from = Center(scene.Renderer.ColonistRectInBuilding(LotOf(a, Building.CarpentersShop), cw)!.Value);
        Assert.Equal(cw, scene.HitTest(from.Item1, from.Item2).Colonist);
        Drag(stack, input, from, Center(ColonyScreenTables.LotRect(lot)));
        Assert.Same(scene, stack.Top);
        Assert.Equal((byte)Job.Blacksmith, a.Colony.Occupations[cw]);
    }

    [UiDataFact]
    public void TapToPickAndTapToPlaceMovesAColonistOntoAFreeCell()
    {
        var a = MakeColony();
        var (scene, stack, input) = Open(a);
        int cw = Carpenter(a);
        var from = Center(scene.Renderer.ColonistRectInBuilding(LotOf(a, Building.CarpentersShop), cw)!.Value);
        Click(stack, input, from, PointerKind.Touch);
        Assert.NotNull(scene.View.PickedRect);
        Click(stack, input, Center(ColonyLayout.CellRect(1, 3)), PointerKind.Touch);
        Assert.Null(scene.View.PickedRect);
        int w = ColonyContext.TileWorker(a.Colony, 1, 3);
        Assert.True(w >= 0);
        Assert.True(a.Colony.Occupations[w] <= 8);
    }

    [UiDataFact]
    public void TutorialGamesExplainTheColonyScreenAndTheShipOnOpening()
    {
        var a = MakeColony(1);
        a.State.Header.OptionFlags &= unchecked((ushort)~0x8080);
        Add(a, UnitType.Caravel);
        var (scene, stack, input) = Open(a);
        // FUN_0006c44a: the farmer on grassland (yields food, cotton...) could produce the last other yield.
        var popup = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("TUTORIAL4", popup.Popup.Section);
        var grass = Rules.Value.Terrain[a.Map.EffectiveType(X - 1, Y - 1)];
        int other = Enumerable.Range(0, 8).Last(g => g != 0 && grass.Yields[g] != 0);
        Assert.Equal(Rules.Value.Cargo[0].Name, UiData.Dialogs.Variables.Strings[0]);
        Assert.Equal(Rules.Value.Cargo[other].Name, UiData.Dialogs.Variables.Strings[1]);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        popup = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("TUTORIAL12", popup.Popup.Section);
        Assert.Equal("Jamestown", UiData.Dialogs.Variables.Strings[0]);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Same(scene, stack.Top);
        Assert.Equal(0x8080, a.State.Header.OptionFlags & 0x8080);
        // Shown once.
        var (_, again, _) = Open(a);
        Assert.IsType<ColonyScene>(again.Top);
    }

    [UiDataFact]
    public void ClickingTheSelectedColonistOpensTheProfessionPopup()
    {
        var a = MakeColony();
        var (scene, stack, input) = Open(a);
        int cw = Carpenter(a);
        var p = Center(scene.Renderer.ColonistRectInBuilding(LotOf(a, Building.CarpentersShop), cw)!.Value);
        Click(stack, input, p);
        Assert.Same(scene, stack.Top);
        Click(stack, input, p);
        var popup = Assert.IsType<PopupScene>(stack.Top);
        Assert.Contains(Labels.Value.ColonyTitle[8], string.Join(" ", popup.Popup.Texts.Select(t => t.Text)));
        var choice = popup.Popup.Choices.Single(c => c.Index == (int)Job.Blacksmith + 1);
        popup.Popup.Selected = choice;
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Same(scene, stack.Top);
        Assert.Equal((byte)Job.Blacksmith, a.Colony.Occupations[cw]);
    }

    [UiDataFact]
    public void ColonyPopupsArePickedThroughPublishedChoices()
    {
        var a = MakeColony();
        var (scene, stack, input) = Open(a);
        int cw = Carpenter(a);
        // Find the row by its popup code, then tap the published choice with the same label.
        void Pick(int code)
        {
            var popup = Assert.IsType<PopupScene>(stack.Top);
            string label = ChoiceList.Plain(popup.Popup.Choices.Single(c => c.Index == code).Label);
            var list = stack.Choices!;
            int i = list.Items.ToList().FindIndex(c => c.Label == label);
            Assert.True(i >= 0, $"{label} not in [{string.Join(", ", list.Items.Select(c => c.Label))}]");
            Tick(stack, input, k => k.PushKey(GameKeys.Choice(i)));
        }

        var p = Center(scene.Renderer.ColonistRectInBuilding(LotOf(a, Building.CarpentersShop), cw)!.Value);
        Click(stack, input, p);
        Click(stack, input, p);
        Assert.NotNull(stack.Choices!.Title);
        Pick((int)Job.Blacksmith + 1);
        Assert.Same(scene, stack.Top);
        Assert.Equal((byte)Job.Blacksmith, a.Colony.Occupations[cw]);

        Click(stack, input, (ColonyLayout.TabX + 4, ColonyLayout.TabY + 2 * (scene.Renderer.TabHeight + 2) + 3));
        Click(stack, input, Center(scene.Renderer.ChangeRect));
        Pick(1);
        Assert.Same(scene, stack.Top);
        Assert.Equal(0xFF, a.Colony.Production);
    }

    [UiDataFact]
    public void MovingTheLastColonistOutAsksToAbandon()
    {
        var a = MakeColony(pop: 1);
        int abandoned = -1;
        var (scene, stack, input) = Open(a, i =>
        {
            abandoned = i;
            return true;
        });
        a.Colony.SetBuilding(Building.Stockade, false);
        Assert.Equal(JobCheck.Abandon, a.Validate(0, 0x13));
        scene.TryJob(0, 0x13);
        var popup = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("ABANDON", popup.Popup.Section);
        popup.Popup.Selected = popup.Popup.Choices[0];
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(0, abandoned);
        Assert.True(scene.IsFinished);
    }

    // ------------------------------------------------------------------ cargo

    [UiDataFact]
    public void GoodsAreDraggedIntoAndOutOfTheSelectedCarrier()
    {
        var a = MakeColony();
        int ship = Add(a, UnitType.Caravel);
        var (scene, stack, input) = Open(a);
        Drag(stack, input, Center(ColonyLayout.GoodsRect((int)Goods.Furs)), Center(ColonyLayout.HoldRect(0)));
        Assert.Equal(25, UnitCargo.Amount(a.Unit(ship), Goods.Furs));
        Assert.Equal(0, a.Colony.Stock[(int)Goods.Furs]);
        Drag(stack, input, Center(ColonyLayout.GoodsRect((int)Goods.Food)), Center(ColonyLayout.ShipSlot(0).Bounds));
        Assert.Equal(100, UnitCargo.Amount(a.Unit(ship), Goods.Food));
        Assert.Equal(20, a.Colony.Stock[0]);

        // Shift asks HOWMUCH2 for the unload.
        Tick(stack, input, i => i.Modifiers = InputModifiers.Shift);
        Drag(stack, input, Center(ColonyLayout.HoldRect(1)), Center(ColonyLayout.GoodsRect(3)));
        var popup = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("HOWMUCH2", popup.Popup.Section);
    }

    [UiDataFact]
    public void UnloadingBeyondTheWarehouseAsksWarehouseFull()
    {
        var a = MakeColony();
        int wagon = Add(a, UnitType.WagonTrain);
        UnitCargo.Load(a.Rules, a.Unit(wagon), Goods.Lumber, 100);
        var (scene, stack, _) = Open(a);
        scene.UnloadHold(wagon, 0, false);
        var popup = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("WAREHOUSEFULL", popup.Popup.Section);
        Assert.Equal(80, a.Colony.Stock[(int)Goods.Lumber]);
    }

    // ------------------------------------------------------------------ production

    [UiDataFact]
    public void BuyAndChangeButtonsOfTheBuildPanel()
    {
        var a = MakeColony();
        var (scene, stack, input) = Open(a);
        int price = a.BuyPrice(out _, out _);
        Assert.True(price > 0);
        Click(stack, input, (ColonyLayout.TabX + 4, ColonyLayout.TabY + 2 * (scene.Renderer.TabHeight + 2) + 3));
        Assert.Equal(2, scene.View.Mode);
        Click(stack, input, Center(scene.Renderer.BuyRect));
        var buy = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("BUYME1", buy.Popup.Section);
        buy.Popup.Selected = buy.Popup.Choices.Single(c => c.Index == 2);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(1500 - price, a.Gold);
        Assert.Equal(0, a.BuyPrice(out _, out _));

        Click(stack, input, Center(scene.Renderer.ChangeRect));
        var change = Assert.IsType<PopupScene>(stack.Top);
        Assert.Contains(change.Popup.Choices, c => c.Index == 1); // (No Production) = code -1
        change.Popup.Selected = change.Popup.Choices.First(c => c.Index == 1);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(0xFF, a.Colony.Production);
    }

    [UiDataFact]
    public void LongPressOpensTheColonizopedia()
    {
        var a = MakeColony();
        var (scene, stack, input) = Open(a);
        var p = scene.HitTest(Center(ColonyLayout.GoodsRect(14)).Item1, 190);
        Assert.Equal(Colonization.Game.Ui.Screens.Pedia.PediaTopic.Cargo(14), scene.HelpTopic(p));
        Tick(stack, input, i => i.SetPointer(20, 30, MouseButtons.Right, true, PointerKind.Touch));
        Assert.NotSame(scene, stack.Top);
    }

    [UiDataFact]
    public void ChangePopupListsHammersAndToolsLikeTheOriginal()
    {
        var a = MakeColony();
        var (scene, _, _) = Open(a);
        var popup = scene.BuildProductionPopup();
        Assert.Equal(Labels.Value.ColonyTitle[5], popup.Choices.Single(c => c.Index == 1).Text);
        var docks = popup.Choices.Single(c => c.Index == (int)Building.Docks + 2);
        Assert.True(docks.Checked);
        var (hammers, tools) = a.Build.Cost((int)Building.Docks);
        string expected = a.ProductionName((int)Building.Docks)!.ToUpperInvariant() + " |   (" + Math.Max(0, hammers - 20) + " " + a.GoodsName(16) + ")"
            + (tools != 0 ? $"({tools} {a.GoodsName((int)Goods.Tools)})" : "");
        Assert.Equal(expected, docks.Text);
        Assert.Equal((1, 20), ColonyScene.ProductionPages(20));
        Assert.Equal((2, 16), ColonyScene.ProductionPages(23));
    }

    [UiDataFact]
    public void JobPopupOffersClearSpecialtyOnlyToExperts()
    {
        var a = MakeColony();
        var (scene, _, _) = Open(a);
        var expert = scene.BuildJobPopup(scene.OpenJobMenu(0));
        Assert.Contains(expert.Choices, c => c.Index == ColonyJobMenu.ChoiceClear);
        var free = scene.BuildJobPopup(scene.OpenJobMenu(1));
        Assert.DoesNotContain(free.Choices, c => c.Index == ColonyJobMenu.ChoiceClear);
        // Outdoor jobs show the yield estimate: name, "|   ", " = " amount and goods.
        var farmer = free.Choices.Single(c => c.Index == (int)Job.Farmer + 1);
        Assert.Contains("|   ", farmer.Text);
        Assert.Contains(a.GoodsName((int)Goods.Food), farmer.Text);
    }

    [UiDataFact]
    public void DroppingAColonistOnTheShipsDoesNothing()
    {
        var a = MakeColony();
        Add(a, UnitType.Caravel);
        int units = a.Stacks.UnitsAt(X, Y).Count;
        var (scene, stack, input) = Open(a);
        int cw = Carpenter(a);
        var from = Center(scene.Renderer.ColonistRectInBuilding(LotOf(a, Building.CarpentersShop), cw)!.Value);
        Drag(stack, input, from, Center(ColonyLayout.ShipSlot(0).Bounds));
        Assert.Same(scene, stack.Top);
        Assert.Equal(6, a.Colony.Population);
        Assert.Equal((byte)Job.Carpenter, a.Colony.Occupations[cw]);
        Assert.Equal(units, a.Stacks.UnitsAt(X, Y).Count);
    }

    [UiDataFact]
    public void UnitOptionsAreEnabledAsInTheOriginal()
    {
        var a = MakeColony();
        int s1 = Add(a, UnitType.Soldier, Job.Soldier);
        int wagon = Add(a, UnitType.WagonTrain);
        Assert.False(a.UnitOptionEnabled(s1, 2, false));
        Assert.True(a.UnitOptionEnabled(s1, 3, false));
        a.Unit(s1).Orders = UnitOrders.Fortified;
        Assert.False(a.UnitOptionEnabled(s1, 4, false));
        Assert.False(a.UnitOptionEnabled(wagon, 4, true));
        Assert.False(a.UnitOptionEnabled(wagon, 5, true));
        UnitCargo.Load(a.Rules, a.Unit(wagon), Goods.Cloth, 10);
        Assert.True(a.UnitOptionEnabled(wagon, 5, true));
    }

    [UiDataFact]
    public void ClaimedLandAsksIndianLandAndCanBeBought()
    {
        var a = MakeColony();
        var tribe = Nation.Arawak;
        a.State.Settlements.Add(new Settlement { X = X - 2, Y = Y, Owner = tribe, Population = 3 });
        a.State.Nations[0].Relations[(int)tribe] |= 0x20;
        a.State.Tribes[(int)tribe - 4].Bytes36[4] |= 0x40;
        a.Refresh();
        a.ComputeClaims();
        Assert.Equal((int)tribe, a.Claims[1 * 5 + 2]);
        var offer = a.ClaimOffer(1, 2);
        Assert.NotNull(offer);
        var (scene, stack, input) = Open(a);
        scene.PlaceOnTile(2, 1, 2);
        var popup = Assert.IsType<PopupScene>(stack.Top);
        Assert.Equal("INDIANLAND", popup.Popup.Section);
        popup.Popup.Selected = popup.Popup.Choices.Single(c => c.Index == 2);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(1500 - offer!.Value.Price, a.Gold);
        Assert.IsType<PopupScene>(stack.Top); // INDIANBRIBE
        Assert.True(ColonyContext.TileWorker(a.Colony, 1, 2) >= 0);
        Assert.Equal(-1, a.Claims[1 * 5 + 2]);
    }

    // ------------------------------------------------------------------ screenshots

    [UiDataFact]
    public void Screenshot()
    {
        var a = MakeColony(8);
        a.Colony.Occupations[6] = (byte)Job.Preacher;
        a.Colony.Occupations[7] = (byte)Job.FurTrader;
        a.Colony.Bells = 300;
        int ship = Add(a, UnitType.Caravel);
        UnitCargo.Load(a.Rules, a.Unit(ship), Goods.Tools, 100);
        UnitCargo.Load(a.Rules, a.Unit(ship), Goods.Sugar, 40);
        int wagon = Add(a, UnitType.WagonTrain);
        UnitCargo.Load(a.Rules, a.Unit(wagon), Goods.Cloth, 60);
        Add(a, UnitType.Soldier, Job.Soldier);
        Add(a, UnitType.Artillery);
        Add(a, UnitType.Colonist, Job.Farmer);
        Add(a, UnitType.Pioneer, Job.Pioneer);
        for (int i = 0; i < 8; i++) Add(a, UnitType.Colonist, Job.Colonist);
        a.State.Settlements.Add(new Settlement { X = X - 2, Y = Y + 2, Owner = Nation.Arawak, Population = 3 });
        a.State.Nations[0].Relations[(int)Nation.Arawak] |= 0x20;
        a.Refresh();
        var (scene, stack, _) = Open(a);
        string dir = UiData.ScreenshotDir();
        var colors = scene.Palette!.Colors;
        void Save(string name)
        {
            var s = new Surface();
            stack.Render(s);
            PngWriter.WriteIndexed(Path.Combine(dir, name + ".png"), s.Image, colors);
        }
        scene.View.SelectedColonist = 2;
        scene.View.SelectedGoods = 14;
        Save("colony");
        scene.View.Mode = 1;
        scene.View.ShowNumbers = true;
        Save("colony_units");
        scene.View.Mode = 2;
        Save("colony_build");
        scene.JobPopup(2);
        Save("colony_jobs");
        stack.Pop();
        scene.ChangeProduction();
        Save("colony_change");
    }
}
