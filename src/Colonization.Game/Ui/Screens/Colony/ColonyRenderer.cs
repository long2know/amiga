using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.Europe;
using Colonization.Game.Ui.Screens.Map;
using Colonization.Game.World;

namespace Colonization.Game.Ui.Screens.ColonyView;

/// <summary>Interaction state the colony renderer draws (the hunk95 view globals).</summary>
public sealed class ColonyViewState
{
    /// <summary>0x78389: lower-right panel (0 production, 1 units present, 2 build).</summary>
    public int Mode { get; set; }
    /// <summary>0x78388: icon rows also print their numbers (toggled by a click on the production panel).</summary>
    public bool ShowNumbers { get; set; }
    /// <summary>0x826bc: selected colonist (residents first, then the units on the colony tile), -1 = none.</summary>
    public int SelectedColonist { get; set; } = -1;
    /// <summary>0x78390: selected carrier (index into <see cref="ColonyActions.Carriers"/>).</summary>
    public int SelectedShip { get; set; }
    /// <summary>0x826ba: selected unit of the "Units Present" panel, -1 = none.</summary>
    public int SelectedUnit { get; set; } = -1;
    /// <summary>0x7838c: selected warehouse goods.</summary>
    public int SelectedGoods { get; set; } = -1;
    /// <summary>0x78382/0x78384: keyboard cursor on the 5×5 map (-1 = hidden).</summary>
    public int CursorA { get; set; } = -1;
    public int CursorB { get; set; } = -1;
    /// <summary>0x78394: BUY (0) / CHANGE (1) drawn pressed, -1 = none.</summary>
    public int PressedButton { get; set; } = -1;
    /// <summary>Drag ghost: 1-based Icons.ss frame drawn at the pointer, or 0.</summary>
    public int DragFrame { get; set; }
    public int PointerX { get; set; }
    public int PointerY { get; set; }
    /// <summary>Touch: an item has been picked up and waits for a tap on its destination.</summary>
    public Rect? PickedRect { get; set; }
    /// <summary>Touch: goods moves ask for the amount.</summary>
    public bool AskAmount { get; set; }
}

/// <summary>
/// Draws the colony screen (hunk95) over Colony.pik: the buildings (FUN_000669f0 / FUN_00066732), the surroundings
/// (FUN_00065b28 / FUN_00065c8a), colonists, SoL and food (FUN_00066ac0), carriers and holds (FUN_0006784a), the
/// lower-right panel (FUN_00067c08: FUN_00066faa / FUN_0006713c / FUN_00067662), the mode tabs (FUN_00067f62) and the
/// warehouse (FUN_00067cd2).
/// </summary>
public sealed class ColonyRenderer
{
    public const int SelectPen = 10, CursorPen = 0xF, BlockedPen = 0xC, WarehousePen = 0x3D, ExportPen = 10, OverPen = 4;
    public const int HammerFrame = 0x37, CrossFrame = 0x39, BellFrame = 0x3F, HorseFrame = 0x1F, RebelFrame = 0x7C,
        ToryFrame = 0x7D;

    private readonly ColonyActions _a;
    private readonly GameLabels _labels;
    private readonly UiTheme _theme;
    private readonly PopupRenderer _text;
    private readonly IndexedImage _background;
    private readonly SpriteSheet _icons;
    private readonly SpriteSheet _buildings;
    private readonly MapRenderer _map;
    private readonly MapView _mapView;
    private readonly EuropeRenderer _figures;

    public ColonyRenderer(ColonyActions actions, GameLabels labels, GameAssets assets, Dialogs dialogs)
    {
        _a = actions;
        _labels = labels;
        _theme = dialogs.Theme;
        _text = dialogs.Renderer;
        _background = assets.Picture("Colony").Image;
        _icons = assets.Sheet("Icons");
        _buildings = assets.Sheet("Building");
        _map = new MapRenderer(assets) { WindowTilesX = 5, WindowTilesY = 5 };
        _mapView = new MapView(_map, _icons.Frames, actions.Rules, labels, _theme);
        // FUN_00025a02 unit figures are shared with the Europe screen.
        _figures = new EuropeRenderer(new EuropeActions(actions.State, actions.Rules, new GameRandom(), actions.Owner), labels, assets, dialogs);
    }

    private GameRules Rules => _a.Rules;
    private Colony C => _a.Colony;
    private BitmapFont Font => _theme.SmallFont;
    private byte Pen(int pen) => _theme.Color(pen);

    /// <summary>1-based Icons.ss frame, or null.</summary>
    public SpriteFrame? Icon(int frame) => frame >= 1 && frame <= _icons.Frames.Count ? _icons.Frames[frame - 1] : null;

    public void Render(Surface s, ColonyViewState v)
    {
        s.Blit(_background, 0, 0);
        DrawStatus(s);
        DrawBuildings(s, v);
        DrawMap(s, v);
        DrawStrip(s, v);
        DrawShips(s, v);
        switch (v.Mode)
        {
            case 0: DrawProductionPanel(s); break;
            case 1: DrawUnitsPanel(s, v); break;
            default: DrawBuildPanel(s, v); break;
        }
        DrawTabs(s, v);
        DrawWarehouse(s, v);
        if (v.PickedRect is Rect r) s.DrawRect(r.X - 1, r.Y - 1, r.W + 2, r.H + 2, Pen(0xF));
        if (v.DragFrame != 0 && Icon(v.DragFrame) is SpriteFrame f)
            s.DrawFrame(f, v.PointerX - f.Width / 2 - f.X, v.PointerY - f.Height / 2 - f.Y);
    }

