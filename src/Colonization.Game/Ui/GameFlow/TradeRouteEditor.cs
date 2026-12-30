using Colonization.Game.Engine;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.Map;

namespace Colonization.Game.Ui.GameFlow;

/// <summary>
/// The trade-route menu and orders of hunk39: assigning a route to a carrier (FUN_0001f532), creating
/// (FUN_00029a08), editing (FUN_0002989a, <see cref="TradeRouteScene"/>) and deleting (FUN_00029c68) routes.
/// </summary>
public sealed class TradeRouteEditor
{
    public const int MaxRoutes = 12;

    /// <summary>FUN_00028f6a filters: every route, land routes, sea routes.</summary>
    public enum Filter { All = 0, Land = 1, Sea = 2 }

    /// <summary>DAT_00077374: the route last edited (preselected in TRADESELECT).</summary>
    private static int _lastEdited;

    private readonly GameController _game;
    private readonly SceneStack _stack;
    private readonly Dialogs _dialogs;
    private readonly GameLabels _labels;
    private readonly GameRules _rules;

    public TradeRouteEditor(GameController game, SceneStack stack, Dialogs dialogs, GameLabels labels, GameRules rules)
    {
        _game = game;
        _stack = stack;
        _dialogs = dialogs;
        _labels = labels;
        _rules = rules;
    }

    private GameState State => _game.State;
    private GameHeader H => State.Header;
    private int Count => H.TradeRouteCount;
    private int Player => _game.Player;

    private PortList Ports => new(State, _game.Session.Map, _rules, _labels, _dialogs);

    private string Label(int i) => i < _labels.Route.Count ? _labels.Route[i] : "";

    /// <summary>FUN_00028778: a stop's name (the home port for Europe).</summary>
    public string StopName(int colony)
    {
        if (colony == TradeRouteRunner.EuropeStop)
            return Player >= 0 && Player < _rules.Nations.Count ? _rules.Nations[Player].HomePort : "";
        return colony >= 0 && colony < State.Colonies.Count ? State.Colonies[colony].Name : "";
    }

    /// <summary>FUN_00028f6a: TRADESELECT/TRADEDELETE list of the routes passing <paramref name="filter"/>; picked gets
    /// the route index or −1. No route at all: TRADENONE; none of the kind: TRADENONE2.</summary>
    public void Select(string section, Filter filter, int current, Action<int> picked)
    {
        if (Count < 1)
        {
            _dialogs.Show(_stack, "TRADENONE", _ => picked(-1));
            return;
        }
        var popup = _dialogs.Create(new PopupRequest { Section = section });
        if (popup == null)
        {
            picked(-1);
            return;
        }
        int shown = 0;
        for (int i = 0; i < Count; i++)
        {
            var r = State.TradeRoutes[i];
            if (filter != Filter.All && (r.Kind != 0) != (filter == Filter.Sea)) continue;
            var choice = PopupParser.AddChoice(popup, $"{i + 1}. {r.Name}", i + 1);
            if (i == current) popup.Selected = choice;
            shown++;
        }
        if (shown == 0)
        {
            _dialogs.Variables.SetString(0, Label(filter == Filter.Sea ? 3 : 4).ToLowerInvariant());
            _dialogs.Show(_stack, "TRADENONE2", _ => picked(-1));
            return;
        }
        popup.Layout();
        _stack.Show(new PopupScene(popup, _dialogs.Renderer), s =>
        {
            int c = s.Result?.Choice ?? -1;
            picked(c >= 1 && c <= Count ? c - 1 : -1);
        });
    }

    /// <summary>FUN_0001f532 (Orders / Trade Route): picks a route of the carrier's kind and the stop to start at;
    /// the carrier gets trade-route orders and sets off at once (FUN_00037c18 with force).</summary>
    public void Assign(int unit)
    {
        var u = State.Units[unit];
        bool ship = UnitContext.IsShip(u.Type);
        int current = TradeRouteRunner.RouteOf(u);
        Select("TRADESELECT", ship ? Filter.Sea : Filter.Land, current, route =>
        {
            if (route < 0) return;
            if (TradeRouteRunner.RouteOf(u) != route)
            {
                u.Specialty = (Job)(((byte)u.Specialty & 0xF0) | (route & 0x0F));
                TradeRouteRunner.SetStop(u, 0);
            }
            PickStop(ship, route, TradeRouteRunner.StopOf(u), stop =>
            {
                if (stop < 0) return;
                TradeRouteRunner.SetStop(u, stop);
                u.Orders = UnitOrders.TradeRoute;
                _game.RunJob(() =>
                {
                    _game.Session.TradeRoutes.Execute(unit, force: true);
                    _game.Session.Run();
                });
            });
        });
    }

