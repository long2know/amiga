using Colonization.Formats.Graphics;
using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Framework;

/// <summary>Parameters of one popup call (the globals the original sets before FUN_0001cca8).</summary>
public sealed record PopupRequest
{
    /// <summary>Section name without '@'.</summary>
    public required string Section { get; init; }

    /// <summary>Initially selected choice, 1-based (d0 of FUN_0001d01a; @DEFAULT overrides it).</summary>
    public int DefaultChoice { get; init; }

    /// <summary>Flags (DAT_00076b76). <see cref="PopupFlags.ClickCloses"/>|<see cref="PopupFlags.Frameless"/> = FUN_0001d16a.</summary>
    public PopupFlags Flags { get; init; }

    /// <summary>Position (DAT_00076b78/7a), −1 = centred.</summary>
    public int X { get; init; } = -1;
    public int Y { get; init; } = -1;

    /// <summary>Help is available (DAT_00076b86): F1/right button returns with <see cref="Popup.HelpRequested"/>.</summary>
    public bool HelpAvailable { get; init; }

    /// <summary>Text-input mode (DAT_00076c12): option lines become input fields.</summary>
    public bool TextInput { get; init; }

    /// <summary>Default text for the field (DAT_0007a454); @DEFAULT= supplies one if null.</summary>
    public string? DefaultText { get; init; }

    /// <summary>Maximum field length (DAT_0007a458); 0 = @LENGTH or 5.</summary>
    public int MaxLength { get; init; }

    /// <summary>Initial checkbox states, bit n−1 = choice n (DAT_00076b74, applied by FUN_0001aa06 at 0x1c1f4).</summary>
    public uint CheckboxMask { get; init; }

    /// <summary>Number input (FUN_0001d1c0): digits only on the on-screen keyboard.</summary>
    public bool Numeric { get; init; }

    /// <summary>Picture shown with the popup (DAT_00076b7c/7e/80 of FUN_0001d0c0/d106/d138).</summary>
    public PopupPicture? Picture { get; init; }
}

