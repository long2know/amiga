using Colonization.Formats.Graphics;
using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Framework;

/// <summary>
/// The 3×3 tool window of hunk11 (FUN_00017d4c, gadgets 2..10): eight direction arrows around a centre
/// button, 17×15 cells drawn from ToolIcons.dat (or ToolIcons2.dat when DAT_0007379e ≠ 1); image n is
/// the normal state and n+9 the pressed state. Pressing a cell shows it pressed; releasing over the same
/// cell fires it (Intuition GADGIMMEDIATE/RELVERIFY), which is also how a tap works. On GADGETUP
/// (FUN_00017564) the original pushes the gadget code into the 10-entry key ring buffer
/// (FUN_00019474, DAT_00079e8a), so the codes reach the game as keys read by FUN_0001334a/FUN_00013362.
/// The map loop FUN_000202d0 turns 0x52f/0x530/0x531/0x535/0x539/0x538/0x537/0x533 into directions
/// 7/0/1/2/3/4/5/6 — the same as keypad 7/8/9/6/3/2/1/4 — and the colony screens FUN_0006b992/FUN_00071c4c
/// read them likewise; the centre cell pushes 'W' (Wait). <see cref="Pressed"/> reports both the code and
/// the keypad key with the same meaning so screens handle it like keyboard movement.
/// </summary>
public sealed class ToolPad
{
    public const int CellWidth = 17, CellHeight = 15;

    /// <summary>Gadget table (cell offset, original code, keypad key) in gadget order 2..10.</summary>
    public static readonly IReadOnlyList<(int X, int Y, int Code, int Key)> Cells =
    [
        (0, 0, 0x52f, '7'),
        (17, 0, 0x530, '8'),
        (34, 0, 0x531, '9'),
        (34, 15, 0x535, '6'),
        (34, 30, 0x539, '3'),
        (17, 30, 0x538, '2'),
        (0, 30, 0x537, '1'),
        (0, 15, 0x533, '4'),
        (17, 15, 'W', 'W'),
    ];

    private readonly IReadOnlyList<IndexedImage> _icons;
    private int _down = -1;
    private bool _over;

    public ToolPad(IReadOnlyList<IndexedImage> icons, int x, int y)
    {
        _icons = icons;
        X = x;
        Y = y;
    }

    public int X { get; set; }
    public int Y { get; set; }
    public Rect Bounds => new(X, Y, 3 * CellWidth, 3 * CellHeight);

    /// <summary>Raised with (original gadget code, keypad key) when a cell is activated.</summary>
    public event Action<int, int>? Pressed;

    public int CellAt(int x, int y)
    {
        for (int i = 0; i < Cells.Count; i++)
            if (new Rect(X + Cells[i].X, Y + Cells[i].Y, CellWidth, CellHeight).Contains(x, y)) return i;
        return -1;
    }

    /// <summary>Returns true when the pointer interaction belonged to the pad.</summary>
    public bool Update(InputState input)
    {
        int hit = CellAt(input.MouseX, input.MouseY);
        if (input.WasPressed(MouseButtons.Left) && hit >= 0) _down = hit;
        if (_down < 0) return false;
        _over = hit == _down;
        if (input.WasReleased(MouseButtons.Left) || !input.IsHeld(MouseButtons.Left))
        {
            int fired = _down;
            _down = -1;
            if (hit == fired) Pressed?.Invoke(Cells[fired].Code, Cells[fired].Key);
        }
        return true;
    }

    public void Render(Surface s)
    {
        for (int i = 0; i < Cells.Count; i++)
        {
            int img = i + (i == _down && _over ? 9 : 0);
            if (img < _icons.Count) s.Blit(_icons[img], X + Cells[i].X, Y + Cells[i].Y);
        }
    }
}
