using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Combat;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.World;

namespace Colonization.Game.Ui.Screens.Map;

/// <summary>
/// The main game screen: the map loop FUN_0002090e (hunk 15) with its mouse handlers (FUN_000202d0 move mode,
/// FUN_0002045c view mode, FUN_000208c8 drag/go-to), mode switch FUN_00020576, menu dispatch FUN_0001fd9e, the
/// active-unit blink and next-unit selection (FUN_00024f7e / FUN_00025034), and the "End of Turn" wait
/// (DAT_0007a4a2). Game rules are reached through <see cref="IMapViewActions"/>.
/// </summary>
public sealed class MapScene : Scene, IDisposable, IWideScene
{
    /// <summary>FUN_0001e0ae: the active unit blinks every 0x14 ticks.</summary>
    public const int BlinkTicks = 0x14;
    /// <summary>
    /// Ticks between the redraws of "Show Hidden Terrain" (FUN_0001f60c). The original redraws the map window
    /// back to back with no delay, so each filter stays up for one full-window terrain redraw (FUN_0003d6fa +
    /// FUN_00022f4e + FUN_00022f90, about a fifth of a second on a 68000); the port paces them by this.
    /// </summary>
    public const int HiddenTerrainStepTicks = 10;
    /// <summary>Text field length of the name popups (24-byte name buffers).</summary>
    public const int NameLength = 23;
    /// <summary>Sound events (SoundCatalog effect events): fortify/sentry and colony founded.</summary>
    public const int SfxFortify = 0x58, SfxColony = 0x54;
    /// <summary>Key injected by the "Orders" context action: opens the orders popup for the active unit.</summary>
    public const int OrdersKey = 0x201;

    private readonly GameAssets? _assets;
    private readonly GameRules _rules;
    private readonly GameLabels _labels;
    private readonly UiTheme _theme;
    private readonly Dialogs _dialogs;
    private readonly Palette? _palette;
    private readonly Queue<MapMessage> _pending = new();
    private int _ticks;
    // FUN_0001f60c: +1 redrawing filters 0..3, -1 redrawing 2..0 after 'H', 0 waiting (FUN_00026e26).
    private int _terrainDir, _terrainTick, _terrainMouseX, _terrainMouseY;
    private bool _needNext = true;
    private (int X, int Y)? _pressTile;
    private bool _dragged;
    private bool _pressOnUnit;
    private int _panX, _panY;
    private (int X, int Y)? _dragTarget;
    private CombatPresentation? _anim;
    private int _animTick;
    private Action? _animDone;

    /// <summary>Creates the screen with the default logic (<see cref="BasicMapViewActions"/>) when
    /// <paramref name="actions"/> is null. <paramref name="player"/> defaults to the human nation.</summary>
    public MapScene(GameState state, GameAssets assets, IMapViewActions? actions = null, int? player = null)
        : this(state, GameRules.Load(assets), GameLabels.Load(assets), UiTheme.Load(assets), Dialogs.Load(assets),
            assets, actions, player)
    {
    }

    public MapScene(GameState state, GameRules rules, GameLabels labels, UiTheme theme, Dialogs dialogs,
        GameAssets assets, IMapViewActions? actions = null, int? player = null)
    {
        _assets = assets;
        _rules = rules;
        _labels = labels;
        _theme = theme;
        _dialogs = dialogs;
        _palette = assets.Palettes.Viceroy;
        State = state;
        Actions = actions ?? new BasicMapViewActions(state, rules, new GameRandom(), ColonyNames.Load(assets));
        Map = Actions is BasicMapViewActions b ? b.Map : WorldMap.FromGame(state);
        View = new MapView(assets, rules, labels, theme) { Map = Map };
        Menu = MenuBar.Load(assets, theme);
        Menu.Selected += item => Dispatch(item.Id);
        Actions.Message += OnMessage;
        if (Actions is BasicMapViewActions basic) basic.ColonyOpened += c => Show(Actions.OpenColony(c));

        int p = player ?? state.Header.HumanNation;
        Model = new MapViewModel
        {
            State = state,
            Map = Map,
            Player = p,
            Reveal = state.Header.Word47E != 0,
            ViewMode = state.Header.Word46C != 0,
            ActiveUnit = state.Header.ActiveUnit,
        };
        if (Session is { } session)
        {
            Model.ViewMode = session.ViewMode;
            Model.ActiveUnit = session.ActiveUnit;
            Model.WaitingForEndOfTurn = session.EndOfTurn;
        }
        RestoreView();
    }

    public GameState State { get; }

