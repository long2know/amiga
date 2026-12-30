using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Screens.Map;
using Colonization.Game.World;

namespace Colonization.Game.Tests;

public class MapViewTests
{
    internal sealed record Game(MapScene Scene, SceneStack Stack, BasicMapViewActions Actions, GameState State,
        int Colonist, int Soldier, int Ship, int CoastX, int CoastY);

    /// <summary>America map, England on the east coast: colonist and soldier on land, a caravel offshore, a colony and
    /// two native villages inland.</summary>
    internal static Game Create()
    {
        var assets = UiData.Assets;
        var g = new GameState();
        g.Header.HumanNation = 0;
        AmericaMap.Setup(assets, new GameRandom(9), g);
        g.Players[0].CountryName = "New England";
        var rules = GameRules.Load(assets);
        var act = new BasicMapViewActions(g, rules, new GameRandom(3), ColonyNames.Load(assets));
        var map = act.Map;

        int cx = -1, cy = -1;
        for (int y = map.Height / 3; y < map.Height - 4 && cx < 0; y++)
            for (int x = map.Width - 3; x > 8; x--)
                if (!map.IsWater(x, y))
                {
                    bool inland = Enumerable.Range(1, 5).All(d => !map.IsWater(x - d, y) && !map.IsWater(x - d, y + 1) &&
                                                                  !map.IsWater(x - d, y - 1));
                    if (inland && map.IsWater(x + 1, y)) (cx, cy) = (x, y);
                    break;
                }
        Assert.True(cx > 0, "no east-coast site found");

        // The founder joins the colony and leaves the unit list, so the colony comes before the other units.
        int colonyUnit = act.Units.Shared.Create(rules, UnitType.Colonist, 0, cx - 1, cy + 1);
        act.Sight.Reveal(colonyUnit, 4);
        new Logic.Colonies.ColonyFounding(act.Colonies).Found(0, cx - 1, cy + 1, colonyUnit, "Jamestown");
        int colonist = act.Units.Shared.Create(rules, UnitType.Colonist, 0, cx, cy);
        int soldier = act.Units.Shared.Create(rules, UnitType.Soldier, 0, cx - 1, cy - 1);
        int ship = act.Units.Shared.Create(rules, UnitType.Caravel, 0, cx + 1, cy);
        g.Settlements.Add(new Settlement { X = (byte)(cx - 4), Y = (byte)cy, Owner = Nation.Iroquois, Population = 3 });
        g.Settlements.Add(new Settlement { X = (byte)(cx - 4), Y = (byte)(cy + 3), Owner = Nation.Iroquois, Population = 2, Flags = 4 });
        foreach (int u in (int[])[colonist, soldier, ship]) act.Sight.Reveal(u, 4);
        g.Header.CurrentPlayer = 0;
        g.Header.ViewNation = 0;
        g.Header.ActiveUnit = -1;

        var scene = new MapScene(g, assets, act);
        var stack = new SceneStack();
        stack.Push(scene);
        return new Game(scene, stack, act, g, colonist, soldier, ship, cx, cy);
    }

    private static void Tick(Game game, InputState input)
    {
        game.Stack.Update(input);
        input.BeginTick();
    }

    private static void Save(Game game, string name)
    {
        var s = new Surface();
        game.Stack.Render(s);
        PngWriter.WriteIndexed(Path.Combine(UiData.ScreenshotDir(), name + ".png"), s.Image,
            UiData.Assets.Palettes.Viceroy.Colors);
    }

    private static void Click(Game game, InputState input, int x, int y, PointerKind kind = PointerKind.Mouse)
    {
        input.SetPointer(x, y, MouseButtons.Left, true, kind);
        Tick(game, input);
        input.SetPointer(x, y, MouseButtons.Left, false, kind);
        Tick(game, input);
    }

    private static (int X, int Y) Centre(MapView view, int tx, int ty)
    {
        var (px, py) = view.TilePixel(tx, ty);
        int ts = view.Viewport.TileSize;
        return (px + ts / 2, py + ts / 2);
    }

