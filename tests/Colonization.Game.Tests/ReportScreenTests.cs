using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.NewGame;
using Colonization.Game.Logic.Politics;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.NewGame;
using Colonization.Game.Ui.Screens.Reports;
using Colonization.Game.World;

namespace Colonization.Game.Tests;

public class ReportScreenTests
{
    private static readonly Lazy<GameRules> Rules = new(() => GameRules.Load(UiData.Assets));
    private static readonly Lazy<GameLabels> Labels = new(() => GameLabels.Load(UiData.Assets));

    /// <summary>A generated England game with three colonies, units, a galleon, fathers and some history.</summary>
    private static ReportContext Sample(Action<GameState>? tweak = null)
    {
        var rules = Rules.Value;
        var g = new NewGameSetup(UiData.Assets, rules, new GameRandom(11), () => 7).Create(new NewGameOptions(false,
            Difficulty.Governor, Nation.England, "Peter Stuyvesant",
            new WorldOptions { LandMass = 1, LandForm = 1, Temperature = 1, Climate = 1, Erosion = 1 }));
        var map = WorldMap.FromGame(g);
        var land = new List<(int X, int Y)>();
        for (int y = 10; y < map.Height - 10 && land.Count < 3; y += 9)
            for (int x = 5; x < map.Width - 5 && land.Count < 3; x++)
                if (!map.IsWater(x, y) && !map.IsWater(x - 1, y) && !map.IsWater(x + 1, y))
                {
                    land.Add((x, y));
                    break;
                }
        string[] names = ["Jamestown", "Plymouth", "Roanoke"];
        Job[][] specs =
        [
            [Job.Farmer, Job.Colonist, Job.Colonist, Job.Statesman, Job.Fisherman, Job.IndenturedServant, Job.Carpenter],
            [Job.Colonist, Job.Criminal, Job.Lumberjack, Job.Preacher],
            [Job.FurTrapper, Job.Colonist],
        ];
        for (int i = 0; i < land.Count; i++)
        {
            var c = new Colony { X = (byte)land[i].X, Y = (byte)land[i].Y, Owner = Nation.England, Population = (byte)specs[i].Length };
            c.Name = names[i];
            for (int w = 0; w < specs[i].Length; w++)
            {
                c.Specialties[w] = (byte)specs[i][w];
                c.Occupations[w] = (byte)specs[i][w];
            }
            c.Stock[0] = 80;
            c.Stock[(int)Goods.Furs] = 40;
            c.Bells = 120 * i;
            g.Colonies.Add(c);
            map.SetFlags(c.X, c.Y, TerrainCodes.FlagSettlement);
        }
        var (cx, cy) = land[0];
        g.Units.Add(new Unit { X = (byte)cx, Y = (byte)cy, Type = UnitType.Soldier, Specialty = Job.Colonist, NationByte = 0, Orders = (UnitOrders)1 });
        g.Units.Add(new Unit { X = (byte)cx, Y = (byte)cy, Type = UnitType.Artillery, NationByte = 0 });
        g.Units.Add(new Unit { X = (byte)cx, Y = (byte)cy, Type = UnitType.Pioneer, Specialty = Job.Pioneer, NationByte = 0 });
        g.Units.Add(new Unit { X = (byte)cx, Y = (byte)cy, Type = UnitType.Dragoon, Specialty = Job.Colonist, NationByte = 0 });
        g.Header.UnitCount = (short)g.Units.Count;
        g.Header.ColonyCount = (short)g.Colonies.Count;
        var n = g.Nations[0];
        n.Gold = 2400;
        n.Byte18 = 2;
        n.RebelPercent = 42;
        n.Words0C[0] = 350;
        foreach (var f in new[] { FoundingFather.AdamSmith, FoundingFather.PeterMinuit, FoundingFather.WilliamPenn, FoundingFather.ThomasJefferson, FoundingFather.Pocahontas })
            n.SetFather(f, true);
        g.Header.Word4AC = 42;
        g.Header.Year = 1650;
        g.Header.Byte483 = 16; // independence year (IndependenceLogic, 0x7A483)
        g.Header.Byte484 = 50;
        tweak?.Invoke(g);
        return new ReportContext(UiData.Assets, g, 0, rules, Labels.Value, UiData.Dialogs.Theme, UiData.Dialogs);
    }

    private static void Tick(SceneStack stack, InputState input, Action<InputState>? act = null)
    {
        input.BeginTick();
        act?.Invoke(input);
        stack.Update(input);
    }

