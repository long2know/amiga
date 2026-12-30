using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.State;
using Colonization.Game.World;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.ColonyView;
using Colonization.Game.Ui.Screens.Map;

namespace Colonization.Game.Tests;

/// <summary>Widescreen layout: the map screen widens, every other screen stays 320×200, centred over a backdrop.</summary>
public class WideScreenTests
{
    private const int Wide = 432, Margin = (Wide - Surface.ScreenWidth) / 2;

    private static Surface Render(SceneStack stack)
    {
        var s = new Surface(stack.ScreenWidth, Surface.ScreenHeight);
        stack.Render(s);
        return s;
    }

    private static void Save(Surface s, string name) =>
        PngWriter.WriteIndexed(Path.Combine(UiData.ScreenshotDir(), name + ".png"), s.Image, UiData.Assets.Palettes.Viceroy.Colors);

    private static bool SameColumns(Surface a, int ax, Surface b, int bx, int w, int y0 = 0)
    {
        for (int y = y0; y < Surface.ScreenHeight; y++)
            for (int x = 0; x < w; x++)
                if (a.Image.Pixels[y * a.Width + ax + x] != b.Image.Pixels[y * b.Width + bx + x]) return false;
        return true;
    }

    private static void Tick(SceneStack stack, InputState input, Action<InputState> act)
    {
        input.BeginTick();
        input.ScreenWidth = stack.ScreenWidth;
        act(input);
        stack.Update(input);
    }

    [UiDataFact]
    public void Map_window_widens_and_the_panel_and_minimap_stay_anchored_right()
    {
        var game = MapViewTests.Create();
        var classic = Render(game.Stack);
        int classicTiles = game.Scene.View.Viewport.Width;

        game.Stack.ScreenWidth = Wide;
        var wide = Render(game.Stack);
        Assert.Null(game.Stack.BackdropView);
        Save(wide, "wide_map");
        var view = game.Scene.View;
        Assert.Equal(new Rect(0, 8, 240 + Wide - 320, 192), view.MapWindow);
        Assert.Equal(22, game.Scene.Renderer.WindowTilesX);
        Assert.True(view.Viewport.Width > classicTiles);
        // The information panel is the classic pixels, moved right (the minimap above it frames the wider view).
        Assert.True(SameColumns(classic, 240, wide, 240 + Wide - 320, 80, MapView.PanelY));
        Assert.True(view.InPanel(view.PanelLeft + 2, 60));
        Assert.False(view.InPanel(300, 60));

        // Tiles beyond the classic window hit-test and are clickable.
        var vp = view.Viewport;
        var tile = (vp.Right, vp.Top + vp.Height / 2);
        var (px, py) = view.TilePixel(tile.Item1, tile.Item2);
        Assert.True(px >= 240);
        Assert.Equal(tile, view.TileAt(px + 4, py + 4));
        Assert.NotNull(view.MinimapTileAt(view.MinimapX + 4, Minimap.ScreenY + 4));
        Assert.Null(view.MinimapTileAt(240 + 4, Minimap.ScreenY + 4));
    }

    [UiDataFact]
    public void Popups_over_the_map_are_centred_and_take_offset_input()
    {
        var game = MapViewTests.Create();
        game.Stack.ScreenWidth = Wide;
        PopupResult? result = null;
        var popup = UiData.Dialogs.Show(game.Stack, "DOS", r => result = r)!;
        Assert.True(game.Stack.IsCentred(popup));
        Assert.False(game.Stack.IsCentred(game.Scene));
        var s = Render(game.Stack);
        Save(s, "wide_map_popup");

        var p = popup.Popup;
        var input = new InputState();
        // Tapping where the choice is on the 320 screen (now the map beside the popup) does nothing.
        Tick(game.Stack, input, i => i.SetPointer(p.ChoiceX + 10 - Margin, p.ChoiceY + 2, MouseButtons.Left, true, PointerKind.Touch));
        Tick(game.Stack, input, i => i.SetPointer(p.ChoiceX + 10 - Margin, p.ChoiceY + 2, MouseButtons.Left, false, PointerKind.Touch));
        Assert.Null(result);
        int x = Margin + p.ChoiceX + 10, y = p.ChoiceY + 2;
        Tick(game.Stack, input, i => i.SetPointer(x, y, MouseButtons.Left, true, PointerKind.Touch));
        Tick(game.Stack, input, i => i.SetPointer(x, y, MouseButtons.Left, false, PointerKind.Touch));
        Assert.Equal(1, result!.Choice);
    }

    [UiDataFact]
    public void Colony_screen_is_centred_over_a_backdrop_and_input_is_offset()
    {
        var (_, classicStack, _) = ColonyScreenTests.Open(ColonyScreenTests.MakeColony());
        var classic = Render(classicStack);
        Assert.Null(classicStack.BackdropView);

        var a = ColonyScreenTests.MakeColony();
        var (scene, stack, input) = ColonyScreenTests.Open(a);
        stack.ScreenWidth = Wide;
        var wide = Render(stack);
        Save(wide, "wide_colony");
        // Hosts paint their smooth GPU backdrop beside this view.
        Assert.Equal(new Rect(Margin, 0, Surface.ScreenWidth, Surface.ScreenHeight), stack.BackdropView);
        Assert.True(SameColumns(classic, 0, wide, Margin, Surface.ScreenWidth));
        // The sides show a backdrop, not black bars.
        Assert.True(Enumerable.Range(0, Margin * Surface.ScreenHeight)
            .Select(i => wide.Image.Pixels[i / Margin * Wide + i % Margin]).Distinct().Count() > 3);

        // A tap at screen x lands at x − margin in the colony screen; taps on the sides do nothing.
        int cw = Array.IndexOf(a.Colony.Occupations, (byte)Job.Carpenter, 0, a.Colony.Population);
        var r = scene.Renderer.ColonistRectInBuilding(Array.IndexOf(a.Lots, (int)Building.CarpentersShop), cw)!.Value;
        Tick(stack, input, i => i.SetPointer(2, r.Y + r.H / 2, MouseButtons.Left, true, PointerKind.Touch));
        Tick(stack, input, i => i.SetPointer(2, r.Y + r.H / 2, MouseButtons.Left, false, PointerKind.Touch));
        Assert.Null(scene.View.PickedRect);
        Tick(stack, input, i => i.SetPointer(Margin + r.X + r.W / 2, r.Y + r.H / 2, MouseButtons.Left, true, PointerKind.Touch));
        Tick(stack, input, i => i.SetPointer(Margin + r.X + r.W / 2, r.Y + r.H / 2, MouseButtons.Left, false, PointerKind.Touch));
        Assert.NotNull(scene.View.PickedRect);
    }

    [Fact]
    public void Width_follows_the_window_aspect_within_range()
    {
        Assert.Equal(400, WideScreen.WidthFor(1920, 960));
        Assert.Equal(394, WideScreen.WidthFor(2560, 1300));
        Assert.Equal(420, WideScreen.WidthFor(1366, 650));
        Assert.Equal(WideScreen.MaxWidth, WideScreen.WidthFor(2400, 600));
        Assert.Equal(Surface.ScreenWidth, WideScreen.WidthFor(1280, 800));
        Assert.Equal(Surface.ScreenWidth, WideScreen.WidthFor(400, 800));
        Assert.Equal(new Rect(40, 0, 320, 200), WideScreen.CentredView(400));
    }
}
