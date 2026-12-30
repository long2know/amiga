using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Framework;

/// <summary>Intuition gadgets of a popup window that are drawn pressed.</summary>
public enum PopupGadget
{
    None,
    /// <summary>WFLG_CLOSEGADGET of the popup window.</summary>
    Close,
    /// <summary>The Continue gadget 0x7410a.</summary>
    Continue,
}

/// <summary>
/// Drawing primitives of the hunk14 popup engine: text with shadow (FUN_00015168), markup runs
/// (FUN_0001a686), frame (FUN_0001bda4), woodtile background (FUN_0001a44c/FUN_0001503e), choice list
/// (FUN_0001b768), input fields (FUN_0001b9b4) and the wrapped text (FUN_0001af76 draw pass).
/// </summary>
public sealed class PopupRenderer
{
    private readonly UiTheme _theme;

    // '{' / '}' set a global highlight flag that persists across draw calls (DAT_00076b6c).
    private bool _highlight;

    public PopupRenderer(UiTheme theme) => _theme = theme;

    public UiTheme Theme => _theme;

    /// <summary>
    /// Label drawn in the popup's bottom right corner when help is available (FUN_0001b68a, string
    /// #DAT_00080b2e of the table DAT_00080ce6, which is filled at run time). Null draws nothing.
    /// </summary>
    public string? HelpLabel { get; set; }

    /// <summary>Draws a whole popup: its windows (FUN_0001c00a order), picture and content.</summary>
    public void Draw(Surface s, Popup p, PopupGadget pressed = PopupGadget.None)
    {
        _highlight = false;
        if (p.Windowed)
        {
            if (p.PictureWindowBelow) DrawPictureWindow(s, p);
            DrawPopupWindow(s, p, pressed);
            if (!p.PictureWindowBelow) DrawPictureWindow(s, p);
        }
        else
        {
            if (p.PictureShown) s.DrawFrame(p.PictureFrame!, p.PictureX, p.PictureY);
            DrawContent(s, p);
        }
    }

    private void DrawPopupWindow(Surface s, Popup p, PopupGadget pressed)
    {
        var pens = _theme.ScreenPens;
        IntuitionWindow.Draw(s, p.Window, pens, _theme.MenuFont, "Colonization", closeGadget: true, depthGadget: true,
            active: true, closePressed: pressed == PopupGadget.Close);
        var clip = s.Clip;
        s.Clip = clip.Intersect(IntuitionWindow.Inner(p.Window, titled: true));
        DrawContent(s, p);
        if (p.HasContinue)
            IntuitionWindow.DrawContinue(s, p.ContinueGadget, IntuitionWindow.ContinueLabel(_theme.Language), pens,
                _theme.MenuFont, pressed == PopupGadget.Continue);
        s.Clip = clip;
    }

    /// <summary>FUN_00018588 window (untitled, inactive) with the picture drawn by FUN_0001b6f6.</summary>
    private void DrawPictureWindow(Surface s, Popup p)
    {
        if (p.PictureWindow is not { } w) return;
        IntuitionWindow.Draw(s, w, _theme.ScreenPens, _theme.MenuFont, null, false, false, active: false);
        var clip = s.Clip;
        s.Clip = clip.Intersect(IntuitionWindow.Inner(w, titled: false));
        s.DrawFrame(p.PictureFrame!, p.PictureX, p.PictureY);
        s.Clip = clip;
    }

    private void DrawContent(Surface s, Popup p)
    {
        if (!p.Flags.HasFlag(PopupFlags.Frameless)) DrawFrame(s, p.X, p.Y, p.Width, p.Height, UiPens.WoodBackground);
        foreach (var (x, y, text) in p.Lines)
            DrawMarkup(s, p.Font, text, p.TextX + p.Margin + x, y, disabled: false);
        if (p.IconLines.Count > 0) DrawIconLines(s, p);
        if (p.Choices.Count > 0) DrawChoices(s, p);
        if (p.Fields.Count > 0) DrawFields(s, p);
        if (p.HelpAvailable && HelpLabel != null)
        {
            // FUN_0001b68a: right-aligned at (x + w − 2, y + h − 7), − 9 with the small font.
            var f = p.Font;
            int ty = p.Y + p.Height - (f == _theme.SmallFont ? 9 : 7);
            DrawText(s, f, HelpLabel, p.X + p.Width - 2 - f.Measure(HelpLabel), ty, _theme.Pens.Highlight);
        }
    }

