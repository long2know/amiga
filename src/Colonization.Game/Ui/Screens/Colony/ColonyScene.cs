using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.Europe;
using Colonization.Game.Ui.Screens.Pedia;
using Colonization.Game.World;

namespace Colonization.Game.Ui.Screens.ColonyView;

/// <summary>
/// The colony screen (hunk95, main loop FUN_0006b6c6 / FUN_0006b89e / keys FUN_0006b992). Colonists are moved between
/// buildings, the surroundings and the outside by dragging them (FUN_00069792 / FUN_00069c76 / FUN_00069944); a click on
/// the selected colonist opens the profession popup (FUN_000689b4). Goods are dragged between the warehouse and the
/// holds of the selected carrier (FUN_0006a00c / FUN_0006a2ac, Shift asks for the amount). The three tabs switch the
/// lower-right panel (production, units present, build with BUY / CHANGE). The band above the surroundings renames
/// the colony (FUN_0006b83c), the door leaves (FUN_0006b88a).
/// Touch: a tap picks an item up and the next tap places it (tapping the picked item again acts as a click); a
/// long press (delivered as the right button) opens the Colonizopedia for the item under the finger.
/// </summary>
public sealed class ColonyScene : Scene
{
    /// <summary>FUN_00069012 → FUN_00029f1e(0x2C): the colony music event.</summary>
    public const int MusicEvent = 0x2C;
    public const int KeyLoad = '=', KeyLoadAmount = '+', KeyUnload = '-', KeyUnloadAmount = '_';
    public const int KeyBuy = 'B', KeyChange = 'C', KeyRename = 'R', KeyAmount = '#';

    private readonly Dialogs _dialogs;
    private readonly GameLabels _labels;
    private readonly GameAssets _assets;
    private readonly Palette _palette;
    private readonly Func<int, bool>? _abandon;
    private Pick? _press;
    private Pick? _picked;
    private bool _dragged;
    private bool _wasSelected;

    /// <summary>
    /// Opens colony <paramref name="colonyIndex"/>. <paramref name="abandon"/> is called when the player confirms
    /// ABANDON (moving the last colonist out); it must remove the colony and return true, the screen then closes.
    /// </summary>
    public ColonyScene(GameState state, int colonyIndex, GameAssets assets, GameRules rules, GameLabels labels, Dialogs dialogs,
        GameRandom random, WorldMap? map = null, Func<int, bool>? abandon = null)
        : this(new ColonyActions(state, rules, random, colonyIndex, map), assets, labels, dialogs, abandon) { }

    public ColonyScene(ColonyActions actions, GameAssets assets, GameLabels labels, Dialogs dialogs, Func<int, bool>? abandon = null)
    {
        Actions = actions;
        actions.ComputeClaims(); // 0x6C4A4: FUN_0004f87c when the screen opens
        _dialogs = dialogs;
        _labels = labels;
        _assets = assets;
        _abandon = abandon;
        _palette = assets.Palette("Colony.pik");
        Renderer = new ColonyRenderer(actions, labels, assets, dialogs);
        Resort();
    }

    /// <summary>FUN_000680c8 → FUN_00065346: a full redraw (FUN_0006814c) sorts the residents by occupation.</summary>
    private void Resort()
    {
        View.SelectedColonist = ColonistOrder.Sort(C, View.SelectedColonist);
        Actions.Refresh();
        if (Stack != null) FoodTutorial(Stack);
    }

    private GameHeader Header => Actions.State.Header;
    private bool Tutorial => (Header.GameFlags & 0x80) != 0;

    /// <summary>
    /// FUN_000681ec: after a redraw of the production, tutorial games show TUTORIAL16 once (hint bit 0x10) while the
    /// colony lacks food (deficit 0x82630 or shortage 0x82658 of food).
    /// </summary>
    private void FoodTutorial(SceneStack stack)
    {
        if (!Tutorial || (Header.HintFlags & 0x10) != 0) return;
        if (Actions.Production.Deficit[0] == 0 && Actions.Production.Shortage[0] == 0) return;
        _dialogs.Show(stack, "TUTORIAL16");
        Header.HintFlags |= 0x10;
    }

    /// <summary>
    /// FUN_0006c44a 0x6C51A..0x6C68C, the colony screen opens in a tutorial game: TUTORIAL4 once (option bit 0x80)
    /// names what the first colonist produces (FUN_0004df74; a carpenter's hammers) and another goods its square
    /// could yield (the last of yields 0..7 of its terrain that is non-zero, food if none); then TUTORIAL12 once
    /// (option bit 0x8000) when a ship (types 13..18) is in the colony. Both under picture MSS5.
    /// </summary>
    private void OpeningTutorials(SceneStack stack)
    {
        void Ships()
        {
            if (!Tutorial || (Header.OptionFlags & 0x8000) != 0) return;
            if (!Actions.Stacks.UnitsAt(C.X, C.Y).Any(u => (int)Actions.Unit(u).Type is > 12 and < 19)) return;
            Vars.SetString(0, C.Name);
            _dialogs.ShowMss(stack, "TUTORIAL12", 5);
            Header.OptionFlags |= 0x8000;
        }

        if (!Tutorial || (Header.OptionFlags & 0x80) != 0)
        {
            Ships();
            return;
        }
        int job = Actions.Context.Occupation(C, 0), now, other = 0;
        if (job == (int)Job.Carpenter) now = 0x10;
        else
        {
            now = job;
            // DEVIATION: FUN_0004e79a leaves its outputs unset for a colonist inside a building (the original then
            // reads a stale square); the alternative stays food.
            if (ColonyJobMenu.FindTile(C, 0) is var (a, b))
            {
                int t = Actions.Map.EffectiveType(C.X + a - 2, C.Y + b - 2);
                for (int g = 0; g < 8; g++)
                    if (Rules.Terrain[t].Yields[g] != 0 && g != job) other = g;
            }
        }
        Vars.SetString(0, now >= 0 && now < Rules.Cargo.Count ? Rules.Cargo[now].Name : "").SetString(1, Rules.Cargo[other].Name);
        Header.OptionFlags |= 0x80;
        _dialogs.ShowMss(stack, "TUTORIAL4", 5, _ => Ships());
    }