    /// <summary>The running game behind <see cref="Actions"/>, when it drives the unit selection.</summary>
    public IMapViewSession? Session => Actions as IMapViewSession;
    public WorldMap Map { get; }
    public IMapViewActions Actions { get; }
    public MapView View { get; }
    public MenuBar Menu { get; }
    public MapViewModel Model { get; }
    public int Player => Model.Player;
    public int ActiveUnit => Model.ActiveUnit;
    public bool WaitingForEndOfTurn => Model.WaitingForEndOfTurn;
    public MapRenderer Renderer => View.Renderer;

    public override bool IsOpaque => true;
    public override Palette? Palette => _palette;

    public override void Attach(SceneStack stack)
    {
        base.Attach(stack);
        while (_pending.Count > 0) OnMessage(_pending.Dequeue());
    }

    // ---- view state ------------------------------------------------------------------------------------------

    /// <summary>FUN_0002386a: restores centre and zoom from the player's saved view (or centres on a unit).</summary>
    private void RestoreView()
    {
        int p = Player;
        var v = p is >= 0 and < GameState.PlayerCount ? State.PlayerViews[p] : null;
        if (v != null && v.X > 0 && v.Y > 0)
        {
            Renderer.CentreX = v.X;
            Renderer.CentreY = v.Y;
            Renderer.Zoom = Math.Clamp((int)v.Mode, 0, 3);
        }
        else
        {
            var u = State.Units.FirstOrDefault(u => (int)u.Owner == p && Map.InBounds(u.X, u.Y));
            Renderer.CentreX = u?.X ?? Map.Width / 2;
            Renderer.CentreY = u?.Y ?? Map.Height / 2;
        }
        Model.CursorX = Renderer.CentreX;
        Model.CursorY = Renderer.CentreY;
        Renderer.ComputeViewport(Map);
    }

    /// <summary>FUN_00023844: stores centre and zoom in the player's view record and the view globals in the header.</summary>
    private void SaveView()
    {
        if (Session == null)
        {
            var h = State.Header;
            h.Word46C = (short)(Model.ViewMode ? 1 : 0);
            h.ActiveUnit = (short)Model.ActiveUnit;
        }
        if (Player is >= 0 and < GameState.PlayerCount)
        {
            var v = State.PlayerViews[Player];
            v.X = (short)Renderer.CentreX;
            v.Y = (short)Renderer.CentreY;
            v.Mode = (short)Renderer.Zoom;
        }
    }

    public void CentreOn(int x, int y)
    {
        Renderer.CentreX = Math.Clamp(x, 1, Map.Width - 2);
        Renderer.CentreY = Math.Clamp(y, 1, Map.Height - 2);
        SaveView();
    }

    public void SetZoom(int zoom)
    {
        Renderer.Zoom = Math.Clamp(zoom, 0, 3);
        SaveView();
    }

    /// <summary>FUN_000361ea: scrolls the map so that the tile is visible (a colony notice shows its colony).</summary>
    public void ShowTile(int x, int y)
    {
        if (Map.InBounds(x, y)) EnsureVisible(x, y);
    }

    /// <summary>FUN_00024f7e: re-centres when the tile is not inside the window less a one-tile border.</summary>
    private void EnsureVisible(int x, int y)
    {
        var vp = Renderer.ComputeViewport(Map);
        if (x <= vp.Left || x >= vp.Left + vp.Width - 1 || y <= vp.Top || y >= vp.Top + vp.Height - 1)
            CentreOn(x, y);
    }

    /// <summary>FUN_00020576: Move Pieces / View Pieces.</summary>
    public void SetViewMode(bool view)
    {
        if (view && !Model.ViewMode && Model.ActiveUnit >= 0 && Model.ActiveUnit < State.Units.Count)
        {
            Model.CursorX = State.Units[Model.ActiveUnit].X;
            Model.CursorY = State.Units[Model.ActiveUnit].Y;
        }
        if (Session is { } session)
        {
            session.SetViewMode(view);
            SyncSession();
            SaveView();
            return;
        }
        Model.ViewMode = view;
        if (!view) _needNext = true;
        SaveView();
    }

    /// <summary>Mirrors the logic's active unit, view mode and end-of-turn state (session mode).</summary>
    private void SyncSession()
    {
        if (Session is not { } s) return;
        Model.ViewMode = s.ViewMode;
        Model.WaitingForEndOfTurn = s.EndOfTurn;
        int a = s.ActiveUnit;
        if (a == Model.ActiveUnit) return;
        Model.ActiveUnit = a;
        Model.ActiveVisible = true;
        _ticks = 0;
        if (a >= 0 && a < State.Units.Count && Map.InBounds(State.Units[a].X, State.Units[a].Y))
        {
            Model.CursorX = State.Units[a].X;
            Model.CursorY = State.Units[a].Y;
            EnsureVisible(Model.CursorX, Model.CursorY);
        }
    }

    // ---- unit selection --------------------------------------------------------------------------------------

