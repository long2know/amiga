using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.Pedia;

namespace Colonization.Game.Ui.Screens.Europe;

/// <summary>
/// The Europe screen (hunk96, main loop FUN_00071c4c): market, harbour, the two sailing lists, the docks and the
/// RECRUIT / PURCHASE / TRAIN buttons. Goods are bought and sold by dragging them between the market strip and
/// the ship's holds (Shift asks for the amount), ships are sent off by dragging them onto a sailing list, a
/// click on a ship or a dock unit opens its options. On touch screens a tap picks an item up and the next tap
/// places it (tapping the picked item again opens its options); the "Amount" action replaces Shift.
/// The right button (or F1 on the focused item) opens the Colonizopedia page of the goods or unit under it.
/// The original has no exit button: Esc/E leaves; touch hosts get an "Exit" context action instead (the screen
/// itself keeps the original look).
/// </summary>
public sealed class EuropeScene : Scene
{
    /// <summary>FUN_0006d0ae → FUN_00029f1e(0x2B): the Europe music event.</summary>
    public const int MusicEvent = 0x2B;

    public const int KeyBuy = '=', KeyBuyAmount = '+', KeySell = '-', KeySellAmount = '_';
    public const int KeyRecruit = 'R', KeyPurchase = 'P', KeyTrain = 'T', KeyExit = 'E', KeyAmount = '#', KeyUnload = 'U';

    /// <summary>0x78: how long a title message stays (50 Hz ticks, FUN_0006e2f2).</summary>
    public const int TitleTicks = 0x78;

    private readonly Dialogs _dialogs;
    private readonly GameAssets _assets;
    private readonly GameLabels _labels;
    private readonly Palette _palette;
    private Pick? _press;
    private Pick? _picked;
    private bool _dragged;

    /// <summary>
    /// FUN_000723a8: opens the Europe screen of <paramref name="nation"/>. <paramref name="arrivingUnit"/> is the
    /// unit whose arrival brought the screen up (≥ 0: "… Now Arriving In {home port}" in the title strip).
    /// </summary>
    public EuropeScene(GameState state, int nation, GameAssets assets, GameRules rules, GameLabels labels, Dialogs dialogs, GameRandom random,
        int arrivingUnit = -1)
        : this(new EuropeActions(state, rules, random, nation), assets, labels, dialogs, arrivingUnit) { }

    public EuropeScene(EuropeActions actions, GameAssets assets, GameLabels labels, Dialogs dialogs, int arrivingUnit = -1)
    {
        Actions = actions;
        _dialogs = dialogs;
        _labels = labels;
        _assets = assets;
        _palette = assets.Palette("Europe.pik");
        Renderer = new EuropeRenderer(actions, labels, assets, dialogs);
        if (arrivingUnit >= 0) ShowTitle(ArrivalText(arrivingUnit));
    }

    public EuropeActions Actions { get; }
    public EuropeRenderer Renderer { get; }
    public EuropeViewState View { get; } = new();

    private int Nation => Actions.Nation;
    private EuropeMarket Market => Actions.Market;
    private GameRules Rules => Actions.Rules;
    private PopupVariables Vars => _dialogs.Variables;

    public override bool IsOpaque => true;
    public override Palette? Palette => _palette;

    public override IReadOnlyList<ContextAction> ContextActions =>
    [
        new(_labels.EuropeLabel[0], KeyRecruit),
        new(_labels.EuropeLabel[1], KeyPurchase),
        new(_labels.EuropeLabel[2], KeyTrain),
        new(View.AskAmount ? "Amount: ask" : "Amount: full", KeyAmount),
        new("Exit", GameKeys.Escape),
    ];

    private bool _entered;

    public override void Attach(SceneStack stack)
    {
        base.Attach(stack);
        stack.Audio.PlayMusic(MusicEvent);
        if (_entered) return;
        _entered = true;
        ShowTutorial17(stack);
    }

    /// <summary>
    /// FUN_000723a8: the arrival line "{nationality} {unit} Now Arriving In {home port}" - the order of the first
    /// two words follows the language (0x7333A == 1, English).
    /// </summary>
    public string ArrivalText(int unit)
    {
        var u = Actions.Unit(unit);
        int n = u.NationByte & 0x0F;
        string nationality = n < Rules.Nations.Count ? Rules.Nations[n].Nationality : "";
        string type = Rules.Units[(int)u.Type].Name;
        string who = _assets.Language == "ENG" ? $"{nationality} {type}" : $"{type} {nationality}";
        return $"{who} {_labels.Misc[7]} {Rules.Nations[Nation].HomePort}";
    }

    /// <summary>
    /// FUN_000723a8: with the tutorial hints on (0x7A45F bit 7) TUTORIAL17 is shown once (0x7A45D bit 5):
    /// STRING0 home port, STRING1 country (FUN_0003d980, "the" for the Dutch), STRING2 the colonies' name (0x7A502).
    /// </summary>
    private void ShowTutorial17(SceneStack stack)
    {
        var h = Actions.State.Header;
        if ((h.GameFlags & 0x80) == 0 || (h.HintFlags & 0x20) != 0) return;
        var info = Rules.Nations[Nation];
        Vars.SetString(0, info.HomePort).SetString(1, Nation == 3 ? "the " + info.Country : info.Country)
            .SetString(2, Actions.State.Players[Nation].CountryName);
        _dialogs.Show(stack, "TUTORIAL17");
        h.HintFlags |= 0x20;
    }

