using Colonization.Formats.Graphics;
using Colonization.Formats.Text;
using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Framework;

/// <summary>Opens the popup sections of Game{LANG}.txt as modal scenes (the FUN_0001d01a family).</summary>
public sealed class Dialogs
{
    public Dialogs(UiTheme theme, TextFileSections text, PopupVariables? variables = null,
        Func<PopupPicture, SpriteFrame?>? pictures = null)
    {
        Pictures = pictures;
        Theme = theme;
        Text = text;
        Variables = variables ?? new PopupVariables();
        Renderer = new PopupRenderer(theme);
    }

    /// <summary>Loads the theme and Game{LANG}.txt.</summary>
    public static Dialogs Load(GameAssets assets) =>
        new(UiTheme.Load(assets), new TextFileSections(GameText.Decode(assets.Bytes($"Game{assets.Language}.txt"))),
            pictures: PictureLoader(assets));

    /// <summary>
    /// FUN_0001a248 / FUN_0001a2b2 / FUN_0001a2e4: loads "IND{t}A{m}" / "MSS{n}" / "MYR{n}" through
    /// FUN_00014734 and uses its first frame; a missing file gives no picture.
    /// </summary>
    public static Func<PopupPicture, SpriteFrame?> PictureLoader(GameAssets assets) => pic =>
    {
        if (pic.SheetName is not { } name) return null;
        try
        {
            var sheet = assets.Sheet(name);
            return sheet.Frames.Count > 0 ? sheet.Frames[0] : null;
        }
        catch (Exception e) when (e is FileNotFoundException or InvalidDataException or KeyNotFoundException)
        {
            return null;
        }
    };

    /// <summary>Picture source for <see cref="PopupRequest.Picture"/>.</summary>
    public Func<PopupPicture, SpriteFrame?>? Pictures { get; }

    /// <summary>
    /// Raised when a popup shown with <see cref="PopupRequest.HelpAvailable"/> closes by F1 / the secondary
    /// button (DAT_00076b88). The original's callers then open the Colonizopedia entry of the choice
    /// (e.g. FUN_0002f674 → FUN_000424b8); subscribers do the same. Raised before the popup's own callback.
    /// </summary>
    public event Action<PopupRequest, PopupResult>? HelpRequested;

    public UiTheme Theme { get; }
    public TextFileSections Text { get; }
    public PopupVariables Variables { get; }
    public PopupRenderer Renderer { get; }

    /// <summary>Parses a popup without showing it (null when the section is missing or empty).</summary>
    public Popup? Create(PopupRequest request) => PopupParser.Parse(Text, request, Variables, Theme, Pictures);

    /// <summary>
    /// Shows a popup over the current scenes; <paramref name="done"/> receives the result. A missing
    /// section completes immediately with choice 0, as FUN_0001d01a returns 0 when the parser fails.
    /// </summary>
    public PopupScene? Show(SceneStack stack, PopupRequest request, Action<PopupResult>? done = null)
    {
        var popup = Create(request);
        if (popup == null)
        {
            done?.Invoke(new PopupResult(0, false, 0, request.TextInput ? request.DefaultText ?? "" : null, 0));
            return null;
        }
        var scene = new PopupScene(popup, Renderer, request.Numeric);
        stack.Show(scene, s =>
        {
            if (s.Result!.Help) HelpRequested?.Invoke(request, s.Result);
            done?.Invoke(s.Result);
        });
        return scene;
    }

    /// <summary>FUN_0001d098 / FUN_0001d01a: message or choice popup.</summary>
    public PopupScene? Show(SceneStack stack, string section, Action<PopupResult>? done = null, int defaultChoice = 0) =>
        Show(stack, new PopupRequest { Section = section, DefaultChoice = defaultChoice }, done);

    /// <summary>
    /// FUN_0001d0c0: popup with the native leader of <paramref name="tribe"/> beside it, calm or angry by
    /// the tribe's <paramref name="alarm"/> (FUN_00050cec). Tribe 8 (FUN_0001d0f2) shows no picture.
    /// </summary>
    public PopupScene? ShowIndian(SceneStack stack, string section, int tribe, int alarm, Action<PopupResult>? done = null, int defaultChoice = 0) =>
        Show(stack, new PopupRequest { Section = section, DefaultChoice = defaultChoice, Picture = PopupPicture.Indian(tribe, alarm) }, done);

    /// <summary>FUN_0001d106: popup below picture MSS<paramref name="n"/>.</summary>
    public PopupScene? ShowMss(SceneStack stack, string section, int n, Action<PopupResult>? done = null, int defaultChoice = 0) =>
        Show(stack, new PopupRequest { Section = section, DefaultChoice = defaultChoice, Picture = PopupPicture.Mss(n) }, done);

    /// <summary>FUN_0001d138: popup below picture MYR<paramref name="n"/>.</summary>
    public PopupScene? ShowMyr(SceneStack stack, string section, int n, Action<PopupResult>? done = null, int defaultChoice = 0) =>
        Show(stack, new PopupRequest { Section = section, DefaultChoice = defaultChoice, Picture = PopupPicture.Myr(n) }, done);

    /// <summary>Checkbox popup (@CHECKBOX sections): initial states in <paramref name="mask"/>, result in <see cref="PopupResult.CheckboxMask"/>.</summary>
    public PopupScene? Checkbox(SceneStack stack, string section, uint mask, Action<PopupResult>? done = null) =>
        Show(stack, new PopupRequest { Section = section, CheckboxMask = mask }, done);

    /// <summary>FUN_0001d172: text input with a default text and a maximum length.</summary>
    public PopupScene? TextInput(SceneStack stack, string section, string defaultText, int maxLength, Action<PopupResult>? done = null) =>
        Show(stack, new PopupRequest { Section = section, TextInput = true, DefaultText = defaultText, MaxLength = maxLength }, done);

    /// <summary>FUN_0001d1c0: number input (5 characters, decimal default); read <see cref="PopupResult.Number"/>.</summary>
    public PopupScene? NumberInput(SceneStack stack, string section, int defaultValue, Action<PopupResult>? done = null) =>
        Show(stack, new PopupRequest
        {
            Section = section,
            TextInput = true,
            Numeric = true,
            DefaultText = defaultValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
            MaxLength = 5,
        }, done);
}
