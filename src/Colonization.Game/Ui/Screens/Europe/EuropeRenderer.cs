using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.Europe;

/// <summary>One line of the transaction log (FUN_0006e922 / FUN_0006e972 / FUN_0006edb4).</summary>
public sealed record EuropeLogLine(string Text, string? Value = null, bool Rule = false);

/// <summary>What the Europe renderer needs to know about the interaction state.</summary>
public sealed class EuropeViewState
{
    /// <summary>0x78e90: keyboard focus (0 market, 1 ships, 2 docks).</summary>
    public int Focus { get; set; }
    /// <summary>0x78e94: selected market goods.</summary>
    public int SelectedGoods { get; set; }
    /// <summary>0x82794: selected ship (index into the harbour list).</summary>
    public int SelectedShip { get; set; }
    /// <summary>0x827a4: selected dock unit (index into the dock list).</summary>
    public int SelectedDock { get; set; } = -1;
    /// <summary>0x827a6: button drawn pressed, or -1.</summary>
    public int PressedButton { get; set; } = -1;
    /// <summary>Transaction log (shown until the next click).</summary>
    public List<EuropeLogLine> Log { get; } = [];
    /// <summary>Drag ghost: Icons.ss frame (1-based) drawn at the pointer, or 0.</summary>
    public int DragFrame { get; set; }
    public int PointerX { get; set; }
    public int PointerY { get; set; }
    /// <summary>Touch: an item has been picked up and waits for a tap on its destination.</summary>
    public Rect? PickedRect { get; set; }
    /// <summary>Touch: the next buy/sell asks for the amount.</summary>
    public bool AskAmount { get; set; }
    /// <summary>
    /// 0x8106C: message shown in the title strip instead of the status line (FUN_0006e2f2 → FUN_00022d38 /
    /// FUN_00022dac) until <see cref="TitleTicks"/> run out (0x810BC, FUN_00022d60) or the mouse is pressed.
    /// </summary>
    public string? TitleMessage { get; set; }
    /// <summary>Remaining 50 Hz ticks of <see cref="TitleMessage"/> (0x78 when set).</summary>
    public double TitleTicks { get; set; }
}

/// <summary>Draws the Europe screen (hunk96 FUN_0006d3d0 … FUN_0006e188) over Europe.pik.</summary>
public sealed class EuropeRenderer
{
    private const int TitlePen = 0x45, PricePen = 0x2F, SelectPen = 10, LogPen = 0x36;
    private const int ButtonLight = 0x11, ButtonDark = 0, ButtonFill = 0x21;

    private readonly EuropeActions _a;
    private readonly GameLabels _labels;
    private readonly UiTheme _theme;
    private readonly PopupRenderer _text;
    private readonly IndexedImage _background;
    private readonly SpriteSheet _icons;

    public EuropeRenderer(EuropeActions actions, GameLabels labels, GameAssets assets, Dialogs dialogs)
    {
        _a = actions;
        _labels = labels;
        _theme = dialogs.Theme;
        _text = dialogs.Renderer;
        _background = assets.Picture("Europe").Image;
        _icons = assets.Sheet("Icons");
    }

    private GameRules Rules => _a.Rules;
    private BitmapFont Font => _theme.SmallFont;
    private byte C(int pen) => _theme.Color(pen);

    /// <summary>1-based Icons.ss frame, or null.</summary>
    public SpriteFrame? Icon(int frame) => frame >= 1 && frame <= _icons.Frames.Count ? _icons.Frames[frame - 1] : null;

    public void Render(Surface s, EuropeViewState v)
    {
        s.Blit(_background, 0, 0);
        DrawStatus(s, v.TitleMessage ?? StatusText());
        DrawMarket(s, v);
        DrawHarbor(s, v);
        DrawSailing(s, _labels.Misc[10], _a.BoundFor(), EuropeLayout.BoundForArea, EuropeLayout.BoundForSlot, Rules.Nations[_a.Nation].ColonyName);
        DrawSailing(s, _labels.Misc[9], _a.ExpectedSoon(), EuropeLayout.ExpectedSoonArea, EuropeLayout.ExpectedSoonSlot, null);
        DrawDocks(s, v);
        DrawButtons(s, v);
        DrawLog(s, v);
        if (v.PickedRect is Rect r) s.DrawRect(r.X - 1, r.Y - 1, r.W + 2, r.H + 2, C(0xF));
        if (v.DragFrame != 0 && Icon(v.DragFrame) is SpriteFrame f) s.DrawFrame(f, v.PointerX - f.Width / 2 - f.X, v.PointerY - f.Height / 2 - f.Y);
    }

