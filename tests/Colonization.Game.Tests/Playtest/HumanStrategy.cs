using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Politics;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.ColonyView;
using Colonization.Game.Ui.Screens.Map;
using Colonization.Game.World;

namespace Colonization.Game.Tests.Playtest;

/// <summary>
/// A human player's plan for a whole game: land, found colonies, staff them, ship goods to Europe, recruit, build,
/// explore with a scout, spread missions, elect fathers, answer the King, raise liberty and declare independence.
/// </summary>
public sealed class HumanStrategy
{
    private readonly PlaytestDriver d;
    private readonly PlaytestBot b;
    private readonly Dictionary<Unit, (int X, int Y)> _targets = [];
    private readonly HashSet<(int, int)> _visited = [];
    private int _taxRaises;

    public HumanStrategy(PlaytestDriver driver)
    {
        d = driver;
        b = new PlaytestBot(d) { UnitHandler = HandleUnit };
        d.Policy = Answer;
    }

    public PlaytestBot Bot => b;
    public GameState St => d.St;
    public int Me => d.Me;
    public int MaxColonies { get; set; } = 4;
    public bool WantIndependence { get; set; } = true;
    public bool Declared { get; private set; }
    public List<string> Notes { get; } = [];

    public void Note(string s)
    {
        Notes.Add($"{St.Header.Year}: {s}");
        d.W("NOTE " + s);
    }

    // ------------------------------------------------------------------------------------------------ popups

    private int? Answer(Popup p)
    {
        string t = PlaytestDriver.PopupText(p);
        int Find(string s)
        {
            int i = p.Choices.FindIndex(c => c.Text.Contains(s, StringComparison.OrdinalIgnoreCase) && !c.Disabled);
            return i + 1;
        }
        switch (p.Section)
        {
            case "WHICHFREEDOM":
                foreach (var want in new[] { "Jefferson", "Paine", "Bol", "Franklin", "Smith", "Brewster", "Cort", "Political", "Trade" })
                    if (Find(want) is > 0 and var k) return k;
                return 1;
            case "KINGTAX":
            case "MERCANTILISM":
            case "PURCHASETAX":
                _taxRaises++;
                // Refuse the second raise (tea party / boycott), accept the others.
                return _taxRaises == 2 && p.Choices.Count > 1 ? 2 : 1;
            case "DECLARE":
                return WantIndependence ? 2 : 1;
            case "WHACKINDIANS":
                return 2;
        }
        // Every tax raise (KINGTAX, KINGNAVACT, KINGWAR, KINGWIFE, ...) offers "Kiss pinky ring" / "Hold ... Party".
        if (Find("Kiss") is > 0 and var kiss && p.Choices.Count > 1)
        {
            _taxRaises++;
            Note($"tax raise {p.Section} #{_taxRaises}");
            return _taxRaises == 2 ? (kiss == 1 ? 2 : 1) : kiss;
        }
        // Villages: a scout speaks with the chief, a missionary establishes a mission, others enter peacefully.
        foreach (var want in new[] { "Speak with chief", "Establish Mission", "Learn", "Live among" })
            if (Find(want) is > 0 and var k) return k;
        if (t.Contains("attack", StringComparison.OrdinalIgnoreCase) || t.Contains("demand tribute", StringComparison.OrdinalIgnoreCase))
        {
            int cancel = Find("Cancel");
            if (cancel > 0) return cancel;
        }
        return null;
    }

    // ------------------------------------------------------------------------------------------------ units

    private Unit U(int i) => St.Units[i];
    private WorldMap Map => d.S.Map;

    private bool HandleUnit(int i)
    {
        var u = U(i);
        if (PlaytestBot.IsShip(u.Type)) return HandleShip(i, u);
        if (!b.OnLand(u)) return HandleAboard(i, u);
        return u.Type switch
        {
            UnitType.Scout => HandleScout(i, u),
            UnitType.Pioneer => HandlePioneer(i, u),
            UnitType.Missionary => HandleMissionary(i, u),
            UnitType.Colonist or UnitType.Soldier => HandleColonist(i, u),
            UnitType.Treasure => HandleTreasure(i, u),
            _ => false,
        };
    }