    private static void Save(string name, Surface s, Palette p) =>
        PngWriter.WriteIndexed(Path.Combine(UiData.ScreenshotDir(), name + ".png"), s.Image, p.Colors);

    [UiDataFact]
    public void EveryReportRendersAllPages()
    {
        var ctx = Sample();
        foreach (var kind in Enum.GetValues<ReportKind>())
        {
            var scene = ReportScenes.Open(kind, ctx);
            var s = new Surface();
            if (scene is ReportScene r)
            {
                for (int p = 0; p < r.PageCount; p++)
                {
                    r.RenderPage(s, p);
                    Save($"report-{kind.ToString().ToLowerInvariant()}-{p}", s, r.Palette!);
                }
                var full = new Surface();
                r.Render(full);
                Save($"report-{kind.ToString().ToLowerInvariant()}-window", full, r.Palette!);
            }
            else
            {
                scene.Render(s);
                Save($"report-{kind.ToString().ToLowerInvariant()}", s, scene.Palette ?? UiData.Assets.Palettes.Viceroy);
            }
        }
    }

    [UiDataFact]
    public void ReportPageIsBlittedToTheWindowInterior()
    {
        // FUN_00014284: buffer (Content.X, Content.Y) lands at the window's (BorderLeft, BorderTop).
        var r = (ReportScene)ReportScenes.Open(ReportKind.Colony, Sample());
        var page = new Surface();
        r.RenderPage(page, 0);
        var full = new Surface();
        r.Render(full);
        var inner = r.Inner;
        Assert.Equal((4, 0x10), (inner.X, inner.Y));
        for (int y = 0; y < 0x60; y++)
            for (int x = 0; x < 0x100; x++)
                Assert.Equal(page.Image.Pixels[(ReportScene.Content.Y + y) * page.Width + ReportScene.Content.X + x],
                    full.Image.Pixels[(inner.Y + y) * full.Width + inner.X + x]);
    }

    [UiDataFact]
    public void KeyAdvancesPagesThenCloses()
    {
        var ctx = Sample();
        var stack = new SceneStack();
        var input = new InputState();
        var scene = (ReportScene)ReportScenes.Open(ReportKind.Economic, ctx);
        stack.Show(scene);
        Assert.True(scene.PageCount >= 2);
        for (int p = 1; p < scene.PageCount; p++)
        {
            Tick(stack, input, i => i.PushKey(GameKeys.Enter));
            Assert.Equal(p, scene.Page);
        }
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.True(scene.IsFinished);
        Assert.Equal(0, stack.Count);
    }

    [UiDataFact]
    public void LaborDetailReturnsToSummary()
    {
        var scene = new LaborReportScene(Sample());
        var stack = new SceneStack();
        var input = new InputState();
        stack.Show(scene);
        scene.ShowDetail((int)Job.Colonist);
        Assert.Equal((int)Job.Colonist, scene.DetailJob);
        var s = new Surface();
        scene.Render(s);
        Save("report-labor-detail", s, scene.Palette!);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(-1, scene.DetailJob);
        Assert.False(scene.IsFinished);
    }

    [Fact]
    public void CitizenIconsStaggerRows()
    {
        var (pos, end) = ScoreScene.IconLayout(36);
        Assert.Equal((0x18, 0x20), pos[0]);
        Assert.Equal((0x120, 0x20), pos[33]);
        Assert.Equal((0x14, 0x28), pos[34]); // 0x128 wrapped: ((0x128 >> 1) & 4) + 0x10
        Assert.Equal((0x1c, 0x28), pos[35]);
        Assert.Equal(0x28, end);
    }

    [UiDataFact]
    public void ScoreShowsBreakdown()
    {
        var ctx = Sample(g => g.Header.GameFlags |= GameFlagBits.Won | GameFlagBits.InterventionArrived);
        var scene = new ScoreScene(ctx);
        var b = scene.Breakdown;
        Assert.Equal(25, b.Fathers);
        Assert.Equal(2, b.Gold);
        Assert.Equal(42, b.Rebels);
        Assert.Equal(3, b.Liberty);
        Assert.Equal(1780 - 1650, b.EarlyIndependence / 2);
        Assert.Contains("Peter Stuyvesant", scene.HeaderLine());
        Assert.Contains("1650", scene.HeaderLine());
        var s = new Surface();
        scene.RenderPage(s, 0);
        Save("report-score-won", s, scene.Palette!);

        var done = Sample(g => g.Header.GameFlags |= GameFlagBits.Scored);
        var scored = new ScoreScene(done);
        scored.RenderPage(s, 0);
        Save("report-score-complete", s, scored.Palette!);
    }