    private bool CanStillMove(int unit)
    {
        if (unit < 0 || unit >= State.Units.Count) return false;
        var u = State.Units[unit];
        return (int)u.Owner == Player && Map.InBounds(u.X, u.Y) && u.Orders == UnitOrders.None &&
               MapView.MovesLeft(State, _rules, unit) > 0;
    }

    /// <summary>FUN_00025034: if the active unit is done, the next one (or the End of Turn wait).</summary>
    private void SelectNextIfNeeded()
    {
        _needNext = false;
        if (Session != null)
        {
            SyncSession();
            return;
        }
        if (Model.ViewMode || CanStillMove(Model.ActiveUnit)) return;
        int next = Actions.NextUnit(Player, Model.ActiveUnit);
        if (!IsTop) _needNext = true;
        Activate(next);
    }

    private void Activate(int unit)
    {
        Model.ActiveUnit = unit;
        Model.WaitingForEndOfTurn = unit < 0;
        Model.ActiveVisible = true;
        _ticks = 0;
        if (unit >= 0)
        {
            var u = State.Units[unit];
            Model.CursorX = u.X;
            Model.CursorY = u.Y;
            EnsureVisible(u.X, u.Y);
        }
        SaveView();
    }

    /// <summary>Makes <paramref name="unit"/> the active unit (clicked or picked from a stack).</summary>
    public void Select(int unit)
    {
        if (unit < 0 || unit >= State.Units.Count) return;
        if (Session is { } session)
        {
            session.SelectUnit(unit);
            SyncSession();
            return;
        }
        if (State.Units[unit].Orders != UnitOrders.None) Actions.Execute(MapCommand.Activate, unit);
        Model.ViewMode = false;
        Activate(unit);
    }

    /// <summary>End of turn (Enter / click on "End of Turn"): the logic's turn processing, then the next turn.</summary>
    public void EndTurn()
    {
        Actions.EndTurn(Player);
        if (Session != null)
        {
            SyncSession();
            return;
        }
        Model.WaitingForEndOfTurn = false;
        Model.ActiveUnit = -1;
        _needNext = true;
        SaveView();
    }

    private bool IsTop => Stack == null || ReferenceEquals(Stack.Top, this);

    // ---- update ----------------------------------------------------------------------------------------------

    /// <summary>Widescreen: lays the map screen out for the stack's screen width (a wider map window).</summary>
    private void SyncScreenWidth()
    {
        int w = Stack?.ScreenWidth ?? Surface.ScreenWidth;
        if (View.ScreenWidth == w) return;
        View.ScreenWidth = w;
        Menu.ScreenWidth = w;
    }

    public override void Update(InputState input, TimeSpan dt)
    {
        SyncScreenWidth();
        if (_anim != null)
        {
            if (++_animTick >= AnimationTicks(_anim)) EndAnimation();
            return;
        }
        if (Model.HiddenTerrain)
        {
            UpdateHiddenTerrain(input);
            return;
        }
        if (++_ticks % BlinkTicks == 0)
        {
            Model.ActiveVisible = !Model.ActiveVisible;
            Model.EndOfTurnVisible = !Model.EndOfTurnVisible;
        }
        if (_needNext || Session != null) SelectNextIfNeeded();
        ApplyMenuStates();

        if (Menu.Update(input)) return;

        if (input.Zoom != 0) SetZoom(Renderer.Zoom - Math.Sign(input.Zoom));
        HandlePointer(input);
        while (IsTop && !IsFinished && input.TryReadKey(out int key)) HandleKey(key);
        if (_needNext && IsTop) SelectNextIfNeeded();
    }

    /// <summary>
    /// FUN_0001f60c "Show Hidden Terrain": with the pointer off (FUN_000172dc) the map window is redrawn as bare
    /// terrain (FUN_0003d6fa, no villages, colonies or units) under display filters 0, 1, 2 and 3 (0x77068: 1+
    /// drops resources, rumours and roads, 2 shows forests as their base terrain colours, 3 removes forests). The
    /// filter goes back to 0 with the last picture left up, the pointer returns (FUN_0001732a) and FUN_00026e26
    /// waits for a key, a button change or a pointer move. 'H' replays filters 2, 1, 0; then FUN_00023704
    /// redraws the full map. Nothing else runs meanwhile: keys typed during the redraws are flushed (FUN_0002fb2c).
    /// </summary>
    private void StartHiddenTerrain()
    {
        Model.HiddenTerrain = true;
        Model.TerrainFilter = 0;
        _terrainDir = 1;
        _terrainTick = 0;
    }