    [UiDataFact]
    public void First_unit_is_activated_and_screenshots_render()
    {
        var game = Create();
        var input = new InputState();
        Tick(game, input);
        Assert.True(game.Scene.ActiveUnit >= 0);
        Assert.False(game.Scene.WaitingForEndOfTurn);
        Save(game, "map_zoom0");

        game.Scene.Select(game.Ship);
        Save(game, "map_ship_active");

        game.Scene.SetZoom(1);
        Save(game, "map_zoom1");
        game.Scene.SetZoom(2);
        Save(game, "map_zoom2");
        game.Scene.SetZoom(3);
        Save(game, "map_zoom3");
        game.Scene.SetZoom(0);
        game.Scene.SetViewMode(true);
        Save(game, "map_viewmode");
    }

    [UiDataFact]
    public void Keypad_moves_the_active_unit()
    {
        var game = Create();
        var input = new InputState();
        Tick(game, input);
        game.Scene.Select(game.Colonist);
        var u = game.State.Units[game.Colonist];
        int x = u.X;
        input.PushKey('4');
        Tick(game, input);
        Assert.Equal(x - 1, game.State.Units[game.Colonist].X);
    }

    [UiDataFact]
    public void Clicking_an_own_unit_selects_it_and_an_adjacent_tile_moves()
    {
        var game = Create();
        var input = new InputState();
        Tick(game, input);
        // The ship is not next to the soldier, so the click selects rather than moves (adjacent clicks move).
        game.Scene.Select(game.Ship);
        Tick(game, input);
        var soldier = game.State.Units[game.Soldier];
        var (sx, sy) = Centre(game.Scene.View, soldier.X, soldier.Y);
        Click(game, input, sx, sy);
        Assert.Equal(game.Soldier, game.Scene.ActiveUnit);

        int oldX = soldier.X;
        var (tx, ty) = Centre(game.Scene.View, soldier.X - 1, soldier.Y);
        Click(game, input, tx, ty, PointerKind.Touch);
        Assert.Equal(oldX - 1, game.State.Units[game.Soldier].X);
    }

    [UiDataFact]
    public void Orders_menu_fortify_ends_the_unit_and_end_of_turn_advances_the_calendar()
    {
        var game = Create();
        var input = new InputState();
        Tick(game, input);
        for (int guard = 0; guard < 10 && game.Scene.ActiveUnit >= 0; guard++)
        {
            int unit = game.Scene.ActiveUnit;
            game.Scene.Dispatch((int)MapCommand.Fortify);
            Assert.NotEqual(UnitOrders.None, game.State.Units[unit].Orders);
            Tick(game, input);
        }
        Assert.True(game.Scene.WaitingForEndOfTurn);
        Save(game, "map_end_of_turn");

        var season = game.State.Header.Season;
        int year = game.State.Header.Year;
        input.PushKey(GameKeys.Enter);
        Tick(game, input);
        Assert.True(game.State.Header.Season != season || game.State.Header.Year != year);
        Assert.Equal(UnitOrders.Fortified, game.State.Units[game.Soldier].Orders);
    }

    [UiDataFact]
    public void Pinch_zooms_and_drag_pans()
    {
        var game = Create();
        var input = new InputState();
        Tick(game, input);
        input.AddZoom(-1);
        Tick(game, input);
        Assert.Equal(1, game.Scene.Renderer.Zoom);
        Assert.Equal(1, game.State.PlayerViews[0].Mode);
        input.AddZoom(1);
        Tick(game, input);
        Assert.Equal(0, game.Scene.Renderer.Zoom);

        game.Scene.SetViewMode(true);
        int cx = game.Scene.Renderer.CentreX;
        input.SetPointer(120, 100, MouseButtons.Left, true, PointerKind.Touch);
        Tick(game, input);
        for (int i = 1; i <= 4; i++)
        {
            input.MoveMouse(120 + i * 10, 100, PointerKind.Touch);
            Tick(game, input);
        }
        input.SetPointer(160, 100, MouseButtons.Left, false, PointerKind.Touch);
        Tick(game, input);
        Assert.True(game.Scene.Renderer.CentreX < cx);
    }