    public ColonyActions Actions { get; }
    public ColonyRenderer Renderer { get; }
    public ColonyViewState View { get; } = new();

    private Colony C => Actions.Colony;
    private GameRules Rules => Actions.Rules;
    private PopupVariables Vars => _dialogs.Variables;

    public override bool IsOpaque => true;
    public override Palette? Palette => _palette;

    public override IReadOnlyList<ContextAction> ContextActions =>
    [
        new(_labels.ColonyTitle[2], KeyBuy),
        new(_labels.ColonyTitle[3], KeyChange),
        new("Rename", KeyRename),
        new(View.AskAmount ? "Amount: ask" : "Amount: full", KeyAmount),
        new("Exit", GameKeys.Escape),
    ];

    public override void Attach(SceneStack stack)
    {
        base.Attach(stack);
        stack.Audio.PlayMusic(MusicEvent);
        if (!ReadOnly) OpeningTutorials(stack);
    }

    public override void Render(Surface surface)
    {
        Renderer.ShowNumbers = View.ShowNumbers;
        Renderer.Render(surface, View);
    }

    // ------------------------------------------------------------------ hit testing

    /// <summary>Something under the pointer: the FUN_0006951e area plus the item within it.</summary>
    public sealed record Pick(ColonyArea Area, int Index = -1, int Colonist = -1, int Unit = -1, int Slot = -1, int Goods = -1,
        int A = -1, int B = -1)
    {
        public bool Draggable => Colonist >= 0 || Goods >= 0;
    }

    public Pick HitTest(int x, int y)
    {
        var area = ColonyLayout.AreaAt(x, y);
        switch (area)
        {
            case ColonyArea.Buildings:
                {
                    int lot = ColonyLayout.LotAt(x, y, Actions.Lots);
                    return new Pick(area, lot, Renderer.ColonistAtInBuilding(lot, x, y));
                }
            case ColonyArea.Map:
                {
                    var (a, b) = ColonyLayout.CellAt(x, y);
                    if (a < 0) return new Pick(ColonyArea.None);
                    int w = a == 2 && b == 2 ? -1 : ColonyContext.TileWorker(C, a, b);
                    return new Pick(area, a * 5 + b, w, A: a, B: b);
                }
            case ColonyArea.Strip:
                return new Pick(area, -1, Renderer.StripColonistAt(x, y));
            case ColonyArea.Ships:
                {
                    var ships = Actions.Carriers();
                    int i = ColonyLayout.IndexAt(Math.Min(ships.Count, ColonyLayout.MaxShips), ColonyLayout.ShipSlot, x, y);
                    if (i >= 0) return new Pick(area, i, Unit: ships[i]);
                    int h = ColonyLayout.HoldAt(x, y);
                    int sel = SelectedCarrier();
                    if (h >= 0 && sel >= 0 && h < Actions.Unit(sel).HoldCount)
                        return new Pick(area, -1, Unit: sel, Slot: h, Goods: (int)Actions.Unit(sel).GetCargoType(h));
                    return new Pick(area);
                }
            case ColonyArea.Panel:
                {
                    if (View.Mode == 1)
                    {
                        var units = Actions.UnitsPresent();
                        int i = ColonyLayout.IndexAt(Math.Min(units.Count, ColonyLayout.MaxUnitsShown), ColonyLayout.UnitSlot, x, y);
                        if (i < 0) return new Pick(area);
                        return new Pick(area, i, Actions.ColonistIndexOf(units[i]), units[i]);
                    }
                    if (View.Mode == 2)
                    {
                        if (C.Production < 0x80 && Renderer.BuyRect.Contains(x, y)) return new Pick(area, 0);
                        if (Renderer.ChangeRect.Contains(x, y)) return new Pick(area, 1);
                    }
                    return new Pick(area);
                }
            case ColonyArea.Modes:
                return new Pick(area, ColonyLayout.TabAt(x, y, Renderer.TabHeight));
            case ColonyArea.Warehouse:
                {
                    int g = ColonyLayout.GoodsAt(x, y);
                    return g < 0 ? new Pick(ColonyArea.None) : new Pick(area, g, Goods: g);
                }
            case ColonyArea.Exit:
            case ColonyArea.Title:
                return new Pick(area);
            default:
                return new Pick(ColonyArea.None);
        }
    }

    /// <summary>0x78390: the selected carrier, or -1.</summary>
    public int SelectedCarrier()
    {
        var ships = Actions.Carriers();
        if (ships.Count == 0) return -1;
        View.SelectedShip = Math.Clamp(View.SelectedShip, 0, ships.Count - 1);
        return ships[View.SelectedShip];
    }

    // ------------------------------------------------------------------ input

    /// <summary>
    /// The read-only view of an infiltrated foreign colony (hunk69_start with 0x78C9C = 1): FUN_0006c44a only
    /// draws the screen with the units panel and waits for any key or click (FUN_00026e26).
    /// </summary>
    public bool ReadOnly { get; init; }