    private void UpdateHiddenTerrain(InputState input)
    {
        if (_terrainDir != 0)
        {
            input.ClearKeys();
            if (++_terrainTick < HiddenTerrainStepTicks) return;
            _terrainTick = 0;
            int next = Model.TerrainFilter + _terrainDir;
            if (next < 0)
            {
                EndHiddenTerrain();
                return;
            }
            Model.TerrainFilter = next;
            if (next == 3)
            {
                _terrainDir = 0;
                (_terrainMouseX, _terrainMouseY) = (input.MouseX, input.MouseY);
            }
            return;
        }
        bool moved = input.Pointer == PointerKind.Mouse && (input.MouseX != _terrainMouseX || input.MouseY != _terrainMouseY);
        if (input.TryReadKey(out int key))
        {
            // 0x1f652: lower case is folded to upper before the 'H' test.
            if (key is 'h' or 'H')
            {
                _terrainDir = -1;
                _terrainTick = 0;
            }
            else EndHiddenTerrain();
        }
        else if (input.Pressed != MouseButtons.None || input.Released != MouseButtons.None || moved)
            EndHiddenTerrain();
    }

    /// <summary>0x1f696: FUN_00023704 redraws the whole map (units, colonies, villages) again.</summary>
    private void EndHiddenTerrain()
    {
        Model.HiddenTerrain = false;
        Model.TerrainFilter = 0;
        _terrainDir = 0;
    }

    /// <summary>FUN_00019d3e/FUN_0001df04/FUN_0001dcbe, then the logic's own availability.</summary>
    private void ApplyMenuStates()
    {
        int unit = Model.ActiveUnit;
        bool hasUnit = !Model.ViewMode && unit >= 0 && unit < State.Units.Count;
        if (!hasUnit) MenuContexts.ViewMode(Menu);
        else MenuContexts.UnitOrders(Menu, Facts(unit));
        foreach (var m in Menu.Menus)
            foreach (var item in m.Items)
            {
                if (item.IsSeparator || item.Hidden || !item.Enabled) continue;
                switch (Actions.GetCommandState((MapCommand)item.Id, hasUnit ? unit : -1))
                {
                    case CommandState.Disabled: Menu.SetDisabled(item.Id); break;
                    case CommandState.Hidden: Menu.SetHidden(item.Id); break;
                }
            }
    }

    private UnitMenuFacts Facts(int unit)
    {
        var u = State.Units[unit];
        int type = (int)u.Type;
        bool colony = State.Colonies.Any(c => c.X == u.X && c.Y == u.Y);
        return new UnitMenuFacts(
            Terrain: Map.InBounds(u.X, u.Y) ? Map.Raw(u.X, u.Y) & 0x1F : 0,
            UnitType: type,
            CanBuildColony: ColonyTables.JobOfUnitType(type) >= 0,
            CanImproveTerrain: u.Type == UnitType.Pioneer,
            ColonyAtTile: colony,
            BuildColonyBlocked: (int)u.Specialty == 0x1b,
            HasCargoHold: _rules.Units[type].Holds > 0,
            CanLoadUnload: colony,
            CarriesCargo: u.HoldCount > 0);
    }

    // ---- pointer ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Left press/release on the map (FUN_000202d0 / FUN_0002045c): a click acts on the tile; a drag that starts on
    /// the active unit gives go-to orders to the tile where it is released (FUN_000208c8 → FUN_00020582); any other
    /// drag pans the view (DEVIATION: touch). Clicks on the minimap centre the view; on the panel toggle the mode
    /// (or end the turn on "End of Turn"). A touch long-press (right button from a touch pointer) opens the orders
    /// popup.
    /// </summary>
    private void HandlePointer(InputState input)
    {
        int mx = input.MouseX, my = input.MouseY;
        if (input.WasPressed(MouseButtons.Right) && input.Pointer != PointerKind.Mouse)
        {
            if (View.TileAt(mx, my) is { } t) SelectAt(t.X, t.Y, openColony: false);
            OpenOrdersPopup(mx, my);
            return;
        }
        if (input.WasPressed(MouseButtons.Left))
        {
            _pressTile = View.TileAt(mx, my);
            _pressOnUnit = _pressTile is { } p && !Model.ViewMode && Model.ActiveUnit >= 0 &&
                           Model.ActiveUnit < State.Units.Count &&
                           State.Units[Model.ActiveUnit].X == p.X && State.Units[Model.ActiveUnit].Y == p.Y;
            _panX = _panY = 0;
            _dragTarget = null;
            _dragged = false;
            if (_pressTile == null)
            {
                if (View.MinimapTileAt(mx, my) is { } mt) CentreOn(mt.X, mt.Y);
                else if (View.EndOfTurnBounds.W > 0 && View.EndOfTurnBounds.Contains(mx, my)) EndTurn();
                else if (View.InPanel(mx, my)) SetViewMode(!Model.ViewMode);
            }
            return;
        }
        if (_pressTile == null) return;
        if (input.IsHeld(MouseButtons.Left))
        {
            if (!input.IsDragging) return;
            _dragged = true;
            if (_pressOnUnit) _dragTarget = View.TileAt(mx, my);
            else PanBy(input.DeltaX, input.DeltaY);
            return;
        }
        if (input.WasReleased(MouseButtons.Left) || !input.IsHeld(MouseButtons.Left))
        {
            var start = _pressTile.Value;
            _pressTile = null;
            // InputState clears IsDragging on the release itself, so the drag is remembered here.
            if (_dragged || input.IsDragging || _dragTarget != null)
            {
                if (_pressOnUnit && View.TileAt(mx, my) is { } target && target != start)
                {
                    Actions.GoTo(Model.ActiveUnit, target.X, target.Y);
                    _needNext = true;
                }
                _dragTarget = null;
                return;
            }
            ClickTile(start.X, start.Y);
        }
    }