    [UiDataFact]
    public void Long_press_opens_orders_popup_and_context_actions_are_published()
    {
        var game = Create();
        var input = new InputState();
        Tick(game, input);
        game.Scene.Select(game.Colonist);
        Assert.Contains(game.Stack.ContextActions, a => a.Key == MapScene.OrdersKey);
        Assert.Contains(game.Stack.ContextActions, a => a.Key == '8');

        var u = game.State.Units[game.Colonist];
        var (px, py) = Centre(game.Scene.View, u.X, u.Y);
        input.SetPointer(px, py, MouseButtons.Right, true, PointerKind.Touch);
        Tick(game, input);
        var popup = Assert.IsType<OrdersPopupScene>(game.Stack.Top);
        Assert.Contains(popup.Items, i => i.Id == (int)MapCommand.Sentry && i.Enabled);
        Save(game, "map_orders_popup");

        int row = popup.Items.ToList().FindIndex(i => i.Id == (int)MapCommand.Sentry);
        var r = popup.RowBounds(row);
        input.SetPointer(px, py, MouseButtons.Right, false, PointerKind.Touch);
        Click(game, input, r.X + 4, r.Y + 2, PointerKind.Touch);
        Assert.Equal(UnitOrders.Sentry, game.State.Units[game.Colonist].Orders);
        Assert.Same(game.Scene, game.Stack.Top);
    }

    [UiDataFact]
    public void Build_colony_asks_for_a_name_and_founds_it()
    {
        var game = Create();
        var input = new InputState();
        Tick(game, input);
        game.Scene.Select(game.Colonist);
        int colonies = game.State.Colonies.Count;
        input.PushKey('B');
        Tick(game, input);
        Assert.NotSame(game.Scene, game.Stack.Top);
        Save(game, "map_colony_name");
        input.PushKey(GameKeys.Enter);
        Tick(game, input);
        Assert.Equal(colonies + 1, game.State.Colonies.Count);
    }

    [UiDataFact]
    public void NationColoursFollowTheLiveTable()
    {
        var assets = UiData.Assets;
        var rules = GameRules.Load(assets);
        var h = new GameHeader();
        Assert.Equal([12, 9, 14, 13], Enumerable.Range(0, 4).Select(n => rules.NationColour(n, h)));
        // Remap.dat sends pen 12 (England) to screen colour 22 of Viceroy.pal (#AA7744), as in the original.
        var theme = Colonization.Game.Ui.Framework.UiTheme.Load(assets);
        Assert.Equal(22, theme.Color(rules.NationColour(0, h)));
        Assert.Equal(new Rgb(0xAA, 0x77, 0x44), assets.Palettes.Viceroy[theme.Color(12)]);

        // FUN_0003a532: after the declaration the withdrawn nation 0x7a4ae is drawn in pen 15.
        h.Words4AE[0] = 2;
        Assert.Equal(14, rules.NationColour(2, h));
        h.GameFlags |= 1;
        Assert.Equal(15, rules.NationColour(2, h));
        Assert.Equal(12, rules.NationColour(0, h));
        Assert.Equal(rules.Tribes[3].ColorIndex, rules.NationColour(7, h));
    }

    [UiDataFact]
    public void MakingLandfallPutsTheSoldierAshore()
    {
        var game = Create();
        var act = game.Actions;
        var st = game.State;
        int soldier = game.Soldier;
        st.Units[soldier].X = (byte)game.CoastX;
        st.Units[soldier].Y = (byte)game.CoastY;
        Assert.Equal(MoveResult.Moved, act.MoveUnit(soldier, 1, 0));
        Assert.Equal((game.CoastX + 1, game.CoastY), (st.Units[soldier].X, st.Units[soldier].Y));
        st.Units[soldier].Byte05 = 0;
        st.Units[game.Ship].Byte05 = 0;
        MapMessage? asked = null;
        act.Message += m => asked ??= m;
        act.MoveUnit(game.Ship, -1, -1);
        Assert.StartsWith("LANDFALL", asked?.Section);
        asked!.Answered!(2);
        Assert.Equal((game.CoastX, game.CoastY - 1), (st.Units[soldier].X, st.Units[soldier].Y));
        Assert.Equal((game.CoastX + 1, game.CoastY), (st.Units[game.Ship].X, st.Units[game.Ship].Y));
    }

