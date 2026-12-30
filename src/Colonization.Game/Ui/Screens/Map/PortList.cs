using Colonization.Game.Engine;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.World;

namespace Colonization.Game.Ui.Screens.Map;

/// <summary>
/// FUN_0002893a / FUN_000287e0 / FUN_0001f4ac: the destination list of "Go to Port" / "Go to Place". Ships get
/// SAILPORT with Europe first (when the ship's water reaches the high seas of the east edge) and the player's
/// coastal colonies on the same water; land units get TRAVELPLACE with the colonies on their continent. The colony
/// the unit is in is shown disabled for ships and left out for land units. More than ten colonies are paged with
/// "(More)" entries.
/// </summary>
public sealed class PortList
{
    /// <summary>Choice id of Europe (the home port line).</summary>
    public const int Europe = 999;
    /// <summary>Choice id of "(Delete Destination)" in the trade-route editor (FUN_0002953a).</summary>
    public const int DeleteStop = 1000;
    public const int PageSize = 10;
    private const int PrevPage = 0x3e5, NextPage = 0x3e6;

    private readonly GameState _state;
    private readonly WorldMap _map;
    private readonly GameRules _rules;
    private readonly GameLabels _labels;
    private readonly Dialogs _dialogs;

    public PortList(GameState state, WorldMap map, GameRules rules, GameLabels labels, Dialogs dialogs)
    {
        _state = state;
        _map = map;
        _rules = rules;
        _labels = labels;
        _dialogs = dialogs;
    }

    public static bool IsShip(int type) => type is >= 0x0D and <= 0x12;

    /// <summary>The water area a ship sails on (off the map: the high seas of the east edge).</summary>
    private int ShipArea(int x, int y)
    {
        if (!_map.InBounds(x, y)) return _map.Area(_map.Width - 2, 1);
        if (_state.Colonies.Any(c => c.X == x && c.Y == y) && TileQueries.TouchesWater(_map, x, y, out int wx, out int wy))
            return _map.Area(wx, wy);
        return _map.Area(x, y);
    }

    /// <summary>The destinations of <paramref name="unit"/>: (choice id, label, disabled).</summary>
    public List<(int Id, string Label, bool Disabled)> Entries(int unit, int player)
    {
        var u = _state.Units[unit];
        return Entries(IsShip((int)u.Type), u.X, u.Y, player);
    }

    /// <summary>The destinations of a ship (or a land unit) at (x, y); off the map is the high seas. FUN_00029e1e
    /// makes a stand-in unit of the trade route's kind at its first stop for the editor's list.</summary>
    public List<(int Id, string Label, bool Disabled)> Entries(bool ship, int x, int y, int player)
    {
        var list = new List<(int, string, bool)>();
        int area = ship ? ShipArea(x, y) : _map.InBounds(x, y) ? _map.Area(x, y) : -1;
        if (ship && area == _map.Area(_map.Width - 2, 1) && player is >= 0 && player < _rules.Nations.Count)
        {
            var n = _rules.Nations[player];
            list.Add((Europe, $"{n.HomePort} ({n.Country})", false));
        }
        for (int i = 0; i < _state.Colonies.Count; i++)
        {
            var c = _state.Colonies[i];
            if ((int)c.Owner != player) continue;
            bool here = c.X == x && c.Y == y;
            if (ship)
            {
                if (!TileQueries.TouchesWater(_map, c.X, c.Y, out int wx, out int wy) || _map.Area(wx, wy) != area) continue;
                list.Add((i + 1, c.Name, here));
            }
            else
            {
                if (here || _map.Area(c.X, c.Y) != area) continue;
                list.Add((i + 1, c.Name, false));
            }
        }
        return list;
    }

    /// <summary>Shows the list; <paramref name="picked"/> gets <see cref="Europe"/> or a colony index (−1 = cancelled).</summary>
    public void Show(SceneStack stack, int unit, int player, Action<int> picked)
    {
        var entries = Entries(unit, player);
        string section = IsShip((int)_state.Units[unit].Type) ? "SAILPORT" : "TRAVELPLACE";
        ShowPage(stack, section, entries, 0, picked);
    }

    /// <summary>Shows <paramref name="entries"/> under <paramref name="section"/>, paged like the port list;
    /// <paramref name="selected"/> is highlighted. <paramref name="picked"/> gets an entry id's colony index,
    /// <see cref="Europe"/>, <see cref="DeleteStop"/> or −1.</summary>
    public void Show(SceneStack stack, string section, List<(int Id, string Label, bool Disabled)> entries, int selected,
        Action<int> picked) => ShowPage(stack, section, entries, 0, picked, selected);

    private void ShowPage(SceneStack stack, string section, List<(int Id, string Label, bool Disabled)> entries, int page,
        Action<int> picked, int selected = -1)
    {
        var popup = _dialogs.Create(new PopupRequest { Section = section });
        if (popup == null)
        {
            picked(-1);
            return;
        }
        // Europe stays on every page; the colonies are paged.
        var europe = entries.Where(e => e.Id == Europe).ToList();
        var delete = entries.Where(e => e.Id == DeleteStop).ToList();
        var colonies = entries.Where(e => e.Id is not (Europe or DeleteStop)).ToList();
        int pages = Math.Max(1, (colonies.Count + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 0, pages - 1);
        string more = _labels.ColonyTitle.Count > 6 ? _labels.ColonyTitle[6] : "(More)";
        if (pages > 1 && page > 0) PopupParser.AddChoice(popup, more, PrevPage);
        foreach (var e in europe) PopupParser.AddChoice(popup, e.Label, e.Id);
        foreach (var e in colonies.Skip(page * PageSize).Take(PageSize))
            PopupParser.AddChoice(popup, e.Label, e.Id).Disabled = e.Disabled;
        if (pages > 1 && page < pages - 1) PopupParser.AddChoice(popup, more, NextPage);
        foreach (var e in delete) PopupParser.AddChoice(popup, e.Label, e.Id);
        popup.Selected = popup.Choices.FirstOrDefault(c => c.Index == selected && !c.Disabled) ??
                         popup.Choices.FirstOrDefault(c => !c.Disabled);
        popup.Layout();
        stack.Show(new PopupScene(popup, _dialogs.Renderer), s =>
        {
            int choice = s.Result?.Choice ?? -1;
            if (choice == PrevPage) ShowPage(stack, section, entries, page - 1, picked, selected);
            else if (choice == NextPage) ShowPage(stack, section, entries, page + 1, picked, selected);
            else if (choice is Europe or DeleteStop) picked(choice);
            else if (choice >= 1 && choice <= _state.Colonies.Count) picked(choice - 1);
            else picked(-1);
        });
    }
}