    /// <summary>FUN_0006e2f2: shows <paramref name="text"/> in the title strip for 0x78 ticks.</summary>
    public void ShowTitle(string text)
    {
        View.TitleMessage = text;
        View.TitleTicks = TitleTicks;
    }

    public override void Render(Surface surface) => Renderer.Render(surface, View);

    // ------------------------------------------------------------------ input

    /// <summary>Something under the pointer (FUN_0006e3e6 area plus the item within it).</summary>
    public sealed record Pick(EuropeArea Area, int Index, int Unit = -1, int Slot = -1, int Goods = -1)
    {
        public bool Draggable => Area switch
        {
            EuropeArea.Market => true,
            EuropeArea.Harbor => Unit >= 0,
            EuropeArea.BoundFor or EuropeArea.ExpectedSoon => Unit >= 0,
            _ => false,
        };
    }

    /// <summary>FUN_0006e3e6 + the per-area hit tests (FUN_0006ff9a, FUN_0006f930, FUN_0006fb22, FUN_0006fcaa, FUN_000708ea).</summary>
    public Pick HitTest(int x, int y)
    {
        var area = EuropeLayout.AreaAt(x, y);
        switch (area)
        {
            case EuropeArea.Market:
                {
                    int g = EuropeLayout.GoodsAt(x, y);
                    return g < 0 ? new Pick(EuropeArea.None, -1) : new Pick(area, g, Goods: g);
                }
            case EuropeArea.Harbor:
                {
                    var ships = Actions.ShipsInPort();
                    int i = EuropeLayout.IndexAt(ships.Count, EuropeLayout.HarborSlot, x, y);
                    if (i >= 0) return new Pick(area, i, ships[i]);
                    int h = EuropeLayout.HoldAt(x, y);
                    int sel = SelectedShip();
                    if (h >= 0 && sel >= 0 && h < Actions.Unit(sel).HoldCount)
                        return new Pick(area, -1, sel, h, (int)Actions.Unit(sel).GetCargoType(h));
                    return new Pick(area, -1);
                }
            case EuropeArea.BoundFor:
            case EuropeArea.ExpectedSoon:
                {
                    var list = area == EuropeArea.BoundFor ? Actions.BoundFor() : Actions.ExpectedSoon();
                    Func<int, EuropeSlot> slot = area == EuropeArea.BoundFor ? EuropeLayout.BoundForSlot : EuropeLayout.ExpectedSoonSlot;
                    int i = EuropeLayout.IndexAt(list.Count, slot, x, y);
                    return i >= 0 && Actions.CanTurnBack(list[i]) ? new Pick(area, i, list[i]) : new Pick(area, -1);
                }
            case EuropeArea.Docks:
                {
                    var units = Actions.DockUnits();
                    int i = EuropeLayout.IndexAt(units.Count, EuropeLayout.DockSlot, x, y);
                    return i >= 0 ? new Pick(area, i, units[i]) : new Pick(area, -1);
                }
            case EuropeArea.Buttons:
                return new Pick(area, EuropeLayout.ButtonAt(x, y, Renderer is null ? 6 : _dialogs.Theme.SmallFont.Height));
            default:
                return new Pick(EuropeArea.None, -1);
        }
    }

    /// <summary>0x82794: the selected ship in port, or -1.</summary>
    public int SelectedShip()
    {
        var ships = Actions.ShipsInPort();
        if (ships.Count == 0) return -1;
        View.SelectedShip = Math.Clamp(View.SelectedShip, 0, ships.Count - 1);
        return ships[View.SelectedShip];
    }

    public override void Update(InputState input, TimeSpan dt)
    {
        View.PointerX = input.MouseX;
        View.PointerY = input.MouseY;
        if (View.TitleMessage != null)
        {
            View.TitleTicks -= dt.TotalSeconds * Clock.TicksPerSecond;
            if (View.TitleTicks <= 0) View.TitleMessage = null; // FUN_00022d60
        }
        bool shift = (input.Modifiers & InputModifiers.Shift) != 0;
        while (input.TryReadKey(out int key))
        {
            HandleKey(key, shift);
            if (IsFinished || Stack?.Top != this) return;
        }

        if (input.WasPressed(MouseButtons.Right))
        {
            // 0x77928 / 0x77938: the right button opens the Colonizopedia page of what is under it; elsewhere it
            // drops a picked item (touch) or clears the log.
            if (HelpTopicAt(input.MouseX, input.MouseY) is PediaTopic topic) ShowPedia(topic);
            else if (_picked != null) ClearPick();
            else View.Log.Clear();
            return;
        }

        if (input.WasPressed(MouseButtons.Left))
        {
            View.TitleMessage = null; // 0x77930 → FUN_00022c52
            if (View.Log.Count > 0)
            {
                View.Log.Clear(); // the log stays until a click (FUN_0006e972 / FUN_0006edb4)
                _press = null;
                return;
            }
            _press = HitTest(input.MouseX, input.MouseY);
            _dragged = false;
            if (_press.Area == EuropeArea.Buttons && _press.Index >= 0) View.PressedButton = _press.Index;
            Select(_press);
        }
        if (_press != null && input.IsHeld(MouseButtons.Left) && input.IsDragging && _press.Draggable && _picked == null)
        {
            _dragged = true;
            View.DragFrame = DragFrame(_press);
        }
        if (input.WasReleased(MouseButtons.Left) && _press != null)
        {
            var press = _press;
            _press = null;
            View.PressedButton = -1;
            View.DragFrame = 0;
            bool ask = shift || View.AskAmount;
            if (_dragged)
            {
                Drop(press, input.MouseX, input.MouseY, ask);
                return;
            }
            var here = HitTest(input.MouseX, input.MouseY);
            if (input.Pointer != PointerKind.Mouse && _picked != null)
            {
                var picked = _picked;
                ClearPick();
                if (here == picked) Click(picked);
                else Drop(picked, input.MouseX, input.MouseY, ask);
                return;
            }
            if (here != press) return;
            if (input.Pointer != PointerKind.Mouse && press.Draggable)
            {
                _picked = press;
                View.PickedRect = PickRect(press);
                return;
            }
            Click(press);
        }
    }