    private void PanBy(int dx, int dy)
    {
        int ts = Math.Max(View.Viewport.TileSize, 1);
        _panX -= dx;
        _panY -= dy;
        int tx = _panX / ts, ty = _panY / ts;
        if (tx == 0 && ty == 0) return;
        _panX -= tx * ts;
        _panY -= ty * ts;
        var vp = Renderer.ComputeViewport(Map);
        int cx = Math.Clamp(Renderer.CentreX + tx, vp.Width / 2, Map.Width - vp.Width / 2);
        int cy = Math.Clamp(Renderer.CentreY + ty, vp.Height / 2, Map.Height - vp.Height / 2);
        CentreOn(cx, cy);
    }

    /// <summary>A click/tap on a map tile.</summary>
    public void ClickTile(int x, int y)
    {
        if (Model.ViewMode)
        {
            // FUN_0002045c: the cursor moves to the tile; own colonies open, own units become active.
            Model.CursorX = x;
            Model.CursorY = y;
            SelectAt(x, y, openColony: true);
            return;
        }
        int a = Model.ActiveUnit;
        if (a >= 0 && a < State.Units.Count)
        {
            var u = State.Units[a];
            int dx = x - u.X, dy = y - u.Y;
            if (Math.Abs(dx) <= 1 && Math.Abs(dy) <= 1 && (dx != 0 || dy != 0))
            {
                Move(dx, dy);
                return;
            }
        }
        if (!SelectAt(x, y, openColony: true)) CentreOn(x, y);
    }

    /// <summary>
    /// Own colony → colony screen; a stack of own units → FUN_0001f12a's stack popup (<see cref="UnitStackPopup"/>).
    /// The touch long-press (<paramref name="openColony"/> false) picks the top unit directly (DEVIATION: touch).
    /// True when something happened.
    /// </summary>
    private bool SelectAt(int x, int y, bool openColony)
    {
        if (openColony)
        {
            int c = State.Colonies.FindIndex(c => c.X == x && c.Y == y);
            if (c >= 0 && (int)State.Colonies[c].Owner == Player)
            {
                Show(Actions.OpenColony(c));
                return true;
            }
            if (Stack != null)
                return new UnitStackPopup(State, Map, _rules, _labels, _dialogs).Show(Stack, x, y, Player, Select,
                    (s, u, ux, uy) => View.DrawUnit(s, Model, u, ux, uy, 100));
        }
        int best = -1;
        for (int i = 0; i < State.Units.Count; i++)
        {
            var u = State.Units[i];
            if (u.X != x || u.Y != y || (int)u.Owner != Player) continue;
            if (best < 0 || (!CanStillMove(best) && (CanStillMove(i) || u.Link18 < 0))) best = i;
        }
        if (best < 0) return false;
        if (openColony && Model.ViewMode == false && best == Model.ActiveUnit) return true;
        Select(best);
        return true;
    }

    private void OpenOrdersPopup(int x, int y)
    {
        if (Stack == null) return;
        ApplyMenuStates();
        var orders = Menu.Menus.FirstOrDefault(m => m.Items.Any(i => i.Id == (int)MapCommand.Activate));
        if (orders == null) return;
        var popup = new OrdersPopupScene(_theme, orders.Visible, x, y, View.ScreenWidth);
        popup.Picked += item => Dispatch(item.Id);
        Stack.Push(popup);
    }

    // ---- keys ------------------------------------------------------------------------------------------------