    // ------------------------------------------------------------------ title

    /// <summary>
    /// FUN_000661b8 (0x662FC..0x66394): name + ".  " + season (0x80584[0x7A468]) + ", " + year (0x7A466) + ".  "
    /// + "Gold:" + " " + owner's gold + "$" (FUN_0004d6f2). The AI-colony debug variant (0x661FA, area stance dump
    /// behind 0x78C9C / 0x76C72) is not shown.
    /// </summary>
    public string StatusText()
    {
        var h = _a.State.Header;
        string season = Rules.Seasons.Count > 0 ? Rules.Seasons[(int)h.Season % Rules.Seasons.Count] : "";
        return $"{C.Name}.  {season}, {h.Year}.  {_labels.ColonyTitle[1]} {_a.Gold}$";
    }

    private void DrawStatus(Surface s)
    {
        var pens = _theme.ScreenPens;
        s.FillRect(0, 0, Surface.ScreenWidth, MenuBar.BarHeight - 1, pens.Shine);
        s.HLine(0, MenuBar.BarHeight - 1, Surface.ScreenWidth, pens.Shadow);
        _theme.MenuFont.Draw(s, StatusText(), 4, 1, pens.Shadow);
    }

    // ------------------------------------------------------------------ buildings

    /// <summary>FUN_000669f0: every lot - an empty lot (FUN_000669c4, frame 0x782b6[class]) or its building.</summary>
    private void DrawBuildings(Surface s, ColonyViewState v)
    {
        var lots = _a.Lots;
        for (int lot = 0; lot < ColonyLots.LotCount && lot < lots.Length; lot++)
        {
            int cls = ColonyLots.LotClass(lot);
            int x = ColonyScreenTables.LotX(lot), y = ColonyScreenTables.LotY(lot);
            if (lots[lot] < 0)
            {
                int empty = ColonyScreenTables.EmptyLotFrame[cls];
                if (empty > 0 && empty <= _buildings.Frames.Count) s.DrawFrame(_buildings.Frames[empty - 1], x, y);
                continue;
            }
            DrawBuilding(s, v, lots[lot], cls, x, y);
        }
    }

    /// <summary>
    /// FUN_00066732: building sprite, its production (FUN_0006663c), the colonists working in it (FUN_00066504) or for
    /// the stockade family the units on the colony square (FUN_000663b4), and the warehouse/town hall level.
    /// </summary>
    private void DrawBuilding(Surface s, ColonyViewState v, int b, int cls, int x, int y)
    {
        if (b < _buildings.Frames.Count) s.DrawFrame(_buildings.Frames[b], x, y);
        bool stable = b == (int)Building.Warehouse && C.HasBuilding(Building.Stable);
        int eff = stable ? (int)Building.Stable : b;
        int px = x + ColonyScreenTables.ProductionDx[cls], py = y + ColonyScreenTables.ProductionDy[cls] + (stable ? 9 : 0);
        int pw = ColonyScreenTables.ProductionWidth[cls];
        var (icon, value) = BuildingProduction(eff);
        if (icon != 0) IconRow(s, icon, value, px, py, pw);

        int count = _a.BuildingCount(b);
        int wx = x + ColonyScreenTables.WorkerDx[cls], wy = y + ColonyScreenTables.WorkerDy[cls] + 1;
        int ww = ColonyScreenTables.WorkerWidth[cls];
        if (count > 0)
            DrawColonists(s, v, _a.Residents(ColonyLots.JobOf(b)), wx, wy, ww);
        else if (count < 0 && ColonyLots.Root(Rules, b) == 0)
            DrawColonists(s, v, Enumerable.Range(C.Population, -count).ToList(), wx, wy, ColonyScreenTables.WorkerWidth[3]);

        int level = b == (int)Building.Warehouse ? C.Bytes95[0] : b == (int)Building.Capitol ? C.Bytes95[1] : 0;
        if (level > 1)
        {
            int cx = x + ColonyScreenTables.ClassWidth[cls] / 2 - 1, cy = y + ColonyScreenTables.ClassHeight[cls] / 2 - 3;
            _text.DrawText(s, Font, level.ToString(), cx, cy, 0xF);
        }
    }

    /// <summary>FUN_0006663c: the production icon and amount of building <paramref name="b"/>.</summary>
    public (int Icon, int Value) BuildingProduction(int b)
    {
        var p = _a.Production;
        if (b is (int)Building.PrintingPress or (int)Building.Newspaper) return (BellFrame, PressBonus());
        if (b == (int)Building.Stable) return (HorseFrame, p.Production[(int)Goods.Horses]);
        int job = ColonyLots.JobOf(b);
        if (job < 0 || _a.BuildingCount(b) <= 0) return (0, 0);
        return job switch
        {
            13 => (HammerFrame, p.Production[16]),
            16 => (CrossFrame, p.Production[17]),
            17 => (BellFrame, p.Production[18] - PressBonus()),
            9 or 10 or 11 or 12 or 14 or 15 => (0x17 + job, p.Production[job]),
            _ => (0, 0),
        };
    }