    public override void Update(InputState input, TimeSpan dt)
    {
        View.PointerX = input.MouseX;
        View.PointerY = input.MouseY;
        if (ReadOnly)
        {
            if (input.TryReadKey(out _) || input.WasPressed(MouseButtons.Left) || input.WasPressed(MouseButtons.Right))
                Finish();
            return;
        }
        bool shift = (input.Modifiers & InputModifiers.Shift) != 0;
        while (input.TryReadKey(out int key))
        {
            HandleKey(key, shift);
            if (IsFinished || Stack?.Top != this) return;
        }

        if (input.WasPressed(MouseButtons.Right))
        {
            // FUN_0006b89e with 0x77928: help on the item under the pointer (FUN_00042112); also drops a picked item.
            if (_picked != null) ClearPick();
            else Help(HitTest(input.MouseX, input.MouseY));
            return;
        }

        if (input.WasPressed(MouseButtons.Left))
        {
            _press = HitTest(input.MouseX, input.MouseY);
            _dragged = false;
            _wasSelected = _press.Colonist >= 0 && _press.Colonist == View.SelectedColonist
                || _press.Area == ColonyArea.Ships && _press.Index >= 0 && _press.Index == View.SelectedShip
                || _press.Area == ColonyArea.Panel && View.Mode == 1 && _press.Index >= 0 && _press.Index == View.SelectedUnit;
            if (_press.Area == ColonyArea.Panel && View.Mode == 2 && _press.Index >= 0) View.PressedButton = _press.Index;
            if (_picked == null) Select(_press);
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
                if (here == picked) Click(picked, true);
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
            Click(press, _wasSelected);
        }
    }

    private void ClearPick()
    {
        _picked = null;
        View.PickedRect = null;
    }

    private Rect? PickRect(Pick p)
    {
        if (p.Goods >= 0) return p.Area == ColonyArea.Warehouse ? ColonyLayout.GoodsRect(p.Goods) : ColonyLayout.HoldRect(p.Slot);
        switch (p.Area)
        {
            case ColonyArea.Map: return ColonyLayout.CellRect(p.A, p.B);
            case ColonyArea.Buildings: return Renderer.ColonistRectInBuilding(p.Index, p.Colonist);
            case ColonyArea.Panel when p.Index >= 0: return ColonyLayout.UnitSlot(p.Index).Bounds;
            case ColonyArea.Strip:
                foreach (var (w, x, f) in Renderer.StripLayout())
                    if (w == p.Colonist) return new Rect(x, ColonyLayout.StripY, f?.Width ?? 16, f?.Height ?? 16);
                return null;
            default: return null;
        }
    }

    private int DragFrame(Pick p)
    {
        if (p.Goods >= 0) return 0x17 + p.Goods;
        if (p.Colonist >= 0) return ColonyScreenTables.ColonistFrame(Actions.Context, C, p.Colonist);
        return p.Unit >= 0 ? EuropeLayout.IconFrame(Rules, Actions.Unit(p.Unit)) : 0;
    }

    /// <summary>A press selects the colonist (0x826bc), carrier (0x78390), unit (0x826ba) or goods (0x7838c) under it.</summary>
    private void Select(Pick p)
    {
        if (p.Colonist >= 0) View.SelectedColonist = p.Colonist;
        switch (p.Area)
        {
            case ColonyArea.Ships when p.Index >= 0:
                View.SelectedShip = p.Index;
                break;
            case ColonyArea.Panel when View.Mode == 1 && p.Index >= 0:
                View.SelectedUnit = p.Index;
                break;
            case ColonyArea.Warehouse:
                View.SelectedGoods = p.Goods;
                break;
            case ColonyArea.Map when p.A >= 0:
                View.CursorA = p.A;
                View.CursorB = p.B;
                break;
        }
    }

    /// <summary>A click without a drag (FUN_00069792 / FUN_00069c76 / FUN_00069944 / FUN_0006b6a4 / FUN_00069ee0 / FUN_0006aca6).</summary>
    public void Click(Pick p, bool again)
    {
        switch (p.Area)
        {
            case ColonyArea.Buildings:
            case ColonyArea.Strip:
                if (p.Colonist >= 0)
                {
                    if (again) JobPopup(p.Colonist);
                }
                else if (p.Area == ColonyArea.Buildings && p.Index >= 0 && Actions.Lots[p.Index] is int b && b >= 0)
                {
                    // Click on an empty building: CUSTOM for the custom house (FUN_000698a2), else the selected colonist moves in.
                    if (ColonyLots.Root(Rules, b) == (int)Building.CustomHouse) CustomHouse();
                    else if (View.SelectedColonist >= 0) DropColonistOnBuilding(View.SelectedColonist, b);
                }
                break;
            case ColonyArea.Map:
                if (p.Colonist >= 0)
                {
                    if (again) JobPopup(p.Colonist);
                }
                else if (View.SelectedColonist >= 0 && !(p.A == 2 && p.B == 2))
                    PlaceOnTile(View.SelectedColonist, p.A, p.B); // FUN_000693fa
                break;
            case ColonyArea.Ships:
                if (p.Index >= 0 && again) UnitOptions(p.Unit);
                else if (p.Slot >= 0) UnloadHold(p.Unit, p.Slot, View.AskAmount);
                break;
            case ColonyArea.Panel:
                if (View.Mode == 0) View.ShowNumbers = !View.ShowNumbers; // FUN_0006b68a
                else if (View.Mode == 1 && p.Index >= 0 && again) UnitOptions(p.Unit);
                else if (View.Mode == 2 && p.Index == 0) BuyProduction();
                else if (View.Mode == 2 && p.Index == 1) ChangeProduction();
                break;
            case ColonyArea.Modes:
                if (p.Index >= 0) View.Mode = p.Index; // FUN_0006805a
                break;
            case ColonyArea.Warehouse:
                if (again) LoadSelected(View.AskAmount);
                break;
            case ColonyArea.Exit:
                Finish();
                break;
            case ColonyArea.Title:
                Rename();
                break;
        }
    }