    [UiDataFact]
    public void ExploitsUsesRatingAndSurname()
    {
        var ctx = Sample();
        var scene = new ExploitsScene(ctx, new RatingResult(300, 64, 12));
        var lines = scene.Lines();
        Assert.Equal(3, lines.Count);
        Assert.Contains("64%", lines[0]);
        var (cat, name) = scene.TitleLine(12);
        Assert.Equal("A College", cat);
        Assert.Equal("Stuyvesant A & M", name);
        Assert.Equal(0x25, ExploitsScene.Music(12));
        Assert.Equal(0x24, ExploitsScene.Music(23));
        Assert.Equal(0x21, ExploitsScene.Music(6));
        var s = new Surface();
        scene.RenderPage(s, 0);
        Save("report-exploits-12", s, scene.Palette!);
        new ExploitsScene(ctx, new RatingResult(900, 99, 23)).RenderPage(s, 0);
        Save("report-exploits-23", s, scene.Palette!);
    }

    [UiDataFact]
    public void FinalScoreRunsScoreRatingAndHallOfFame()
    {
        var ctx = Sample(g => g.Header.GameFlags |= GameFlagBits.Won);
        var stack = new SceneStack();
        var input = new InputState();
        bool finished = false;
        ReportScenes.ShowFinalScore(stack, ctx, () => finished = true);
        Assert.IsType<ScoreScene>(stack.Top);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.IsType<ExploitsScene>(stack.Top);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        var hof = Assert.IsType<HallOfFameScene>(stack.Top);
        Assert.Contains(hof.Table.Entries, e => e.Name == "Peter Stuyvesant");
        var s = new Surface();
        hof.Render(s);
        Save("report-halloffame-entry", s, UiData.Assets.Palettes.Viceroy);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.True(finished);
    }

    [UiDataFact]
    public void CongressIsFollowedByTheGallery()
    {
        var ctx = Sample();
        var stack = new SceneStack();
        var input = new InputState();
        bool done = false;
        ReportScenes.Show(stack, ReportKind.Congress, ctx, () => done = true);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        var gallery = Assert.IsType<FatherGalleryScene>(stack.Top);
        Assert.Equal(5, gallery.Portraits(true).Count());
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.True(done);
    }

    [UiDataFact]
    public void GalleryRevealsTheNewFather()
    {
        var ctx = Sample();
        var scene = new FatherGalleryScene(ctx, (int)FoundingFather.BenjaminFranklin);
        var stack = new SceneStack();
        var input = new InputState();
        stack.Show(scene);
        Assert.False(scene.Revealed);
        Assert.DoesNotContain((int)FoundingFather.BenjaminFranklin, scene.Portraits(scene.Revealed));
        var s = new Surface();
        scene.Render(s);
        Save("report-gallery-before", s, scene.Palette!);
        while (!scene.Revealed) Tick(stack, input);
        Assert.Contains((int)FoundingFather.BenjaminFranklin, scene.Portraits(scene.Revealed));
        scene.Render(s);
        Save("report-gallery-after", s, scene.Palette!);
    }

    [UiDataFact]
    public void VictoryShowsWinningThenFinalScore()
    {
        var ctx = Sample(g => g.Header.GameFlags |= GameFlagBits.Declared | GameFlagBits.Won);
        var stack = new SceneStack();
        var input = new InputState();
        ReportScenes.Show(stack, ReportKind.Victory, ctx);
        Assert.IsType<PopupScene>(stack.Top);
        var s = new Surface();
        stack.Render(s);
        Save("report-victory", s, UiData.Assets.Palettes.Viceroy);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.IsType<ScoreScene>(stack.Top);
    }

    [UiDataFact]
    public void ForeignAffairsUnavailableAfterDeclaration()
    {
        var ctx = Sample(g => g.Header.GameFlags |= GameFlagBits.Declared);
        var stack = new SceneStack();
        var input = new InputState();
        var scene = ReportScenes.Show(stack, ReportKind.Foreign, ctx);
        Assert.IsType<PopupScene>(stack.Top);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.True(scene.IsFinished);
    }
}