    private bool HandleTreasure(int i, Unit u)
    {
        int c = b.ColonyAt(u.X, u.Y);
        if (c >= 0) return false; // the cash-in offer is made when it enters the colony
        var near = b.MyColonies().OrderBy(k => Dist(u, St.Colonies[k].X, St.Colonies[k].Y)).FirstOrDefault(-1);
        if (near < 0) return false;
        return GoTo(i, St.Colonies[near].X, St.Colonies[near].Y);
    }

    private static int Dist(Unit u, int x, int y) => Math.Max(Math.Abs(u.X - x), Math.Abs(u.Y - y));

    private bool GoTo(int i, int x, int y)
    {
        var u = U(i);
        if (u.X == x && u.Y == y) return false;
        if (Dist(u, x, y) == 1)
        {
            int dir = PlaytestBot.DirTo(u.X, u.Y, x, y);
            d.Do(s => s.Move((Direction)dir));
            return true;
        }
        d.Do(s => s.GoToTile(x, y));
        return true;
    }

    /// <summary>A unit on a ship at sea: lands next to its target or stays aboard.</summary>
    private bool HandleAboard(int i, Unit u)
    {
        foreach (var (dx, dy) in PlaytestBot.Dirs8)
        {
            int x = u.X + dx, y = u.Y + dy;
            if (!Map.InBounds(x, y) || Map.IsWater(x, y)) continue;
            int c = b.ColonyAt(x, y);
            if (c >= 0 && (int)St.Colonies[c].Owner != Me) continue;
            if (Map.SettlementTribe(x, y) >= 0) continue;
            if (_targets.TryGetValue(u, out var t) && (t.X, t.Y) != (x, y) && Dist(u, t.X, t.Y) > 1 && b.ColonyAt(x, y) < 0) continue;
            d.Do(s => s.Move((Direction)PlaytestBot.DirTo(u.X, u.Y, x, y)));
            return true;
        }
        return false;
    }

    private bool HandleColonist(int i, Unit u)
    {
        int c = b.ColonyAt(u.X, u.Y);
        int colonies = b.MyColonies().Count();
        if (_targets.TryGetValue(u, out var t))
        {
            if ((u.X, u.Y) == t)
            {
                _targets.Remove(u);
                if (b.GoodSite(u.X, u.Y, needPort: false) && c < 0)
                {
                    int before = St.Colonies.Count;
                    d.Do(s => s.BuildColony());
                    if (St.Colonies.Count > before) Note($"founded {St.Colonies[^1].Name} at {St.Colonies[^1].X},{St.Colonies[^1].Y}");
                    return true;
                }
            }
            else if (b.GoodSite(t.X, t.Y, needPort: false)) return GoTo(i, t.X, t.Y);
            else _targets.Remove(u);
        }
        if (colonies == 0)
        {
            if (b.GoodSite(u.X, u.Y, needPort: false))
            {
                d.Do(s => s.BuildColony());
                if (St.Colonies.Count > 0) Note($"founded {St.Colonies[^1].Name} at {St.Colonies[^1].X},{St.Colonies[^1].Y}");
                return true;
            }
            var site = b.FindSiteOverLand(u.X, u.Y, 6, needPort: false);
            if (site is { } s0)
            {
                _targets[u] = s0;
                return GoTo(i, s0.X, s0.Y);
            }
            return false;
        }
        if (c >= 0)
        {
            var col = St.Colonies[c];
            bool founder = colonies < MaxColonies && col.Population >= 3 && u.Type == UnitType.Colonist && St.Header.Year >= 1500;
            if (founder)
            {
                var site = b.FindSiteOverLand(u.X, u.Y, 8);
                if (site is { } s1)
                {
                    _targets[u] = s1;
                    Note($"colonist leaves {col.Name} to found a colony at {s1}");
                    return GoTo(i, s1.X, s1.Y);
                }
            }
            if (u.Type == UnitType.Soldier && col.Population >= 2 && u.Orders != UnitOrders.Fortified && u.Orders != UnitOrders.Fortify)
            {
                d.Do(s => s.Fortify());
                return true;
            }
            if (u.Type == UnitType.Soldier) return false;
            // Join the colony (the colony screen gives the job later).
            int pop = col.Population;
            d.Do(s => s.BuildColony());
            if (St.Colonies[c].Population > pop) return true;
            return false;
        }
        // Outside a colony: walk to the nearest one.
        int near = b.MyColonies().OrderBy(k => Dist(u, St.Colonies[k].X, St.Colonies[k].Y)).First();
        return GoTo(i, St.Colonies[near].X, St.Colonies[near].Y);
    }