    /// <summary>The end of a drag (or the second tap): moves a colonist or goods to the item under (x, y).</summary>
    public void Drop(Pick from, int x, int y, bool ask)
    {
        var to = HitTest(x, y);
        if (from.Goods >= 0)
        {
            if (from.Area == ColonyArea.Warehouse)
            {
                if (to.Area != ColonyArea.Ships) return;
                int carrier = to.Unit >= 0 ? to.Unit : SelectedCarrier();
                if (to.Index >= 0) View.SelectedShip = to.Index;
                LoadGoods(carrier, from.Goods, ask);
            }
            else if (to.Area == ColonyArea.Warehouse) UnloadHold(from.Unit, from.Slot, ask);
            else if (to.Area == ColonyArea.Ships && to.Index >= 0 && to.Unit != from.Unit) TransferHold(from.Unit, from.Slot, to.Unit, ask);
            return;
        }
        if (from.Colonist < 0) return;
        int w = from.Colonist;
        switch (to.Area)
        {
            case ColonyArea.Buildings when to.Index >= 0 && Actions.Lots[to.Index] is int b && b >= 0:
                DropColonistOnBuilding(w, b);
                break;
            case ColonyArea.Map when to.A >= 0 && !(to.A == 2 && to.B == 2):
                PlaceOnTile(w, to.A, to.B);
                break;
            case ColonyArea.Strip when from.Area != ColonyArea.Strip:
                // FUN_00069792 (0x697A4): a colonist dragged from a building or cell to the strip opens FUN_000689b4(0).
                JobPopup(w);
                break;
            // The jump table at 0x6B8E0 sends a colonist drag (0x826A4 = 6) only to areas 0..2; over the carriers
            // (area 8) or the panel it ends without effect, so colonists never board by drag and drop.
        }
    }

    private void DropColonistOnBuilding(int w, int b)
    {
        if (ColonyLots.Root(Rules, b) == 0)
        {
            // Stockade family (local_2 == 0x15): FUN_000689b4(1) offers the outdoor professions.
            JobPopup(w, unitsOnly: true);
            return;
        }
        int job = ColonyLots.JobOf(b);
        if (job >= 0 && TryJob(w, job) >= 0) Resort();
    }

    // ------------------------------------------------------------------ jobs

    /// <summary>FUN_000683a2: validates (FUN_0006513c) and applies a job; tile jobs from indoors look for a cell.</summary>
    public int TryJob(int w, int job)
    {
        var check = Actions.Validate(w, job);
        if (check != JobCheck.Ok)
        {
            Refuse(check, w);
            return -1;
        }
        int index = Actions.ApplyJob(w, job, out int sfx);
        if (sfx != 0) Stack?.Audio.PlaySfx(sfx);
        View.SelectedColonist = index;
        return index;
    }

    /// <summary>
    /// FUN_000693fa / FUN_00069d10: FUN_000683a2 validates the tile job, then (0x78CBE set) offers INDIANLAND when a
    /// tribe at peace claims the cell: 1 leaves it, 2 buys it (disabled by FUN_0001a984 when gold is short) followed
    /// by INDIANBRIBE, 3 takes it (FUN_0004d824 then raises the tribe's tension).
    /// </summary>
    public void PlaceOnTile(int w, int a, int b)
    {
        if (Actions.TileJob(w, a, b) is not int job) return;
        var check = Actions.Validate(w, job);
        if (check != JobCheck.Ok)
        {
            Refuse(check, w);
            return;
        }
        if (Actions.ClaimOffer(a, b) is not var (_, tribe, price) || Stack == null)
        {
            FinishPlace(w, a, b, job);
            return;
        }
        Vars.SetString(0, TribeName(tribe)).SetNumber(1, price);
        var popup = _dialogs.Create(new PopupRequest { Section = "INDIANLAND" });
        if (popup == null)
        {
            FinishPlace(w, a, b, job);
            return;
        }
        if (popup.Choices.Count > 1 && Actions.State.Nations[Actions.Owner].Gold < price) popup.Choices[1].Disabled = true;
        ShowPopup(popup, choice =>
        {
            if (choice == 1 || choice < 0) return;
            if (choice == 2)
            {
                Actions.BuyClaim(a, b, tribe, price);
                Vars.SetString(0, TribeName(tribe));
                _dialogs.Show(Stack, "INDIANBRIBE");
            }
            FinishPlace(w, a, b, job);
        });
    }

    private void FinishPlace(int w, int a, int b, int job)
    {
        int index = Actions.FinishPlaceOnTile(w, a, b, job, out int sfx);
        if (index < 0) return;
        if (sfx != 0) Stack?.Audio.PlaySfx(sfx);
        View.SelectedColonist = index;
        Resort();
    }

    /// <summary>FUN_0003da50: the tribe's name.</summary>
    private string TribeName(int tribe) =>
        tribe >= 0 && tribe < Rules.Tribes.Count ? Rules.Tribes[tribe].Name : "";