    private void ClearPick()
    {
        _picked = null;
        View.PickedRect = null;
    }

    private Rect? PickRect(Pick p) => p.Area switch
    {
        EuropeArea.Market => EuropeLayout.GoodsRect(p.Index),
        EuropeArea.Harbor when p.Slot >= 0 => EuropeLayout.HoldRect(p.Slot),
        EuropeArea.Harbor => EuropeLayout.HarborSlot(p.Index).Bounds,
        EuropeArea.BoundFor => EuropeLayout.BoundForSlot(p.Index).Bounds,
        EuropeArea.ExpectedSoon => EuropeLayout.ExpectedSoonSlot(p.Index).Bounds,
        _ => null,
    };

    private int DragFrame(Pick p) => p.Area switch
    {
        EuropeArea.Market => EuropeLayout.GoodsFrame(p.Goods),
        EuropeArea.Harbor when p.Slot >= 0 => EuropeLayout.GoodsFrame(p.Goods),
        _ when p.Unit >= 0 => EuropeLayout.IconFrame(Rules, Actions.Unit(p.Unit)),
        _ => 0,
    };

    /// <summary>A press selects the goods (0x78e94), the ship (0x82794) or the dock unit (0x827a4) under it.</summary>
    private void Select(Pick p)
    {
        switch (p.Area)
        {
            case EuropeArea.Market:
                View.SelectedGoods = p.Goods;
                View.Focus = 0;
                break;
            case EuropeArea.Harbor when p.Index >= 0:
                View.SelectedShip = p.Index;
                View.Focus = 1;
                break;
            case EuropeArea.Docks when p.Index >= 0:
                View.SelectedDock = p.Index;
                View.Focus = 2;
                break;
        }
    }

    /// <summary>FUN_00071c4c keyboard commands.</summary>
    public void HandleKey(int key, bool shift = false)
    {
        bool ask = shift || View.AskAmount;
        switch (key)
        {
            case GameKeys.Escape:
            case 'E':
            case 'e':
                if (View.Log.Count > 0) View.Log.Clear();
                else Finish();
                return;
            case '1' or 'R' or 'r':
                Recruit();
                return;
            case '2' or 'P' or 'p' or 'A' or 'a':
                Purchase();
                return;
            case '3' or 'T' or 't' or 'F' or 'f':
                Train();
                return;
            case KeyAmount:
                View.AskAmount = !View.AskAmount;
                return;
            case 'U' or 'u':
                if (SelectedShip() is int ship && ship >= 0) UnloadOne(ship);
                return;
            case GameKeys.F1:
                if (FocusedHelpTopic() is PediaTopic topic) ShowPedia(topic);
                return;
            case KeyBuy:
                BuySelected(false);
                return;
            case KeyBuyAmount or 'L' or 'l':
                BuySelected(true);
                return;
            case KeySell:
                SellSelected(false);
                return;
            case KeySellAmount:
                SellSelected(true);
                return;
            case GameKeys.Tab:
                View.Focus = (View.Focus + 1) % 3;
                return;
            case GameKeys.Enter or GameKeys.Space:
                if (View.Focus == 0) BuySelected(ask);
                else if (View.Focus == 1 && SelectedShip() is int s && s >= 0) ShipOptions(s);
                else if (View.Focus == 2 && View.SelectedDock >= 0 && View.SelectedDock < Actions.DockUnits().Count)
                    ArmOptions(Actions.DockUnits()[View.SelectedDock]);
                return;
            case GameKeys.Left or GameKeys.Right:
                {
                    int d = key == GameKeys.Left ? -1 : 1;
                    if (View.Focus == 0) View.SelectedGoods = (View.SelectedGoods + d + EuropeLayout.GoodsCount) % EuropeLayout.GoodsCount;
                    else if (View.Focus == 1 && Actions.ShipsInPort().Count is int n && n > 0) View.SelectedShip = (View.SelectedShip + d + n) % n;
                    else if (View.Focus == 2 && Actions.DockUnits().Count is int m && m > 0) View.SelectedDock = (Math.Max(0, View.SelectedDock) + d + m) % m;
                    return;
                }
            case '$' when (Actions.State.Header.GameFlags & 0x20) != 0:
                EuropeMarket.AddGold(Actions.NationState, 1000);
                return;
            case '[' when (Actions.State.Header.GameFlags & 0x20) != 0:
                if (Actions.NationState.TaxRate > 0) Actions.NationState.TaxRate--;
                return;
            case ']' when (Actions.State.Header.GameFlags & 0x20) != 0:
                if (Actions.NationState.TaxRate < 99) Actions.NationState.TaxRate++;
                return;
        }
    }

