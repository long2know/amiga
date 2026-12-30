using Colonization.Game.Engine;
using Colonization.Game.Engine.Presentation;

namespace Colonization.Game.Tests.Engine.Presentation;

public class ActionBarLayoutTests
{
    [Fact]
    public void NoButtonsKeepsFullViewport()
    {
        var l = ActionBarLayout.Compute(1920, 1080, 0);
        Assert.True(l.Bar.IsEmpty);
        Assert.Equal(Viewport.Compute(1920, 1080), l.Viewport);
    }

    [Fact]
    public void LandscapeShrinksGameAboveTheBar()
    {
        var l = ActionBarLayout.Compute(1366, 768, 5);
        Assert.Equal(new PixelRect(0, 699, 1366, 69), l.Bar);
        Assert.Equal(new PixelRect(203, 49, 960, 600), l.Viewport.Dest);
        Assert.True(l.Viewport.Dest.Bottom <= l.Bar.Y);
        Assert.Equal(5, l.Buttons.Count);
        Assert.All(l.Buttons, b => Assert.True(b.X >= 0 && b.Right <= 1366 && b.Y > l.Bar.Y && b.Bottom < l.Bar.Bottom));
    }

    [Fact]
    public void PortraitUsesLetterboxSpace()
    {
        var l = ActionBarLayout.Compute(800, 1280, 3);
        Assert.Equal(Viewport.Compute(800, 1280).Dest, l.Viewport.Dest);
        Assert.Equal(1280, l.Bar.Bottom);
    }

    [Fact]
    public void ButtonsAreCentredCappedAndHitTested()
    {
        var bar = new PixelRect(0, 900, 1600, 100);
        var buttons = ActionBarLayout.LayoutButtons(bar, 2);
        Assert.All(buttons, b => Assert.Equal(400, b.Width));
        Assert.Equal(1600 - buttons[1].Right, buttons[0].X);
        var l = new ActionBarLayout(Viewport.Compute(1600, 900), bar, buttons);
        Assert.Equal(1, l.HitTest(buttons[1].X + 1, 950));
        Assert.Equal(-1, l.HitTest(5, 950));
        Assert.True(l.OnBar(5, 950));
    }

    private static ChoiceList List(int count, int selected = -1, bool pager = false, string? title = "Title") =>
        new(title, [.. Enumerable.Range(0, count).Select(i => new Choice($"Item {i}"))], selected,
            pager ? new ContextAction("Less", GameKeys.PageUp) : null, pager ? new ContextAction("More", GameKeys.PageDown) : null);

    private static void AssertPanelClear(ActionBarLayout l, int width, int height)
    {
        var p = l.Choices!.Panel;
        Assert.True(p.X >= 0 && p.Y >= 0 && p.Right <= width && p.Bottom <= height);
        Assert.False(Overlaps(p, l.Viewport.Dest));
        if (!l.Bar.IsEmpty) Assert.False(Overlaps(p, l.Bar));
        Assert.All(l.Choices.Targets, t => Assert.True(t.Rect.Height >= ActionBarLayout.MinHeight && Inside(t.Rect, p)));
        for (int i = 0; i < l.Choices.Targets.Count; i++)
            for (int j = i + 1; j < l.Choices.Targets.Count; j++)
                Assert.False(Overlaps(l.Choices.Targets[i].Rect, l.Choices.Targets[j].Rect));
    }

    private static bool Overlaps(PixelRect a, PixelRect b) => a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;
    private static bool Inside(PixelRect a, PixelRect b) => a.X >= b.X && a.Y >= b.Y && a.Right <= b.Right && a.Bottom <= b.Bottom;

    [Theory]
    [InlineData(1366, 768)]
    [InlineData(1920, 1080)]
    [InlineData(800, 1280)]
    [InlineData(1024, 768)]
    [InlineData(640, 400)]
    public void ChoicePanelNeverCoversTheGameOrTheBar(int w, int h)
    {
        foreach (int count in new[] { 3, 12, 40 })
        {
            var l = ActionBarLayout.Compute(w, h, 3, null, List(count, pager: count == 40));
            AssertPanelClear(l, w, h);
            Assert.Equal(Math.Min(count, l.Choices!.Visible), l.Choices.Targets.Count(t => t.Kind == ChoiceTargetKind.Item));
        }
    }

    [Fact]
    public void ChoicePanelUsesTheLetterboxWithoutMovingTheGame()
    {
        var plain = ActionBarLayout.Compute(2560, 1080, 3);
        var l = ActionBarLayout.Compute(2560, 1080, 3, null, List(5));
        Assert.Equal(plain.Viewport, l.Viewport);
        Assert.True(l.Choices!.Panel.X >= l.Viewport.Dest.Right);
        Assert.False(l.Choices.Title.IsEmpty);
        // Portrait: below the game.
        var portrait = ActionBarLayout.Compute(800, 1280, 3, null, List(5));
        Assert.Equal(ActionBarLayout.Compute(800, 1280, 3).Viewport, portrait.Viewport);
        Assert.True(portrait.Choices!.Panel.Y >= portrait.Viewport.Dest.Bottom);
        // A narrow letterbox: the game moves left, keeping its size.
        var wide = ActionBarLayout.Compute(1920, 1080, 3, null, List(5));
        Assert.Equal(ActionBarLayout.Compute(1920, 1080, 3).Viewport.Dest.Width, wide.Viewport.Dest.Width);
        // No room at all: the game narrows to make room.
        var narrow = ActionBarLayout.Compute(1024, 768, 3, null, List(5));
        Assert.True(narrow.Viewport.Dest.Width < ActionBarLayout.Compute(1024, 768, 3).Viewport.Dest.Width);
    }

    [Fact]
    public void LongListsScrollToTheSelectionAndHitTestAfterTheButtons()
    {
        var list = List(60, selected: 50, pager: true);
        var l = ActionBarLayout.Compute(1366, 768, 2, null, list);
        var c = l.Choices!;
        Assert.True(c.Visible < 60);
        Assert.InRange(50, c.First, c.First + c.Visible - 1);
        Assert.Equal([ChoiceTargetKind.ScrollUp, ChoiceTargetKind.ScrollDown, ChoiceTargetKind.Less, ChoiceTargetKind.More],
            c.Targets.Where(t => t.Kind != ChoiceTargetKind.Item).Select(t => t.Kind));
        var item = c.Targets.First(t => t.Kind == ChoiceTargetKind.Item);
        Assert.Equal(2, l.HitTest(item.Rect.X + 1, item.Rect.Y + 1));
        Assert.True(l.OnBar(c.Panel.X + 1, c.Panel.Bottom - 1));
        // Scrolling pages through and stops at both ends.
        Assert.Equal(60 - c.Visible, c.Scrolled(1, 60));
        var top = ActionBarLayout.Compute(1366, 768, 2, null, list, scroll: 0).Choices!;
        Assert.Equal(0, top.First);
        Assert.Equal(0, top.Scrolled(-1, 60));
        Assert.Equal(top.Visible - 1, top.Scrolled(1, 60));
    }
}