    /// <summary>FUN_000290ba: the route's stops, the current one preselected.</summary>
    private void PickStop(bool ship, int route, int current, Action<int> picked)
    {
        var r = State.TradeRoutes[route];
        var popup = _dialogs.Create(new PopupRequest { Section = ship ? "SAILPORT" : "TRAVELPLACE" });
        if (popup == null)
        {
            picked(-1);
            return;
        }
        for (int i = 0; i < r.StopsUsed; i++)
        {
            var choice = PopupParser.AddChoice(popup, StopName(r.Stops[i].Colony), i + 1);
            if (i == current) popup.Selected = choice;
        }
        popup.Layout();
        _stack.Show(new PopupScene(popup, _dialogs.Renderer), s =>
        {
            int c = s.Result?.Choice ?? -1;
            picked(c >= 1 && c <= r.StopsUsed ? c - 1 : -1);
        });
    }

    /// <summary>FUN_0002893a(−1, 0) for a new route: TRADESTART "Select destination number n" over all colonies.</summary>
    private void PickStart(int number, Action<int> picked)
    {
        var entries = State.Colonies.Select((c, i) => (c, i)).Where(t => (int)t.c.Owner == Player)
            .Select(t => (t.i + 1, t.c.Name, false)).ToList();
        _dialogs.Variables.SetNumber(0, number);
        Ports.Show(_stack, "TRADESTART", entries, -1, picked);
    }

    /// <summary>FUN_00029a08 (Create Trade Route): first stop, kind (TRADETYPE when the colony is coastal), a
    /// suggested TRADENAMES name, TRADENAME input, the second stop, then the editor.</summary>
    public void Create()
    {
        if (Count >= MaxRoutes)
        {
            _dialogs.Variables.SetNumber(0, MaxRoutes);
            _dialogs.Show(_stack, "TRADEMANY");
            return;
        }
        PickStart(1, first =>
        {
            if (first < 0 || first >= State.Colonies.Count) return;
            var colony = State.Colonies[first];
            if (World.TileQueries.TouchesWater(_game.Session.Map, colony.X, colony.Y, out _, out _))
                _dialogs.Show(_stack, "TRADETYPE", r =>
                {
                    if (r.Cancelled) return;
                    Name(first, r.Choice == 1);
                });
            else Name(first, false);
        });
    }

    private void Name(int first, bool sea)
    {
        string proposed = ProposedName(State.Colonies[first].Name);
        _dialogs.TextInput(_stack, "TRADENAME", proposed, 31, r =>
        {
            if (r.Cancelled || string.IsNullOrWhiteSpace(r.Text)) return;
            string name = r.Text.Trim();
            PickStart(2, second =>
            {
                if (second < 0 || Count >= MaxRoutes) return;
                int index = Count;
                var route = State.TradeRoutes[index];
                route.Name = name;
                route.Kind = (byte)(sea ? 1 : 0);
                route.StopsUsed = 2;
                SetStop(route.Stops[0], first);
                SetStop(route.Stops[1], second);
                H.TradeRouteCount++;
                Edit(index);
            });
        });
    }

    /// <summary>FUN_00028d72: a stop at <paramref name="colony"/> with no cargo.</summary>
    public static void SetStop(TradeRouteStop stop, int colony)
    {
        stop.Colony = (short)colony;
        stop.Data[0] = 0;
    }

    /// <summary>The name FUN_00029a08 proposes: a random TRADENAMES word after the colony name (before it in
    /// French), with " 2", " 3" … appended while another route already has it.</summary>
    private string ProposedName(string colony)
    {
        var names = _dialogs.Text.Section("TRADENAMES")?.Where(l => l.Trim().Length > 0).ToList() ?? [];
        string word = "";
        if (names.Count > 1 && int.TryParse(names[0].Trim(), out int n) && n > 0)
            word = names[Math.Clamp(_game.Session.Random.Next(1, Math.Min(n, names.Count - 1)), 1, names.Count - 1)].Trim();
        string name = _dialogs.Theme.Language == "FRE" ? $"{word} {colony}" : $"{colony} {word}";
        name = name.Trim();
        if (State.TradeRoutes.Take(Count).All(r => r.Name != name)) return name;
        for (int i = 2; ; i++)
        {
            string candidate = $"{name} {i}";
            if (State.TradeRoutes.Take(Count).All(r => r.Name != candidate)) return candidate;
        }
    }

    /// <summary>FUN_0002989a (Edit Trade Route): TRADESELECT, then the editor screen.</summary>
    public void Edit(int route = -1)
    {
        if (route < 0)
        {
            Select("TRADESELECT", Filter.All, _lastEdited, r =>
            {
                if (r >= 0) Edit(r);
            });
            return;
        }
        _lastEdited = route;
        _stack.Push(new TradeRouteScene(this, _game.ReportContext(), State.TradeRoutes[route], route));
    }