    /// <summary>The map loop's own keys (after FUN_00019da4 menu shortcuts): keypad moves, Enter, Esc.</summary>
    private void HandleKey(int key)
    {
        if (key == OrdersKey)
        {
            int a = Model.ActiveUnit;
            var (px, py) = a >= 0 && a < State.Units.Count ? View.TilePixel(State.Units[a].X, State.Units[a].Y) : (View.MapWindow.W / 2, 100);
            OpenOrdersPopup(px, py);
            return;
        }
        if (GameKeys.Direction(key) is { } d)
        {
            if (Model.ViewMode || Model.ActiveUnit < 0)
            {
                Model.CursorX = Math.Clamp(Model.CursorX + d.Dx, 1, Map.Width - 2);
                Model.CursorY = Math.Clamp(Model.CursorY + d.Dy, 1, Map.Height - 2);
                EnsureVisible(Model.CursorX, Model.CursorY);
            }
            else Move(d.Dx, d.Dy);
            return;
        }
        switch (key)
        {
            case GameKeys.Enter:
                if (Model.WaitingForEndOfTurn) EndTurn();
                else
                {
                    int x = Model.CursorX, y = Model.CursorY;
                    if (!Model.ViewMode && Model.ActiveUnit >= 0)
                        (x, y) = (State.Units[Model.ActiveUnit].X, State.Units[Model.ActiveUnit].Y);
                    int c = State.Colonies.FindIndex(c => c.X == x && c.Y == y && (int)c.Owner == Player);
                    if (c >= 0) Show(Actions.OpenColony(c));
                }
                break;
            case GameKeys.Escape:
                Popup("DOSYES", r => { if (r.Choice == 1 && Stack != null) Stack.QuitRequested = true; });
                break;
            case GameKeys.Space:
                // "No Orders (~s~p~a~c~e~)" has no single command letter; the map loop takes the space bar.
                if (!Model.ViewMode && Model.ActiveUnit >= 0) Dispatch((int)MapCommand.NoOrders);
                break;
        }
    }

    /// <summary>FUN_00036be0 for the active unit.</summary>
    public MoveResult Move(int dx, int dy)
    {
        int a = Model.ActiveUnit;
        if (a < 0 || a >= State.Units.Count) return MoveResult.Refused;
        var r = Actions.MoveUnit(a, dx, dy);
        if (r != MoveResult.Refused && a < State.Units.Count && State.Units[a] is { } u && Map.InBounds(u.X, u.Y))
        {
            Model.CursorX = u.X;
            Model.CursorY = u.Y;
            EnsureVisible(u.X, u.Y);
        }
        Model.ActiveVisible = true;
        _ticks = 0;
        _needNext = true;
        return r;
    }

    // ---- menu dispatch ---------------------------------------------------------------------------------------

    /// <summary>FUN_0001fd9e: a menu item (or its shortcut) was picked.</summary>
    public void Dispatch(int id)
    {
        var cmd = (MapCommand)id;
        int unit = Model.ViewMode ? -1 : Model.ActiveUnit;
        switch (cmd)
        {
            case MapCommand.MovePieces: SetViewMode(false); return;
            case MapCommand.ViewPieces: SetViewMode(true); return;
            case MapCommand.ZoomIn: SetZoom(Renderer.Zoom - 1); return;
            case MapCommand.ZoomOut: SetZoom(Renderer.Zoom + 1); return;
            case MapCommand.Zoom0 or MapCommand.Zoom1 or MapCommand.Zoom2 or MapCommand.Zoom3:
                SetZoom(id - (int)MapCommand.Zoom0);
                return;
            case MapCommand.ShowHiddenTerrain: StartHiddenTerrain(); return;
            case MapCommand.CenterView:
                if (unit >= 0 && unit < State.Units.Count) CentreOn(State.Units[unit].X, State.Units[unit].Y);
                else CentreOn(Model.CursorX, Model.CursorY);
                return;
            case MapCommand.FindColony: FindColony(); return;
            case MapCommand.ExitToDos:
                Popup("DOSYES", r => { if (r.Choice == 1 && Stack != null) Stack.QuitRequested = true; });
                return;
            case MapCommand.Retire:
                Popup("RETIRE", r =>
                {
                    if (r.Choice != 1) return;
                    var s = Actions.Execute(MapCommand.Retire, unit);
                    if (s != null) Show(s);
                    else if (Session == null && Stack != null) Stack.QuitRequested = true;
                }, 2);
                return;
            case MapCommand.Wait:
                // FUN_0001e45a: the unit keeps its moves; the next unit after it becomes active.
                if (Session != null) break;
                if (unit >= 0)
                {
                    int next = Actions.NextUnit(Player, unit);
                    if (next >= 0 && next != unit) Activate(next);
                }
                return;
            case MapCommand.GoToPlace or MapCommand.GoToPort:
                if (unit >= 0 && unit < State.Units.Count && Stack != null)
                    new PortList(State, Map, _rules, _labels, _dialogs).Show(Stack, unit, Player, pick =>
                    {
                        _needNext = true;
                        if (pick == PortList.Europe) Actions.GoToEurope(unit);
                        else if (pick >= 0) Actions.GoTo(unit, State.Colonies[pick].X, State.Colonies[pick].Y);
                    });
                return;
        }
        if (cmd is MapCommand.Fortify or MapCommand.FortifyAlt or MapCommand.Sentry) Sound(SfxFortify);
        int colonies = State.Colonies.Count;
        var scene = Actions.Execute(cmd, unit);
        if (State.Colonies.Count > colonies) Sound(SfxColony);
        Show(scene);
        _needNext = true;
    }

