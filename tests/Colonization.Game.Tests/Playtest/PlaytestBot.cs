using Colonization.Game.Engine;
using Colonization.Game.Logic.Turn;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.ColonyView;
using Colonization.Game.Ui.Screens.Europe;
using Colonization.Game.World;

namespace Colonization.Game.Tests.Playtest;

/// <summary>Human-like decisions on top of <see cref="PlaytestDriver"/>.</summary>
public sealed class PlaytestBot(PlaytestDriver d)
{
    public PlaytestDriver D => d;
    public WorldMap Map => d.S.Map;
    public GameState St => d.St;
    public int Me => d.Me;
    public int TurnCount { get; private set; }

    /// <summary>Per-turn custom handler for the active unit: return true when it was given a command.</summary>
    public Func<int, bool>? UnitHandler { get; set; }

    public IEnumerable<int> MyUnits()
    {
        for (int i = 0; i < St.Units.Count; i++)
            if ((int)St.Units[i].Owner == Me && St.Units[i].X != Unit.PositionUnplaced) yield return i;
    }

    public static bool IsShip(UnitType t) => t is >= UnitType.Caravel and <= UnitType.ManOWar;

    public bool OnLand(Unit u) => Map.InBounds(u.X, u.Y) && !Map.IsWater(u.X, u.Y);

    public int ColonyAt(int x, int y) => St.Colonies.FindIndex(c => c.X == x && c.Y == y);

    public IEnumerable<int> MyColonies()
    {
        for (int i = 0; i < St.Colonies.Count; i++)
            if ((int)St.Colonies[i].Owner == Me) yield return i;
    }

    // --------------------------------------------------------------------------------------- turns

    /// <summary>Plays the rest of the human turn; returns false when the game is over.</summary>
    public bool PlayTurn()
    {
        int year = St.Header.Year; var season = St.Header.Season;
        var tries = new Dictionary<int, int>();
        for (int iter = 0; iter < 3000; iter++)
        {
            if (d.S.Phase == TurnPhase.GameOver) return false;
            if (St.Header.Year != year || St.Header.Season != season)
            {
                TurnCount++;
                return true;
            }
            if (d.S.CurrentHumanNation < 0) throw new InvalidOperationException("Settled outside the human turn");
            int u = d.Game.ActiveUnit;
            if (u < 0)
            {
                d.Do(s => s.EndTurn());
                continue;
            }
            int n = tries[u] = tries.GetValueOrDefault(u) + 1;
            bool acted = n <= 12 && UnitHandler != null && UnitHandler(u);
            if (!acted) d.Do(s => s.Skip());
        }
        throw new InvalidOperationException($"Turn {year}/{season} never ended (active {d.Game.ActiveUnit})");
    }

    // --------------------------------------------------------------------------------------- map helpers

    public static readonly (int Dx, int Dy)[] Dirs8 = [(0, -1), (1, -1), (1, 0), (1, 1), (0, 1), (-1, 1), (-1, 0), (-1, -1)];

    /// <summary>A tile good for a colony (port, land around, no neighbour too near).</summary>
    public bool GoodSite(int x, int y, bool needPort = true)
    {
        if (!Map.InBounds(x, y) || Map.IsWater(x, y)) return false;
        int t = Map.EffectiveType(x, y);
        if (t is TerrainCodes.Mountains or TerrainCodes.Arctic or TerrainCodes.Tundra) return false;
        if (Map.SettlementTribe(x, y) >= 0 || Map.HasRumour(x, y)) return false;
        for (int dy = -3; dy <= 3; dy++)
            for (int dx = -3; dx <= 3; dx++)
            {
                if (Math.Abs(dx) <= 2 && Math.Abs(dy) <= 2 && Map.InBounds(x + dx, y + dy) && Map.SettlementTribe(x + dx, y + dy) >= 0) return false;
                if (ColonyAt(x + dx, y + dy) >= 0) return false;
            }
        int land = 0, ocean = 0;
        foreach (var (dx, dy) in Dirs8)
        {
            if (!Map.InBounds(x + dx, y + dy)) continue;
            if (Map.IsWater(x + dx, y + dy)) { if (Map.Area(x + dx, y + dy) == 1) ocean++; }
            else if (Map.EffectiveType(x + dx, y + dy) is not (TerrainCodes.Mountains or TerrainCodes.Arctic)) land++;
        }
        return land >= 4 && (!needPort || ocean >= 1);
    }

