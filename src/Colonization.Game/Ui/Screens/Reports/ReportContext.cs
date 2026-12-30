using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Politics;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.World;

namespace Colonization.Game.Ui.Screens.Reports;

/// <summary>
/// Everything the advisor reports (hunk82), the score / rating / Hall of Fame screens (hunk77), the endgame
/// (hunk79) and the Continental Congress portrait gallery (hunk49) read: the game state, the viewing nation, the
/// rules and LABELS tables, the UI theme and Game{LANG}.txt popups, and the ICONS sheet (0x76ccc).
/// </summary>
public sealed class ReportContext
{
    private PoliticsContext? _politics;
    private ColonyContext? _colonies;

    public ReportContext(GameAssets assets, GameState state, int nation, GameRules? rules = null,
        GameLabels? labels = null, UiTheme? theme = null, Dialogs? dialogs = null, string? saveDirectory = null)
    {
        Assets = assets;
        State = state;
        Nation = nation;
        Rules = rules ?? GameRules.Load(assets);
        Labels = labels ?? GameLabels.Load(assets);
        Dialogs = dialogs ?? Dialogs.Load(assets);
        Theme = theme ?? Dialogs.Theme;
        SaveDirectory = saveDirectory;
        Icons = assets.Sheet("Icons");
        BellProduction = c => ColonyProduction.Compute(Colonies, c).Production[(int)Goods.LibertyBells];
    }

    public GameAssets Assets { get; }
    public GameState State { get; }
    public GameHeader Header => State.Header;

    /// <summary>The nation the report is about (0x7a474 for the human player).</summary>
    public int Nation { get; set; }

    public GameRules Rules { get; }
    public GameLabels Labels { get; }
    public UiTheme Theme { get; }
    public Dialogs Dialogs { get; }
    public PopupRenderer Renderer => Dialogs.Renderer;
    public SpriteSheet Icons { get; }

    /// <summary>Directory holding HallFame.dat (null: the Hall of Fame is kept in memory only).</summary>
    public string? SaveDirectory { get; set; }

    /// <summary>fonttiny/6 (0x76d4a), the reports' text font; its height is "fh".</summary>
    public BitmapFont Small => Theme.SmallFont;

    /// <summary>fontintr/9 (0x76d4e), used by the score screens; its height is "fh2".</summary>
    public BitmapFont Intro => Theme.Font;

    /// <summary>ICONS.SS frame by its 1-based number (the original's icon numbering).</summary>
    public SpriteFrame Icon(int n) => Icons.Frames[Math.Clamp(n - 1, 0, Icons.Frames.Count - 1)];

    /// <summary>Politics helpers (unit stacks, market, bells needed FUN_0002f928), built on first use.</summary>
    public PoliticsContext Politics => _politics ??= new PoliticsContext(State, Rules, new GameRandom(), SilentPoliticsUi.Instance,
        labels: Labels);

    public ColonyContext Colonies => _colonies ??= new ColonyContext(State, Rules, new GameRandom(), Politics.Map);
    public UnitStacks Stacks => Politics.Stacks;
    public EuropeMarket Market => Politics.Market;
    public WorldMap Map => Politics.Map;

    /// <summary>Liberty bell production of a colony (0x825e2 after FUN_0004ee5a); replaceable for tests and hosts.</summary>
    public Func<Colony, int> BellProduction { get; set; }

    /// <summary>0x7333a: 1 English, 2 French, 3 German.</summary>
    public int LanguageCode => Assets.Language switch { "FRE" => 2, "GER" => 3, _ => 1 };

    public bool Declared => (Header.GameFlags & GameFlagBits.Declared) != 0;
    public bool InterventionArrived => (Header.GameFlags & GameFlagBits.InterventionArrived) != 0;
    public bool Won => (Header.GameFlags & GameFlagBits.Won) != 0;
    public bool Scored => (Header.GameFlags & GameFlagBits.Scored) != 0;

    /// <summary>0x7a4ae: the nation that stays loyal to the Crown (the "Tory" side) after the declaration.</summary>
    public int ToryNation => Header.Words4AE[0];

    public int Difficulty => (int)Header.Difficulty;

    /// <summary>LABELS @MISC entry (0x809b4 + 2·i).</summary>
    public string Misc(int i) => i < Labels.Misc.Count ? Labels.Misc[i] : "";

    public byte Pen(int pen) => Theme.Color(pen);

    public NationState NationState(int n) => State.Nations[n];

    public bool HasFather(int nation, int father) => nation < 4 && State.Nations[nation].HasFather((FoundingFather)father);

    /// <summary>FUN_0002f928 (ported as <see cref="CongressLogic.Cost"/>): liberty bells for the next founding father.</summary>
    public int BellsNeeded(int nation) => new CongressLogic(Politics).Cost(nation);

    /// <summary>FUN_0003daf0: adjective of a nation (0x80564 Nationality; 0x8056c Abbreviation in German), or the tribe adjective.</summary>
    public string NationAdjective(int n) => n < 4
        ? LanguageCode == 3 ? Rules.Nations[n].Abbreviation : Rules.Nations[n].Nationality
        : Rules.Tribes[n - 4].Adjective;

    /// <summary>
    /// FUN_0003da50: nation name used by the reports: after the declaration "Rebel" (M69) for the player and "Tory"
    /// (M70) for 0x7a4ae; otherwise 0x80564 in English and 0x8056c elsewhere; tribes use their adjective.
    /// </summary>
    public string NationName(int n)
    {
        if (n > 3) return Rules.Tribes[n - 4].Adjective;
        if (Declared)
        {
            if (Header.HumanNation == n) return Misc(69);
            if (ToryNation == n) return Misc(70);
        }
        return LanguageCode == 1 ? Rules.Nations[n].Nationality : Rules.Nations[n].Abbreviation;
    }

    /// <summary>
    /// The colonies and units a report counts for <paramref name="nation"/>: its own, plus (after the declaration)
    /// those of the Tory nation 0x7a4ae, as the score's ownership test at 0x3e0b6 does.
    /// </summary>
    public bool CountsFor(Nation owner, int nation) => (int)owner == nation || Declared && (int)owner == ToryNation;

    /// <summary>FUN_00020e28: the unit stands on the map (not in Europe / on the high seas off the board).</summary>
    public bool OnMap(Unit u) => Map.InBounds(u.X, u.Y);

    private sealed class SilentPoliticsUi : IPoliticsUi
    {
        public static readonly SilentPoliticsUi Instance = new();
        public void Show(PoliticsEvent e) { }
        public int Ask(PoliticsEvent e) => 1;
    }
}