    /// <summary>0x82600: bells added by the printing press (+50 %) or newspaper (×2) of the last production pass.</summary>
    public int PressBonus()
    {
        int total = _a.Production.Production[18];
        if (C.HasBuilding(Building.Newspaper)) return total - total / 2;
        if (!C.HasBuilding(Building.PrintingPress)) return 0;
        for (int b = 0; b <= total; b++)
            if (b + (b >> 1) >= total) return total - b;
        return 0;
    }

    /// <summary>FUN_00066504 / FUN_000663b4: colonist figures spread over <paramref name="width"/> (hunk22 spacing).</summary>
    private void DrawColonists(Surface s, ColonyViewState v, List<int> colonists, int x, int y, int width)
    {
        if (colonists.Count == 0) return;
        var frames = colonists.Select(w => Icon(ColonyScreenTables.ColonistFrame(_a.Context, C, w))).ToList();
        int iconW = frames.Max(f => f?.Width ?? 0);
        int step = Spacing(colonists.Count, iconW, width);
        for (int i = 0; i < colonists.Count; i++)
        {
            int cx = x + i * step;
            if (frames[i] is SpriteFrame f)
            {
                s.DrawFrame(f, cx, y);
                if (colonists[i] == v.SelectedColonist) s.DrawRect(cx, y, f.Width + 2, f.Height + 1, Pen(SelectPen));
            }
        }
    }

    /// <summary>Screen rectangle of colonist <paramref name="w"/> inside its building, or null.</summary>
    public Rect? ColonistRectInBuilding(int lot, int w)
    {
        var lots = _a.Lots;
        if (lot < 0 || lot >= lots.Length || lots[lot] < 0) return null;
        int b = lots[lot], cls = ColonyLots.LotClass(lot);
        List<int> list;
        int width;
        int count = _a.BuildingCount(b);
        if (count > 0)
        {
            list = _a.Residents(ColonyLots.JobOf(b));
            width = ColonyScreenTables.WorkerWidth[cls];
        }
        else if (count < 0 && ColonyLots.Root(Rules, b) == 0)
        {
            list = Enumerable.Range(C.Population, -count).ToList();
            width = ColonyScreenTables.WorkerWidth[3];
        }
        else return null;
        int i = list.IndexOf(w);
        if (i < 0) return null;
        int iconW = list.Max(c => Icon(ColonyScreenTables.ColonistFrame(_a.Context, C, c))?.Width ?? 0);
        var f = Icon(ColonyScreenTables.ColonistFrame(_a.Context, C, w));
        int x = ColonyScreenTables.LotX(lot) + ColonyScreenTables.WorkerDx[cls] + i * Spacing(list.Count, iconW, width);
        int y = ColonyScreenTables.LotY(lot) + ColonyScreenTables.WorkerDy[cls] + 1;
        return new Rect(x, y, f?.Width ?? 16, f?.Height ?? 16);
    }

    /// <summary>Colonist drawn under (x, y) inside building lot <paramref name="lot"/>, or -1 (last drawn wins).</summary>
    public int ColonistAtInBuilding(int lot, int x, int y)
    {
        var lots = _a.Lots;
        if (lot < 0 || lot >= lots.Length || lots[lot] < 0) return -1;
        int b = lots[lot];
        int count = _a.BuildingCount(b);
        List<int> list = count > 0 ? _a.Residents(ColonyLots.JobOf(b))
            : count < 0 && ColonyLots.Root(Rules, b) == 0 ? Enumerable.Range(C.Population, -count).ToList() : [];
        for (int i = list.Count - 1; i >= 0; i--)
            if (ColonistRectInBuilding(lot, list[i]) is Rect r && r.Contains(x, y)) return list[i];
        return -1;
    }

    // ------------------------------------------------------------------ icon rows

    /// <summary>hunk22_start spacing: icons overlap so that <paramref name="count"/> of them fit <paramref name="width"/>.</summary>
    public static int Spacing(int count, int iconW, int width) =>
        count > 1 ? Math.Clamp((width - iconW) / (count - 1), 1, iconW + 1) : iconW + 1;

    /// <summary>
    /// hunk22_start / FUN_00022630: a row of <paramref name="count"/> icons squeezed into <paramref name="width"/>; when
    /// even a 1-pixel step does not fit, every 2nd (4th, …) icon is drawn. The last <paramref name="deficit"/> icons are
    /// shaded. The numbers are printed when <see cref="ShowNumbers"/> is on or the icons touch.
    /// </summary>
    public void IconRow(Surface s, int frame, int count, int x, int y, int width, int deficit = 0)
    {
        if (count <= 0 || Icon(frame) is not SpriteFrame f) return;
        int iconW = f.Width;
        int step = Spacing(count, iconW, width);
        int shift = 0;
        while (((count >> shift) - 1) * step > width - iconW && shift < 8) shift++;
        int n = count >> shift, split = (count - deficit) >> shift;
        int splitX = -1;
        for (int i = 0; i < n; i++)
        {
            int ix = x + i * step;
            if (i >= split)
            {
                if (splitX < 0) splitX = ix;
                DrawShaded(s, f, ix, y);
            }
            else s.DrawFrame(f, ix, y);
        }
        // 0x2275E: numbers when 0x77150 is set or the icons are 1 pixel apart.
        if (ShowNumbers || (step == 1 && count > 1))
        {
            Number(s, count - deficit, x + 2, y, 0xF);
            Number(s, deficit, splitX + 2, y, BlockedPen);
        }
    }