    /// <summary>
    /// FUN_0006d0ae status line: "{home port}, {country}.  {season}, {year}.  Tax: n%  Gold: n$" in the
    /// screen-title strip.
    /// </summary>
    public string StatusText()
    {
        var info = Rules.Nations[_a.Nation];
        var h = _a.State.Header;
        var n = _a.NationState;
        string season = Rules.Seasons.Count > 0 ? Rules.Seasons[(int)h.Season % Rules.Seasons.Count] : "";
        return $"{info.HomePort}, {info.Country}.  {season}, {h.Year}.  {_labels.ColonyTitle[9]} {(sbyte)n.TaxRate}%  {_labels.ColonyTitle[1]} {n.Gold}$";
    }

    /// <summary>FUN_00019340 via FUN_00022d98(0, 0x140, 7): the title strip (0, 0, 320, 7).</summary>
    private void DrawStatus(Surface s, string text)
    {
        var pens = _theme.ScreenPens;
        s.FillRect(0, 0, Surface.ScreenWidth, MenuBar.BarHeight - 1, pens.Shine);
        s.HLine(0, MenuBar.BarHeight - 1, Surface.ScreenWidth, pens.Shadow);
        _theme.MenuFont.Draw(s, text, 4, 1, pens.Shadow);
    }

    /// <summary>FUN_0006d3d0: the sixteen goods with sell/buy prices, boycott marks and the selection box.</summary>
    private void DrawMarket(Surface s, EuropeViewState v)
    {
        var m = _a.Market;
        int n = _a.Nation;
        for (int g = 0; g < EuropeLayout.GoodsCount; g++)
        {
            int x0 = EuropeLayout.GoodsSlotX(g);
            if (Icon(EuropeLayout.GoodsFrame(g)) is SpriteFrame f)
                s.Blit(f.Image, x0 + 9 - f.Width / 2, EuropeLayout.GoodsIconY);
            string price = $"{m.SellPrice(n, g)}/{m.AskPrice(n, g)}";
            Centered(s, price, x0 + 9, EuropeLayout.GoodsPriceY, PricePen);
            if (m.IsBoycotted(n, g) && Icon(EuropeLayout.BoycottFrame) is SpriteFrame b)
                s.DrawFrame(b, x0 + 5, 0xB8);
            if (v.Focus == 0 && g == v.SelectedGoods)
                s.DrawRect(x0 - 1, 0xB3, 0x13, 0x15, C(SelectPen));
        }
    }

    private void Centered(Surface s, string text, int cx, int y, int pen) =>
        _text.DrawText(s, Font, text, cx - Font.Measure(text) / 2, y, pen);

    private void CenteredIn(Surface s, string text, Rect r, int y, int pen) =>
        _text.DrawText(s, Font, text, r.X + (r.W - Font.Measure(text)) / 2, y, pen);

    /// <summary>
    /// FUN_0006d7c8: "No Ships In Port", or "Loading" and the selected ship's name over the ship row, then
    /// the six holds of the selected ship.
    /// </summary>
    private void DrawHarbor(Surface s, EuropeViewState v)
    {
        var area = EuropeLayout.HarborArea;
        var ships = _a.ShipsInPort();
        if (ships.Count == 0)
        {
            CenteredIn(s, _labels.Misc[11], area, 0x78, TitlePen);
            return;
        }
        int sel = Math.Clamp(v.SelectedShip, 0, ships.Count - 1);
        var ship = _a.Unit(ships[sel]);
        CenteredIn(s, _labels.Misc[23], area, 0x78, TitlePen);
        CenteredIn(s, Rules.Units[(int)ship.Type].Name, area, 0x79 + Font.Height, TitlePen);
        for (int i = 0; i < ships.Count; i++)
            DrawListUnit(s, ships[i], EuropeLayout.HarborSlot(i), i == sel && v.Focus == 1 ? SelectPen : i == sel ? SelectPen : -1, false);

        int holds = Rules.Units[(int)ship.Type].Holds;
        for (int i = 0; i < EuropeLayout.MaxHolds; i++)
        {
            var r = EuropeLayout.HoldRect(i);
            if (i >= holds)
            {
                if (Icon(EuropeLayout.NoHoldFrame) is SpriteFrame nf) s.DrawFrame(nf, r.X, r.Y);
                continue;
            }
            if (i >= ship.HoldCount) continue;
            int g = (int)ship.GetCargoType(i);
            int amount = ship.CargoAmounts[i];
            if (Icon(EuropeLayout.GoodsFrame(g, amount >= 100)) is SpriteFrame gf)
                s.Blit(gf.Image, r.X + 5 - gf.Width / 2, r.Y);
            if (amount < 100) Centered(s, amount.ToString(), r.X + 5, r.Y + r.H - 1, PricePen);
        }
    }