    /// <summary>BFS over water from (x, y): the first water tile next to a good site; returns (water, site).</summary>
    public ((int X, int Y) Water, (int X, int Y) Site)? FindLanding(int x, int y)
    {
        var seen = new HashSet<(int, int)> { (x, y) };
        var q = new Queue<(int, int)>();
        q.Enqueue((x, y));
        while (q.Count > 0)
        {
            var (cx, cy) = q.Dequeue();
            foreach (var (dx, dy) in Dirs8)
            {
                int nx = cx + dx, ny = cy + dy;
                if (!Map.InBounds(nx, ny) || !seen.Add((nx, ny))) continue;
                if (Map.IsWater(nx, ny)) q.Enqueue((nx, ny));
                else if (GoodSite(nx, ny)) return ((cx, cy), (nx, ny));
            }
        }
        return null;
    }

    /// <summary>BFS over land from (x, y): the nearest good site (within <paramref name="max"/> steps).</summary>
    public (int X, int Y)? FindSiteOverLand(int x, int y, int max = 10, bool needPort = true)
    {
        var seen = new HashSet<(int, int)> { (x, y) };
        var q = new Queue<(int, int, int)>();
        q.Enqueue((x, y, 0));
        while (q.Count > 0)
        {
            var (cx, cy, k) = q.Dequeue();
            if (k > 0 && GoodSite(cx, cy, needPort)) return (cx, cy);
            if (k >= max) continue;
            foreach (var (dx, dy) in Dirs8)
            {
                int nx = cx + dx, ny = cy + dy;
                if (Map.InBounds(nx, ny) && !Map.IsWater(nx, ny) && seen.Add((nx, ny))) q.Enqueue((nx, ny, k + 1));
            }
        }
        return null;
    }

    public static int DirTo(int fx, int fy, int tx, int ty) =>
        Array.IndexOf(Dirs8, (Math.Sign(tx - fx), Math.Sign(ty - fy)));

    // --------------------------------------------------------------------------------------- screens

    /// <summary>Answers popups shown over <paramref name="owner"/> until it is on top again.</summary>
    public void AnswerOver(Scene owner, int limit = 200)
    {
        for (int i = 0; i < limit && d.Stack.Top != owner; i++)
        {
            if (d.Stack.Top is PopupScene ps)
            {
                var p = ps.Popup;
                int? choice = p.Choices.Count > 0 ? d.Policy?.Invoke(p) : null;
                d.W($"  popup {p.Section}: {PlaytestDriver.PopupText(p)}{(choice is { } c ? $" => {c}" : "")}");
                d.Popups.Add((St.Header.Year, p.Section, PlaytestDriver.PopupText(p), choice ?? 0));
                if (choice is { } ch && ch >= 1 && ch <= p.Choices.Count) d.TapChoice(ch);
                else d.Key(GameKeys.Enter);
            }
            else if (d.Stack.Top is null || !d.Stack.Scenes.Contains(owner)) return;
            else d.Key(GameKeys.Enter);
        }
    }

    /// <summary>Opens the colony screen, runs <paramref name="act"/>, closes it.</summary>
    public void InColony(int colony, Action<ColonyScene> act, string? shot = null)
    {
        d.Game.OpenColonyScreen(colony);
        var scene = d.Stack.Top as ColonyScene ?? throw new InvalidOperationException($"No colony screen: {d.Stack.Top}");
        for (int i = 0; i < 3; i++) d.Tick();
        act(scene);
        AnswerOver(scene);
        for (int i = 0; i < 2; i++) d.Tick();
        if (shot != null) d.Shot(shot);
        d.Key(GameKeys.Escape);
        AnswerOver(d.Game.Map, 50);
        d.Settle();
    }

    /// <summary>Opens the Europe screen, runs <paramref name="act"/>, closes it.</summary>
    public void InEurope(Action<EuropeScene> act, string? shot = null)
    {
        d.Game.OpenEurope();
        var scene = d.Stack.Top as EuropeScene ?? throw new InvalidOperationException($"No Europe screen: {d.Stack.Top}");
        for (int i = 0; i < 130; i++) d.Tick(); // title
        act(scene);
        AnswerOver(scene);
        for (int i = 0; i < 2; i++) d.Tick();
        if (shot != null) d.Shot(shot);
        scene.View.Log.Clear();
        d.Key(GameKeys.Escape);
        AnswerOver(d.Game.Map, 50);
        d.Settle();
    }
}
