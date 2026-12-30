using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Screens.Pedia;

namespace Colonization.Game.Tests;

public class PediaTests
{
    private static readonly Lazy<PediaContent> LazyContent = new(() => PediaContent.Load(UiData.Assets));
    private static PediaContent Content => LazyContent.Value;

    [Theory]
    [InlineData("abc", "ABC", 0)]
    [InlineData("Ore", "ore", 0)]
    [InlineData("A", "B", -1)]
    [InlineData("Zz", "Z", 1)]
    [InlineData("[", "a", 1)] // only 'a'..'z' fold, so 'a' compares as 'A' (0x41) < '[' (0x5B)
    public void CompareFoldsOnlyLowerCaseLetters(string a, string b, int sign) =>
        Assert.Equal(sign, Math.Sign(PediaList.Compare(a, b)));

    [UiDataFact]
    public void CategoriesHoldTheirValidEntries()
    {
        Assert.Equal(16, new PediaList(Content, PediaCategory.Cargo).Count);
        Assert.Equal(23, new PediaList(Content, PediaCategory.Unit).Count);
        Assert.Equal(21, new PediaList(Content, PediaCategory.Terrain).Count);
        Assert.Equal(27, new PediaList(Content, PediaCategory.Skill).Count);
        Assert.Equal(38, new PediaList(Content, PediaCategory.Building).Count);
        Assert.Equal(25, new PediaList(Content, PediaCategory.FoundingFather).Count);
        // FUN_000404b6 caps the combined list at 144: the later fathers and every concept are dropped.
        var all = new PediaList(Content, PediaCategory.All);
        Assert.Equal(PediaList.MaxItems, all.Count);
        Assert.DoesNotContain(all.Items, t => t.Category == PediaCategory.Concept);
    }

    [UiDataFact]
    public void ListIsSortedByName()
    {
        var list = new PediaList(Content, PediaCategory.All);
        for (int i = 1; i < list.Count; i++)
            Assert.True(PediaList.Compare(Content.SortName(list.Items[i - 1]), Content.SortName(list.Items[i])) <= 0);
    }

    [UiDataFact]
    public void HitTestAndPaging()
    {
        var list = new PediaList(Content, PediaCategory.All);
        Assert.Equal(0, list.HitTest(5, 5));
        Assert.Equal(1, list.HitTest(104, 15));
        Assert.Equal(16 + 2, list.HitTest(105, 25));
        // Entries win over the header strip; only its uncovered edges are left for "(More)"/exit.
        Assert.Equal(32, list.HitTest(300, 14));
        Assert.Equal(PediaList.HitMore, list.HitTest(100, 2));
        Assert.Equal(PediaList.HitExit, list.HitTest(310, 10));
        Assert.Equal(-1, list.HitTest(310, 190));
        Assert.Equal(48, list.NextPage());
        Assert.Equal(96, list.NextPage());
        Assert.Equal(0, list.NextPage());
        // 0x42b30: entry 60 lies past the three visible columns, so the view scrolls by one column.
        Assert.True(list.Reveal(60));
        Assert.Equal(1, list.Page);
    }

    private static void Tap(PediaScene scene, InputState input, int x, int y)
    {
        input.BeginTick();
        input.SetPointer(x, y, MouseButtons.Left, true);
        scene.Update(input, TimeSpan.Zero);
        input.BeginTick();
        input.SetPointer(x, y, MouseButtons.Left, false);
        scene.Update(input, TimeSpan.Zero);
    }

    [UiDataFact]
    public void TappingOpensAnEntryAndTheIndexComesBack()
    {
        var scene = new PediaScene(Content, PediaCategory.Unit);
        var input = new InputState();
        Tap(scene, input, 120, 30);
        var expected = scene.List.Items[18];
        Assert.Equal(expected, scene.CurrentTopic);
        Tap(scene, input, 200, 100);
        Assert.Null(scene.CurrentTopic);
        Assert.Equal(0, scene.Selected);
        Assert.False(scene.IsFinished);
        Tap(scene, input, 300, 2);
        Assert.True(scene.IsFinished);
    }

