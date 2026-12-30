using Colonization.Formats.Graphics;
using Colonization.Formats.Text;
using Colonization.Game.Engine;
using Colonization.Game.Rules;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.Pedia;

/// <summary>
/// Everything the Colonizopedia (hunk81) reads: the rules tables, the LABELS strings, Pedia{LANG}.txt and the
/// sprite sheets it draws from (ICONS 0x76CCC, TERRAIN 0x77046, PHYS0 0x7704E, BUILDING 0x76CD0).
/// </summary>
public sealed class PediaContent
{
    public PediaContent(GameAssets assets, UiTheme theme, GameRules rules, GameLabels labels)
    {
        Assets = assets;
        Theme = theme;
        Rules = rules;
        Labels = labels;
        Text = new TextFileSections(GameText.Decode(assets.Bytes($"Pedia{assets.Language}.txt")));
        Dialogs = new Dialogs(theme, Text);
        Icons = assets.Sheet("Icons");
        Terrain = assets.Sheet("Terrain");
        Phys = assets.Sheet("Phys0");
        Buildings = assets.Sheet("Building");
        // FUN_0004077e: the category names are the lines of the PEDIA section.
        CategoryNames = (Text.Section("PEDIA") ?? []).Take(7).ToArray();
    }

    public static PediaContent Load(GameAssets assets) =>
        new(assets, UiTheme.Load(assets), GameRules.Load(assets), GameLabels.Load(assets));

    public GameAssets Assets { get; }
    public UiTheme Theme { get; }
    public GameRules Rules { get; }
    public GameLabels Labels { get; }

    /// <summary>Pedia{LANG}.txt.</summary>
    public TextFileSections Text { get; }

    /// <summary>Popup engine over <see cref="Text"/> (FUN_000407d8 shows the entry text through it).</summary>
    public Dialogs Dialogs { get; }

    public SpriteSheet Icons { get; }
    public SpriteSheet Terrain { get; }
    public SpriteSheet Phys { get; }
    public SpriteSheet Buildings { get; }

    /// <summary>The PEDIA section: "Cargo Type", "Unit Type", … (indexed by <see cref="PediaCategory"/>).</summary>
    public IReadOnlyList<string> CategoryNames { get; }

    /// <summary>Language check of 0x7333a == 2 (German word order for "Forest" names).</summary>
    public bool German => Assets.Language == "GER";

    /// <summary>Language check of 0x7333a == 1 (French layout variants of the unit and terrain pages).</summary>
    public bool French => Assets.Language == "FRE";

    public string Misc(int i) => Labels.Misc[i];

    /// <summary>
    /// FUN_000406d8: the name shown for an entry. Terrain types 8..15 get the forest word appended
    /// (0x805a2, OtherNames[0]); German puts it in front.
    /// </summary>
    public string DisplayName(PediaTopic t)
    {
        string name = SortName(t);
        if (t.Category == PediaCategory.Terrain && t.Id >= 8 && t.Id < 16)
            return German ? Rules.OtherNames[0] + " " + name : name + " " + Rules.OtherNames[0];
        return name;
    }

    /// <summary>The name string of an entry (the string id stored in 0x7810c, compared by the sort FUN_00040554).</summary>
    public string SortName(PediaTopic t) => t.Category switch
    {
        PediaCategory.Cargo => Rules.Cargo[t.Id].Name,
        PediaCategory.Unit => Rules.Units[t.Id].Name,
        PediaCategory.Terrain => Rules.Terrain[t.Id].Name,
        PediaCategory.Skill => Rules.Jobs[t.Id].Name,
        PediaCategory.Building => Rules.Buildings[t.Id].Name,
        PediaCategory.FoundingFather => Rules.Fathers[t.Id].Name,
        PediaCategory.Concept => Labels.PediaMiscellaneous[t.Id],
        _ => throw new ArgumentOutOfRangeException(nameof(t)),
    };

    /// <summary>Whether the category has an entry with this id (the ranges of the list filter FUN_00042912).</summary>
    public bool IsValid(PediaTopic t) => t.Category switch
    {
        PediaCategory.Cargo => t.Id is >= 0 and < 16,
        PediaCategory.Unit => t.Id is >= 0 and < GameRules.UnitCount,
        PediaCategory.Terrain => t.Id is >= 0 and < 29 and not (>= 16 and < 24),
        PediaCategory.Skill => t.Id is >= 0 and < GameRules.JobCount and not 18,
        PediaCategory.Building => t.Id is >= 0 and < GameRules.BuildingCount and not (10 or 11 or 30 or 31),
        PediaCategory.FoundingFather => t.Id is >= 0 and < GameRules.FatherCount,
        PediaCategory.Concept => t.Id >= 0 && t.Id < Labels.PediaMiscellaneous.Count,
        _ => false,
    };
}
