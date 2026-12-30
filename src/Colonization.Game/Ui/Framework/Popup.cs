using Colonization.Formats.Graphics;
using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Framework;

/// <summary>Popup behaviour flags (popup word +0xa, seeded from DAT_00076b76).</summary>
[Flags]
public enum PopupFlags
{
    None = 0,
    /// <summary>A click outside any choice may close the popup (together with <see cref="ClickCloses"/>).</summary>
    ClickAnywhere = 0x01,
    /// <summary>Icon-browsing popup ('2'/'8' step through icons).</summary>
    IconMode = 0x02,
    /// <summary>Choices are checkboxes (@CHECKBOX sets 0x05).</summary>
    Checkbox = 0x04,
    /// <summary>A click closes the popup; the background under it is not saved.</summary>
    ClickCloses = 0x08,
    /// <summary>No frame, no margins (DAT_00076bac = 1).</summary>
    Frameless = 0x10,
    /// <summary>Draw only, do not run the modal loop.</summary>
    DrawOnly = 0x20,
    /// <summary>Layout did not fit.</summary>
    TooTall = 0x40,
    /// <summary>A key was used to close/browse (set by the modal loop).</summary>
    KeyUsed = 0x80,
}

/// <summary>Kind of a text node (FUN_0001abe4): normal text flows; "^^" centres a line; "^" starts a left line.</summary>
public enum PopupLineKind
{
    Flow = 0,
    Centered = 1,
    Left = 2,
}

/// <summary>A text node (FUN_0001abe4: +0 kind flags, +2 text).</summary>
public sealed record PopupText(PopupLineKind Kind, string Text);

/// <summary>A choice (FUN_0001aa38: +0 flags, +2 hotkey, +4 index, +6 checked, +8 text).</summary>
public sealed class PopupChoice
{
    public PopupChoice(string text, string label, int index, int hotkey)
    {
        Text = text;
        Label = label;
        Index = index;
        Hotkey = hotkey;
        Disabled = label.Length == 0;
    }

    /// <summary>Display text (checkbox choices are prefixed with "~[ ").</summary>
    public string Text { get; internal set; }

    /// <summary>The text as written in the file.</summary>
    public string Label { get; }

    /// <summary>1-based choice number (the popup result).</summary>
    public int Index { get; }

    /// <summary>Hotkey (character after the last '~', upper-cased; "~F~n" → F-key) or 0.</summary>
    public int Hotkey { get; }

    /// <summary>Flag bit 0: empty line → separator, not selectable.</summary>
    public bool Disabled { get; set; }

    /// <summary>Checkbox state (+6).</summary>
    public bool Checked { get; set; }
}

/// <summary>
/// An icon line (FUN_0001add8: 0x14-byte node of the +0x5c list): +0/+2 top and bottom relative to the popup's inner
/// top, +4 icon, +6 id (the popup result when it is the selected line), +8 text.
/// </summary>
public sealed class PopupIconLine
{
    internal PopupIconLine(int top, int bottom, int icon, int id, string? text)
    {
        Top = top;
        Bottom = bottom;
        Icon = icon;
        Id = id;
        Text = text;
    }

    public int Top { get; }
    public int Bottom { get; }
    public int Icon { get; }
    public int Id { get; }
    public string? Text { get; }
}

/// <summary>A text-input field (FUN_0001ac8c).</summary>
public sealed class PopupField
{
    public PopupField(string prompt, int promptWidth, int boxWidth, int maxLength, string text)
    {
        Prompt = prompt;
        PromptWidth = promptWidth;
        BoxWidth = boxWidth;
        MaxLength = maxLength;
        Text = text;
        Untouched = text.Length > 0;
    }

    /// <summary>Prompt including the trailing space (DAT_00076bde).</summary>
    public string Prompt { get; }
    public int PromptWidth { get; }
    /// <summary>Width of "W" × max length.</summary>
    public int BoxWidth { get; }
    public int MaxLength { get; }
    public string Text { get; set; }
    /// <summary>Flag 0x80: the default text has not been edited yet (typing replaces it).</summary>
    public bool Untouched { get; set; }
}