    /// <summary>FINDCITY / NOCITY: centre on the colony whose name starts with the text (case-insensitive).</summary>
    private void FindColony()
    {
        TextPopup("FINDCITY", "", text =>
        {
            text = text.Trim();
            if (text.Length == 0) return;
            var c = State.Colonies.FirstOrDefault(c => c.Name.StartsWith(text, StringComparison.OrdinalIgnoreCase) &&
                                                      (Model.Reveal || Map.IsExplored(c.X, c.Y, Player)));
            if (c == null)
            {
                _dialogs.Variables.SetString(0, text);
                Popup("NOCITY", null);
                return;
            }
            SetViewMode(true);
            Model.CursorX = c.X;
            Model.CursorY = c.Y;
            CentreOn(c.X, c.Y);
        });
    }

    // ---- combat animation ------------------------------------------------------------------------------------

    /// <summary>A unit animation is playing (input is ignored until it ends).</summary>
    public bool Animating => _anim != null;

    /// <summary>
    /// FUN_000268b8 + FUN_00026c9e: the attacker slides one pixel per step onto the defender's tile, then (for an
    /// attack) the smoke cloud plays over it; <paramref name="done"/> is called when it ends. The scene ticks at
    /// 50 Hz like the original's timer.
    /// </summary>
    public void PlayCombat(CombatPresentation p, Action? done = null)
    {
        if (_anim != null) EndAnimation();
        if (!Map.InBounds(p.X, p.Y) || !Map.InBounds(p.FromX, p.FromY))
        {
            done?.Invoke();
            return;
        }
        EnsureVisible(p.X, p.Y);                                               // FUN_000361ea(ox, oy, ox, oy, 1)
        _anim = p;
        _animTick = 0;
        _animDone = done;
        Model.HiddenUnitTiles.Add((p.FromX, p.FromY));
        Model.HiddenUnitTiles.Add((p.X, p.Y));
    }

    /// <summary>
    /// FUN_000268b8 for a plain move (FUN_00023dd4): <paramref name="unit"/>, already lifted off its stack by the
    /// logic, slides to the next tile; what stays on its tiles is drawn as usual.
    /// </summary>
    public void PlayMove(CombatPresentation p, int unit, Action? done = null)
    {
        if (_anim != null) EndAnimation();
        if (!Map.InBounds(p.X, p.Y) || !Map.InBounds(p.FromX, p.FromY))
        {
            done?.Invoke();
            return;
        }
        EnsureVisible(p.FromX, p.FromY);
        _anim = p;
        _animTick = 0;
        _animDone = done;
        Model.HiddenUnit = unit;
    }

    /// <summary>Length of the animation in 50 Hz ticks at the current zoom.</summary>
    public int AnimationTicks(CombatPresentation p) =>
        CombatPresentation.SlideSteps(Renderer.Zoom) * CombatPresentation.SlideStepTicks(p.FastSlide, Renderer.Zoom)
        + (p.Cloud ? CombatPresentation.CloudFrames * CombatPresentation.CloudFrameTicks : 0);

    private void EndAnimation()
    {
        _anim = null;
        Model.HiddenUnitTiles.Clear();
        Model.HiddenUnit = -1;
        var done = _animDone;
        _animDone = null;
        done?.Invoke();
    }

    private void RenderAnimation(Surface surface, CombatPresentation p)
    {
        int zoom = Renderer.Zoom, size = View.SizeParam;
        int steps = CombatPresentation.SlideSteps(zoom);
        int slide = steps * CombatPresentation.SlideStepTicks(p.FastSlide, zoom);
        var (fx, fy) = View.TilePixel(p.FromX, p.FromY);
        var (tx, ty) = View.TilePixel(p.X, p.Y);
        var clip = surface.Clip;
        surface.Clip = View.MapWindow.Intersect(clip);
        if (_animTick < slide)
        {
            int step = Math.Min(steps, _animTick * steps / slide + 1);
            if (p.HasDefender) View.DrawUnit(surface, Model, p.Defender, tx, ty, size, p.DefenderIcon);
            View.DrawUnit(surface, Model, p.Attacker, fx + Math.Sign(tx - fx) * step, fy + Math.Sign(ty - fy) * step,
                size, p.AttackerIcon);
        }
        else
        {
            // After the slide the attacker is redrawn on its own tile and the defender on top of its tile.
            if (p.Cloud) View.DrawUnit(surface, Model, p.Attacker, fx, fy, size, p.AttackerIcon);
            else View.DrawUnit(surface, Model, p.Attacker, tx, ty, size, p.AttackerIcon);
            if (p.HasDefender) View.DrawUnit(surface, Model, p.Defender, tx, ty, size, p.DefenderIcon);
            if (p.Cloud && _assets != null)
            {
                int frame = Math.Min((_animTick - slide) / CombatPresentation.CloudFrameTicks, CombatPresentation.CloudFrames - 1);
                var frames = _assets.Sheet("Cloud").Frames;
                if (frame < frames.Count) surface.DrawFrame(frames[frame], tx - 6, ty - 6);   // 0x810c4/0x810c6
            }
        }
        surface.Clip = clip;
    }