    /// <summary>"=" / "+": buys the selected goods into the selected ship.</summary>
    private void BuySelected(bool ask)
    {
        int ship = SelectedShip();
        if (ship < 0)
        {
            NothingToTransport(View.SelectedGoods);
            return;
        }
        Buy(ship, View.SelectedGoods, ask);
    }

    /// <summary>"-" / "_": sells the first hold of the selected ship.</summary>
    private void SellSelected(bool ask)
    {
        int ship = SelectedShip();
        if (ship < 0 || Actions.Unit(ship).HoldCount == 0) return;
        Sell(ship, 0, ask);
    }

    // ------------------------------------------------------------------ clicks and drops

    private void Click(Pick p)
    {
        switch (p.Area)
        {
            case EuropeArea.Market when Market.IsBoycotted(Nation, p.Goods):
                KissUp(p.Goods, null);
                break;
            case EuropeArea.Harbor when p.Index >= 0:
                ShipOptions(p.Unit);
                break;
            case EuropeArea.Docks when p.Index >= 0:
                ArmOptions(p.Unit);
                break;
            case EuropeArea.Buttons:
                if (p.Index == 0) Recruit();
                else if (p.Index == 1) Purchase();
                else if (p.Index == 2) Train();
                break;
        }
    }

    /// <summary>Drop of a dragged (or picked) item at (x, y): FUN_0006f930 / FUN_0006fb22 / FUN_0006ff9a / FUN_000708ea / FUN_0006fcaa.</summary>
    public void Drop(Pick src, int x, int y, bool ask)
    {
        var target = HitTest(x, y);
        switch (src.Area)
        {
            case EuropeArea.Market when target.Area == EuropeArea.Harbor:
                {
                    if (target.Index >= 0) View.SelectedShip = target.Index;
                    int ship = SelectedShip();
                    if (ship < 0) NothingToTransport(src.Goods);
                    else Buy(ship, src.Goods, ask);
                    break;
                }
            case EuropeArea.Harbor when src.Slot >= 0:
                if (target.Area is EuropeArea.Market or EuropeArea.Docks)
                    Sell(src.Unit, src.Slot, ask);
                else if (target.Area == EuropeArea.Harbor && target.Index >= 0 && target.Unit != src.Unit)
                    Transfer(src.Unit, src.Slot, target.Unit, ask);
                break;
            case EuropeArea.Harbor when src.Unit >= 0:
                if (target.Area is EuropeArea.BoundFor or EuropeArea.ExpectedSoon) SailAway(src.Unit);
                break;
            case EuropeArea.BoundFor or EuropeArea.ExpectedSoon when src.Unit >= 0:
                if (target.Area is EuropeArea.BoundFor or EuropeArea.ExpectedSoon && target.Area != src.Area)
                    Actions.TurnBack(src.Unit);
                break;
        }
    }

    // ------------------------------------------------------------------ Colonizopedia

    private PediaContent? _pedia;

    /// <summary>
    /// What the right button explains at (x, y) (0x77928 / 0x77938): market goods and hold goods → their cargo page
    /// (FUN_00040a74), a ship in port, a unit in a sailing list or on the docks → its unit page (FUN_00040cd0).
    /// </summary>
    public PediaTopic? HelpTopicAt(int x, int y)
    {
        var area = EuropeLayout.AreaAt(x, y);
        int Type(int unit) => (int)Actions.Unit(unit).Type;
        switch (area)
        {
            case EuropeArea.Market:
                {
                    int g = EuropeLayout.GoodsAt(x, y);
                    return g >= 0 ? PediaTopic.Cargo(g) : null;
                }
            case EuropeArea.Harbor:
                {
                    var p = HitTest(x, y);
                    if (p.Slot >= 0) return PediaTopic.Cargo(p.Goods);
                    return p.Unit >= 0 ? PediaTopic.Unit(Type(p.Unit)) : null;
                }
            case EuropeArea.BoundFor or EuropeArea.ExpectedSoon:
                {
                    var list = area == EuropeArea.BoundFor ? Actions.BoundFor() : Actions.ExpectedSoon();
                    Func<int, EuropeSlot> slot = area == EuropeArea.BoundFor ? EuropeLayout.BoundForSlot : EuropeLayout.ExpectedSoonSlot;
                    int i = EuropeLayout.IndexAt(list.Count, slot, x, y);
                    return i >= 0 ? PediaTopic.Unit(Type(list[i])) : null;
                }
            case EuropeArea.Docks:
                {
                    var p = HitTest(x, y);
                    return p.Unit >= 0 ? PediaTopic.Unit(Type(p.Unit)) : null;
                }
            default:
                return null;
        }
    }