    /// <summary>FUN_0006dada / FUN_0006dc18: a sailing list with its title.</summary>
    private void DrawSailing(Surface s, string title, List<int> units, Rect area, Func<int, EuropeSlot> slot, string? second)
    {
        CenteredIn(s, title, area, 0x78, TitlePen);
        if (second != null) CenteredIn(s, second, area, 0x79 + Font.Height, TitlePen);
        for (int i = 0; i < units.Count; i++) DrawListUnit(s, units[i], slot(i), -1, true);
    }

    /// <summary>
    /// FUN_0006d62c: a unit of a ship list. Full and half size use the unit figure (FUN_00025a02 at 100 and 50 %),
    /// the mini row the plain type icon (FUN_000169d0). A full-size ship at sea also shows its first cargo.
    /// </summary>
    private void DrawListUnit(Surface s, int unit, EuropeSlot slot, int selectPen, bool sailing)
    {
        if (!slot.Visible) return;
        var u = _a.Unit(unit);
        if (slot.Level == 0)
        {
            DrawFigure(s, u, slot.X - 4, slot.Y);
            if (sailing && u.HoldCount > 0 && Icon(EuropeLayout.GoodsFrame((int)u.GetCargoType(0))) is SpriteFrame cf)
                s.DrawFrame(cf, slot.X + 4, slot.Y + 6);
        }
        else if (slot.Level == 1)
        {
            DrawHalfFigure(s, u, slot.X - 4, slot.Y);
        }
        else if (Icon(Rules.Units[(int)u.Type].Icon) is SpriteFrame mini)
        {
            BlitScaled(s, mini.Image, slot.X, slot.Y, 4);
        }
        if (selectPen >= 0) s.DrawRect(slot.X - 1, slot.Y - 1, slot.Size + 2, slot.Size + 2, C(selectPen));
    }

    /// <summary>
    /// FUN_00025a02 mode 50 (0x25cb4..0x25d3e): the unit icon at half size centred in the 16-pixel cell
    /// (thunk_FUN_000169d0), then the nation box shrunk to a 2×2 square of the nation colour at (x + 5, y + 5)
    /// (FUN_00014eae); the orders letter is not drawn.
    /// </summary>
    public void DrawHalfFigure(Surface s, Unit u, int x, int y)
    {
        if (Icon(EuropeLayout.IconFrame(Rules, u)) is not SpriteFrame f) return;
        int w = f.Image.Width / 2;
        BlitScaled(s, f.Image, x + (16 - w) / 2, y, 2);
        s.FillRect(x + 5, y + 5, 2, 2, C(BoxPen(u)));
    }

    /// <summary>0x76CDA[nation]: the colour of the nation box.</summary>
    private int BoxPen(Unit u)
    {
        int nation = u.NationByte & 0x0F;
        return nation < 4 && nation < Rules.Nations.Count ? Rules.NationColour(nation, _a.State.Header) : 0;
    }

    /// <summary>Nearest-neighbour reduction by <paramref name="div"/> (the zoomed blit of the original).</summary>
    private static void BlitScaled(Surface s, IndexedImage img, int x, int y, int div) =>
        s.BlitReduced(img, x, y, div, img.Width / div, img.Height / div);