/// <summary>Source of a popup picture (the three sprite families FUN_0001a248/FUN_0001a2b2/FUN_0001a2e4 load).</summary>
public enum PopupPictureKind
{
    /// <summary>Native leader, "IND{tribe}A{mood}" (DAT_00076b7c, FUN_0001d0c0).</summary>
    Indian,
    /// <summary>"MSS{n}" (DAT_00076b7e, FUN_0001d106).</summary>
    Mss,
    /// <summary>"MYR{n}" (DAT_00076b80, FUN_0001d138).</summary>
    Myr,
}

/// <summary>A picture shown with a popup.</summary>
/// <param name="Number">Tribe (Indian; 8 = none, as FUN_0001d0f2 passes) or picture number.</param>
/// <param name="Mood">Indian picture variant 0 or 3 (see <see cref="IndianMood"/>).</param>
public sealed record PopupPicture(PopupPictureKind Kind, int Number, int Mood = 0)
{
    /// <summary>Sprite sheet name, or null when the tribe has no picture (FUN_0001a248 only loads tribes ≤ 7).</summary>
    public string? SheetName => Kind switch
    {
        PopupPictureKind.Indian => Number is >= 0 and <= 7 ? $"Ind{Number}a{Mood}" : null,
        _ when Number < 0 => null, // −1: the "no picture" value the globals are reset to
        PopupPictureKind.Mss => $"Mss{Number}",
        _ => $"Myr{Number}",
    };

    /// <summary>
    /// FUN_0001a248: the tribe's alarm towards the player (FUN_00050cec) is banded by FUN_00050cc0
    /// (&lt;25 → 0, &lt;50 → 1, &lt;75 → 2, else 3), then 1 → 0 and 2 → 3: only the calm and the angry
    /// pictures exist.
    /// </summary>
    public static int IndianMood(int alarm)
    {
        int band = alarm < 25 ? 0 : alarm < 50 ? 1 : alarm < 75 ? 2 : 3;
        return band switch { 1 => 0, 2 => 3, _ => band };
    }

    public static PopupPicture Indian(int tribe, int alarm) => new(PopupPictureKind.Indian, tribe, IndianMood(alarm));
    public static PopupPicture Mss(int n) => new(PopupPictureKind.Mss, n);
    public static PopupPicture Myr(int n) => new(PopupPictureKind.Myr, n);

    /// <summary>FUN_0001b19a (0x1b468): tribes 0, 3, 5, 7 and 8 stand left of the text, the others right.</summary>
    public bool PictureLeft => Number is 0 or 3 or 5 or 7 or 8;
}

/// <summary>
/// A parsed popup: the in-memory structure created by FUN_0001a7ea and filled by the parser
/// FUN_0001cca8, plus its layout (FUN_0001b19a). Offsets of the original struct are noted per field.
/// </summary>
public sealed class Popup
{
    public const int DefaultWidth = 0x50;

    internal Popup(UiTheme theme, PopupFlags flags)
    {
        Theme = theme;
        Flags = flags;
        Font = theme.Font;
        bool framed = !flags.HasFlag(PopupFlags.Frameless);
        Gap = framed ? 3 : 0;
        Margin = framed ? 3 : 0;
    }

    public UiTheme Theme { get; }
    public string Section { get; internal set; } = "";
    public PopupFlags Flags { get; set; }

    /// <summary>+0x80 font: fontintr 9, or fonttiny 6 after @SMALLFONT / when a choice is too wide.</summary>
    public BitmapFont Font { get; internal set; }

    /// <summary>+0xc/+0xe requested position (−1 = centred).</summary>
    public int RequestX { get; set; } = -1;
    public int RequestY { get; set; } = -1;

