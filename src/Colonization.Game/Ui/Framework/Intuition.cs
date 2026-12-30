using Colonization.Formats.Graphics;
using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Framework;

/// <summary>
/// Raw screen colours used by the Intuition parts of the screen (windows, menus, system gadgets).
/// Unlike <see cref="UiPens"/> these are not remapped. hunk05 FUN_00013d6a (0x13f06..0x13f28) compares
/// GetRGB4 of colours 1 and 2 and, when colour 1 is the lighter one, swaps the game's light/dark pens
/// (DAT_000737a0 = 1, DAT_0007379e = 2; the menu pen table DAT_000737ac is swapped the same way), so the
/// light pen is always the lighter of the two whichever palette the screen inherited.
/// </summary>
public sealed record IntuitionPens
{
    /// <summary>BACKGROUNDPEN: window interior (colour 0).</summary>
    public byte Background { get; init; }
    /// <summary>Lighter of colours 1/2 (DAT_000737a0): SHINEPEN, menu background.</summary>
    public byte Shine { get; init; } = 1;
    /// <summary>Darker of colours 1/2 (DAT_0007379e): SHADOWPEN, menu text, text.</summary>
    public byte Shadow { get; init; } = 2;
    /// <summary>FILLPEN: active window border (colour 3).</summary>
    public byte Fill { get; init; } = 3;
    /// <summary>Plain colour 1: the gadget labels (IntuiText FrontPen 1, e.g. "Continue" at 0x73d9c).</summary>
    public byte Pen1 { get; init; } = 1;
    /// <summary>Menu command-key letters (NextText FrontPen 3).</summary>
    public byte CommandKey { get; init; } = 3;
    /// <summary>Disabled menu items (FUN_00019e16 sets pen 0).</summary>
    public byte Disabled { get; init; }

    /// <summary>The 0x13f1c comparison on a concrete palette.</summary>
    public static IntuitionPens FromPalette(IReadOnlyList<Rgb> colors)
    {
        static int Rgb4(Rgb c) => ((c.R >> 4) << 8) | ((c.G >> 4) << 4) | (c.B >> 4);
        bool oneLighter = colors.Count > 2 && Rgb4(colors[1]) > Rgb4(colors[2]);
        return oneLighter ? new IntuitionPens() : new IntuitionPens { Shine = 2, Shadow = 1 };
    }

    /// <summary>With the runtime defaults of colours 0–3 (<see cref="Palette.RuntimeSlotDefaults"/>).</summary>
    public static IntuitionPens Default { get; } = FromPalette(
        [.. Enumerable.Range(0, 4).Select(i => Palette.RuntimeSlotDefaults[i])]);
}

/// <summary>
/// The Intuition windows the popups live in. FUN_00017a80 turns a content rectangle into a window
/// (NewWindow table at 0x7431a, 0x30 bytes each): with a title the top grows by the screen font height
/// + 1, without WFLG_BORDERLESS it grows by the screen's WBorLeft/Top/Right/Bottom, then it is clamped
/// to x,y ≥ 0 and shifted back inside the screen. The border metrics are the Kickstart 3 lores defaults
/// (WBorLeft/Right 4, WBorTop/Bottom 2) and the system gadget sizes are those of the lores sysiclass
/// images; Kickstart's own drawing is not part of the game, so its look is approximated in the V39
/// style (raised outer / recessed inner bevel, FILLPEN border on the active window).
/// </summary>
public static class IntuitionWindow
{
    public const int BorderLeft = 4, BorderRight = 4, BorderTop = 2, BorderBottom = 2;
    /// <summary>Screen font fonttiny 8: title bar = WBorTop + YSize + 1.</summary>
    public const int FontHeight = 8;
    public const int TitleHeight = BorderTop + FontHeight + 1;
    public const int CloseWidth = 15, DepthWidth = 18;

    /// <summary>FUN_00017a80: window rectangle for a content rectangle.</summary>
    public static Rect Outer(Rect content, bool titled, bool bordered = true)
    {
        int x = content.X, y = content.Y, w = content.W, h = content.H;
        if (titled)
        {
            y -= FontHeight + 1;
            h += FontHeight + 1;
        }
        if (bordered)
        {
            x -= BorderLeft;
            y -= BorderTop;
            w += BorderLeft + BorderRight;
            h += BorderTop + BorderBottom;
        }
        if (x < 0) x = 0;
        if (y < 0) y = 0;
        if (x + w > Surface.ScreenWidth) x = Surface.ScreenWidth - w;
        if (y + h > Surface.ScreenHeight) y = Surface.ScreenHeight - h;
        return new Rect(x, y, w, h);
    }

    /// <summary>Interior (content origin) of a window made by <see cref="Outer"/>.</summary>
    public static Rect Inner(Rect outer, bool titled, bool bordered = true)
    {
        if (!bordered) return titled ? new Rect(outer.X, outer.Y + FontHeight + 1, outer.W, outer.H - FontHeight - 1) : outer;
        int top = titled ? TitleHeight : BorderTop;
        return new Rect(outer.X + BorderLeft, outer.Y + top, outer.W - BorderLeft - BorderRight, outer.H - top - BorderBottom);
    }