    /// <summary>F1 (0x13B in FUN_00071c4c): the page of the focused goods, ship or dock unit.</summary>
    public PediaTopic? FocusedHelpTopic()
    {
        switch (View.Focus)
        {
            case 0:
                return PediaTopic.Cargo(View.SelectedGoods);
            case 1:
                {
                    int ship = SelectedShip();
                    return ship >= 0 ? PediaTopic.Unit((int)Actions.Unit(ship).Type) : null;
                }
            default:
                {
                    var units = Actions.DockUnits();
                    return View.SelectedDock >= 0 && View.SelectedDock < units.Count
                        ? PediaTopic.Unit((int)Actions.Unit(units[View.SelectedDock]).Type) : null;
                }
        }
    }

    /// <summary>Opens the Colonizopedia page of <paramref name="topic"/>; <paramref name="then"/> runs when it closes.</summary>
    public void ShowPedia(PediaTopic topic, Action? then = null)
    {
        if (Stack == null) return;
        _pedia ??= PediaContent.Load(_assets);
        Stack.Show(PediaScene.ForTopic(_pedia, topic, Nation), _ => then?.Invoke());
    }

    private void Log(params EuropeLogLine[] lines)
    {
        View.Log.Clear();
        View.Log.AddRange(lines);
    }

    private string GoodsName(int g) => Rules.Cargo[g].Name;
    private string UnitName(int unit) => Rules.Units[(int)Actions.Unit(unit).Type].Name;

    // ------------------------------------------------------------------ market

    /// <summary>FUN_0006e972 without ships in port: "Nothing to transport {goods}!" (ColonyMessage 5).</summary>
    private void NothingToTransport(int g) => ShowTitle($"{_labels.ColonyMessage[5]} {GoodsName(g)}!");

    /// <summary>
    /// FUN_0006e972: buys goods <paramref name="g"/> into <paramref name="ship"/> (HOWMUCH4 when asked). The title
    /// strip says "n goods bought for c", the log "Bought n goods at p$/ton" / "Price: c$"; then the market update
    /// reports its price changes (PRICEUP / PRICEDOWN). "No room for goods!" and "goods (c) too expensive!" go to the
    /// title strip; the latter, for a purchase without the prompt, also explains the Shift key (TUTORIAL18).
    /// </summary>
    public void Buy(int ship, int g, bool ask)
    {
        if (Market.IsBoycotted(Nation, g))
        {
            KissUp(g, null);
            return;
        }
        var u = Actions.Unit(ship);
        if (UnitCargo.FreeSpace(Rules, u, (Goods)g, out int room) == 0)
        {
            ShowTitle($"{_labels.ColonyMessage[4]} {GoodsName(g)}!");
            return;
        }
        int max = Math.Min(room, UnitCargo.HoldCapacity);
        if (!ask)
        {
            DoBuy(ship, g, null);
            return;
        }
        Vars.SetString(0, GoodsName(g)).SetString(1, UnitName(ship)).SetNumber(0, max).SetNumber(1, Market.AskPrice(Nation, g));
        AskNumber("HOWMUCH4", max, n => DoBuy(ship, g, Math.Min(n, max)));
    }

    private void DoBuy(int ship, int g, int? amount)
    {
        if (amount is <= 0) return;
        int ask = Market.AskPrice(Nation, g);
        UnitCargo.FreeSpace(Rules, Actions.Unit(ship), (Goods)g, out int room);
        int want = Math.Min(room, UnitCargo.HoldCapacity);
        if (amount is int r && r <= want) want = r;
        int cost = (short)(ask * want);
        int gold = Actions.NationState.Gold;
        if (gold < cost)
        {
            ShowTitle($"{GoodsName(g)} ({cost}) {_labels.ColonyMessage[8]}");
            if (amount == null && Stack != null)
            {
                Vars.SetString(0, GoodsName(g)).SetNumber(0, ask).SetNumber(1, gold);
                _dialogs.Show(Stack, "TUTORIAL18");
            }
            return;
        }
        var changes = new List<(int Goods, int Change)>();
        int got = Market.Buy(ship, (Goods)g, amount, changes);
        if (got == 0) return;
        int paid = (short)(ask * got);
        ShowTitle($"{Math.Min(got, 100)} {GoodsName(g)} {_labels.ColonyMessage[0]} {paid}");
        Log(new EuropeLogLine($"{_labels.Misc[136]} {got} {GoodsName(g)} {_labels.Misc[137]} {ask}{_labels.Misc[138]}"),
            new EuropeLogLine($"{_labels.Misc[139]}: {paid}$"));
        ShowPriceChanges(changes);
    }

    /// <summary>
    /// FUN_0006edb4: sells the goods of hold <paramref name="slot"/> (HOWMUCH5 when asked); a boycott offers to
    /// pay the arrears (KISSUP) instead. The title strip says "n goods sold for g. t% Tax: x. Net: y", the log
    /// lists price, tax and net, then the market update reports its price changes. Unlike the original, which
    /// always sells the first hold with those goods (FUN_000504da), the dragged hold is the one sold.
    /// </summary>
    public void Sell(int ship, int slot, bool ask)
    {
        var u = Actions.Unit(ship);
        if (slot >= u.HoldCount) return;
        int g = (int)u.GetCargoType(slot);
        if (Market.IsBoycotted(Nation, g))
        {
            KissUp(g, null);
            return;
        }
        int have = u.CargoAmounts[slot];
        if (!ask)
        {
            DoSell(ship, slot, UnitCargo.HoldCapacity);
            return;
        }
        Vars.SetString(0, GoodsName(g)).SetNumber(0, have).SetNumber(1, Market.SellPrice(Nation, g))
            .SetString(2, Rules.Nations[Nation].HomePort);
        AskNumber("HOWMUCH5", have, n => DoSell(ship, slot, Math.Min(n, have)));
    }