    /// <summary>0x78388 at draw time (copied to 0x77150 by the panels).</summary>
    public bool ShowNumbers { get; set; }

    /// <summary>ICONS frame blitted over a shortage icon (0x22726, 0x22A5C).</summary>
    public const int ShadeFrame = 0x38;
    /// <summary>ICONS frame drawn instead of the first icons of a split group (0x22A18).</summary>
    public const int SplitFrame = 0x3A;

    /// <summary>A shortage icon: the icon, then frame 0x38 over it (FUN_000169d0 twice).</summary>
    private void DrawShaded(Surface s, SpriteFrame f, int x, int y)
    {
        s.DrawFrame(f, x, y);
        if (Icon(ShadeFrame) is SpriteFrame shade) s.DrawFrame(shade, x, y);
    }

    /// <summary>
    /// FUN_00022584: a positive <paramref name="value"/> on a black box (FUN_00014eae, text width + 2 by 7) at
    /// (x, y + 2), printed in <paramref name="pen"/> at (x + 1, y + 3).
    /// </summary>
    private void Number(Surface s, int value, int x, int y, int pen)
    {
        if (value <= 0) return;
        string t = value.ToString();
        s.FillRect(x, y + 2, Font.Measure(t) + 1, 7, Pen(0));
        _text.DrawText(s, Font, t, x + 1, y + 3, pen);
    }

    /// <summary>An entry of a FUN_00022b66 icon list: flags 0x4000 split, 0x8000 shortage.</summary>
    public readonly record struct IconGroup(int Frame, int Count, int Part = 0, bool Split = false, bool Shortage = false);

    /// <summary>
    /// FUN_00022874: several icon groups on one line of <paramref name="width"/> pixels, <paramref name="gap"/> apart; the
    /// step between icons is shared so that every group fits. Split groups (0x4000) shade their first Count − Part
    /// icons, other groups their last Part icons; shortage groups (0x8000) are shaded completely.
    /// Split groups draw frame 0x3A instead of their first Count − Part icons (0x22A02), not a shaded icon.
    /// </summary>
    public void IconGroups(Surface s, IReadOnlyList<IconGroup> groups, int x, int y, int width, int gap)
    {
        groups = groups.Where(g => g.Count != 0 || g.Part != 0).ToList();
        if (groups.Count == 0) return;
        int multi = 0, extra = 0;
        foreach (var g in groups)
            if (g.Count > 1)
            {
                multi++;
                extra += g.Count - 1;
            }
        int widths = groups.Sum(g => Icon(g.Frame)?.Width ?? 0);
        int avail;
        while ((avail = width - widths - (groups.Count - 1) * gap) < multi && gap > 0) gap--;
        avail = Math.Max(avail, multi);
        int step = extra != 0 ? avail / extra : 0, shift = 0;
        if (extra != 0 && step == 0)
            do shift++; while (avail < extra >> shift && shift < 8);
        foreach (var g in groups)
        {
            if (Icon(g.Frame) is not SpriteFrame f) continue;
            int st = step == 0 ? 1 : Math.Min(step, f.Width + 1);
            int n = g.Count >> shift, split = (g.Count - g.Part) >> shift;
            int px = x, splitX = -1;
            for (int i = 0; i < n; i++)
            {
                if (i == split) splitX = px;
                if (g.Split && i < split)
                {
                    if (Icon(SplitFrame) is SpriteFrame sf) s.DrawFrame(sf, px, y);
                }
                else if (g.Shortage || (!g.Split && i >= split)) DrawShaded(s, f, px, y);
                else s.DrawFrame(f, px, y);
                if (i < n - 1) px += st;
            }
            // 0x22A88: numbers when 0x77150 is set or the step is 1 pixel; split groups print their whole count.
            if (ShowNumbers || (step == 1 && g.Count > 1))
            {
                int first = g.Split ? g.Count : g.Count - g.Part;
                int second = g.Split ? 0 : g.Part;
                Number(s, first, x + 2, y, g.Shortage ? BlockedPen : 0xF);
                Number(s, second, splitX + 2, y, g.Split ? 0xF : BlockedPen);
            }
            x = px + f.Width + gap;
        }
    }

    // ------------------------------------------------------------------ map