    // ---- popups and sounds -----------------------------------------------------------------------------------

    private void Sound(int code) => Stack?.Audio.PlaySfx(code);

    private void Show(Scene? scene)
    {
        if (scene == null) return;
        Stack?.Push(scene);
        _needNext = true;
    }

    private void Popup(string section, Action<PopupResult>? done, int defaultChoice = 0)
    {
        if (Stack == null) return;
        _dialogs.Show(Stack, section, r =>
        {
            _needNext = true;
            done?.Invoke(r);
        }, defaultChoice);
    }

    private void TextPopup(string section, string defaultText, Action<string> entered)
    {
        if (Stack == null) return;
        _dialogs.TextInput(Stack, section, defaultText, NameLength, r =>
        {
            _needNext = true;
            if (!r.Cancelled && r.Text != null) entered(r.Text);
        });
    }

    /// <summary>A message of the logic: sound, centre on its tile, then the popup (question or name input).</summary>
    private void OnMessage(MapMessage m)
    {
        if (Stack == null)
        {
            _pending.Enqueue(m);
            return;
        }
        if (m.Sound != 0) Sound(m.Sound);
        if (m.X >= 0 && m.Y >= 0) EnsureVisible(m.X, m.Y);
        m.Prepare?.Invoke(_dialogs.Variables);
        if (m.Entered != null) TextPopup(m.Section, m.DefaultText ?? "", m.Entered);
        else Popup(m.Section, r => m.Answered?.Invoke(r.Choice), m.DefaultChoice);
    }

    // ---- touch -----------------------------------------------------------------------------------------------

    /// <summary>On-screen buttons for touch hosts: menu, orders, the eight directions, the unit's main orders and
    /// End of Turn when waiting; only Close while the menu bar is open.</summary>
    public override IReadOnlyList<ContextAction> ContextActions
    {
        get
        {
            if (Menu.IsOpen) return [new("Close", GameKeys.Escape)];
            var list = new List<ContextAction> { new("Menu", GameKeys.Menu) };
            if (Model.WaitingForEndOfTurn)
            {
                list.Add(new(_labels.Misc[2], GameKeys.Enter));
                return list;
            }
            bool unit = !Model.ViewMode && Model.ActiveUnit >= 0;
            if (unit) list.Add(new("Orders", OrdersKey));
            foreach (var (label, key) in (ReadOnlySpan<(string, int)>)
                     [("\u2196", '7'), ("\u2191", '8'), ("\u2197", '9'), ("\u2190", '4'), ("\u2192", '6'),
                      ("\u2199", '1'), ("\u2193", '2'), ("\u2198", '3')])
                list.Add(new(label, key));
            if (!unit) return list;
            foreach (var id in (ReadOnlySpan<MapCommand>)[MapCommand.NoOrders, MapCommand.Wait, MapCommand.Fortify,
                         MapCommand.Sentry, MapCommand.BuildColony, MapCommand.JoinColony, MapCommand.PlowFields,
                         MapCommand.ClearForest, MapCommand.BuildRoad, MapCommand.GoToPort, MapCommand.GoToPlace,
                         MapCommand.LoadCargo, MapCommand.UnloadCargo, MapCommand.TradeRoute])
                if (Menu.Find((int)id) is { Hidden: false, Enabled: true, CommandKey: not '\0' } item)
                    list.Add(new(item.Label, item.CommandKey));
            return list;
        }
    }

    /// <summary>The open menu drop-down as large touch buttons.</summary>
    public override ChoiceList? Choices => Menu.Choices;

    /// <summary>Releases the logic behind <see cref="Actions"/> (a running game's worker).</summary>
    public void Dispose() => (Actions as IDisposable)?.Dispose();

    // ---- render ----------------------------------------------------------------------------------------------

    public override void Render(Surface surface)
    {
        SyncScreenWidth();
        surface.Clear(_theme.Color(0));
        View.Render(surface, Model);
        if (_anim != null) RenderAnimation(surface, _anim);
        if (_dragTarget is { } t && View.Viewport.Contains(t.X, t.Y))
        {
            var (px, py) = View.TilePixel(t.X, t.Y);
            int ts = View.Viewport.TileSize;
            surface.DrawRect(px, py, ts, ts, _theme.Color(0xF));
        }
        Menu.Render(surface);
    }
}