    /// <summary>
    /// FUN_00025a02 (mode 100): unit icon (FUN_00025888) plus the nation box with the orders letter (0x8063e);
    /// sentried/fortified units get the darker letter pen (0x25f58).
    /// </summary>
    public void DrawFigure(Surface s, Unit u, int x, int y)
    {
        var frame = Icon(EuropeLayout.IconFrame(Rules, u));
        if (frame == null) return;
        int nation = u.NationByte & 0x0F;
        int orders = (int)u.Orders;
        char key = orders < Rules.Orders.Count ? Rules.Orders[orders].Key : ' ';
        string letter = key.ToString();
        int boxPen = BoxPen(u);
        int letterPen = orders is 1 or 6 ? (nation < 4 ? boxPen - 8 : 8) : 0;
        int boxW = Font.Measure(letter) + 3, boxH = Font.Height + 3;
        int iconW = frame.Width, iconH = frame.Height;
        bool damaged = u.Type == UnitType.Artillery && (u.Byte04 & 0x80) != 0;
        int iconX = x, boxX = x + iconW, boxY;
        if (iconW + boxW > 16) boxX = x + 16 - boxW;
        bool silhouetteFirst;
        int shape = Pedia.UnitFigure.Shape((int)u.Type, damaged);
        switch (shape)
        {
            case 1:
                boxY = y;
                silhouetteFirst = false;
                break;
            case 2:
            case 4:
                boxX = x - boxW / 2 + 9;
                boxY = shape == 4 ? y + 2 : y;
                silhouetteFirst = true;
                break;
            case 3:
                boxX = x;
                boxY = y;
                iconX = iconW + boxW + 2 > 16 ? x + 14 - iconW : x + boxW;
                silhouetteFirst = true;
                break;
            default:
                boxY = y + iconH - boxH;
                silhouetteFirst = false;
                break;
        }
        if (silhouetteFirst) s.BlitSolid(frame.Image, iconX + frame.X, y + frame.Y, C(0));
        s.FillRect(boxX, boxY, boxW, boxH, C(0));
        s.FillRect(boxX + 1, boxY + 1, boxW - 2, boxH - 2, C(boxPen));
        if (!silhouetteFirst) s.BlitSolid(frame.Image, iconX + frame.X, y + frame.Y, C(0));
        s.DrawFrame(frame, iconX + 2, y);
        _text.DrawText(s, Font, letter, boxX + 2, boxY + 2, letterPen);
    }

    /// <summary>FUN_0006de9a / FUN_0006dd92: units on the docks, three in the front row and five behind.</summary>
    private void DrawDocks(Surface s, EuropeViewState v)
    {
        var units = _a.DockUnits();
        for (int i = units.Count - 1; i >= 0; i--)
        {
            var slot = EuropeLayout.DockSlot(i);
            if (!slot.Visible) continue;
            DrawFigure(s, _a.Unit(units[i]), slot.X, slot.Y);
        }
        if (v.SelectedDock >= 0 && v.SelectedDock < units.Count)
        {
            var slot = EuropeLayout.DockSlot(v.SelectedDock);
            if (slot.Visible)
                s.DrawRect(slot.X - 1, slot.Y - 1, slot.Size + 2, slot.Size + 2, C(v.Focus == 2 ? 0xF : SelectPen));
        }
    }

    /// <summary>
    /// FUN_0006e188 / FUN_0006df9e: the RECRUIT / PURCHASE / TRAIN buttons. The initial is drawn on its own in
    /// pen 0x11 (white, the bevel highlight) and the rest in pen 0, regardless of the pressed state (0x6e150-0x6e170).
    /// </summary>
    private void DrawButtons(Surface s, EuropeViewState v)
    {
        for (int i = 0; i < 3 && i < _labels.EuropeLabel.Count; i++)
        {
            var r = EuropeLayout.ButtonRect(i, Font.Height);
            bool pressed = v.PressedButton == i;
            byte light = C(pressed ? ButtonDark : ButtonLight), dark = C(pressed ? ButtonLight : ButtonDark);
            s.FillRect(r.X, r.Y, r.W, r.H, C(ButtonFill));
            s.HLine(r.X, r.Y, r.W, light);
            s.VLine(r.X, r.Y, r.H, light);
            s.HLine(r.X, r.Bottom - 1, r.W, dark);
            s.VLine(r.Right - 1, r.Y, r.H, dark);
            string label = _labels.EuropeLabel[i];
            int x = r.X + (r.W - Font.Measure(label)) / 2;
            if (label.Length == 0) continue;
            x = _text.DrawText(s, Font, label.AsSpan(0, 1), x, r.Y + 2, ButtonLight);
            _text.DrawText(s, Font, label.AsSpan(1), x, r.Y + 2, ButtonDark);
        }
    }

    /// <summary>FUN_0006e922 / FUN_0006e940: log lines from y 0x0C, centred, or label at 0x96 / value at 200.</summary>
    private void DrawLog(Surface s, EuropeViewState v)
    {
        int y = EuropeLayout.LogTop;
        foreach (var line in v.Log)
        {
            if (line.Rule)
            {
                s.HLine(0x96 - 40, y, 200 - 0x96 + 80, C(LogPen));
                y += 3;
                continue;
            }
            if (line.Value == null)
                Centered(s, line.Text, Surface.ScreenWidth / 2, y, LogPen);
            else
            {
                _text.DrawText(s, Font, line.Text, 0x96 - Font.Measure(line.Text), y, LogPen);
                _text.DrawText(s, Font, line.Value, 200 - Font.Measure(line.Value), y, LogPen);
            }
            y += Font.Height + 2;
        }
    }
}