    /// <summary>The popup of the jump table at 0x68400 for a refused job change; ABANDON for the last colonist.</summary>
    private void Refuse(JobCheck check, int w)
    {
        if (Stack == null) return;
        Vars.SetString(0, C.Name).SetString(1, JobName(Actions.Context.Specialty(C, w)));
        if (check == JobCheck.Abandon)
        {
            _dialogs.Show(Stack, "ABANDON", r =>
            {
                if (r.Choice == 1 && _abandon != null && _abandon(Actions.ColonyIndex)) Finish();
            }, 2);
            return;
        }
        if (ColonyActions.SectionOf(check) is string section) _dialogs.Show(Stack, section);
    }

    private string JobName(int job) => job >= 0 && job < Rules.Jobs.Count ? Rules.Jobs[job].Name : "";

    /// <summary>
    /// FUN_000689b4: "Select a Profession for &lt;expert name&gt;(&lt;job&gt;): " listing jobs 0..24 (only the unit
    /// jobs 0x13..0x18 for <paramref name="unitsOnly"/> or a full colony) as "Name|    = [cur/]estimate goods" plus
    /// " (amount equipment)"; disabled when the equipment is missing (1a984), checked at the specialty (1a9a6);
    /// sixteen per page between "(More)" items; "(CLEAR SPECIALTY)" (hunk84_start) on the first page.
    /// </summary>
    public ColonyJobMenu OpenJobMenu(int w, bool unitsOnly = false) => new(Actions, w, unitsOnly);

    public Popup BuildJobPopup(ColonyJobMenu m)
    {
        int occ = m.Occupation, spec = m.Specialty;
        int named = spec == 0x1C ? 0x13 : spec;
        string title = $"{_labels.ColonyTitle[8]} {ExpertName(named)}";
        if (occ != named && occ != 0x13) title += $"({JobName(occ)})";
        var popup = AdHoc(title + ": ");
        if (m.Pages > 1 && m.Page > 0) PopupParser.AddChoice(popup, _labels.ColonyTitle[6], ColonyJobMenu.ChoiceMore);
        if (m.ClearAvailable && m.Page == 0 && !m.UnitsOnly)
            PopupParser.AddChoice(popup, _labels.Misc[ClearMisc], ColonyJobMenu.ChoiceClear);
        if (m.UnitsOnly && m.Page == 0 && occ < m.First)
        {
            var cur = PopupParser.AddChoice(popup, JobName(occ), occ + 1);
            cur.Checked = occ == m.LastSpecialty;
            popup.Selected = cur;
        }
        foreach (int job in m.PageJobs())
        {
            var avail = m.Available(job);
            string text = JobName(job) + "|   ";
            if (job < 0x13 && job != 0x12)
            {
                text += " = ";
                if (m.OnTile && job <= 8) text += $"{m.Current[job]}/";
                text += $"{m.Value[job]} {Actions.GoodsName(m.Goods[job])}";
            }
            if (job != occ)
                foreach (int g in ColonyJobs.Equipment(job))
                    text += $" ({m.Amount[g]} {Actions.GoodsName(g)})";
            var c = PopupParser.AddChoice(popup, text, job + 1);
            if (job != occ && avail == JobAvailability.Disabled) c.Disabled = true;
            else c.Checked = job == spec || job == 0x17 && spec == 0x15;
            if (job == occ) popup.Selected = c;
        }
        m.LastSpecialty = spec;
        if (m.Pages > 1 && m.Page == 0) PopupParser.AddChoice(popup, _labels.ColonyTitle[6], ColonyJobMenu.ChoiceMore);
        popup.Selected ??= popup.Choices.FirstOrDefault(c => !c.Disabled);
        Fit(popup);
        return popup;
    }

    public void JobPopup(int w, bool unitsOnly = false)
    {
        if (Stack == null || w < 0) return;
        ShowJobMenu(OpenJobMenu(w, unitsOnly));
    }

    private void ShowJobMenu(ColonyJobMenu m)
    {
        ShowPopup(BuildJobPopup(m), choice =>
        {
            if (choice == ColonyJobMenu.ChoiceMore)
            {
                m.Page = m.Page == 0 ? 1 : 0;
                ShowJobMenu(m);
                return;
            }
            m.Close();
            ApplyJobChoice(m, choice);
        });
    }

    /// <summary>0x692D0..0x692EA: LOBOTOMIZE, or FUN_000683a2 then FUN_0004fa4c for a colonist sent outdoors.</summary>
    public void ApplyJobChoice(ColonyJobMenu m, int choice)
    {
        int w = m.Worker;
        if (choice == ColonyJobMenu.ChoiceClear) ClearSpecialty(w);
        else if (choice >= 1 && choice <= 0x19)
        {
            int job = choice - 1;
            int index = TryJob(w, job);
            if (index >= 0 && m.Occupation >= 9 && job < 9) Actions.BestTile(index, job);
            if (index >= 0) w = index;
        }
        if (m.Veteran)
        {
            int u = Actions.Context.TileUnit(C, w);
            int occ = Actions.Context.Occupation(C, w);
            if (u >= 0 && occ == 0x15) Actions.Unit(u).Type = UnitType.ContinentalArmy;
            if (u >= 0 && occ == 0x17) Actions.Unit(u).Type = UnitType.ContinentalCavalry;
        }
        Actions.Refresh();
        Resort();
    }

    /// <summary>LOBOTOMIZE: clears the specialty (0x1C) after confirmation.</summary>
    private void ClearSpecialty(int w)
    {
        Vars.SetString(0, JobName(Actions.Context.Specialty(C, w)));
        _dialogs.Show(Stack!, "LOBOTOMIZE", r =>
        {
            if (r.Choice != 1) return;
            Actions.Context.SetSpecialty(C, w, 0x1C);
            Actions.Refresh();
        }, 2);
    }

    private string ExpertName(int job) => job >= 0 && job < Rules.Jobs.Count ? Rules.Jobs[job].ExpertName : "";