    /// <summary>
    /// FUN_00065b28: the 5×5 surroundings (FUN_0003d796, radius of the colony) with the colony (FUN_000230e0),
    /// magnified 1.5× (FUN_000396ba), then the overlays of FUN_00065c8a.
    /// </summary>
    private void DrawMap(Surface s, ColonyViewState v)
    {
        var map = _a.Map;
        var small = new Surface(80, 80);
        small.Clear(Pen(0));
        _map.CentreX = C.X;
        _map.CentreY = C.Y;
        int owner = _a.Owner < 4 ? _a.Owner : -1;
        var vp = _map.DrawRadius(small, map, owner, _a.Context.RadiusClass(C));
        var model = new MapViewModel { State = _a.State, Map = map, Player = owner, Reveal = owner < 0 };
        _mapView.DrawColony(small, model, C, vp.CentreX(C.X) - 8, vp.BottomY(C.Y) - 15, 100);
        s.BlitMagnified(small, ColonyLayout.MapArea);

        for (int a = 0; a < 5; a++)
            for (int b = 0; b < 5; b++)
                DrawCell(s, v, a, b);
    }

    /// <summary>ICONS frames of FUN_00065c8a: land claimed by natives (0x65DE6), the fisherman's fish (0x65F40) and
    /// the cross over an unproductive tile (0x65FC0).</summary>
    public const int ClaimFrame = 0x6D, FishFrame = 0x3A, NoYieldFrame = 0x41;

    /// <summary>FUN_00065c8a: overlay of cell (a, b); only the inner 3×3 (0x65D54) gets one.</summary>
    private void DrawCell(Surface s, ColonyViewState v, int a, int b)
    {
        if (a == 0 || b == 0 || a == 4 || b == 4) return;
        var r = ColonyLayout.CellRect(a, b);
        int flags = _a.Flags(a, b);
        if ((flags & 0x40) != 0) s.DrawRect(r.X, r.Y, r.W, r.H, Pen(BlockedPen));
        if (flags == 0 && _a.Claims[a * 5 + b] >= 0 && Icon(ClaimFrame) is SpriteFrame claim)
            s.DrawFrame(claim, r.X + 8, r.Y + 4);
        if ((flags & 0x80) != 0)
        {
            // 0x65E20: the first unit on the tile with attack above 1, as a FUN_00025a02 figure.
            foreach (int u in _a.Stacks.UnitsAt(C.X + a - 2, C.Y + b - 2))
            {
                var unit = _a.Unit(u);
                if ((sbyte)Rules.Units[(int)unit.Type].Attack <= 1) continue;
                _figures.DrawFigure(s, unit, r.X + 4, r.Y + 4);
                break;
            }
        }
        if ((flags & 0x08) != 0)
        {
            var p = _a.Production;
            IconRow(s, 0x17, p.CenterFood, r.X, r.Y, ColonyLayout.CellSize);
            if (p.CenterGoods >= 0) IconRow(s, 0x17 + p.CenterGoods, p.CenterAmount, r.X, r.Y + 0xD, ColonyLayout.CellSize);
        }
        int amount = ColonyProduction.TileYield(_a.Context, C, a, b, out int goods, true);
        int w = ColonyContext.TileWorker(C, a, b);
        if (goods >= 0)
        {
            int frame = w >= 0 && _a.Context.Occupation(C, w) == 8 ? FishFrame : 0x17 + goods;
            if (amount > 0) IconRow(s, frame, amount, r.X, r.Y, ColonyLayout.CellSize);
            else
            {
                if (Icon(0x17 + goods) is SpriteFrame gf && Icon(frame) is SpriteFrame ff)
                    s.DrawFrame(ff, r.X + (16 - gf.Width) / 2, r.Y + 1);
                if (Icon(NoYieldFrame) is SpriteFrame nf) s.DrawFrame(nf, r.X, r.Y);
            }
            if (w >= 0 && Icon(ColonyScreenTables.ColonistFrame(_a.Context, C, w)) is SpriteFrame cf)
                s.DrawFrame(cf, r.X + (r.W - cf.Width) / 2, r.Y + 6);
        }
        if (w >= 0 && w == v.SelectedColonist) s.DrawRect(r.X, r.Y, r.W, r.H, Pen(SelectPen));
        if (a == v.CursorA && b == v.CursorB) s.DrawRect(r.X, r.Y, r.W, r.H, Pen(CursorPen));
    }

    // ------------------------------------------------------------------ strip

    /// <summary>Strip x of every colonist (FUN_00066ac0): residents, a 4-pixel gap, then the units on the tile.</summary>
    public List<(int Colonist, int X, SpriteFrame? Frame)> StripLayout()
    {
        int total = C.Population + _a.TileUnits().Count;
        var frames = Enumerable.Range(0, total).Select(w => Icon(ColonyScreenTables.ColonistFrame(_a.Context, C, w))).ToList();
        int gap = 2;
        int Width(int g)
        {
            int sum = 0;
            for (int i = 0; i < total; i++)
            {
                int st = Math.Max((frames[i]?.Width ?? 16) + g, 1);
                sum += st;
                if (i == C.Population - 1) sum += 4;
            }
            return sum;
        }
        while (Width(gap) > ColonyLayout.StripWidth && gap > -16) gap--;
        var list = new List<(int, int, SpriteFrame?)>();
        int x = ColonyLayout.StripX;
        for (int i = 0; i < total; i++)
        {
            list.Add((i, x, frames[i]));
            x += Math.Max((frames[i]?.Width ?? 16) + gap, 1);
            if (i == C.Population - 1) x += 4;
        }
        return list;
    }