    /// <summary>
    /// FUN_0001bda4: popup frame — black outline, inner outline, light/dark bevel, then the background
    /// (pen 7 = woodtile, else a flat pen).
    /// </summary>
    public void DrawFrame(Surface s, int x, int y, int w, int h, int backgroundPen)
    {
        var pens = _theme.Pens;
        s.DrawRect(x, y, w, h, _theme.Color(pens.Shadow));
        s.DrawRect(x + 1, y + 1, w - 2, h - 2, _theme.Color(pens.FrameInner));
        s.VLine(x + 2, y + 2, h - 4, _theme.Color(pens.FrameDark));
        s.VLine(x + w - 3, y + 2, h - 4, _theme.Color(pens.FrameLight));
        s.HLine(x + 2, y + 2, w - 4, _theme.Color(pens.FrameLight));
        s.HLine(x + 2, y + h - 3, w - 4, _theme.Color(pens.FrameDark));
        FillBackground(s, x + 3, y + 3, w - 6, h - 6, backgroundPen);
    }

    /// <summary>FUN_0001a44c: fills with the woodtile (pen 7, tiled from the screen origin) or a flat pen.</summary>
    public void FillBackground(Surface s, int x, int y, int w, int h, int pen, int tileOriginX = 0)
    {
        var tile = _theme.WoodTile;
        if (pen != UiPens.WoodBackground || tile == null)
        {
            s.FillRect(x, y, w, h, _theme.Color(pen));
            return;
        }
        s.FillTiled(tile, x, y, w, h, tileOriginX, 0);
    }

    /// <summary>
    /// FUN_00015168: draws one run of text with its top at <paramref name="y"/>. Lines that would cross
    /// the clip bottom are skipped; the string is shortened from its end until it fits the clip right.
    /// The intro font (fontintr) gets a pen-0 drop shadow at (+1,+1).
    /// </summary>
    public int DrawText(Surface s, BitmapFont font, ReadOnlySpan<char> text, int x, int y, int pen)
    {
        var clip = s.Clip;
        if (y < 0 || y + font.Height > clip.Bottom) return x;
        while (text.Length > 0 && x + font.Measure(text) + 1 > clip.Right) text = text[..^1];
        if (text.Length == 0) return x;
        bool intro = font == _theme.Font;
        int baseline = y + 5 + (intro ? 3 : 0);
        int top = baseline - font.Baseline;
        if (intro) font.Draw(s, text, x + 1, top + 1, _theme.Color(_theme.Pens.Shadow));
        return font.Draw(s, text, x, top, _theme.Color(pen));
    }