/// <summary>Port of the popup script parser FUN_0001cca8 (hunk14).</summary>
public static class PopupParser
{
    /// <summary>
    /// Parses a section into a laid-out popup, or returns null when the section is missing or empty.
    /// Modes: 1 = TEXT, 2 = OPTIONS/PROMPT; an empty line advances the mode and mode 3 ends the
    /// section, as does any unknown "@" line (the next section header).
    /// </summary>
    /// <param name="pictures">Loads the first frame of a picture sheet (FUN_0001a248/a2b2/a2e4); a
    /// null result shows the popup without a picture, as FUN_0001b19a does when loading fails.</param>
    public static Popup? Parse(TextFileSections file, PopupRequest req, PopupVariables vars, UiTheme theme,
        Func<PopupPicture, SpriteFrame?>? pictures = null)
    {
        var lines = file.Section(req.Section);
        if (lines == null) return null;
        // FUN_0001a7ea: create
        var popup = new Popup(theme, req.Flags)
        {
            Section = req.Section,
            RequestX = req.X,
            RequestY = req.Y,
            HelpAvailable = req.HelpAvailable,
        };
        int mode = 1;
        int index = 1;
        int defaultChoice = req.DefaultChoice;
        int maxLength = req.MaxLength;
        string? defaultText = req.DefaultText;
        bool checkbox = false;

        foreach (var line in lines)
        {
            if (mode >= 3) break;
            if (line.Length == 0)
            {
                mode++;
                continue;
            }
            if (line[0] == '@')
            {
                string d = line.ToUpperInvariant()[1..];
                if (d.StartsWith("OPTIONS", StringComparison.Ordinal) || d.StartsWith("PROMPT", StringComparison.Ordinal)) mode = 2;
                else if (d.StartsWith("TEXT", StringComparison.Ordinal)) mode = 1;
                else if (d.StartsWith("SMALLFONT", StringComparison.Ordinal)) popup.Font = theme.SmallFont;
                else if (d.StartsWith('Y')) popup.RequestY = NumberAfterFirstDigit(d);
                else if (d.StartsWith('X')) popup.RequestX = NumberAfterFirstDigit(d);
                else if (d.StartsWith("WIDTH", StringComparison.Ordinal)) popup.TextWidth = NumberAfterFirstDigit(d);
                else if (d.StartsWith("LENGTH", StringComparison.Ordinal))
                {
                    if (maxLength == 0) maxLength = NumberAfterFirstDigit(d);
                }
                else if (d.StartsWith("CHECKBOX", StringComparison.Ordinal))
                {
                    popup.Flags |= PopupFlags.ClickAnywhere | PopupFlags.Checkbox;
                    checkbox = true;
                }
                else if (d.StartsWith("DEFAULT", StringComparison.Ordinal))
                {
                    if (req.TextInput)
                    {
                        // The default text keeps its original case (taken from the raw line).
                        int eq = line.IndexOf('=');
                        if (defaultText == null && eq >= 0) defaultText = line[(eq + 1)..];
                    }
                    else if (defaultChoice == 0) defaultChoice = NumberAfterFirstDigit(d); // caller default wins (0x1cf46)
                }
                else mode = 3;
                continue;
            }
            string text = vars.Substitute(line);
            if (mode == 1)
            {
                // FUN_0001abe4
                if (text.StartsWith("^^", StringComparison.Ordinal)) popup.Texts.Add(new PopupText(PopupLineKind.Centered, text[2..]));
                else if (text.StartsWith('^')) popup.Texts.Add(new PopupText(PopupLineKind.Left, text[1..]));
                else popup.Texts.Add(new PopupText(PopupLineKind.Flow, text));
            }
            else if (req.TextInput)
            {
                if (maxLength == 0) maxLength = 5;
                AddField(popup, text, maxLength, defaultText ?? "");
            }
            else
            {
                var c = AddChoice(popup, text, index);
                if (checkbox) c.Checked = index <= 32 && (req.CheckboxMask & (1u << (index - 1))) != 0;
                if (index == defaultChoice) popup.Selected = c;
                index++;
            }
        }
        if (req.Picture != null && pictures != null)
        {
            popup.Picture = req.Picture;
            popup.PictureFrame = req.Picture.SheetName == null ? null : pictures(req.Picture);
        }
        if (!popup.Layout()) return null;
        return popup;
    }

    private static int NumberAfterFirstDigit(string s)
    {
        int i = 0;
        while (i < s.Length && !char.IsAsciiDigit(s[i])) i++;
        int n = 0;
        while (i < s.Length && char.IsAsciiDigit(s[i])) n = n * 10 + (s[i++] - '0');
        return n;
    }

    /// <summary>FUN_0001aa38: appends a choice and widens the popup's choice column.</summary>
    public static PopupChoice AddChoice(Popup popup, string label, int index)
    {
        string text = popup.Flags.HasFlag(PopupFlags.Checkbox) ? "~[ " + label : label;
        var c = new PopupChoice(text, label, index, PopupMarkup.Hotkey(label));
        popup.Choices.Add(c);
        popup.Selected ??= c;
        int w = ChoiceWidth(popup, text);
        if (w > 320 - 30 && popup.Font == popup.Theme.Font)
        {
            popup.Font = popup.Theme.SmallFont;
            w = ChoiceWidth(popup, text);
        }
        popup.ChoiceWidth = Math.Max(popup.ChoiceWidth, w);
        return c;
    }

    private static int ChoiceWidth(Popup popup, string text)
    {
        int w = popup.Indent + 2 * popup.Margin + popup.Measure(text);
        if (text.Contains('|')) w += popup.Indent;
        return w;
    }

    /// <summary>FUN_0001ac8c: appends a text field ("prompt " + box of maxLength × width("W")).</summary>
    public static PopupField AddField(Popup popup, string prompt, int maxLength, string defaultText)
    {
        string p = prompt + " ";
        int pw = popup.Measure(p);
        int box = popup.Measure("W") * maxLength;
        if (defaultText.Length > maxLength) defaultText = defaultText[..maxLength];
        var field = new PopupField(p, pw, box, maxLength, defaultText);
        popup.Fields.Add(field);
        popup.FieldWidth = Math.Max(popup.FieldWidth, box + 4 + pw + 6);
        return field;
    }
}