    /// <summary>Colonist of the strip under (x, y), or -1 (the later icon wins).</summary>
    public int StripColonistAt(int x, int y)
    {
        var list = StripLayout();
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var (w, sx, f) = list[i];
            if (new Rect(sx, ColonyLayout.StripY, f?.Width ?? 16, f?.Height ?? 16).Contains(x, y)) return w;
        }
        return -1;
    }

    /// <summary>FUN_00066ac0: SoL line, colonists and the food line.</summary>
    private void DrawStrip(Surface s, ColonyViewState v)
    {
        foreach (var (w, x, f) in StripLayout())
        {
            if (f == null) continue;
            s.DrawFrame(f, x, ColonyLayout.StripY);
            if (w == v.SelectedColonist) s.DrawRect(x - 1, ColonyLayout.StripY - 1, f.Width + 2, f.Height + 2, Pen(0xF));
        }

        int sol = _a.Context.SonsOfLiberty(C);
        int tory = 100 - sol;
        int pop = C.Population;
        int tories = (pop * tory + 50) / 100;
        int threshold = _a.ToryThreshold();
        int pen = tories >= 2 * threshold ? 0xC : tories >= threshold ? 4 : 0xF;
        if (sol != 0 && Icon(RebelFrame) is SpriteFrame rf)
        {
            s.DrawFrame(rf, 4, 0x84);
            _text.DrawText(s, Font, $"{sol}% ({pop - tories})", rf.Width + 6, 0x85, pen);
        }
        if (tory != 0 && Icon(ToryFrame) is SpriteFrame tf)
        {
            string t = $"{tory}% ({tories})";
            int tx = 0x79 - tf.Width - Font.Measure(t) - 2;
            _text.DrawText(s, Font, t, tx, 0x85, pen);
            s.DrawFrame(tf, 0x79 - tf.Width, 0x84);
        }
        IconGroups(s, FoodGroups(), 6, 0xA3, 0x6F, 4);
    }

    /// <summary>FUN_00066ac0 food list: food eaten (fish shaded apart), surplus or shortage, crosses, bells.</summary>
    public List<IconGroup> FoodGroups()
    {
        var p = _a.Production;
        int fish = p.FishFood, cons = p.Consumption[0], prod = p.Production[0];
        var list = new List<IconGroup>();
        if (p.Deficit[0] == 0)
        {
            int fishEaten = Math.Min(fish, cons);
            int fishLeft = Math.Max(fish - fishEaten, 0);
            list.Add(new IconGroup(0x17, cons, cons - fishEaten, Split: true));
            int surplus = prod - cons;
            list.Add(new IconGroup(0x17, surplus, surplus - fishLeft, Split: true));
        }
        else
        {
            list.Add(new IconGroup(0x17, prod, prod - fish, Split: true));
            list.Add(new IconGroup(0x17, p.Deficit[0], 0, Shortage: true));
        }
        if (p.Production[17] != 0) list.Add(new IconGroup(CrossFrame, p.Production[17]));
        if (p.Production[18] != 0) list.Add(new IconGroup(BellFrame, p.Production[18]));
        return list;
    }

    // ------------------------------------------------------------------ carriers

    /// <summary>FUN_0006784a: "No Ships In Port" or the carrier's name, the carriers and the six holds (FUN_0006781c).</summary>
    private void DrawShips(Surface s, ColonyViewState v)
    {
        var ships = _a.Carriers();
        if (ships.Count == 0)
        {
            Title(s, _labels.Misc[11], ColonyLayout.ShipsTitleX, ColonyLayout.ShipsTitleW, ColonyLayout.PanelTitleY, ColonyLayout.TitlePen);
            return;
        }
        int sel = Math.Clamp(v.SelectedShip, 0, ships.Count - 1);
        var ship = _a.Unit(ships[sel]);
        Title(s, _a.UnitName(ships[sel]), ColonyLayout.ShipsTitleX, ColonyLayout.ShipsTitleW, ColonyLayout.PanelTitleY, ColonyLayout.TitlePen);
        for (int i = 0; i < Math.Min(ships.Count, ColonyLayout.MaxShips); i++)
        {
            var slot = ColonyLayout.ShipSlot(i);
            var u = _a.Unit(ships[i]);
            // 0x679A4: front-row ships (types 0x0D..0x12) are raised a pixel, and one more unless first in the list.
            int dy = slot.Large && (int)u.Type is >= 0x0D and <= 0x12 ? (i == 0 ? -1 : -2) : 0;
            // 0x679D8: back rows show the type's @UNIT icon (0x7A7A2 + 2).
            DrawUnitIcon(s, u, slot, dy, Rules.Units[(int)u.Type].Icon);
            if (i == sel) s.DrawRect(slot.X - 1, slot.Y - 1 + dy, slot.Size + 2, slot.Size + 2, Pen(SelectPen));
        }
        int holds = (byte)Rules.Units[(int)ship.Type].Holds;
        for (int i = 0; i < ColonyLayout.MaxHolds; i++)
        {
            var r = ColonyLayout.HoldRect(i);
            if (i >= holds)
            {
                if (Icon(ColonyLayout.ClosedHoldFrame) is SpriteFrame cf) s.DrawFrame(cf, r.X, r.Y);
                continue;
            }
            if (i >= ship.HoldCount) continue;
            int g = (int)ship.GetCargoType(i), amount = ship.CargoAmounts[i];
            if (Icon(EuropeLayout.GoodsFrame(g, amount >= 100)) is SpriteFrame gf)
                s.Blit(gf.Image, r.X + 4 - gf.Width / 2 + 1, r.Y);
            if (amount < 100)
            {
                string t = amount.ToString();
                _text.DrawText(s, Font, t, r.X + 5 - Font.Measure(t) / 2, r.Bottom - Font.Height, 0x3D);
            }
        }
    }

    /// <summary>
    /// A list unit: the FUN_00025a02 figure (size 0x10, 100%) in the first row; back rows blit the whole ICONS
    /// <paramref name="frame"/> (FUN_000169d0) every 5 pixels, later units overlapping earlier ones.
    /// </summary>
    private void DrawUnitIcon(Surface s, Unit u, ColonySlot slot, int dy, int frame)
    {
        if (slot.Large) _figures.DrawFigure(s, u, slot.X, slot.Y + dy);
        else if (Icon(frame) is SpriteFrame f) s.DrawFrame(f, slot.X, slot.Y + dy);
    }

    // ------------------------------------------------------------------ lower-right panel

    /// <summary>FUN_000254f4: <paramref name="text"/> centred in (x, width).</summary>
    private void Title(Surface s, string text, int x, int width, int y, int pen) =>
        _text.DrawText(s, Font, text, x + (width - Font.Measure(text)) / 2, y, pen);

    /// <summary>FUN_00066faa: raw materials, manufactured goods (with raw shortages) and lumber → hammers.</summary>
    public List<List<IconGroup>> ProductionGroups()
    {
        var p = _a.Production;
        var rows = new List<List<IconGroup>> { new(), new(), new() };
        for (int g = 1; g < 8; g++)
            if (g != 5 && p.Production[g] != 0)
                rows[0].Add(new IconGroup(0x17 + g, p.Production[g] + p.Deficit[g], p.Deficit[g]));
        for (int g = 8; g < 16; g++)
        {
            int raw = ColonyTables.InputOf(g);
            int shortage = raw >= 0 ? p.Shortage[raw] : 0;
            if (p.Production[g] != 0 || shortage != 0)
                rows[1].Add(new IconGroup(0x17 + g, Math.Max(p.Production[g], shortage), shortage));
        }
        int lumber = p.Production[5], used = p.Consumption[5];
        if (used < lumber)
        {
            if (used != 0) rows[2].Add(new IconGroup(0x1C, used));
            rows[2].Add(new IconGroup(0x1C, lumber - used));
        }
        else
        {
            if (lumber != 0) rows[2].Add(new IconGroup(0x1C, lumber));
            if (p.Deficit[5] != 0) rows[2].Add(new IconGroup(0x1C, p.Deficit[5], Shortage: true));
        }
        int hammers = p.Production[16] - p.Shortage[5];
        if (hammers != 0) rows[2].Add(new IconGroup(HammerFrame, hammers));
        if (p.Shortage[5] != 0) rows[2].Add(new IconGroup(HammerFrame, p.Shortage[5], Shortage: true));
        return rows;
    }

    private void DrawProductionPanel(Surface s)
    {
        var rows = ProductionGroups();
        IconGroups(s, rows[0], 0xD3, 0x86, 0x57, 2);
        IconGroups(s, rows[1], 0xD3, 0x94, 0x57, 2);
        IconGroups(s, rows[2], 0xD3, 0xA2, 0x57, 4);
    }

    /// <summary>FUN_0006713c: "Units Present" and the units on the colony square.</summary>
    private void DrawUnitsPanel(Surface s, ColonyViewState v)
    {
        Title(s, _labels.ColonyMisc[1], ColonyLayout.PanelTitleX, ColonyLayout.PanelTitleW, ColonyLayout.PanelTitleY, ColonyLayout.TitlePen);
        var units = _a.UnitsPresent();
        for (int i = 0; i < Math.Min(units.Count, ColonyLayout.MaxUnitsShown); i++)
        {
            var slot = ColonyLayout.UnitSlot(i);
            var u = _a.Unit(units[i]);
            // 0x67268: back rows show the FUN_00025888 profession icon.
            DrawUnitIcon(s, u, slot, 0, EuropeLayout.IconFrame(Rules, u));
            if (i == v.SelectedUnit) s.DrawRect(slot.X - 1, slot.Y - 1, slot.Size + 2, slot.Size + 2, Pen(SelectPen));
        }
    }

    public Rect BuyRect => ColonyLayout.BuyButton(Font.Measure(_labels.ColonyTitle[2]), Font.Height);
    public Rect ChangeRect => ColonyLayout.ChangeButton(Font.Measure(_labels.ColonyTitle[3]), Font.Height);

    /// <summary>FUN_00067662: production name, BUY/CHANGE (FUN_00067562), the hammers and the tools required.</summary>
    private void DrawBuildPanel(Surface s, ColonyViewState v)
    {
        int code = (sbyte)C.Production;
        Title(s, _a.ProductionName(code) ?? "", ColonyLayout.PanelTitleX, ColonyLayout.PanelTitleW, ColonyLayout.PanelTitleY, ColonyLayout.TitlePen);
        if (code >= 0) Button(s, _labels.ColonyTitle[2], BuyRect, v.PressedButton == 0);
        Button(s, _labels.ColonyTitle[3], ChangeRect, v.PressedButton == 1);

        var (cost, tools) = _a.CurrentCost();
        var hammer = Icon(HammerFrame);
        if (hammer != null && cost > 0)
        {
            int perRow = Math.Max(0x58 / (hammer.Width + 1), 1);
            int rows = (cost - 1) / perRow + 1;
            if (rows > 4)
            {
                perRow = (cost - 1) / 4 + 1;
                rows = 4;
            }
            int left = Math.Min((int)C.Hammers, cost), y = 0x92;
            for (int row = 0; row < rows && left > 0; row++)
            {
                int n = Math.Min(left, perRow);
                int step = Spacing(perRow, hammer.Width, 0x57);
                for (int i = 0; i < n; i++) s.DrawFrame(hammer, 0xD2 + i * step, y);
                left -= n;
                y += hammer.Height >> 1;
            }
        }
        if (tools != 0)
        {
            string t = $"({_labels.Misc[43]} {tools} {_a.GoodsName((int)Goods.Tools)})";
            Title(s, t, ColonyLayout.PanelTitleX, ColonyLayout.PanelTitleW, 0xAA, C.Stock[(int)Goods.Tools] >= tools ? 0xF : 7);
        }
    }

    /// <summary>FUN_000673b4: bevelled button (0x30 light / 0x39 dark, swapped and filled with 0xF when pressed).</summary>
    private void Button(Surface s, string label, Rect r, bool pressed)
    {
        byte light = Pen(pressed ? 0x39 : 0x30), dark = Pen(pressed ? 0x30 : 0x39);
        if (pressed) s.FillRect(r.X + 1, r.Y + 1, r.W - 2, r.H - 2, Pen(0xF));
        s.HLine(r.X, r.Bottom - 1, r.W, dark);
        s.VLine(r.Right - 1, r.Y, r.H, dark);
        s.HLine(r.X, r.Y, r.W, light);
        s.VLine(r.X, r.Y, r.H, light);
        _text.DrawText(s, Font, label, r.X + 3, r.Y + 2, pressed ? 0 : 0xF);
    }

    /// <summary>FUN_00067f62 / FUN_0006805a: the three mode tabs; the selected one is drawn pushed in.</summary>
    private void DrawTabs(Surface s, ColonyViewState v)
    {
        for (int i = 0; i < ColonyLayout.TabCount; i++)
        {
            if (Icon(ColonyLayout.TabFrame + i) is not SpriteFrame f) continue;
            int y = ColonyLayout.TabY + (f.Height + 2) * i;
            byte edge = Pen(0x3F);
            if (i == v.Mode)
            {
                s.DrawFrame(f, ColonyLayout.TabX + 1, y + 1);
                s.HLine(ColonyLayout.TabX, y, f.Width + 1, edge);
                s.VLine(ColonyLayout.TabX, y, f.Height + 1, edge);
            }
            else
            {
                s.DrawFrame(f, ColonyLayout.TabX, y);
                s.HLine(ColonyLayout.TabX, y + f.Height, f.Width + 1, edge);
                s.VLine(ColonyLayout.TabX + f.Width, y, f.Height + 1, edge);
            }
        }
    }

    /// <summary>Height of a tab icon (tab hit testing).</summary>
    public int TabHeight => Icon(ColonyLayout.TabFrame)?.Height ?? 13;

    // ------------------------------------------------------------------ warehouse

    /// <summary>
    /// FUN_00067cd2: the sixteen goods and their amounts (0x3D; 10 when the custom house exports them; 4 above the
    /// warehouse capacity except food) and the selection frame (FUN_00067c76).
    /// </summary>
    private void DrawWarehouse(Surface s, ColonyViewState v)
    {
        int capacity = ColonyContext.Capacity(C);
        bool custom = C.HasBuilding(Building.CustomHouse);
        for (int g = 0; g < 16; g++)
        {
            int cx = ColonyLayout.GoodsX + g * ColonyLayout.GoodsPitch;
            if (Icon(0x17 + g) is SpriteFrame f) s.Blit(f.Image, cx + 9 - f.Width / 2, ColonyLayout.GoodsIconY);
            int amount = C.Stock[g];
            int pen = WarehousePen;
            if (custom && _a.Exports(g)) pen = ExportPen;
            if (g != 0 && amount > capacity) pen = OverPen;
            string t = amount.ToString();
            _text.DrawText(s, Font, t, cx + 10 - (Font.Measure(t) + 1) / 2, ColonyLayout.GoodsAmountY, pen);
            if (g == v.SelectedGoods)
            {
                var r = ColonyLayout.GoodsRect(g);
                s.DrawRect(r.X, r.Y, r.W, r.H, Pen(SelectPen));
            }
        }
    }
}
