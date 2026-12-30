using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;
using Colonization.Game.World;

namespace Colonization.Game.Ui.Screens.Map;

/// <summary>
/// FUN_0001f12a: a click on a tile holding a stack of the current player's units (map command 0x300 or the mouse
/// release handler). The stack is put in display order (FUN_00023e10); a lone unit that can still move or has
/// orders is selected at once with its orders cleared. Otherwise a popup (FUN_0001a7ea, gap 0, pad 2, flags
/// 0x82 = icon mode and the selection box) lists up to ten units from the top as icon lines (FUN_0001add8: the
/// unit figure, FUN_00025a02, beside its text; id = line number) with the ICONS frame 0x13 node (FUN_0001af0e).
/// No line is selected at first; '2'/'8' or the pointer select, and a unit with orders is woken (orders cleared)
/// by the first click/key on it. The picked one becomes the active unit (FUN_000242a2), its orders cleared.
/// </summary>
public sealed class UnitStackPopup
{
    /// <summary>At most ten units are listed (0x1f3d6).</summary>
    public const int MaxLines = 10;

    private readonly GameState _state;
    private readonly GameRules _rules;
    private readonly GameLabels _labels;
    private readonly Dialogs _dialogs;
    private readonly UnitStacks _stacks;

    public UnitStackPopup(GameState state, WorldMap map, GameRules rules, GameLabels labels, Dialogs dialogs)
    {
        _state = state;
        _rules = rules;
        _labels = labels;
        _dialogs = dialogs;
        _stacks = new UnitStacks(new UnitContext(state, map, rules, new GameRandom(0)));
    }

    /// <summary>
    /// The 0x1f1f6 loop text: in English (0x7333A == 1) the type name, a space and @NATIONABBREV (0x8056C);
    /// otherwise @NATIONALITY (0x80564), a space and the type name. People (FUN_0004da56 ≥ 0) add " (" + "Expert"
    /// (M4, specialty equal to the type's occupation code) / "None" (M3, specialty 0x1C) / the job name + ")".
    /// </summary>
    public static string Line(GameRules rules, GameLabels labels, Unit u, string language)
    {
        int owner = (int)u.Owner, type = (int)u.Type;
        string name = type < rules.Units.Count ? rules.Units[type].Name : "";
        var nation = owner < rules.Nations.Count ? rules.Nations[owner] : null;
        string text = language == "ENG"
            ? $"{name} {nation?.Abbreviation}"
            : $"{nation?.Nationality} {name}";
        int code = VillageActions.Occupation(u.Type);
        if (code >= 0)
        {
            int spec = (int)u.Specialty;
            string job = spec == code ? Misc(labels, 4)
                : spec == (int)Job.NotApplicable ? Misc(labels, 3)
                : spec < rules.Jobs.Count ? rules.Jobs[spec].Name : "";
            text += $" ({job})";
        }
        return text;
    }

    private static string Misc(GameLabels labels, int i) => i < labels.Misc.Count ? labels.Misc[i] : "";

    /// <summary>The popup of 0x1f1ba..0x1f3ea for the stack from <paramref name="head"/> (not yet laid out).</summary>
    internal Popup Build(int head, Action<Surface, int, int, int>? drawUnit, out List<int> units)
    {
        var popup = new Popup(_dialogs.Theme, PopupFlags.IconMode | PopupFlags.KeyUsed)
        {
            Gap = 0,
            IconPad = 2,
            IconDrawer = drawUnit,
            FrameIcon = 0x13,
        };
        popup.WakeIcon = u =>
        {
            var unit = _state.Units[u];
            if (unit.Orders == UnitOrders.None) return false;
            unit.Orders = UnitOrders.None;
            return true;
        };
        units = [];
        for (int u = head; u >= 0 && units.Count < MaxLines; u = _stacks.Next(u))
        {
            units.Add(u);
            popup.AddIconLine(u, Line(_rules, _labels, _state.Units[u], _dialogs.Theme.Language), units.Count);
        }
        return popup;
    }

    /// <summary>
    /// Runs the selection for (x, y): false when there is no stack of <paramref name="player"/> there. Otherwise
    /// <paramref name="picked"/> receives the chosen unit (orders already cleared), or is not called when cancelled.
    /// </summary>
    /// <param name="drawUnit">FUN_00025a02 at size 0x10, 100 %: draws unit (index) at (x, y).</param>
    public bool Show(SceneStack stack, int x, int y, int player, Action<int> picked,
        Action<Surface, int, int, int>? drawUnit = null)
    {
        int head = _stacks.At(x, y);
        if (head < 0 || (int)_state.Units[head].Owner != player) return false;
        _stacks.Sort(head);
        head = _stacks.Head(head);
        var top = _state.Units[head];
        if (top.Link1A < 0 && (_stacks.CanActivate(head) || top.Orders != UnitOrders.None))
        {
            top.Orders = UnitOrders.None;
            picked(head);
            return true;
        }
        var popup = Build(head, drawUnit, out var units);
        popup.Layout();
        stack.Show(new PopupScene(popup, _dialogs.Renderer), s =>
        {
            int choice = s.Result?.Choice ?? -1;
            if (choice < 1 || choice > units.Count) return;
            int unit = units[choice - 1];
            _state.Units[unit].Orders = UnitOrders.None;
            picked(unit);
        });
        return true;
    }
}