    private void DoSell(int ship, int slot, int max)
    {
        if (max <= 0) return;
        var u = Actions.Unit(ship);
        int g = slot < u.HoldCount ? (int)u.GetCargoType(slot) : -1;
        int bid = g >= 0 ? Market.SellPrice(Nation, g) : 0;
        var changes = new List<(int Goods, int Change)>();
        var r = g >= 0 ? Market.SellSlot(ship, slot, max, false, changes) : default;
        if (!r.Sold)
        {
            if (g >= 0) ShowTitle($"{_labels.ColonyMessage[9]} {GoodsName(g)} {_labels.ColonyMessage[10]}");
            return;
        }
        ShowSale(g, bid, r);
        ShowPriceChanges(changes);
    }

    /// <summary>FUN_0006edb4 (0x6eee8..): title message and log of a sale.</summary>
    private void ShowSale(int g, int bid, EuropeMarket.SaleResult r)
    {
        ShowTitle($"{r.Amount} {GoodsName(g)} {_labels.ColonyMessage[1]} {r.Gross}. " +
                  $"{(sbyte)Actions.NationState.TaxRate}{_labels.ColonyMessage[17]} {r.Tax}{_labels.ColonyMessage[18]} {r.Net}");
        Log(SaleLines(g, bid, r));
    }

    private EuropeLogLine[] SaleLines(int g, int bid, EuropeMarket.SaleResult r) =>
    [
        new($"{_labels.Misc[135]} {r.Amount} {GoodsName(g)} {_labels.Misc[137]} {bid}{_labels.Misc[138]}"),
        new($"{_labels.Misc[139]}:", $"{r.Gross}$"),
        new($"{(sbyte)Actions.NationState.TaxRate}{_labels.Misc[140]}:", $"-{r.Tax}$"),
        new("", Rule: true),
        new($"{_labels.Misc[141]}:", $"{r.Net}$"),
    ];

    /// <summary>
    /// FUN_0006c8dc: for a human nation every price the market update moved is announced in turn - PRICEUP /
    /// PRICEDOWN with STRING0 goods, STRING1 home port, NUMBER0 the new bid (FUN_0006c8bc).
    /// </summary>
    public void ShowPriceChanges(IReadOnlyList<(int Goods, int Change)> changes)
    {
        if (!Market.IsHuman(Nation)) return;
        void Next(int i)
        {
            if (i >= changes.Count || Stack == null) return;
            var (g, change) = changes[i];
            Vars.SetString(0, GoodsName(g)).SetString(1, Rules.Nations[Nation].HomePort).SetNumber(0, Market.SellPrice(Nation, g));
            _dialogs.Show(Stack, change > 0 ? "PRICEUP" : "PRICEDOWN", _ => Next(i + 1));
        }
        Next(0);
    }

    /// <summary>
    /// FUN_00037f94 mode 1 (the 'U' key): sells, without a prompt, the goods of the least valuable hold
    /// (<see cref="EuropeActions.UnloadOneSlot"/>) via FUN_0006edb4, i.e. the first hold carrying those goods.
    /// An empty ship gives "No cargo on board!" (Misc 22).
    /// </summary>
    public void UnloadOne(int ship)
    {
        int slot = Actions.UnloadOneSlot(ship);
        if (slot < 0)
        {
            ShowTitle(_labels.Misc[22]);
            return;
        }
        var g = Actions.Unit(ship).GetCargoType(slot);
        if (Market.IsBoycotted(Nation, (int)g))
        {
            KissUp((int)g, null);
            return;
        }
        DoSell(ship, UnitCargo.FindSlot(Actions.Unit(ship), g), UnitCargo.HoldCapacity);
    }

    /// <summary>FUN_0006f832 (KISSUP): pay the arrears to lift a boycott (choice 2).</summary>
    private void KissUp(int g, Action? then)
    {
        if (Stack == null) return;
        int cost = Market.ArrearsCost(Nation, g);
        Vars.SetString(0, GoodsName(g)).SetString(1, Rules.Nations[Nation].HomePort).SetNumber(0, cost);
        _dialogs.Show(Stack, "KISSUP", r =>
        {
            if (r.Choice != 2) return;
            Market.PayArrears(Nation, g, true, out bool paid);
            if (!paid)
            {
                Vars.SetNumber(0, Actions.NationState.Gold);
                _dialogs.Show(Stack, "NOTENOUGH");
                return;
            }
            then?.Invoke();
        });
    }