    [UiDataFact]
    public void Clicking_a_stack_lists_its_units_and_activates_the_pick()
    {
        // FUN_0001f12a: a lone unit that can move is selected at once; a stack gets a popup of its units.
        var game = Create();
        var input = new InputState();
        Tick(game, input);
        var rules = GameRules.Load(UiData.Assets);
        var labels = GameLabels.Load(UiData.Assets);
        game.Scene.ClickTile(game.CoastX, game.CoastY);
        Assert.Same(game.Scene, game.Stack.Top);
        Assert.Equal(game.Colonist, game.Scene.ActiveUnit);

        int pioneer = game.Actions.Units.Shared.Create(rules, UnitType.Pioneer, 0, game.CoastX, game.CoastY);
        game.State.Units[pioneer].Orders = UnitOrders.Fortify;
        game.Scene.ClickTile(game.CoastX, game.CoastY);
        var popup = Assert.IsType<Colonization.Game.Ui.Framework.PopupScene>(game.Stack.Top);
        var pp = popup.Popup;
        var p = game.State.Units[pioneer];
        // Icon lines, no choices; nothing selected until '2' (next, from the first) or '8' (previous, wrapping).
        Assert.Empty(pp.Choices);
        Assert.Equal(2, pp.IconLines.Count);
        Assert.Null(pp.IconSelected);
        var line = pp.IconLines.Single(l => l.Text == UnitStackPopup.Line(rules, labels, p, "ENG"));
        Assert.Equal(pioneer, line.Icon);
        // FUN_0001b19a: framed width 33 + widest text; height 12 + 16 per line (pad 2, gap 0, 16-pixel icons).
        Assert.Equal(33 + pp.IconLines.Max(l => pp.Measure(l.Text!)), pp.Width);
        Assert.Equal(12 + 16 * 2, pp.Height);
        Assert.Equal(0x10, pp.IconWidth);
        Assert.Equal(2, pp.IconLines[0].Top);
        Assert.Equal(0x12, pp.IconLines[1].Top);
        input.PushKey('8');
        Tick(game, input);
        Assert.Same(pp.IconLines[^1], pp.IconSelected);
        input.PushKey('2');
        Tick(game, input);
        Assert.Same(pp.IconLines[0], pp.IconSelected);
        pp.IconSelected = line;
        // The fortified pioneer is woken by the first Enter and the popup stays; the second picks it.
        input.PushKey(GameKeys.Enter);
        Tick(game, input);
        Assert.Same(popup, game.Stack.Top);
        Assert.Equal(UnitOrders.None, p.Orders);
        input.PushKey(GameKeys.Enter);
        Tick(game, input);
        Assert.Same(game.Scene, game.Stack.Top);
        Assert.Equal(pioneer, game.Scene.ActiveUnit);
    }

    [UiDataFact]
    public void Stack_popup_draws_each_unit_icon_and_boxes_the_selected_one()
    {
        var game = Create();
        var input = new InputState();
        Tick(game, input);
        var rules = GameRules.Load(UiData.Assets);
        int pioneer = game.Actions.Units.Shared.Create(rules, UnitType.Pioneer, 0, game.CoastX, game.CoastY);
        game.Scene.ClickTile(game.CoastX, game.CoastY);
        var pp = Assert.IsType<Colonization.Game.Ui.Framework.PopupScene>(game.Stack.Top).Popup;
        var before = new Surface();
        game.Stack.Render(before);
        foreach (var l in pp.IconLines)
        {
            var (x, y) = pp.IconOrigin(l);
            var icon = new Surface();
            icon.Clear(0);
            game.Scene.View.DrawUnit(icon, game.Scene.Model, l.Icon, x, y, 100);
            for (int dy = 0; dy < 16; dy++)
                for (int dx = 0; dx < 16; dx++)
                    if (icon.Image[x + dx, y + dy] != 0)
                        Assert.Equal(icon.Image[x + dx, y + dy], before.Image[x + dx, y + dy]);
        }
        // Clicking a line selects it (pen-15 box round its icon) and, the pioneer being ready, picks it.
        var target = pp.IconLines.Single(l => l.Icon == pioneer);
        var (ix, iy) = pp.IconOrigin(target);
        input.PushKey('2');
        Tick(game, input);
        if (pp.IconSelected != target) { input.PushKey('2'); Tick(game, input); }
        Save(game, "map-stack-popup");
        var boxed = new Surface();
        game.Stack.Render(boxed);
        byte pen = pp.Theme.Color(15);
        Assert.Equal(pen, boxed.Image[ix - 1, iy - 1]);
        Assert.Equal(pen, boxed.Image[ix + 16, iy + 16]);
        Click(game, input, ix + 4, iy + 8);
        Assert.Same(game.Scene, game.Stack.Top);
        Assert.Equal(pioneer, game.Scene.ActiveUnit);
    }