    private bool HandlePioneer(int i, Unit u)
    {
        if (u.Tools == 0)
        {
            int cc = b.ColonyAt(u.X, u.Y);
            if (cc >= 0 && St.Colonies[cc].Stock[(int)Goods.Tools] >= 20)
            {
                // Re-equip in the colony screen.
                bool done = false;
                b.InColony(cc, scene =>
                {
                    int k = scene.Actions.TileUnits().IndexOf(i);
                    if (k >= 0)
                    {
                        // ColonyActions.ApplyUnitOption choice 3 = equip tools? find by trying.
                        done = true;
                    }
                });
                if (done) return false;
            }
            return false;
        }
        // Work tiles worked by the colonists of the nearest colony.
        foreach (int c in b.MyColonies().OrderBy(k => Dist(u, St.Colonies[k].X, St.Colonies[k].Y)))
        {
            var col = St.Colonies[c];
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = col.X + dx, y = col.Y + dy;
                    if (!Map.InBounds(x, y) || Map.IsWater(x, y)) continue;
                    if (Map.SettlementTribe(x, y) >= 0) continue;
                    int type = Map.EffectiveType(x, y);
                    bool plowed = (Map.FlagsAt(x, y) & TerrainCodes.FlagPlowed) != 0;
                    bool road = (Map.FlagsAt(x, y) & TerrainCodes.FlagRoad) != 0;
                    bool worked = dx == 0 && dy == 0 || IsWorked(c, dx, dy);
                    if (!worked) continue;
                    bool forest = TerrainCodes.IsForestType(type);
                    bool want = !forest && !plowed && type is not (TerrainCodes.Mountains or TerrainCodes.HillsType or TerrainCodes.Arctic);
                    if (!want && !(dx == 0 && dy == 0) && !road && forest) want = false;
                    if (!want) continue;
                    if (u.X != x || u.Y != y) return GoTo(i, x, y);
                    int before = Map.FlagsAt(x, y);
                    d.Do(s => s.Plow());
                    return true;
                }
        }
        return false;
    }

    private bool IsWorked(int c, int dx, int dy)
    {
        var col = St.Colonies[c];
        for (int k = 0; k < 8; k++)
            if (Directions.Dx8(k) == dx && Directions.Dy8(k) == dy) return col.TileWorkers[k] != 0xFF;
        return false;
    }

    private bool HandleScout(int i, Unit u)
    {
        // Nearest unvisited village or rumour on this land mass.
        (int X, int Y)? best = null;
        int bestD = int.MaxValue;
        int area = Map.Area(u.X, u.Y);
        for (int y = 1; y < Map.Height - 1; y++)
            for (int x = 1; x < Map.Width - 1; x++)
            {
                if (Map.IsWater(x, y) || Map.Area(x, y) != area || _visited.Contains((x, y))) continue;
                if (!(Map.HasRumour(x, y) || Map.SettlementTribe(x, y) >= 0 && IsVillageCentre(x, y))) continue;
                int dd = Math.Max(Math.Abs(u.X - x), Math.Abs(u.Y - y));
                if (dd < bestD) { bestD = dd; best = (x, y); }
            }
        if (best is not { } t) return false;
        if (bestD == 1)
        {
            _visited.Add(t);
            int before = St.Units.Count;
            d.Do(s => s.Move((Direction)PlaytestBot.DirTo(u.X, u.Y, t.X, t.Y)));
            return true;
        }
        // Go next to it (go-to into a village would be refused).
        var adj = PlaytestBot.Dirs8.Select(v => (X: t.X + v.Dx, Y: t.Y + v.Dy))
            .Where(p => Map.InBounds(p.X, p.Y) && !Map.IsWater(p.X, p.Y) && Map.SettlementTribe(p.X, p.Y) < 0 && !Map.HasRumour(p.X, p.Y) && b.ColonyAt(p.X, p.Y) < 0)
            .OrderBy(p => Dist(u, p.X, p.Y)).ToList();
        if (adj.Count == 0) { _visited.Add(t); return false; }
        if ((u.X, u.Y) == adj[0]) { _visited.Add(t); return false; }
        return GoTo(i, adj[0].X, adj[0].Y);
    }

    private bool IsVillageCentre(int x, int y) => St.Settlements.Any(s => s.X == x && s.Y == y);

    private bool HandleMissionary(int i, Unit u)
    {
        var target = St.Settlements.Where(s => s.X != 0 && Map.Area(s.X, s.Y) == Map.Area(u.X, u.Y) && !_visited.Contains((s.X + 1000, s.Y)))
            .OrderBy(s => Dist(u, s.X, s.Y)).FirstOrDefault();
        if (target == null) return false;
        if (Dist(u, target.X, target.Y) == 1)
        {
            _visited.Add((target.X + 1000, target.Y));
            d.Do(s => s.Move((Direction)PlaytestBot.DirTo(u.X, u.Y, target.X, target.Y)));
            return true;
        }
        var adj = PlaytestBot.Dirs8.Select(v => (X: target.X + v.Dx, Y: target.Y + v.Dy))
            .Where(p => Map.InBounds(p.X, p.Y) && !Map.IsWater(p.X, p.Y) && Map.SettlementTribe(p.X, p.Y) < 0)
            .OrderBy(p => Dist(u, p.X, p.Y)).ToList();
        if (adj.Count == 0) return false;
        return GoTo(i, adj[0].X, adj[0].Y);
    }

    // ------------------------------------------------------------------------------------------------ ships

    private bool HandleShip(int i, Unit u)
    {
        var aboard = b.MyUnits().Where(k => k != i && U(k).X == u.X && U(k).Y == u.Y && !PlaytestBot.IsShip(U(k).Type)).ToList();
        int home = b.MyColonies().FirstOrDefault(-1);
        if (home < 0)
        {
            // First landing.
            if (aboard.Count == 0) return false;
            var landing = b.FindLanding(u.X, u.Y);
            if (landing is not { } l) return false;
            if ((u.X, u.Y) == l.Water)
            {
                foreach (var k in aboard) _targets[U(k)] = l.Site;
                d.Do(s => s.Activate(aboard[0]));
                return true;
            }
            d.Do(s => s.GoToTile(l.Water.X, l.Water.Y));
            return true;
        }
        var hc = St.Colonies[home];
        if (u.X == hc.X && u.Y == hc.Y)
        {
            // In port: unload everything once, load the cash crops, then sail to Europe. (Units on the colony
            // square that are not sentried are colony guards, not passengers.)
            var passengers = aboard.Where(k => U(k).Orders == UnitOrders.Sentry).ToList();
            if (passengers.Count > 0)
            {
                d.Do(s => s.Activate(passengers[0]));
                return true;
            }
            if (_ported.Add((u, St.Header.Turn))) b.InColony(home, scene => Port(scene, i));
            (int x0, int y0) = (u.X, u.Y);
            d.Game.GoToEurope(i);
            d.Settle();
            return (u.X, u.Y) != (x0, y0);
        }
        if (aboard.Any(k => U(k).Orders == UnitOrders.Sentry) || u.HoldCount > 0) return GoToShip(i, hc.X, hc.Y);
        if (Map.EffectiveType(u.X, u.Y) == TerrainCodes.SeaLane)
        {
            d.Do(s => s.SailToEurope());
            return true;
        }
        d.Game.GoToEurope(i);
        d.Settle();
        return true;
    }

    private readonly HashSet<(Unit, int)> _ported = [];

    private bool GoToShip(int i, int x, int y)
    {
        d.Do(s => s.GoToTile(x, y));
        return true;
    }

    private void Port(ColonyScene scene, int ship)
    {
        var a = scene.Actions;
        a.UnloadAll(ship);
        a.Refresh();
        int cap = a.Colony.HasBuilding(Building.Warehouse) ? 200 : 100;
        foreach (var g in new[] { Goods.Furs, Goods.Sugar, Goods.Tobacco, Goods.Cotton, Goods.Rum, Goods.Cigars, Goods.Cloth, Goods.Coats, Goods.Silver, Goods.Ore })
        {
            if (g == Goods.Ore) continue;
            int have = a.Colony.Stock[(int)g];
            if (have >= 40 || have > cap - 40)
            {
                int n = a.Load(ship, (int)g, Math.Min(have, 100));
                if (n > 0) d.W($"  loaded {n} {g} at {a.Colony.Name}");
            }
        }
    }

    // ------------------------------------------------------------------------------------------------ Europe

    public void EuropePhase()
    {
        var ships = b.MyUnits().Where(k => PlaytestBot.IsShip(U(k).Type) && U(k).X == EuropeTiles.Docks + Me && U(k).Y == EuropeTiles.Docks + Me).ToList();
        if (ships.Count == 0) return;
        bool first = !_europeShot;
        _europeShot = true;
        b.InEurope(scene =>
        {
            int ship = ships[0];
            var n = St.Nations[Me];
            for (int slot = U(ship).HoldCount - 1; slot >= 0; slot--)
            {
                int g = (int)U(ship).GetCargoType(slot);
                int gold = n.Gold;
                scene.Sell(ship, slot, false);
                b.AnswerOver(scene);
                Note($"sold {(Goods)g} in Europe: gold {gold} -> {n.Gold} (tax {n.TaxRate}%)");
            }
            // Recruit while rich (keep a reserve for tools).
            int guard = 0;
            while (n.Gold > scene.Actions.Docks.RecruitPrice(Me) + 300 && guard++ < 3 && scene.Actions.DockUnits().Count < 4)
            {
                int price = scene.Actions.Docks.RecruitPrice(Me);
                int before = scene.Actions.DockUnits().Count;
                d.Policy = p => p.Section == "RECRUIT" ? 2 : Answer(p);
                scene.Recruit();
                b.AnswerOver(scene);
                d.Policy = Answer;
                Note($"recruited for {price}: dock {before} -> {scene.Actions.DockUnits().Count}, gold {n.Gold}");
            }
            // Tools for the colonies.
            int tools = b.MyColonies().Sum(c => (int)St.Colonies[c].Stock[(int)Goods.Tools]);
            if (tools < 50 && n.Gold > 600 && U(ship).HoldCount < 3)
            {
                int gold = n.Gold;
                scene.Buy(ship, (int)Goods.Tools, false);
                b.AnswerOver(scene);
                Note($"bought tools: gold {gold} -> {n.Gold}");
            }
            if (St.Header.Year >= 1520 && n.Gold > 3500 && !b.MyUnits().Any(k => U(k).Type == UnitType.Merchantman))
            {
                int gold = n.Gold;
                d.Policy = p => p.Section == "PURCHASE" ? p.Choices.FindIndex(c => c.Text.StartsWith("Merchantman")) + 1 : p.Section == "REALLYBUY" ? 1 : Answer(p);
                scene.Purchase();
                b.AnswerOver(scene);
                d.Policy = Answer;
                Note($"bought a merchantman: gold {gold} -> {n.Gold}");
            }
            if (!b.MyUnits().Any(k => U(k).Type == UnitType.Missionary) && n.Gold > 1500 && scene.Actions.DockUnits().Count > 0)
            {
                int unit = scene.Actions.DockUnits()[0];
                d.Policy = p => p.Section == "EUROPEARM" ? p.Choices.FindIndex(c => c.Text.Contains("Missionar")) + 1 : Answer(p);
                scene.ArmOptions(unit);
                b.AnswerOver(scene);
                d.Policy = Answer;
                if (U(unit).Type == UnitType.Missionary) Note("blessed a missionary");
            }
            foreach (int s in ships) { scene.SailAway(s); b.AnswerOver(scene); }
        }, first ? "europe" : null);
    }

    private bool _europeShot;

    // ------------------------------------------------------------------------------------------------ colonies

    private static readonly Building[] BuildOrder =
    [
        Building.Docks, Building.LumberMill, Building.Stockade, Building.PrintingPress, Building.Schoolhouse,
        Building.Warehouse, Building.TownHall2, Building.Newspaper, Building.Armory, Building.FurTradingPost,
        Building.WeaversShop, Building.TobacconistsShop, Building.RumDistillery, Building.WarehouseExpansion,
        Building.Church, Building.College, Building.CustomHouse, Building.Fort,
    ];

    public void ManageColonies(bool shots)
    {
        foreach (int c in b.MyColonies().ToList())
        {
            if (c >= St.Colonies.Count) break;
            b.InColony(c, scene => Manage(scene), shots ? $"colony-{St.Colonies[c].Name}" : null);
        }
    }

    private void Manage(ColonyScene scene)
    {
        var a = scene.Actions;
        var col = a.Colony;
        a.Refresh();
        // Newly arrived colonists on the tile: put them to work.
        foreach (int unit in a.TileUnits().ToList())
        {
            var u = U(unit);
            if (u.Type != UnitType.Colonist) continue;
            int w = col.Population + a.TileUnits().IndexOf(unit);
            int job = ChooseJob(a);
            int idx = scene.TryJob(w, job);
            b.AnswerOver(scene);
            if (idx >= 0 && job <= 8 && a.Colony.TileWorkers.All(t => t != idx)) a.BestTile(idx, job);
            a.Refresh();
            d.W($"  {col.Name}: colonist joins as {(Job)job} -> {idx}");
        }
        // Keep food balanced.
        a.Refresh();
        var p = a.Production;
        if (p.Production[0] < p.Consumption[0] && col.Stock[0] < 40)
        {
            int w = Enumerable.Range(0, col.Population).Reverse().FirstOrDefault(k => col.Occupations[k] is not (0 or 8), -1);
            if (w >= 0)
            {
                int idx = scene.TryJob(w, 0);
                b.AnswerOver(scene);
                if (idx >= 0) a.BestTile(idx, -1);
                a.Refresh();
                d.W($"  {col.Name}: food short, colonist {w} -> farmer");
            }
        }
        // Production.
        var choices = a.ProductionChoices();
        int cur = (sbyte)col.Production;
        bool done = cur < 0 || cur < 42 && col.HasBuilding((Building)cur) || !choices.Contains(cur);
        if (done)
        {
            foreach (var bld in BuildOrder)
                if (choices.Contains((int)bld) && !col.HasBuilding(bld))
                {
                    a.SetProduction((int)bld);
                    d.W($"  {col.Name}: builds {bld}");
                    break;
                }
        }
        if (col.Hammers > 0 && a.Gold > 3000)
        {
            int price = a.BuyPrice(out _, out _);
            if (price > 0 && price < a.Gold - 2000)
            {
                d.Policy = q => q.Section == "BUYME1" ? 2 : Answer(q);
                int gold = a.Gold;
                scene.BuyProduction();
                b.AnswerOver(scene);
                d.Policy = Answer;
                Note($"{col.Name}: bought {a.ProductionName(cur)} for {price} ({gold} -> {a.Gold})");
            }
        }
    }

    private int ChooseJob(ColonyActions a)
    {
        var col = a.Colony;
        var p = a.Production;
        int statesmen = Enumerable.Range(0, col.Population).Count(k => col.Occupations[k] == 17);
        int carpenters = Enumerable.Range(0, col.Population).Count(k => col.Occupations[k] == 13);
        if (p.Production[0] - p.Consumption[0] < 2) return col.HasBuilding(Building.Docks) ? 8 : 0;
        if (carpenters == 0 && col.Stock[(int)Goods.Lumber] > 10) return 13;
        if (!Enumerable.Range(0, col.Population).Any(k => col.Occupations[k] == 5)) return 5;
        if (statesmen < 3) return 17;
        return 4;
    }

    // ------------------------------------------------------------------------------------------------ politics

    public void TryDeclare()
    {
        if (Declared || !WantIndependence) return;
        var n = St.Nations[Me];
        if (n.RebelPercent < 50) return;
        Note($"rebels at {n.RebelPercent}% - declaring independence");
        d.Game.Execute(MapCommand.DeclareIndependence, d.Game.ActiveUnit);
        d.Settle();
        Declared = (St.Header.GameFlags & GameFlagBits.Declared) != 0;
        Note(Declared ? "independence declared" : "declaration refused/failed");
    }
}
