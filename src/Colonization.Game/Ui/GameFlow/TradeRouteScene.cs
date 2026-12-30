using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic.Europe;
using Colonization.Game.State;
using Colonization.Game.Ui.Screens.Map;
using Colonization.Game.Ui.Screens.Reports;

namespace Colonization.Game.Ui.GameFlow;

/// <summary>
/// FUN_0002989a / FUN_00029162: the EDIT TRADE ROUTE window (0x138 × 0xaa at (0, 0x14) on the woodtile screen). It
/// shows the route name and type, then up to four rows of destination, unload cargo and load cargo between lines at
/// y 0x3d + 20n. FUN_00029820 handles clicks: the name line renames (TRADENAME); a row's destination column picks
/// or deletes the stop (FUN_0002953a; the row after the last adds one); its cargo columns remove the clicked goods
/// icon or add goods (FUN_00029690, six at most). Enter, Esc or Continue close the editor.
/// </summary>
public sealed class TradeRouteScene : ReportScene
{
    public const int RowTop = 0x3d, RowPitch = 0x14, Rows = TradeRoute.StopCount;
    public const int DestinationX = 10, UnloadX = 0x7d, LoadX = 0xd0;
    private const int UnloadColumn = 0x72, LoadColumn = 0xc5, MaxGoods = 6, NameY = 0x19;

    private readonly TradeRouteEditor _editor;
    private readonly TradeRoute _route;
    private readonly int _index;
    private bool _waiting;

    public TradeRouteScene(TradeRouteEditor editor, ReportContext context, TradeRoute route, int index)
        : base(context, context.Labels.Route.Count > 0 ? context.Labels.Route[0] : "EDIT TRADE ROUTE")
    {
        _editor = editor;
        _route = route;
        _index = index;
    }

    public override int PageCount => 1;

    private string Label(int i) => i < Context.Labels.Route.Count ? Context.Labels.Route[i] : "";

    private static int Count(TradeRouteStop s, bool load) => load ? TradeRouteRunner.LoadCount(s) : TradeRouteRunner.UnloadCount(s);

    private static int GoodsAt(TradeRouteStop s, bool load, int i) =>
        load ? TradeRouteRunner.LoadGoods(s, i) : TradeRouteRunner.UnloadGoods(s, i);

    /// <summary>FUN_00028cc8: the unload (low) or load (high) count nibble of +2.</summary>
    private static void SetCount(TradeRouteStop s, bool load, int n) =>
        s.Data[0] = load ? (byte)((s.Data[0] & 0x0F) | (n << 4)) : (byte)((s.Data[0] & 0xF0) | (n & 0x0F));

    /// <summary>FUN_00028d2e: goods nibble i of the unload (+6) or load (+3) list.</summary>
    private static void SetGoods(TradeRouteStop s, bool load, int i, int goods)
    {
        int at = (load ? 1 : 4) + (i >> 1);
        s.Data[at] = (i & 1) != 0 ? (byte)((s.Data[at] & 0x0F) | (goods << 4)) : (byte)((s.Data[at] & 0xF0) | (goods & 0x0F));
    }

    private int IconWidth(int goods) => Draw.IconWidth(0x17 + goods);

    protected override void DrawPage(Surface s, int page)
    {
        int fh = Fh;
        int x = DestinationX;
        x += Draw.Text(s, $"{Label(1)} ", DestinationX, NameY, 15) - DestinationX;
        Draw.Text(s, _route.Name, Math.Max(x, 0x50), NameY, 15);
        int typeY = fh + 0x1b;
        Draw.Text(s, Label(2), DestinationX, typeY, 15);
        Draw.Text(s, Label(_route.Kind != 0 ? 3 : 4), 0x50, typeY, 15);
        int headY = 0x37 - fh;
        Draw.Text(s, Label(5), DestinationX, headY, 15);
        Draw.Text(s, Label(6), UnloadX, headY, 15);
        Draw.Text(s, Label(7), LoadX, headY, 15);
        for (int i = 0; i <= Rows; i++) Draw.HLine(s, 2, 0x135, RowTop + i * RowPitch, 15);
        Draw.VLine(s, UnloadX - 4, RowTop, RowTop + Rows * RowPitch, 15);
        Draw.VLine(s, LoadX - 4, RowTop, RowTop + Rows * RowPitch, 15);
        for (int r = 0; r < _route.StopsUsed && r < Rows; r++)
        {
            var stop = _route.Stops[r];
            int y = RowTop + r * RowPitch;
            Draw.Text(s, $"{r + 1}. {_editor.StopName(stop.Colony)}", DestinationX, y + 8 - fh / 2, 15);
            foreach (bool load in new[] { false, true })
            {
                int ix = load ? LoadX : UnloadX;
                for (int i = 0; i < Count(stop, load); i++)
                {
                    int g = GoodsAt(stop, load, i);
                    Draw.Icon(s, 0x17 + g, ix, y + 2);
                    ix += IconWidth(g) + 2;
                }
            }
        }
    }

    protected override bool Key(int key)
    {
        if (key is GameKeys.Enter or GameKeys.Escape) Finish();
        return true;
    }

    protected override bool Click(int x, int y)
    {
        if (_waiting || Stack == null) return true;
        if (y >= RowTop && y < RowTop + Rows * RowPitch)
        {
            int row = Math.Min((y - RowTop) / RowPitch, Rows - 1);
            if (x <= UnloadColumn) Destination(row);
            else Cargo(row, x > LoadColumn, x);
            return true;
        }
        if (y >= NameY && y < Fh * 2 + 0x1d)
        {
            _waiting = true;
            _editor.Rename(_route, () => _waiting = false);
            return true;
        }
        if (y > 0xa9) Finish();
        return true;
    }

    /// <summary>FUN_0002953a.</summary>
    private void Destination(int row)
    {
        bool adding = row >= _route.StopsUsed;
        if (adding && _route.StopsUsed >= Rows) return;
        if (adding) row = _route.StopsUsed;
        _waiting = true;
        _editor.PickDestination(_route, row, picked =>
        {
            _waiting = false;
            if (picked < 0) return;
            int colony = picked == PortList.Europe ? TradeRouteRunner.EuropeStop : picked;
            if (picked == PortList.DeleteStop)
            {
                if (!adding) _editor.DeleteStop(_route, _index, row);
                return;
            }
            if (adding)
            {
                TradeRouteEditor.SetStop(_route.Stops[row], colony);
                _route.StopsUsed++;
            }
            else _route.Stops[row].Colony = (short)colony;
        });
    }

    /// <summary>FUN_00029690.</summary>
    private void Cargo(int row, bool load, int x)
    {
        if (row >= _route.StopsUsed) return;
        var stop = _route.Stops[row];
        int count = Count(stop, load);
        int hit = -1, ix = load ? LoadX : UnloadX;
        for (int i = 0; i < count && hit < 0; i++)
        {
            ix += IconWidth(GoodsAt(stop, load, i)) + 2;
            if (x < ix) hit = i;
        }
        if (hit >= 0)
        {
            for (int i = hit; i < count - 1; i++) SetGoods(stop, load, i, GoodsAt(stop, load, i + 1));
            SetCount(stop, load, count - 1);
            return;
        }
        if (count >= MaxGoods) return;
        _waiting = true;
        _editor.PickCargo(load, _editor.StopName(stop.Colony), goods =>
        {
            _waiting = false;
            if (goods < 0) return;
            SetGoods(stop, load, count, goods);
            SetCount(stop, load, count + 1);
        });
    }
}