    /// <summary>FUN_0002953a's destination list for the editor: the ports a carrier of the route's kind reaches
    /// from the first stop, plus "(Delete Destination)" when the route has more than one stop.</summary>
    internal void PickDestination(TradeRoute route, int row, Action<int> picked)
    {
        bool sea = route.Kind != 0;
        int first = route.Stops[0].Colony;
        var (x, y) = first >= 0 && first < State.Colonies.Count ? (State.Colonies[first].X, State.Colonies[first].Y) : (-1, -1);
        var entries = Ports.Entries(sea, x, y, Player).Select(e => (e.Id, e.Label, false)).ToList();
        int current = row < route.StopsUsed ? route.Stops[row].Colony : -1;
        if (row < route.StopsUsed && route.StopsUsed > 1) entries.Add((PortList.DeleteStop, Label(8), false));
        Ports.Show(_stack, sea ? "SAILPORT" : "TRAVELPLACE", entries,
            current == TradeRouteRunner.EuropeStop ? PortList.Europe : current + 1, picked);
    }

    /// <summary>FUN_000295ea: CARGOLOAD / CARGOUNLOAD at <paramref name="stop"/> with the sixteen goods.</summary>
    internal void PickCargo(bool load, string stop, Action<int> picked)
    {
        _dialogs.Variables.SetString(0, stop);
        var popup = _dialogs.Create(new PopupRequest { Section = load ? "CARGOLOAD" : "CARGOUNLOAD" });
        if (popup == null)
        {
            picked(-1);
            return;
        }
        for (int g = 0; g < 16 && g < _rules.Cargo.Count; g++) PopupParser.AddChoice(popup, _rules.Cargo[g].Name, g + 1);
        popup.Layout();
        _stack.Show(new PopupScene(popup, _dialogs.Renderer), s =>
        {
            int c = s.Result?.Choice ?? -1;
            picked(c is >= 1 and <= 16 ? c - 1 : -1);
        });
    }

    internal void Rename(TradeRoute route, Action done)
    {
        _dialogs.TextInput(_stack, "TRADENAME", route.Name, 31, r =>
        {
            if (!r.Cancelled && !string.IsNullOrWhiteSpace(r.Text)) route.Name = r.Text.Trim();
            done();
        });
    }

    /// <summary>FUN_00028d94: removes stop <paramref name="row"/>; carriers of the route heading to it or a later
    /// stop start over at the first one.</summary>
    internal void DeleteStop(TradeRoute route, int index, int row)
    {
        foreach (var u in OwnCarriers(index))
            if (TradeRouteRunner.StopOf(u) >= row) TradeRouteRunner.SetStop(u, 0);
        for (int i = row; i < route.StopsUsed - 1; i++)
        {
            route.Stops[i].Colony = route.Stops[i + 1].Colony;
            Array.Copy(route.Stops[i + 1].Data, route.Stops[i].Data, TradeRouteStop.Size - 2);
        }
        route.StopsUsed--;
    }

    private IEnumerable<Unit> OwnCarriers(int route) =>
        State.Units.Take(State.Header.UnitCount).Where(u => (int)u.Owner == Player && UnitCargo.Holds(_rules, u) > 0 &&
                                                            TradeRouteRunner.RouteOf(u) == route);

    /// <summary>FUN_00029c68 (Delete Trade Route): TRADEDELETE, SUREDELETE; carriers on it lose their orders and
    /// those on later routes are renumbered.</summary>
    public void Delete()
    {
        Select("TRADEDELETE", Filter.All, -1, route =>
        {
            if (route < 0) return;
            _dialogs.Variables.SetString(0, State.TradeRoutes[route].Name);
            _dialogs.Show(_stack, "SUREDELETE", r =>
            {
                if (r.Choice != 1) return;
                foreach (var u in State.Units.Take(State.Header.UnitCount)
                             .Where(u => (int)u.Owner == Player && UnitCargo.Holds(_rules, u) > 0))
                {
                    int ur = TradeRouteRunner.RouteOf(u);
                    if (ur == route)
                    {
                        u.Specialty = (Job)((byte)u.Specialty & 0xF0);
                        TradeRouteRunner.SetStop(u, 0);
                        if (u.Orders == UnitOrders.TradeRoute) u.Orders = UnitOrders.None;
                    }
                    else if (ur > route) u.Specialty = (Job)(((byte)u.Specialty & 0xF0) | (ur - 1));
                }
                for (int i = route; i < Count - 1; i++) State.TradeRoutes[i] = State.TradeRoutes[i + 1];
                State.TradeRoutes[Count - 1] = new TradeRoute();
                H.TradeRouteCount--;
            });
        });
    }
}
