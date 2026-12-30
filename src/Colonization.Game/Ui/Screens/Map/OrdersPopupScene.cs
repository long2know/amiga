using Colonization.Game.Engine;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.Map;

/// <summary>
/// DEVIATION (touch): the long-press context popup. The Amiga picks unit orders from the ORDERS drop-down with the
/// right button held; on touch screens a long-press opens this list of the same items (linked, with their enabled
/// state from FUN_0001df04) next to the unit instead. Picking one raises <see cref="Picked"/> with the item id.
/// </summary>
// Anchored to the map, so it lays out on the whole (possibly wide) screen.
public sealed class OrdersPopupScene : Scene, IWideScene
{
    private const int RowPad = 2, Margin = 6;
    private readonly UiTheme _theme;
    private readonly PopupRenderer _renderer;
    private readonly List<MenuItem> _items;
    private readonly Rect _box;
    private int _hot = -1;

    public OrdersPopupScene(UiTheme theme, IEnumerable<MenuItem> items, int anchorX, int anchorY,
        int screenWidth = Surface.ScreenWidth)
    {
        _theme = theme;
        _renderer = new PopupRenderer(theme);
        _items = items.Where(i => !i.IsSeparator && !i.Hidden && !i.Unlinked).ToList();
        var font = theme.SmallFont;
        int w = Margin * 2 + (_items.Count == 0 ? 40 : _items.Max(i => font.Measure(i.Label)));
        int h = Margin * 2 + _items.Count * RowHeight;
        int x = Math.Clamp(anchorX + 8, 0, screenWidth - w);
        int y = Math.Clamp(anchorY - h / 2, MenuBar.BarHeight, Surface.ScreenHeight - h);
        _box = new Rect(x, y, w, h);
    }

    public IReadOnlyList<MenuItem> Items => _items;
    public Rect Bounds => _box;
    public int RowHeight => _theme.SmallFont.Height + RowPad;

    /// <summary>Raised with the chosen item; not raised when the popup is dismissed.</summary>
    public event Action<MenuItem>? Picked;

    /// <summary>The orders as touch choices; <see cref="GameKeys.Choice"/>(i) picks item i.</summary>
    public override ChoiceList? Choices => IsFinished ? null
        : new ChoiceList("Orders", _items.Take(GameKeys.MaxChoices).Select(i => new Choice(i.Label, i.Enabled)).ToList(), _hot);

    public Rect RowBounds(int i) => new(_box.X + 3, _box.Y + Margin + i * RowHeight - 1, _box.W - 6, RowHeight);

    public override void Update(InputState input, TimeSpan dt)
    {
        while (input.TryReadKey(out int key))
        {
            if (GameKeys.ChoiceIndex(key) is var pick and >= 0)
            {
                if (pick < _items.Count && _items[pick].Enabled) Close(_items[pick]);
            }
            else if ((key = GameKeys.ToKeypad(key)) is GameKeys.Escape or GameKeys.Menu) Close(null);
            else if (key is '8' or '2' && _items.Count > 0)
            {
                for (int n = 0, i = _hot; n < _items.Count; n++)
                {
                    i = key == '2' ? (i + 1) % _items.Count : ((i < 0 ? _items.Count : i) - 1 + _items.Count) % _items.Count;
                    if (_items[i].Enabled)
                    {
                        _hot = i;
                        break;
                    }
                }
            }
            else if (key is GameKeys.Enter or GameKeys.Space && _hot >= 0) Close(_items[_hot]);
            else
            {
                int k = key is >= 'a' and <= 'z' ? key - 0x20 : key;
                var hit = _items.FirstOrDefault(i => i.Enabled && i.CommandKey != '\0' && i.CommandKey == k);
                if (hit != null) Close(hit);
            }
            if (IsFinished) return;
        }
        if (input.WasPressed(MouseButtons.Left) || input.WasReleased(MouseButtons.Left))
        {
            int row = RowAt(input.MouseX, input.MouseY);
            _hot = row;
            if (input.WasReleased(MouseButtons.Left) && row >= 0) Close(_items[row]);
            else if (input.WasPressed(MouseButtons.Left) && !_box.Contains(input.MouseX, input.MouseY)) Close(null);
        }
        else if (input.WasPressed(MouseButtons.Right)) Close(null);
    }

    private int RowAt(int x, int y)
    {
        for (int i = 0; i < _items.Count; i++)
            if (_items[i].Enabled && RowBounds(i).Contains(x, y)) return i;
        return -1;
    }

    private void Close(MenuItem? item)
    {
        Finish();
        if (item != null) Picked?.Invoke(item);
    }

    public override void Render(Surface s)
    {
        _renderer.DrawFrame(s, _box.X, _box.Y, _box.W, _box.H, UiPens.WoodBackground);
        var font = _theme.SmallFont;
        for (int i = 0; i < _items.Count; i++)
        {
            var r = RowBounds(i);
            if (i == _hot) s.FillRect(r.X, r.Y, r.W, r.H, _theme.Color(_theme.Pens.Selection));
            int pen = _items[i].Enabled ? _theme.Pens.Text : _theme.Pens.Disabled;
            font.Draw(s, _items[i].Label, _box.X + Margin, r.Y + 1, _theme.Color(pen));
        }
    }
}