    /// <summary>Misc label "(CLEAR SPECIALTY)".</summary>
    public const int ClearMisc = 44;

    // ------------------------------------------------------------------ units

    /// <summary>
    /// FUN_0006ad20 (units on the colony square, UNITOPTIONS) / FUN_0006a76c (carriers, SHIPOPTIONS): COLONYUNIT with
    /// "Move to front" disabled for the unit already on top, "Clear orders" / "Sentry" disabled when already so,
    /// "Fortify" disabled when fortifying / fortified (and for wagon trains), "Unload all cargo" disabled when empty.
    /// "Sentry / Board ship." only sets the orders; a sentried unit boards a carrier when it sails, there is no
    /// drag-and-drop boarding in the original (see <see cref="Drop"/>).
    /// </summary>
    public void UnitOptions(int unit)
    {
        if (Stack == null || unit < 0) return;
        var u = Actions.Unit(unit);
        bool carrier = (byte)Rules.Units[(int)u.Type].Holds > 0;
        Vars.SetString(0, Actions.UnitName(unit)).SetString(1, "");
        var popup = _dialogs.Create(new PopupRequest { Section = "COLONYUNIT" });
        var lines = _dialogs.Text.Section(carrier ? "SHIPOPTIONS" : "UNITOPTIONS")?.ToList();
        if (popup == null || lines == null) return;
        int count = carrier ? 6 : 5;
        for (int i = 1; i <= lines.Count && i <= count; i++)
        {
            var c = PopupParser.AddChoice(popup, Vars.Substitute(lines[i - 1]), i);
            c.Disabled = !Actions.UnitOptionEnabled(unit, i, carrier);
        }
        popup.Selected = popup.Choices.LastOrDefault();
        popup.Layout();
        ShowPopup(popup, choice =>
        {
            if (choice < 1 || choice >= count || !Actions.UnitOptionEnabled(unit, choice, carrier)) return;
            int sfx = Actions.ApplyUnitOption(unit, choice);
            if (sfx != 0) Stack?.Audio.PlaySfx(sfx);
        });
    }

    // ------------------------------------------------------------------ cargo

    /// <summary>'=' / '+' (FUN_0006a00c): loads the selected goods into the selected carrier.</summary>
    public void LoadSelected(bool ask)
    {
        if (View.SelectedGoods < 0) return;
        LoadGoods(SelectedCarrier(), View.SelectedGoods, ask);
    }

    /// <summary>FUN_0006a00c: up to 100 (or HOWMUCH1) of goods <paramref name="g"/> into <paramref name="carrier"/>.</summary>
    public void LoadGoods(int carrier, int g, bool ask)
    {
        if (carrier < 0)
        {
            Message(_labels.Misc[11]);
            return;
        }
        int max = Actions.MaxLoad(carrier, g);
        if (max <= 0) return;
        if (!ask || Stack == null)
        {
            Actions.Load(carrier, g, max);
            return;
        }
        Vars.SetString(0, Actions.GoodsName(g)).SetString(1, Actions.UnitName(carrier)).SetNumber(0, max);
        AskNumber("HOWMUCH1", max, n => Actions.Load(carrier, g, Math.Min(n, max)));
    }

    /// <summary>'-' / '_': unloads the first hold of the selected carrier holding the selected goods (or its first hold).</summary>
    public void UnloadSelected(bool ask)
    {
        int carrier = SelectedCarrier();
        if (carrier < 0) return;
        var u = Actions.Unit(carrier);
        if (u.HoldCount == 0) return;
        int slot = 0;
        for (int i = 0; i < u.HoldCount; i++)
            if ((int)u.GetCargoType(i) == View.SelectedGoods)
            {
                slot = i;
                break;
            }
        UnloadHold(carrier, slot, ask);
    }

    /// <summary>FUN_0006a2ac: HOWMUCH2, then WAREHOUSEFULL when the warehouse would overflow.</summary>
    public void UnloadHold(int carrier, int slot, bool ask)
    {
        if (carrier < 0) return;
        var u = Actions.Unit(carrier);
        if (slot < 0 || slot >= u.HoldCount) return;
        int g = (int)u.GetCargoType(slot), max = u.CargoAmounts[slot];
        void Do(int n)
        {
            if (n <= 0) return;
            if (Actions.Overfills(g, n) && Stack != null)
            {
                Vars.SetString(0, C.Name).SetString(1, Actions.GoodsName(g))
                    .SetNumber(0, C.Stock[g]).SetNumber(1, ColonyContext.Capacity(C)).SetNumber(2, n);
                _dialogs.Show(Stack, "WAREHOUSEFULL", r =>
                {
                    if (r.Choice == 2) Actions.Unload(carrier, slot, n);
                }, 1);
                return;
            }
            Actions.Unload(carrier, slot, n);
        }
        if (!ask || Stack == null)
        {
            Do(max);
            return;
        }
        Vars.SetString(0, Actions.GoodsName(g)).SetString(1, Actions.UnitName(carrier)).SetString(2, C.Name).SetNumber(0, max);
        AskNumber("HOWMUCH2", max, n => Do(Math.Min(n, max)));
    }

    /// <summary>Hold to another carrier (HOWMUCH3).</summary>
    public void TransferHold(int from, int slot, int to, bool ask)
    {
        var u = Actions.Unit(from);
        if (slot < 0 || slot >= u.HoldCount) return;
        int g = (int)u.GetCargoType(slot);
        int max = Math.Min(u.CargoAmounts[slot], Actions.Room(to, g));
        if (max <= 0) return;
        if (!ask || Stack == null)
        {
            Actions.Transfer(from, slot, to, max);
            return;
        }
        Vars.SetString(0, Actions.GoodsName(g)).SetString(1, Actions.UnitName(from)).SetString(2, Actions.UnitName(to)).SetNumber(0, max);
        AskNumber("HOWMUCH3", max, n => Actions.Transfer(from, slot, to, Math.Min(n, max)));
    }

