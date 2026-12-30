using Colonization.Game.Engine;
using Colonization.Game.Logic.Politics;
using Colonization.Game.State;
using Colonization.Game.Ui.Screens.NewGame;

namespace Colonization.Game.Ui.Screens.Reports;

/// <summary>The report, score and endgame screens.</summary>
public enum ReportKind
{
    /// <summary>FUN_00042d3e: INDIAN ADVISOR (native affairs).</summary>
    Indian,
    /// <summary>FUN_00042f7c area: RELIGIOUS ADVISOR (crosses).</summary>
    Religious,
    /// <summary>FUN_000434a0: CONTINENTAL CONGRESS (fathers, bells, expeditionary / intervention force).</summary>
    Congress,
    /// <summary>LABOR ADVISOR (colonists by job, per-job detail).</summary>
    Labor,
    /// <summary>TRADE ADVISOR (market and cargo pages).</summary>
    Economic,
    /// <summary>COLONY ADVISOR (garrisons, Sons of Liberty).</summary>
    Colony,
    /// <summary>NAVAL ADVISOR (ships and their cargo / destinations).</summary>
    Naval,
    /// <summary>FOREIGN AFFAIRS ADVISOR (not available after the declaration).</summary>
    Foreign,
    /// <summary>FUN_0003deb2: COLONIZATION SCORE.</summary>
    Score,
    /// <summary>FUN_0003e9ee: COLONIZATION RATING (EXPLOITS).</summary>
    Exploits,
    /// <summary>FUN_0003edea: Hall of Fame.</summary>
    HallOfFame,
    /// <summary>FUN_0002f11e: Continental Congress portrait gallery.</summary>
    FatherGallery,
    /// <summary>0x3fcc2: independence won (WIN picture + WINNING).</summary>
    Victory,
}

/// <summary>
/// Creates and chains the report scenes. Each <see cref="ReportKind"/> maps to one scene; the chains reproduce
/// the original flow: the Congress report is followed by the portrait gallery (hunk82 0x434a0 tail), and the
/// final scoring FUN_0003f41a runs score → rating → Hall of Fame (FUN_0003edea).
/// </summary>
public static class ReportScenes
{
    /// <summary>Creates the scene of <paramref name="kind"/> for <paramref name="nation"/> (usually the human player).</summary>
    public static Scene Open(ReportKind kind, GameState state, int nation, GameAssets assets) =>
        Open(kind, new ReportContext(assets, state, nation));

    /// <summary>Creates the scene of <paramref name="kind"/>.</summary>
    public static Scene Open(ReportKind kind, ReportContext context) => kind switch
    {
        ReportKind.Indian => new IndianReportScene(context),
        ReportKind.Religious => new ReligiousReportScene(context),
        ReportKind.Congress => new CongressReportScene(context),
        ReportKind.Labor => new LaborReportScene(context),
        ReportKind.Economic => new EconomicReportScene(context),
        ReportKind.Colony => new ColonyReportScene(context),
        ReportKind.Naval => new NavalReportScene(context),
        ReportKind.Foreign => new ForeignAffairsReportScene(context),
        ReportKind.Score => new ScoreScene(context),
        ReportKind.Exploits => new ExploitsScene(context),
        ReportKind.HallOfFame => context.SaveDirectory != null
            ? new HallOfFameScene(context.Theme, context.Rules, context.Labels, context.SaveDirectory, null,
                context.Assets.Palettes.Viceroy)
            : HallOfFame(context),
        ReportKind.FatherGallery => new FatherGalleryScene(context),
        ReportKind.Victory => new VictoryScene(context),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    /// <summary>
    /// Shows a report on <paramref name="stack"/>. The Congress report is followed by the portrait gallery
    /// unless <paramref name="portraits"/> is false (the original skips it while 0x78398 / 0x82786 are set,
    /// i.e. when opened from inside the colony or Europe screen loops). Victory continues with the final
    /// scoring.
    /// </summary>
    public static Scene Show(SceneStack stack, ReportKind kind, ReportContext context, Action? done = null,
        bool portraits = true)
    {
        var scene = Open(kind, context);
        stack.Show(scene, _ =>
        {
            if (kind == ReportKind.Congress && portraits)
                stack.Show(new FatherGalleryScene(context), _ => done?.Invoke());
            else if (kind == ReportKind.Victory)
                ShowFinalScore(stack, context, done);
            else done?.Invoke();
        });
        return scene;
    }

    /// <summary>
    /// FUN_0003f41a: the score screen, the rating (when FUN_0003e9ee shows it), then the entry is rated and put
    /// into the Hall of Fame (<see cref="ScoreLogic.FinalScore"/>, table <see cref="PoliticsContext.HallOfFame"/>,
    /// written to <see cref="ReportContext.SaveDirectory"/>) and the Hall of Fame shown.
    /// </summary>
    public static void ShowFinalScore(SceneStack stack, ReportContext context, Action? done = null)
    {
        var logic = new ScoreLogic(context.Politics);
        var rating = logic.Rating();
        stack.Show(new ScoreScene(context), _ =>
        {
            if (ExploitsScene.Shown(context, rating))
                stack.Show(new ExploitsScene(context, rating), _ => Enter());
            else Enter();
        });

        void Enter()
        {
            if (context.SaveDirectory != null)
                context.Politics.HallOfFame = Logic.NewGame.HallOfFame.Load(context.SaveDirectory);
            logic.FinalScore();
            stack.Show(HallOfFame(context), _ => done?.Invoke());
        }
    }

    /// <summary>
    /// Presents a politics event that has a dedicated screen: WINNING (victory picture and popup) and EXPLOITS
    /// (the rating screen; <see cref="ScoreLogic.FinalScore"/> raises it). Returns false for other events.
    /// </summary>
    public static bool ShowEvent(SceneStack stack, ReportContext context, PoliticsEvent e, Action? done = null)
    {
        switch (e.Key)
        {
            case "WINNING":
                stack.Show(new VictoryScene(context), _ => done?.Invoke());
                return true;
            case "EXPLOITS":
                int title = e.Data.TryGetValue("title", out var t) ? t : -1;
                int score = e.Data.TryGetValue("score", out var sc) ? sc : 0;
                stack.Show(new ExploitsScene(context, new RatingResult(score, e.Numbers[0], title)), _ => done?.Invoke());
                return true;
            default:
                return false;
        }
    }

    /// <summary>The Hall of Fame of the context's table (<see cref="PoliticsContext.HallOfFame"/>).</summary>
    public static HallOfFameScene HallOfFame(ReportContext context) =>
        new(context.Theme, context.Rules, context.Labels, context.Politics.HallOfFame, context.SaveDirectory,
            context.Assets.Palettes.Viceroy);
}