    /// <summary>
    /// FUN_0001a686: draws markup text. '{'…'}' highlights (persistently), '~' toggles the highlight for
    /// the following run up to the next markup character, '|' ends the drawing. Returns the end x.
    /// </summary>
    public int DrawMarkup(Surface s, BitmapFont font, string text, int x, int y, bool disabled)
    {
        var pens = _theme.Pens;
        int Pen(bool hl) => disabled ? pens.Disabled : hl ? pens.Highlight : pens.Text;
        int i = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '|') break;
            if (c == '{') { _highlight = true; i++; continue; }
            if (c == '}') { _highlight = false; i++; continue; }
            bool toggled = false;
            if (c == '~')
            {
                toggled = true;
                i++;
            }
            int e = text.AsSpan(i).IndexOfAny("{}|~");
            e = e < 0 ? text.Length : i + e;
            if (e > i) x = DrawText(s, font, text.AsSpan(i, e - i), x, y, Pen(toggled ? !_highlight : _highlight));
            i = e;
        }
        return x;
    }

    /// <summary>
    /// FUN_0001bb88 as FUN_0001c00a calls it (texts and selection, d0 = 1): each icon (icon mode: FUN_00025a02 at
    /// x + frame + margin, 16 × 16), the pen-15 box from (x − 1, y − 1) to (x + 16, y + 16) around the selected
    /// line's icon (flag 0x80 and the +0x64 node), and the text at x + icon width + gap + 4, centred in the line.
    /// The column refill (d1 = 1, FUN_0001a44c) only erases the old box in the original's partial redraw.
    /// </summary>
    public void DrawIconLines(Surface s, Popup p)
    {
        bool box = p.Flags.HasFlag(PopupFlags.KeyUsed) && p.FrameIcon != null;
        foreach (var line in p.IconLines)
        {
            var (x, y) = p.IconOrigin(line);
            p.IconDrawer?.Invoke(s, line.Icon, x, y);
            if (box && line == p.IconSelected) s.DrawRect(x - 1, y - 1, 0x12, 0x12, _theme.Color(15));
            if (line.Text == null) continue;
            int tx = x + p.IconWidth + p.Gap + p.IconTextIndent;
            int ty = y + (line.Bottom - line.Top) / 2 - p.LineHeight / 2;
            DrawMarkup(s, p.Font, line.Text, tx, ty, disabled: false);
        }
    }

    /// <summary>FUN_0001b768: the choice rows with the selection bar, separators, checkboxes and right-aligned columns.</summary>
    public void DrawChoices(Surface s, Popup p)
    {
        int rowH = p.ChoiceRowHeight;
        int fh = p.LineHeight;
        int x0 = p.ChoiceX + p.Margin + p.Indent;
        for (int i = 0; i < p.Choices.Count; i++)
        {
            var c = p.Choices[i];
            int y = p.ChoiceY + i * rowH;
            if (c == p.Selected)
                s.FillRect(x0 - p.Indent - 1, y, p.ChoiceWidth - 2 * p.Margin + 2, fh + 2, _theme.Color(_theme.Pens.Selection));
            if (c.Text.Length == 0)
            {
                s.HLine(x0 - p.Indent, y + fh / 2, p.ChoiceWidth - 2 * p.Margin, _theme.Color(_theme.Pens.Text));
                continue;
            }
            string text = c.Text;
            if (p.Flags.HasFlag(PopupFlags.Checkbox) && text.Length > 1)
                text = string.Concat(text.AsSpan(0, 1), c.Checked ? "]" : "[", text.AsSpan(2));
            DrawMarkup(s, p.Font, text, x0, y + 1, c.Disabled);
            int bar = text.IndexOf('|');
            if (bar >= 0)
            {
                string right = text[(bar + 1)..];
                int w = p.Measure(right);
                DrawMarkup(s, p.Font, right, x0 + p.ChoiceWidth - 2 * p.Margin - 2 * p.Indent - w, y + 1, c.Disabled);
            }
        }
    }

    /// <summary>FUN_0001b9b4: prompt, outlined box, untouched-default highlight, text and "_" cursor.</summary>
    public void DrawFields(Surface s, Popup p)
    {
        int fh = p.LineHeight;
        int x = p.ChoiceX + p.Margin;
        for (int i = 0; i < p.Fields.Count; i++)
        {
            var f = p.Fields[i];
            int y = p.ChoiceY + i * p.FieldRowHeight;
            DrawMarkup(s, p.Font, f.Prompt, x, y + 3, false);
            int bx = x + f.PromptWidth;
            s.DrawRect(bx, y, f.BoxWidth + 6, fh + 5, _theme.Color(_theme.Pens.Text));
            FillBackground(s, bx + 2, y + 2, f.BoxWidth + 2, fh + 1, p.Framed ? UiPens.WoodBackground : _theme.Pens.Background);
            int tw = p.Font.Measure(f.Text);
            if (f.Untouched) s.FillRect(bx + 2, y + 2, tw + 2, fh + 1, _theme.Color(_theme.Pens.Selection));
            string shown = f.Text.Length < f.MaxLength ? f.Text + "_" : f.Text;
            DrawText(s, p.Font, shown, bx + 3, y + 3, _theme.Pens.Text);
        }
    }
}