    private void AskNumber(string section, int def, Action<int> done) =>
        _dialogs.NumberInput(Stack!, section, def, r =>
        {
            if (!r.Cancelled) done(r.Number);
        });

    // ------------------------------------------------------------------ production

    /// <summary>FUN_0006b420: BUYME1 (BUYME0 when the treasury is short), "Complete it." pays.</summary>
    public void BuyProduction()
    {
        int price = Actions.BuyPrice(out _, out _);
        if (price <= 0 || Stack == null) return;
        Vars.SetString(0, Actions.ProductionName((sbyte)C.Production) ?? "").SetNumber(0, price).SetNumber(1, Actions.Gold);
        if (Actions.Gold < price)
        {
            _dialogs.Show(Stack, "BUYME0");
            return;
        }
        _dialogs.Show(Stack, "BUYME1", r =>
        {
            if (r.Choice == 2 && Actions.Buy()) Stack?.Audio.PlaySfx(ColonyActions.SfxCompleted);
        }, 1);
    }

    /// <summary>
    /// FUN_0006b1e8 (CHANGE): "Select An Item To Build" listing FUN_00050b78's codes; one page unless more than 22
    /// (then two of 16 between "(More)" items 0x62 / 0x63). The current production is default and checked; help
    /// (0x76B86) opens the building or unit Colonizopedia article and the popup returns.
    /// </summary>
    public Popup BuildProductionPopup(int page = 0)
    {
        var codes = Actions.ProductionChoices();
        var (pages, perPage) = ProductionPages(codes.Count);
        var popup = AdHoc(_labels.ColonyTitle[4]);
        if (page > 0) PopupParser.AddChoice(popup, _labels.ColonyTitle[6], ChoiceLess);
        foreach (int code in codes.Skip(page * perPage).Take(perPage))
        {
            var c = PopupParser.AddChoice(popup, ProductionItem(code), code + 2);
            if (code == (sbyte)C.Production)
            {
                popup.Selected = c;
                c.Checked = true;
            }
        }
        // 0x6B31C / 0x6B344 make the absent choices 0x65 / 0x64 default, which leaves the first item selected.
        if (page < pages - 1) PopupParser.AddChoice(popup, _labels.ColonyTitle[6], ChoiceMoreProduction);
        popup.HelpAvailable = true;
        popup.Selected ??= popup.Choices.FirstOrDefault();
        Fit(popup);
        return popup;
    }

    public const int ChoiceLess = 0x62, ChoiceMoreProduction = 0x63;

    /// <summary>FUN_00050b50 count → pages: two of 16 when more than 22 (0x6B208), otherwise all on one.</summary>
    public static (int Pages, int PerPage) ProductionPages(int count) => count > 22 ? (2, 16) : (1, count);

    /// <summary>
    /// FUN_0006b072: "(No Production)", or the name in capitals (FUN_00010e50) + " |   (" + hammers still needed
    /// + " hammers)" — "COMPLETE)" for a building the colony already has — then "(" + tools + " tools)" if any.
    /// </summary>
    public string ProductionItem(int code)
    {
        if (code == -1) return _labels.ColonyTitle[5];
        var kind = ColonyBuild.Decode(code, out int item);
        var (hammers, tools) = Actions.Build.Cost(code);
        string text = (Actions.ProductionName(code) ?? "").ToUpperInvariant() + " " + "|   " + "(";
        int left = Math.Max(0, hammers - C.Hammers);
        if (kind == BuildKind.Building && C.HasBuilding((Building)item))
        {
            text += _labels.Misc[CompleteMisc];
            tools = 0;
        }
        else text += $"{left} {Actions.GoodsName(16)}";
        text += ")";
        if (tools != 0) text += $"({tools} {Actions.GoodsName((int)Goods.Tools)})";
        return text;
    }

    /// <summary>Misc label 0x80AB2 "COMPLETE".</summary>
    public const int CompleteMisc = 127;

    public void ChangeProduction(int page = 0)
    {
        if (Stack == null) return;
        Stack.Show(new PopupScene(BuildProductionPopup(page), _dialogs.Renderer), s =>
        {
            if (s.Result is not PopupResult r) return;
            if (r.Choice == ChoiceLess)
            {
                ChangeProduction(page - 1);
                return;
            }
            if (r.Choice == ChoiceMoreProduction)
            {
                ChangeProduction(page + 1);
                return;
            }
            if (r.Choice <= 0) return;
            int code = r.Choice - 2;
            if (r.Help)
            {
                // 0x6B3AC: Colonizopedia for the item, then the popup again.
                var kind = ColonyBuild.Decode(code, out int item);
                PediaTopic? topic = kind == BuildKind.Building ? PediaTopic.Building(item)
                    : kind == BuildKind.Unit ? PediaTopic.Unit(item) : null;
                if (topic is PediaTopic t)
                    Stack.Show(PediaScene.ForTopic(_assets, t, Actions.Owner < 4 ? Actions.Owner : 0), _ => ChangeProduction(page));
                else ChangeProduction(page);
                return;
            }
            Actions.SetProduction(code);
        });
    }

    // ------------------------------------------------------------------ misc