    /// <summary>WFLG_CLOSEGADGET hit area (left end of the title bar).</summary>
    public static Rect CloseGadget(Rect outer) => new(outer.X, outer.Y, CloseWidth, TitleHeight);

    /// <summary>WFLG_DEPTHGADGET hit area (right end of the title bar).</summary>
    public static Rect DepthGadget(Rect outer) => new(outer.Right - DepthWidth, outer.Y, DepthWidth, TitleHeight);

    /// <summary>Draws the window frame and clears the interior to BACKGROUNDPEN.</summary>
    public static void Draw(Surface s, Rect outer, IntuitionPens pens, BitmapFont font, string? title,
        bool closeGadget, bool depthGadget, bool active, bool closePressed = false)
    {
        bool titled = title != null;
        var inner = Inner(outer, titled);
        s.FillRect(outer.X, outer.Y, outer.W, outer.H, active ? pens.Fill : pens.Background);
        s.FillRect(inner.X, inner.Y, inner.W, inner.H, pens.Background);
        Bevel(s, outer, pens.Shine, pens.Shadow);
        Bevel(s, new Rect(inner.X - 1, inner.Y - 1, inner.W + 2, inner.H + 2), pens.Shadow, pens.Shine);
        if (!titled) return;
        int textX = outer.X + 4;
        if (closeGadget)
        {
            var g = CloseGadget(outer);
            Bevel(s, g, closePressed ? pens.Shadow : pens.Shine, closePressed ? pens.Shine : pens.Shadow);
            int cx = g.X + g.W / 2, cy = g.Y + g.H / 2;
            s.FillRect(cx - 2, cy - 2, 5, 5, pens.Shadow);
            s.FillRect(cx - 1, cy - 1, 3, 3, pens.Shine);
            textX = g.Right + 3;
        }
        int textRight = outer.Right - 2;
        if (depthGadget)
        {
            var g = DepthGadget(outer);
            Bevel(s, g, pens.Shine, pens.Shadow);
            s.DrawRect(g.X + 4, g.Y + 2, 8, 5, pens.Shadow);
            s.FillRect(g.X + 7, g.Y + 4, 8, 5, pens.Shine);
            s.DrawRect(g.X + 7, g.Y + 4, 8, 5, pens.Shadow);
            textRight = g.X - 2;
        }
        var clip = s.Clip;
        s.Clip = clip.Intersect(new Rect(textX, outer.Y, Math.Max(0, textRight - textX), TitleHeight));
        font.Draw(s, title!, textX, outer.Y + 1, pens.Shadow);
        s.Clip = clip;
    }

    /// <summary>A 1-pixel bevel: <paramref name="topLeft"/> on the top/left edges, <paramref name="bottomRight"/> on the others.</summary>
    public static void Bevel(Surface s, Rect r, byte topLeft, byte bottomRight)
    {
        s.HLine(r.X, r.Y, r.W, topLeft);
        s.VLine(r.X, r.Y, r.H, topLeft);
        s.HLine(r.X + 1, r.Bottom - 1, r.W - 1, bottomRight);
        s.VLine(r.Right - 1, r.Y + 1, r.H - 1, bottomRight);
    }

    /// <summary>
    /// The "Continue" BOOLGADGET 0x7410a, added by FUN_000186f6 to popups without choices: LeftEdge 4,
    /// TopEdge winH − (fontH + 4) − 2 (DAT_00074110), Width winW − 8 (DAT_00074112), Height fontH + 4
    /// (DAT_00074114). Its two Borders (0x73cac/0x73cbc) draw bottom/right in DAT_0007379e and top/left in
    /// DAT_000737a0; the SelectRender pair (0x73ccc) swaps them (GFLG_GADGHIMAGE). The label IntuiText
    /// 0x73d9c is pen 1 JAM1 at TopEdge 2, centred: LeftEdge = (width − 1)/2 − TextLength/2.
    /// </summary>
    public static Rect ContinueGadget(Rect outer) =>
        new(outer.X + 4, outer.Y + outer.H - (FontHeight + 4) - 2, outer.W - 8, FontHeight + 4);

    public static void DrawContinue(Surface s, Rect g, string label, IntuitionPens pens, BitmapFont font, bool pressed)
    {
        byte br = pressed ? pens.Shine : pens.Shadow, tl = pressed ? pens.Shadow : pens.Shine;
        s.HLine(g.X, g.Bottom - 1, g.W, br);
        s.VLine(g.Right - 1, g.Y, g.H, br);
        s.HLine(g.X, g.Y, g.W, tl);
        s.VLine(g.X, g.Y, g.H, tl);
        int x = g.X + (g.W - 1) / 2 - font.Measure(label) / 2;
        font.Draw(s, label, x, g.Y + 2, pens.Pen1);
    }

    /// <summary>Label of the gadget per language (0x73d6c "Continue", 0x73e42 "Continuer", 0x73f02 "Weiter").</summary>
    public static string ContinueLabel(string language) => language switch
    {
        "FRE" => "Continuer",
        "GER" => "Weiter",
        _ => "Continue",
    };
}