    [UiDataFact]
    public void Show_hidden_terrain_steps_through_the_filters_then_waits_and_H_replays_them()
    {
        // FUN_0001f60c: bare terrain under filters 0..3, one redraw per step, then a wait; 'H' replays 2..0.
        var game = Create();
        var input = new InputState();
        Tick(game, input);
        var m = game.Scene.Model;
        var normal = new Surface();
        game.Stack.Render(normal);
        game.Scene.Dispatch((int)MapCommand.ShowHiddenTerrain);
        Assert.True(m.HiddenTerrain);
        var filters = new List<int>();
        var shots = new List<Surface>();
        for (int i = 0; i < 4 * MapScene.HiddenTerrainStepTicks; i++)
        {
            if (filters.Count == 0 || filters[^1] != m.TerrainFilter)
            {
                filters.Add(m.TerrainFilter);
                var s = new Surface();
                game.Stack.Render(s);
                shots.Add(s);
                Save(game, $"map-hidden-terrain-{m.TerrainFilter}");
            }
            if (m.TerrainFilter < 3) input.PushKey('x');  // flushed while redrawing
            Tick(game, input);
        }
        Assert.Equal([0, 1, 2, 3], filters);
        Assert.Equal(0, input.PendingKeys);
        Assert.Equal(0, game.Scene.Map.DisplayMode);
        // Filter 0 drops the units and colonies; filter 3 also removes the forests.
        Assert.NotEqual(normal.Image.Pixels, shots[0].Image.Pixels);
        Assert.NotEqual(shots[0].Image.Pixels, shots[3].Image.Pixels);
        // Waiting: the picture stays up until input.
        for (int i = 0; i < 100; i++) Tick(game, input);
        Assert.True(m.HiddenTerrain);
        Assert.Equal(3, m.TerrainFilter);
        input.PushKey('h');
        Tick(game, input);
        filters.Clear();
        while (m.HiddenTerrain)
        {
            if (filters.Count == 0 || filters[^1] != m.TerrainFilter) filters.Add(m.TerrainFilter);
            Tick(game, input);
        }
        Assert.Equal([3, 2, 1, 0], filters);
        var after = new Surface();
        game.Stack.Render(after);
        Assert.Equal(normal.Image.Pixels, after.Image.Pixels);

        // Any other key (or a button / pointer move) ends the wait at once.
        game.Scene.Dispatch((int)MapCommand.ShowHiddenTerrain);
        for (int i = 0; i < 4 * MapScene.HiddenTerrainStepTicks; i++) Tick(game, input);
        input.PushKey(GameKeys.Space);
        Tick(game, input);
        Assert.False(m.HiddenTerrain);
        game.Scene.Dispatch((int)MapCommand.ShowHiddenTerrain);
        for (int i = 0; i < 4 * MapScene.HiddenTerrainStepTicks; i++) Tick(game, input);
        input.SetPointer(input.MouseX + 5, input.MouseY, MouseButtons.None, false, PointerKind.Mouse);
        Tick(game, input);
        Assert.False(m.HiddenTerrain);
    }

    [UiDataFact]
    public void Stack_lines_name_the_unit_its_nation_and_expertise()
    {
        var rules = GameRules.Load(UiData.Assets);
        var labels = GameLabels.Load(UiData.Assets);
        var u = new Unit { Type = UnitType.Soldier, Owner = Nation.France, Specialty = Job.Soldier };
        Assert.Equal($"{rules.Units[(int)UnitType.Soldier].Name} {rules.Nations[1].Abbreviation} ({labels.Misc[4]})",
            UnitStackPopup.Line(rules, labels, u, "ENG"));
        u.Specialty = Job.Farmer;
        Assert.Equal($"{rules.Nations[1].Nationality} {rules.Units[(int)UnitType.Soldier].Name} ({rules.Jobs[0].Name})",
            UnitStackPopup.Line(rules, labels, u, "FRE"));
        u.Specialty = Job.NotApplicable;
        Assert.EndsWith($"({labels.Misc[3]})", UnitStackPopup.Line(rules, labels, u, "ENG"));
        Assert.Equal($"{rules.Units[(int)UnitType.Caravel].Name} {rules.Nations[1].Abbreviation}",
            UnitStackPopup.Line(rules, labels, new Unit { Type = UnitType.Caravel, Owner = Nation.France }, "ENG"));
    }
}