    /// <summary>FUN_0006b83c: RENAMECOLONY (23 characters).</summary>
    public void Rename()
    {
        if (Stack == null) return;
        _dialogs.TextInput(Stack, "RENAMECOLONY", C.Name, 0x17, r =>
        {
            if (!r.Cancelled && r.Text is string t) Actions.Rename(t);
        });
    }

    /// <summary>FUN_000698a2: CUSTOM checkboxes for the sixteen goods (FUN_0004d42c / FUN_0004d44c).</summary>
    public void CustomHouse()
    {
        if (Stack == null) return;
        var popup = _dialogs.Create(new PopupRequest { Section = "CUSTOM" });
        if (popup == null) return;
        for (int g = 0; g < 16; g++)
            PopupParser.AddChoice(popup, Actions.GoodsName(g), g + 1).Checked = Actions.Exports(g);
        popup.Selected = popup.Choices[0];
        popup.Layout();
        Stack.Show(new PopupScene(popup, _dialogs.Renderer), s =>
        {
            if (s.Result is not PopupResult r || r.Cancelled) return;
            for (int g = 0; g < 16; g++) Actions.SetExport(g, r.IsChecked(g + 1));
        });
    }

    /// <summary>FUN_00042112: the Colonizopedia entry of the item under the pointer.</summary>
    public PediaTopic? HelpTopic(Pick p)
    {
        if (p.Goods >= 0) return PediaTopic.Cargo(p.Goods);
        if (p.Colonist >= 0)
        {
            int spec = Actions.Context.Specialty(C, p.Colonist);
            return PediaTopic.Skill(spec == 0x1C ? 0x13 : spec);
        }
        if (p.Unit >= 0) return PediaTopic.Unit((int)Actions.Unit(p.Unit).Type);
        return p.Area switch
        {
            ColonyArea.Buildings when p.Index >= 0 && Actions.Lots[p.Index] >= 0 => PediaTopic.Building(Actions.Lots[p.Index]),
            ColonyArea.Map when p.A >= 0 => PediaTopic.Terrain(Actions.Map.EffectiveType(C.X + p.A - 2, C.Y + p.B - 2)),
            _ => null,
        };
    }

    private void Help(Pick p)
    {
        if (Stack == null || HelpTopic(p) is not PediaTopic topic) return;
        Stack.Show(PediaScene.ForTopic(_assets, topic, Actions.Owner < 4 ? Actions.Owner : 0));
    }

    /// <summary>Long lists fall back to the small font so the popup fits the 200-line screen (as FUN_0001aa38 does for width).</summary>
    private void Fit(Popup popup)
    {
        popup.Layout();
        if (popup.Height <= 200 || popup.Font == _dialogs.Theme.SmallFont) return;
        popup.Font = _dialogs.Theme.SmallFont;
        popup.Layout();
    }

    private Popup AdHoc(string title)
    {
        var text = new TextFileSections($"@COLONYPICK\n@width=190\n{title}\n");
        return PopupParser.Parse(text, new PopupRequest { Section = "COLONYPICK" }, Vars, _dialogs.Theme, _dialogs.Pictures)!;
    }

    private void Message(string text)
    {
        if (Stack == null) return;
        var popup = AdHoc(text);
        popup.Layout();
        Stack.Show(new PopupScene(popup, _dialogs.Renderer));
    }

    private void ShowPopup(Popup popup, Action<int> done) =>
        Stack!.Show(new PopupScene(popup, _dialogs.Renderer), s => done(s.Result?.Choice ?? -1));

    /// <summary>FUN_0006b992 keyboard commands.</summary>
    public void HandleKey(int key, bool shift = false)
    {
        bool ask = shift || View.AskAmount;
        switch (key)
        {
            case GameKeys.Escape:
                Finish();
                return;
            case KeyAmount:
                View.AskAmount = !View.AskAmount;
                return;
            case KeyLoad:
                LoadSelected(ask);
                return;
            case KeyLoadAmount:
                LoadSelected(true);
                return;
            case KeyUnload:
                UnloadSelected(ask);
                return;
            case KeyUnloadAmount:
                UnloadSelected(true);
                return;
            case '1' or '2' or '3':
                View.Mode = key - '1';
                return;
            case 'B' or 'b':
                BuyProduction();
                return;
            case 'C' or 'c':
                ChangeProduction();
                return;
            case 'R' or 'r':
                Rename();
                return;
            case GameKeys.F1:
                if (View.SelectedColonist >= 0) Help(new Pick(ColonyArea.Strip, Colonist: View.SelectedColonist));
                else if (View.SelectedGoods >= 0) Help(new Pick(ColonyArea.Warehouse, View.SelectedGoods, Goods: View.SelectedGoods));
                return;
            case GameKeys.Enter or GameKeys.Space:
                if (View.SelectedColonist >= 0) JobPopup(View.SelectedColonist);
                else if (SelectedCarrier() is int s && s >= 0) UnitOptions(s);
                return;
            case GameKeys.Tab:
                {
                    int n = C.Population + Actions.TileUnits().Count;
                    if (n > 0) View.SelectedColonist = (View.SelectedColonist + 1) % n;
                    return;
                }
            case GameKeys.Left or GameKeys.Right:
                {
                    int d = key == GameKeys.Left ? -1 : 1;
                    View.SelectedGoods = ((View.SelectedGoods < 0 ? 0 : View.SelectedGoods) + d + 16) % 16;
                    return;
                }
            case GameKeys.Up or GameKeys.Down:
                {
                    int n = Actions.Carriers().Count;
                    if (n > 0) View.SelectedShip = (View.SelectedShip + (key == GameKeys.Up ? -1 : 1) + n) % n;
                    return;
                }
        }
    }
}
