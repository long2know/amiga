using Colonization.Formats.Graphics;
using Colonization.Formats.Text;
using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Framework;

/// <summary>
/// Raw pen numbers used by the popup engine. They are parsed from the <c>@COLORS</c> section of
/// Names&lt;LANG&gt;.txt at startup (hunk54, FUN_00035220 → DAT_00076cb4..bd) and copied into the popup
/// globals DAT_00076b5c..b72. Pens are indices into the remap table (Exe/Remap.dat, DAT_000799e8)
/// that maps them onto the 32 screen colours.
/// </summary>
public sealed record UiPens
{
    /// <summary>Normal text (DAT_00076b6a, @COLORS[0]).</summary>
    public int Text { get; init; } = 64;
    /// <summary>Highlighted text, inside <c>{}</c> or after <c>~</c> (DAT_00076b6e, @COLORS[1]).</summary>
    public int Highlight { get; init; } = 144;
    /// <summary>Disabled text (DAT_00076b6c, @COLORS[2]).</summary>
    public int Disabled { get; init; } = 8;
    /// <summary>Text-style pen +8 (DAT_00076b70, @COLORS[3]).</summary>
    public int Style8 { get; init; } = 128;
    /// <summary>Text-style pen +a (DAT_00076b72, @COLORS[4]).</summary>
    public int StyleA { get; init; } = 47;
    /// <summary>Selection bar (DAT_00076b60/62, @COLORS[5]).</summary>
    public int Selection { get; init; } = 116;
    /// <summary>Inner frame outline (DAT_00076b64, @COLORS[6]).</summary>
    public int FrameInner { get; init; } = 134;
    /// <summary>Frame top/right bevel (DAT_00076b66, @COLORS[7]).</summary>
    public int FrameLight { get; init; } = 128;
    /// <summary>Frame left/bottom bevel (DAT_00076b68, @COLORS[8]).</summary>
    public int FrameDark { get; init; } = 138;
    /// <summary>Background pen (DAT_00076b5c/5e, static 7): pen 7 means "wood tile" (FUN_0001a44c).</summary>
    public int Background { get; init; } = 7;
    /// <summary>Outer frame outline and text shadow (pen 0).</summary>
    public int Shadow { get; init; }

    public const int WoodBackground = 7;

    /// <summary>Parses the first line of the @COLORS section ("64, 144, 8, 128, 47, 116, 134, 128, 138").</summary>
    public static UiPens Parse(string colorsLine)
    {
        var v = colorsLine.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(s => int.TryParse(s, out int n) ? n : 0).ToArray();
        if (v.Length < 9) return new UiPens();
        return new UiPens
        {
            Text = v[0], Highlight = v[1], Disabled = v[2], Style8 = v[3], StyleA = v[4],
            Selection = v[5], FrameInner = v[6], FrameLight = v[7], FrameDark = v[8],
        };
    }
}

/// <summary>Fonts, pens, remap table and tile graphics shared by the UI framework.</summary>
public sealed class UiTheme
{
    public UiTheme(byte[] remap, UiPens pens, BitmapFont font, BitmapFont smallFont, BitmapFont menuFont,
        IndexedImage? woodTile, IReadOnlyList<IndexedImage>? toolIcons = null, IReadOnlyList<IndexedImage>? toolIcons2 = null,
        IntuitionPens? screenPens = null, string language = "ENG")
    {
        ScreenPens = screenPens ?? IntuitionPens.Default;
        Language = language;
        Remap = remap.Length >= 256 ? remap : [.. remap, .. new byte[256 - remap.Length]];
        Pens = pens;
        Font = font;
        SmallFont = smallFont;
        MenuFont = menuFont;
        WoodTile = woodTile;
        ToolIcons = toolIcons ?? [];
        ToolIcons2 = toolIcons2 ?? [];
    }

    /// <summary>Exe/Remap.dat: pen → screen colour (DAT_000799e8).</summary>
    public byte[] Remap { get; }
    public UiPens Pens { get; }

    /// <summary>Default popup font fontintr/9 (DAT_00076d4e).</summary>
    public BitmapFont Font { get; }
    /// <summary>@SMALLFONT popup font fonttiny/6 (DAT_00076d4a).</summary>
    public BitmapFont SmallFont { get; }
    /// <summary>Screen/menu font fonttiny/8.</summary>
    public BitmapFont MenuFont { get; }

    /// <summary>Background tile for framed popups ("woodtile", DAT_00076b8c).</summary>
    public IndexedImage? WoodTile { get; }
    public IReadOnlyList<IndexedImage> ToolIcons { get; }
    public IReadOnlyList<IndexedImage> ToolIcons2 { get; }

    /// <summary>FUN_00017d4c (0x17d7a): ToolIcons.dat when the dark pen DAT_0007379e is 1, else ToolIcons2.dat.</summary>
    public IReadOnlyList<IndexedImage> PadIcons => ScreenPens.Shadow == 1 ? ToolIcons : ToolIcons2;

    /// <summary>Raw screen colours of the Intuition chrome (windows, menus, gadgets).</summary>
    public IntuitionPens ScreenPens { get; }

    /// <summary>Language suffix (ENG/FRE/GER) for built-in strings such as the Continue gadget.</summary>
    public string Language { get; }

    public byte Color(int pen) => Remap[pen & 0xFF];

    public static UiTheme Load(GameAssets assets)
    {
        byte[] remap = assets.Bytes("Remap.dat");
        var pens = new UiPens();
        string names = GameText.Decode(assets.Bytes($"Names{assets.Language}.txt"));
        var colors = new TextFileSections(names).Section("COLORS")?.FirstOrDefault(l => l.Length > 0 && char.IsDigit(l[0]));
        if (colors != null) pens = UiPens.Parse(colors);
        var wood = assets.Sheet("WoodTile").Frames.FirstOrDefault()?.Image;
        return new UiTheme(remap, pens, assets.Font("fontintr", 9), assets.Font("fonttiny", 6), assets.Font("fonttiny", 8), wood,
            assets.ToolIcons(1), assets.ToolIcons(2),
            IntuitionPens.Default, assets.Language);
    }
}