    /// <summary>
    /// FUN_0006f278: moves the goods of a hold to another ship in port (HOWMUCH3 when asked); title strip
    /// "n goods moved to {ship}", "No room for goods!" or "Nothing to transfer!".
    /// </summary>
    public void Transfer(int from, int slot, int to, bool ask)
    {
        var a = Actions.Unit(from);
        int g = (int)a.GetCargoType(slot);
        if (UnitCargo.FreeSpace(Rules, Actions.Unit(to), (Goods)g, out int room) == 0)
        {
            ShowTitle($"{_labels.ColonyMessage[4]} {GoodsName(g)}!");
            return;
        }
        int max = Math.Min(Math.Min(room, 100), a.CargoAmounts[slot]);
        void Do(int n)
        {
            int moved = Actions.Transfer(from, slot, to, n);
            ShowTitle(moved > 0 ? $"{moved} {GoodsName(g)} {_labels.ColonyMessage[2]} {UnitName(to)}" : _labels.ColonyMessage[11]);
        }
        if (!ask)
        {
            Do(max);
            return;
        }
        Vars.SetString(0, GoodsName(g)).SetString(1, UnitName(from)).SetString(2, UnitName(to)).SetNumber(0, max);
        AskNumber("HOWMUCH3", max, n => Do(Math.Min(n, max)));
    }

    private void AskNumber(string section, int def, Action<int> done)
    {
        if (Stack == null)
        {
            done(def);
            return;
        }
        _dialogs.NumberInput(Stack, section, def, r =>
        {
            if (!r.Cancelled) done(r.Number);
        });
    }

    // ------------------------------------------------------------------ ships

    /// <summary>FUN_0006f63e: EUROPESHIPCLICK with the four EUROPESHIPOPTIONS.</summary>
    public void ShipOptions(int ship)
    {
        if (Stack == null) return;
        Vars.SetString(0, UnitName(ship));
        var popup = ChoicePopup("EUROPESHIPCLICK", "EUROPESHIPOPTIONS", 4, null);
        if (popup == null) return;
        ShowPopup(popup, choice =>
        {
            switch (choice)
            {
                case 1:
                    Actions.ShipToFront(ship);
                    View.SelectedShip = 0;
                    break;
                case 2:
                    SailAway(ship);
                    break;
                case 3:
                    UnloadAll(ship);
                    break;
            }
        });
    }

    /// <summary>EUROPESHIPOPTIONS 3: sells every hold; boycotted goods stay aboard (SOMEBOYCOTT).</summary>
    private void UnloadAll(int ship)
    {
        var prices = Enumerable.Range(0, EuropeLayout.GoodsCount).Select(g => Market.SellPrice(Nation, g)).ToArray();
        var (sales, boycotted) = Actions.UnloadAll(ship);
        if (sales.Count > 0)
        {
            var (g, r) = sales[^1];
            Log(SaleLines((int)g, prices[(int)g], r));
        }
        if (boycotted && Stack != null) _dialogs.Show(Stack, "SOMEBOYCOTT");
    }

    /// <summary>FUN_0006f4ea: SAILAWAY (default yes) → the ship sails for the New World (FUN_0003873c).</summary>
    public void SailAway(int ship)
    {
        void Go()
        {
            Actions.Transit.SailToAmerica(ship);
            SelectedShip();
        }
        if (Stack == null)
        {
            Go();
            return;
        }
        _dialogs.Show(Stack, "SAILAWAY", r =>
        {
            if (r.Choice == 1) Go();
        }, 1);
    }

    // ------------------------------------------------------------------ dock units

    /// <summary>FUN_0007024e: EUROPEARM with the applicable ARMOPTIONS lines.</summary>
    public void ArmOptions(int unit)
    {
        if (Stack == null) return;
        var (muskets, tools, horses) = Actions.ArmPrices(unit);
        Vars.SetNumber(0, muskets).SetNumber(1, tools).SetNumber(2, horses);
        var choices = Actions.ArmChoices(unit);
        var popup = ChoicePopup("EUROPEARM", "ARMOPTIONS", 12, choices.ToDictionary(c => (int)c.Option, c => c.Affordable));
        if (popup == null) return;
        ShowPopup(popup, choice =>
        {
            if (choice < 1 || choice > 12) return;
            var opt = (ArmOption)choice;
            int sfx = Actions.ApplyArm(unit, opt);
            if (opt == ArmOption.MoveToFront) View.SelectedDock = 0;
            if (sfx != 0) Stack?.Audio.PlaySfx(sfx);
        });
    }

    /// <summary>
    /// Builds a popup from <paramref name="section"/> with choices taken from the lines of
    /// <paramref name="options"/> (FUN_0001aa38); <paramref name="enabled"/> lists the line numbers offered
    /// (value false = disabled, FUN_0001a984), or null for all.
    /// </summary>
    private Popup? ChoicePopup(string section, string options, int count, IReadOnlyDictionary<int, bool>? enabled)
    {
        var popup = _dialogs.Create(new PopupRequest { Section = section });
        var lines = _dialogs.Text.Section(options)?.ToList();
        if (popup == null || lines == null) return null;
        for (int i = 1; i <= count && i <= lines.Count; i++)
        {
            if (enabled != null && !enabled.ContainsKey(i)) continue;
            var c = PopupParser.AddChoice(popup, Vars.Substitute(lines[i - 1]), i);
            if (enabled != null && !enabled[i]) c.Disabled = true;
        }
        popup.Selected = popup.Choices.LastOrDefault(c => !c.Disabled);
        popup.Layout();
        return popup;
    }