    [UiDataFact]
    public void ChoicesListVisibleEntriesAndOpenThem()
    {
        var scene = new PediaScene(Content, PediaCategory.Unit);
        var input = new InputState();
        var list = scene.Choices!;
        Assert.Equal(Enumerable.Range(0, list.Items.Count).Select(scene.List.Label), list.Items.Select(c => c.Label));
        input.PushKey(GameKeys.Choice(3));
        scene.Update(input, TimeSpan.Zero);
        Assert.Equal(scene.List.Items[3], scene.CurrentTopic);
        Assert.Null(scene.Choices);
    }

    [UiDataFact]
    public void KeysOpenAndClose()
    {
        var scene = new PediaScene(Content, PediaCategory.Building);
        var input = new InputState();
        input.PushKey(GameKeys.Down);
        input.PushKey(GameKeys.Enter);
        scene.Update(input, TimeSpan.Zero);
        Assert.Equal(scene.List.Items[1], scene.CurrentTopic);
        input.PushKey(GameKeys.Escape);
        scene.Update(input, TimeSpan.Zero);
        Assert.Null(scene.CurrentTopic);
        input.PushKey(GameKeys.Escape);
        scene.Update(input, TimeSpan.Zero);
        Assert.True(scene.IsFinished);
    }

    [UiDataFact]
    public void ForTopicShowsOnePageAndFinishes()
    {
        var scene = PediaScene.ForTopic(Content, PediaTopic.Unit(11));
        var s = new Surface();
        scene.Render(s);
        Assert.Equal("UNIT11", scene.LastPage!.Section);
        Assert.NotNull(scene.LastPage.Text);
        Tap(scene, new InputState(), 100, 100);
        Assert.True(scene.IsFinished);
        Assert.Throws<ArgumentOutOfRangeException>(() => PediaScene.ForTopic(Content, PediaTopic.Terrain(20)));
    }

    [UiDataFact]
    public void PageTextPositions()
    {
        var pages = new PediaPages(Content);
        var s = new Surface();
        int small = Content.Theme.SmallFont.Height;
        int y2 = small + 7;
        // FUN_000424b8: the father's text starts right under the header.
        Assert.Equal(y2 + small + 14, pages.Draw(s, PediaTopic.Father(0)).TextY);
        // FUN_00040cd0: artillery is one row of figures, stats 24 below, text 12 below that.
        Assert.Equal(y2 + small + 14 + 24 + 12, pages.Draw(s, PediaTopic.Unit(11)).TextY);
        // The colonist page wraps its 25 figures onto a second row.
        Assert.Equal(y2 + small + 14 + 20 + 24 + 12, pages.Draw(s, PediaTopic.Unit(0)).TextY);
        // FUN_00040a74: ore has two rows (ore and tools).
        Assert.Equal(y2 + small + 14 + 40 + 10, pages.Draw(s, PediaTopic.Cargo(4)).TextY);
    }

    [UiDataFact]
    public void Screenshots()
    {
        string dir = UiData.ScreenshotDir();
        var palette = UiData.Assets.Palettes.Viceroy;
        void Save(string name, Surface s) => PngWriter.WriteIndexed(Path.Combine(dir, name + ".png"), s.Image, palette.Colors);

        var scene = new PediaScene(Content);
        var list = new Surface();
        scene.Render(list);
        Save("pedia-list-all", list);
        scene.DrawList(list, PediaList.HitMore);
        scene.List.NextPage();
        scene.DrawList(list, 50);
        Save("pedia-list-more", list);

        var pages = new PediaPages(Content);
        foreach (var t in new[]
        {
            PediaTopic.Unit(0), PediaTopic.Unit(1), PediaTopic.Unit(11), PediaTopic.Unit(15),
            PediaTopic.Cargo(4), PediaTopic.Cargo(0), PediaTopic.Cargo(6),
            PediaTopic.Terrain(1), PediaTopic.Terrain(10), PediaTopic.Terrain(27), PediaTopic.Terrain(25),
            PediaTopic.Skill(0), PediaTopic.Skill(9), PediaTopic.Skill(17),
            PediaTopic.Building(0), PediaTopic.Building(24), PediaTopic.Building(16),
            PediaTopic.Father(3),
        })
        {
            var s = new Surface();
            pages.Draw(s, t);
            Save($"pedia-{t.Category.ToString().ToLowerInvariant()}{t.Id}", s);
        }
    }
}