    /// <summary>+0x10..+0x16 screen rectangle after layout.</summary>
    public int X { get; private set; }
    public int Y { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public Rect Bounds => new(X, Y, Width, Height);

    /// <summary>+0x20 content width (choices), +0x28 text width (@WIDTH, default 0x50), +0x34 field width.</summary>
    public int ChoiceWidth { get; internal set; }
    public int TextWidth { get; set; } = DefaultWidth;
    public int FieldWidth { get; internal set; }

    /// <summary>+0x22 choice indent.</summary>
    public int Indent { get; } = 4;
    /// <summary>+0x46 vertical gap (3 framed / 0 frameless).</summary>
    public int Gap { get; internal set; }
    /// <summary>+0x4a extra padding above and below the content (0; the unit-stack popup sets 2).</summary>
    public int IconPad { get; internal set; }
    /// <summary>+0x48 inner margin (3 framed / 0 frameless).</summary>
    public int Margin { get; }

    /// <summary>+0x2a/+0x2c text origin, +0x24/+0x26 choice/field origin (screen coordinates after layout).</summary>
    public int TextX { get; private set; }
    public int TextY { get; private set; }
    public int ChoiceX { get; private set; }
    public int ChoiceY { get; private set; }

    public List<PopupText> Texts { get; } = [];
    public List<PopupChoice> Choices { get; } = [];
    public List<PopupField> Fields { get; } = [];

    /// <summary>+0x5c icon lines (FUN_0001add8), drawn in a column left of the text and choices.</summary>
    public List<PopupIconLine> IconLines { get; } = [];

    /// <summary>+0x50 selected icon line (FUN_0001c184).</summary>
    public PopupIconLine? IconSelected { get; set; }

    /// <summary>+0x2e widest icon, +0x30 widest icon-line text (indent + gap + text), +0x32 text indent (4).</summary>
    public int IconWidth { get; private set; }
    public int IconTextWidth { get; private set; }
    public int IconTextIndent { get; } = 4;

    /// <summary>
    /// +0x64 node (FUN_0001af0e: sheet and icon number): while it exists and flag 0x80 is set, the selected icon
    /// line gets a pen-15 box (FUN_0001bb88 0x1bcd4).
    /// </summary>
    public int? FrameIcon { get; set; }

    /// <summary>FUN_00025a02 (icon mode, size 0x10 at 100 %): draws icon line <c>Icon</c> at (x, y).</summary>
    public Action<Surface, int, int, int>? IconDrawer { get; set; }

    /// <summary>
    /// FUN_0001c1a0 0x1c64a / 0x1c8ca: in icon mode the selected icon is a unit; when its orders (+8) are set they
    /// are cleared (returns true) and the popup stays open instead of closing.
    /// </summary>
    public Func<int, bool>? WakeIcon { get; set; }

    /// <summary>
    /// FUN_0001add8: appends an icon line. The first starts at gap + pad, each next one at the previous bottom; its
    /// height is the larger of the icon (16×16 in icon mode, flag 0x02) and the line height, plus the gap. A
    /// text clears the text width (+0x28) when there are no choices yet.
    /// </summary>
    public PopupIconLine AddIconLine(int icon, string? text, int id)
    {
        if (!Flags.HasFlag(PopupFlags.IconMode))
            throw new NotSupportedException("Icon lines from a sprite sheet (flag 0x02 clear) are not used by the game.");
        int top = IconLines.Count == 0 ? Gap + IconPad : IconLines[^1].Bottom;
        int textW = 0, textH = 0;
        if (text != null)
        {
            if (Choices.Count == 0) TextWidth = 0;
            textW = IconTextIndent + Gap + Measure(text);
            textH = LineHeight;
        }
        const int iconW = 0x10, iconH = 0x10;
        var line = new PopupIconLine(top, top + Math.Max(iconH, textH) + Gap, icon, id, text);
        IconLines.Add(line);
        IconWidth = Math.Max(IconWidth, iconW);
        IconTextWidth = Math.Max(IconTextWidth, textW);
        return line;
    }

    /// <summary>Screen origin of an icon line's icon (FUN_0001bb88: x + frame + margin, y + frame + top).</summary>
    public (int X, int Y) IconOrigin(PopupIconLine line)
    {
        int f = Framed ? 3 : 0;
        return (X + f + Margin, Y + f + line.Top);
    }

    /// <summary>FUN_0001c1a0 0x1c3f4: the icon line whose rows [top, bottom) hold screen row <paramref name="y"/>.</summary>
    public PopupIconLine? IconLineAt(int y)
    {
        int f = Framed ? 3 : 0;
        foreach (var l in IconLines)
            if (y >= Y + f + l.Top && y < Y + f + l.Bottom) return l;
        return null;
    }

    /// <summary>+0x4c selected choice.</summary>
    public PopupChoice? Selected { get; set; }

    /// <summary>+0 result (−1 = cancelled).</summary>
    public int Result { get; set; }

    /// <summary>The user asked for help (F1 / right button, DAT_00076b88).</summary>
    public bool HelpRequested { get; set; }

    /// <summary>Help is available for this popup (DAT_00076b86): adds space and enables F1.</summary>
    public bool HelpAvailable { get; set; }

    internal bool Framed => !Flags.HasFlag(PopupFlags.Frameless);

    /// <summary>Picture request (+0x68/+0x6c) and its first frame (frame 1 of the sheet).</summary>
    public PopupPicture? Picture { get; internal set; }
    public SpriteFrame? PictureFrame { get; internal set; }

    /// <summary>Picture position (+0x68 → +0/+4); valid when <see cref="PictureShown"/>.</summary>
    public int PictureX { get; private set; }
    public int PictureY { get; private set; }

    /// <summary>The picture is drawn: it was loaded and the layout fitted (flag 0x40 clear).</summary>
    public bool PictureShown => PictureFrame != null && !Flags.HasFlag(PopupFlags.TooTall);

    /// <summary>+0x18..+0x1e: rectangle covering popup and picture.</summary>
    public Rect Union { get; private set; }

    /// <summary>
    /// The popup opens its own Intuition window (FUN_0001c00a → FUN_000186f6) unless it is a
    /// click-to-close popup (flag 0x08).
    /// </summary>
    public bool Windowed => !Flags.HasFlag(PopupFlags.ClickCloses);

    /// <summary>Popups without choices get the Continue gadget (FUN_000186f6 d5 = choices == null).</summary>
    public bool HasContinue => Windowed && Choices.Count == 0;

    /// <summary>Popup window (NewWindow 1: title "Colonization", close and depth gadgets).</summary>
    public Rect Window { get; private set; }

    /// <summary>Picture window (NewWindow 2, FUN_00018588), when one is opened.</summary>
    public Rect? PictureWindow { get; private set; }

    /// <summary>The picture window is opened before the popup window (Indian pictures) and so lies below it.</summary>
    public bool PictureWindowBelow => Picture?.Kind == PopupPictureKind.Indian;

    public Rect CloseGadget => IntuitionWindow.CloseGadget(Window);
    public Rect ContinueGadget => IntuitionWindow.ContinueGadget(Window);

    /// <summary>FUN_0001adba: line height — the font's YSize, but 5 for the 6-pixel font in a framed popup.</summary>
    public int LineHeight => Font.Height == 6 && Framed ? 5 : Font.Height;

    /// <summary>Height of one choice row (line height + gap).</summary>
    public int ChoiceRowHeight => LineHeight + Gap;

    /// <summary>Height of one field row (line height + gap + 5).</summary>
    public int FieldRowHeight => LineHeight + Gap + 5;

    /// <summary>FUN_0001a5dc: width of a string ignoring the markup characters "~{}|".</summary>
    public int Measure(string s) => Font.Measure(PopupMarkup.Strip(s));

    /// <summary>Wrapped text lines from the last layout (x offset relative to the text column, y on screen).</summary>
    public IReadOnlyList<(int X, int Y, string Text)> Lines => _lines;
    private readonly List<(int X, int Y, string Text)> _lines = [];

    /// <summary>Sets the screen rectangle directly (used by callers that place a popup themselves).</summary>
    public void MoveTo(int x, int y)
    {
        int dx = x - X, dy = y - Y;
        X = x;
        Y = y;
        TextX += dx;
        TextY += dy;
        ChoiceX += dx;
        ChoiceY += dy;
        for (int i = 0; i < _lines.Count; i++) _lines[i] = (_lines[i].X, _lines[i].Y + dy, _lines[i].Text);
    }

    /// <summary>
    /// FUN_0001b19a: computes size and position. Returns false when the popup has no content.
    /// </summary>
    public bool Layout()
    {
        if (Fields.Count > 0 && Choices.Count > 0) Fields.Clear();
        int f = Framed ? 3 : 0;
        X = RequestX;
        Y = RequestY;
        Width = 0;
        Height = 2 * IconPad + Gap;
        TextX = f;
        TextY = f + Gap;
        ChoiceX = f;
        ChoiceY = f + Gap;
        int w = Math.Max(Math.Max(TextWidth, ChoiceWidth), FieldWidth);
        TextWidth = FieldWidth = ChoiceWidth = w;
        if (Choices.Count + Texts.Count + Fields.Count + IconLines.Count == 0) return false;

        // 0x1b276: the icon column (margin, icons, texts, indent) shifts text and choices right.
        int iconsH = 0;
        if (IconLines.Count > 0)
        {
            int d = Margin + IconWidth + IconTextWidth + IconTextIndent;
            Width += d;
            TextX += d;
            ChoiceX += d;
            iconsH = IconLines[^1].Bottom;
        }
        int textH = 0, choicesH = 0, fieldsH = 0;
        if (Texts.Count > 0)
        {
            textH = Wrap();
            ChoiceY += textH + Gap;
        }
        if (Choices.Count > 0) choicesH = ChoiceRowHeight * Choices.Count;
        if (Fields.Count > 0) fieldsH = FieldRowHeight * Fields.Count;
        int content = textH + choicesH + fieldsH;
        if (content != 0) content += Gap;
        content = Math.Max(content, iconsH);
        Height += content + 2 * f;
        Width += ChoiceWidth + 2 * f;
        if (HelpAvailable) Height += Font == Theme.SmallFont ? 6 : 3;

        if (X == -1) X = 160 - (Width >> 1);
        if (Y == -1) Y = 100 - (Height >> 1);
        if (X + Width > Surface.ScreenWidth) X = Surface.ScreenWidth - Width;
        if (Y + Height > Surface.ScreenHeight) Y = Surface.ScreenHeight - Height;
        // DEVIATION: the original reports an error (FUN_00029f1e) for negative positions; clamp instead.
        if (X < 0) X = 0;
        if (Y < 0)
        {
            Y = 0;
            Flags |= PopupFlags.TooTall;
        }

        Union = new Rect(X, Y, Width, Height);
        if (PictureFrame != null && Picture != null) LayoutPicture(PictureFrame.Width, PictureFrame.Height);

        TextX += X;
        TextY += Y;
        ChoiceX += X;
        ChoiceY += Y;
        for (int i = 0; i < _lines.Count; i++) _lines[i] = (_lines[i].X, _lines[i].Y + Y, _lines[i].Text);
        if (Windowed) LayoutWindows();
        return true;
    }

    /// <summary>
    /// FUN_0001b19a 0x1b424..0x1b61e. Indian: the picture stands beside the popup, 3 pixels apart, the
    /// pair centred (at most 320 wide, overlapping when wider), the picture vertically centred.
    /// MSS/MYR (sheet word +0x12 = 1, as FUN_00014734 sets it): the picture stands centred above the
    /// popup and the pair is centred vertically; when both together are 200 or taller flag 0x40 is set
    /// and no picture is shown.
    /// </summary>
    private void LayoutPicture(int picW, int picH)
    {
        if (Picture!.Kind == PopupPictureKind.Indian)
        {
            int gap = -3;
            int total = Width + picW + 3;
            if (total > Surface.ScreenWidth)
            {
                gap = total - (Surface.ScreenWidth + 3);
                total = Surface.ScreenWidth;
            }
            int left = 160 - (total >> 1);
            if (Picture.PictureLeft)
            {
                PictureX = left;
                X = left + picW - gap;
            }
            else
            {
                X = left;
                PictureX = left + Width - gap;
            }
            PictureY = 100 - (picH >> 1);
            int bottom = Math.Max(Y + Height, PictureY + picH - 1);
            int top = Math.Min(PictureY, Y);
            Union = new Rect(left, top, total, bottom - top + 1);
            return;
        }
        int sum = Height + picH; // sheet word +0x10 (vertical overlap) is 0
        if (sum >= Surface.ScreenHeight)
        {
            Flags |= PopupFlags.TooTall;
            return;
        }
        PictureY = 100 - (sum >> 1);
        Y = PictureY + picH;
        PictureX = 160 - (picW >> 1);
        Union = new Rect(X, PictureY, Width, Math.Max(sum, picH));
    }

    /// <summary>
    /// FUN_0001c00a: opens the popup window (FUN_000186f6 → FUN_00017a80, height + the Continue gadget)
    /// and the picture window (FUN_00018588) — picture first for Indian pictures, popup first otherwise.
    /// Intuition keeps the content at the window's inner origin, so clamping the window moves the content.
    /// </summary>
    private void LayoutWindows()
    {
        int extra = HasContinue ? IntuitionWindow.FontHeight + 4 : 0;
        Window = IntuitionWindow.Outer(new Rect(X, Y, Width, Height + extra), titled: true);
        var inner = IntuitionWindow.Inner(Window, titled: true);
        MoveTo(inner.X, inner.Y);
        PictureWindow = null;
        if (!PictureShown) return;
        var f = PictureFrame!;
        // FUN_00018588 refuses pictures that do not lie fully on the screen.
        if (PictureX < 0 || PictureY < 0 || PictureX + f.Width > Surface.ScreenWidth || PictureY + f.Height > Surface.ScreenHeight) return;
        var pw = IntuitionWindow.Outer(new Rect(PictureX, PictureY, f.Width, f.Height), titled: false);
        if (!PictureWindowBelow)
        {
            // 0x185e4: keep the popup's title bar visible above the picture window's lower 10 rows.
            int py = pw.Y, px = pw.X;
            if (Window.Y + 10 < pw.Bottom)
            {
                py = Window.Y - pw.H + 10;
                if (py < 0) py = 0;
            }
            if (px < Window.X)
            {
                // DEVIATION: the original reads the not yet opened picture window here (a null
                // pointer); move the picture to 5 pixels inside the popup window instead.
                if (px + pw.W > Window.X + 5) px = Math.Max(0, Window.X + 5);
            }
            else
            {
                int right = Window.Right;
                if (px + pw.W > right && right - 5 > px)
                {
                    px = right - 5;
                    if (pw.W + px > Surface.ScreenWidth) px = Surface.ScreenWidth - pw.W;
                }
            }
            pw = new Rect(px, py, pw.W, pw.H);
        }
        PictureWindow = pw;
        var pi = IntuitionWindow.Inner(pw, titled: false);
        PictureX = pi.X;
        PictureY = pi.Y;
    }

    /// <summary>
    /// FUN_0001af76 (measure pass): word-wraps the text nodes into <see cref="Lines"/> and returns the
    /// height. Flow nodes run together as one paragraph; "^^"/"^" nodes flush the paragraph and occupy
    /// a line of their own. Each line advances fh + 1.
    /// </summary>
    private int Wrap()
    {
        _lines.Clear();
        int maxW = TextWidth - 2 * Margin;
        int lineStep = LineHeight + 1;
        int y = TextY, h = 0;
        string line = "";
        int lineW = 0;
        const int spacing = 0; // text style +0

        void Flush()
        {
            _lines.Add((0, y, line));
            h += lineStep;
            y += lineStep;
            line = "";
            lineW = 0;
        }

        foreach (var node in Texts)
        {
            if (node.Kind != PopupLineKind.Flow)
            {
                if (line.Length > 0) Flush();
                int x = node.Kind == PopupLineKind.Centered ? (maxW >> 1) - (Measure(node.Text) >> 1) : 0;
                _lines.Add((x, y, node.Text));
                h += lineStep;
                y += lineStep;
                continue;
            }
            int p = 0;
            string s = node.Text;
            while (p < s.Length)
            {
                while (p < s.Length && s[p] == ' ') p++;
                int e = s.IndexOf(' ', p);
                if (e < 0) e = s.Length;
                string word = s[p..e];
                p = e;
                string candidate = line.Length > 0 ? " " + word : word;
                int cw = Measure(candidate);
                if (lineW + cw + spacing > maxW)
                {
                    Flush();
                    candidate = candidate.TrimStart(' ');
                }
                line += candidate;
                // The original keeps the width measured with the leading space after a wrap.
                lineW += cw + spacing;
            }
        }
        if (line.Length > 0) Flush();
        return h;
    }
}

/// <summary>Helpers for the popup text markup.</summary>
public static class PopupMarkup
{
    /// <summary>FUN_0001a5dc: removes '~', '{', '}' and '|'.</summary>
    public static string Strip(string s)
    {
        if (s.AsSpan().IndexOfAny("~{}|") < 0) return s;
        var sb = new System.Text.StringBuilder(s.Length);
        foreach (char c in s)
            if (c is not ('~' or '{' or '}' or '|')) sb.Append(c);
        return sb.ToString();
    }

    /// <summary>
    /// FUN_0001a766: hotkey of a choice — the character after the last '~', upper-cased; if the first
    /// '~' is followed by 'F' and the last by a digit, the F-key 0x10A + digit ("~F~1" = F1).
    /// </summary>
    public static int Hotkey(string s)
    {
        int last = s.LastIndexOf('~');
        int first = s.IndexOf('~');
        if (last != first && first + 1 < s.Length && s[first + 1] == 'F' && last + 1 < s.Length && char.IsAsciiDigit(s[last + 1]))
            return 0x10A + s[last + 1];
        if (last < 0 || last + 1 >= s.Length) return 0;
        char c = s[last + 1];
        return char.IsAsciiLetterLower(c) ? c - 0x20 : c;
    }
}