    /// <summary>
    /// Shows a built popup; when it was closed by the help key / right button (DAT_00076b88) and
    /// <paramref name="help"/> is given, that runs with the selected choice instead of <paramref name="done"/>.
    /// </summary>
    private void ShowPopup(Popup popup, Action<int> done, Action<int>? help = null) =>
        Stack!.Show(new PopupScene(popup, _dialogs.Renderer), s =>
        {
            int choice = s.Result?.Choice ?? -1;
            if (help != null && s.Result?.Help == true) help(choice);
            else done(choice);
        });

    // ------------------------------------------------------------------ buttons

    /// <summary>FUN_00071580: RECRUIT - one of the three colonists in the pool for the recruit price.</summary>
    public void Recruit()
    {
        if (Stack == null) return;
        int price = Docks.RecruitPrice(Nation);
        Vars.SetNumber(0, price);
        var popup = _dialogs.Create(new PopupRequest { Section = "RECRUIT", HelpAvailable = true });
        if (popup == null) return;
        PopupParser.AddChoice(popup, _labels.Misc[3], 4);
        bool afford = Actions.NationState.Gold >= price;
        for (int i = 0; i < 3; i++)
        {
            int job = Actions.NationState.Bytes02[i];
            var c = PopupParser.AddChoice(popup, Rules.Jobs[job == 0x1C ? 0x13 : job].Name, i + 1);
            c.Disabled = !afford;
        }
        popup.Selected = popup.Choices[0];
        popup.Layout();
        ShowPopup(popup, choice =>
        {
            if (choice is >= 1 and <= 3) Docks.Recruit(Nation, choice - 1);
        }, choice =>
        {
            // FUN_00071580: help on a recruit shows its skill page (FUN_00041d4e, 0x1C as 0x13), then RECRUIT again.
            if (choice is < 1 or > 3) return;
            int job = Actions.NationState.Bytes02[choice - 1];
            ShowPedia(PediaTopic.Skill(job == 0x1C ? 0x13 : job), Recruit);
        });
    }

    /// <summary>FUN_00071838: PURCHASE (artillery and ships) and REALLYBUY.</summary>
    public void Purchase()
    {
        if (Stack == null) return;
        var popup = _dialogs.Create(new PopupRequest { Section = "PURCHASE", HelpAvailable = true });
        if (popup == null) return;
        PopupParser.AddChoice(popup, _labels.Misc[3], 1);
        int gold = Actions.NationState.Gold;
        for (int i = 0; i < Rules.EuropeOffers.Count; i++)
        {
            var o = Rules.EuropeOffers[i];
            int price = Docks.OfferPrice(Nation, i);
            var c = PopupParser.AddChoice(popup, $"{Rules.Units[o.UnitType].Name}|   {price}", i + 2);
            c.Disabled = gold < price;
        }
        popup.Selected = popup.Choices[0];
        popup.Layout();
        ShowPopup(popup, choice =>
        {
            int offer = choice - 2;
            if (offer < 0 || offer >= Rules.EuropeOffers.Count) return;
            int price = Docks.OfferPrice(Nation, offer);
            Vars.SetString(0, Rules.Units[Rules.EuropeOffers[offer].UnitType].Name).SetNumber(0, price);
            _dialogs.Show(Stack!, "REALLYBUY", r =>
            {
                if (r.Choice == 1) Docks.Purchase(Nation, offer);
            }, 2);
        }, choice =>
        {
            // FUN_00071838: help on an offer shows its unit page (FUN_00040cd0, type 0x804F7 + 6 × offer), then PURCHASE.
            int offer = choice - 2;
            if (offer < 0 || offer >= Rules.EuropeOffers.Count) return;
            ShowPedia(PediaTopic.Unit(Rules.EuropeOffers[offer].UnitType), Purchase);
        });
    }

    /// <summary>FUN_00070e48: KINGRECRUIT - the trainable experts by ascending price, twenty per page.</summary>
    public void Train(int page = 0)
    {
        if (Stack == null) return;
        var jobs = Rules.Jobs.Where(j => j.EuropePrice > 0).OrderBy(j => j.EuropePrice).ToList();
        var popup = _dialogs.Create(new PopupRequest { Section = "KINGRECRUIT", HelpAvailable = true });
        if (popup == null) return;
        const int PerPage = 20, More = 0x62;
        PopupParser.AddChoice(popup, _labels.Misc[3], 1);
        int gold = Actions.NationState.Gold;
        foreach (var j in jobs.Skip(page * PerPage).Take(PerPage))
        {
            var c = PopupParser.AddChoice(popup, $"{j.Name}|   {_labels.Misc[13]} {j.EuropePrice}{_labels.Misc[14]}", j.Index + 2);
            c.Disabled = gold < j.EuropePrice;
        }
        bool more = jobs.Count > (page + 1) * PerPage;
        if (more) PopupParser.AddChoice(popup, _labels.ColonyTitle[6], More);
        popup.Selected = popup.Choices[0];
        popup.Layout();
        ShowPopup(popup, choice =>
        {
            if (choice == More) Train(more ? page + 1 : 0);
            else if (choice >= 2) Docks.Train(Nation, (Job)(choice - 2));
        }, choice =>
        {
            // FUN_00070e48: help on an expert shows its skill page (FUN_00041d4e), then KINGRECRUIT again.
            if (choice == More) Train(more ? page + 1 : 0);
            else if (choice >= 2) ShowPedia(PediaTopic.Skill(choice - 2), () => Train(page));
        });
    }

    private EuropeDocks Docks => Actions.Docks;
}
