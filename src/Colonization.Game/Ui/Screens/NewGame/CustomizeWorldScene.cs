using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Rules;
using Colonization.Game.Ui.Framework;
using Colonization.Game.World;

namespace Colonization.Game.Ui.Screens.NewGame;

/// <summary>
/// hunk54 FUN_0003591c, "CUSTOMIZE New World": a 4×3 grid of pictures (Customiz.pik, palette 0x81b1c)
/// where each column is one world option (words 0x77944.., land mass / temperature / climate / age) and
/// the row its value. The original opens window type 3 at (7, 13) with an inner size of 0x133×0xae plus
/// the Continue gadget (FUN_0001891e(0x13300ae), title Misc[160] = 0x80af4), then blits the whole
/// 320×200 picture over the screen (FUN_00014c38), which hides the window frame and its gadget; the
/// gadget still answers clicks. The selected cell of each column gets a 0xE5 frame and two labels
/// (FUN_00035680). The cursor column is DAT_00081e1c.
/// </summary>
public sealed class CustomizeWorldScene : Scene
{
    public const int Columns = 4, Rows = 3;
    /// <summary>Selection frame and label colour (0x3570a / 0x3589a).</summary>
    public const byte FramePen = 0xE5;
    /// <summary>Label outline colour (pen 0 passed to FUN_000254f4).</summary>
    public const byte OutlinePen = 0;
    /// <summary>Cell size for the hit test and the label centring (0x48 × 0x30).</summary>
    public const int CellWidth = 0x48, CellHeight = 0x30;
    /// <summary>Misc[] index of the window title (0x80af4) and the first column / value labels (0x80ad4 / 0x80adc).</summary>
    public const int TitleMisc = 160, ColumnMisc = 144, ValueMisc = 148;

    /// <summary>Content rectangle of the window opened by FUN_0001891e(0x13300ae) at (7, 13): 0x133 × (0xae + Continue gadget).</summary>
    public static readonly Rect Content = new(7, 13, 0x133, 0xae + IntuitionWindow.FontHeight + 4);

    private static readonly ContextAction[] Actions =
    [
        new("Continue", GameKeys.Enter),
        new("Cancel", GameKeys.Escape),
    ];

    private readonly IndexedImage _picture;
    private readonly Palette _palette;
    private readonly BitmapFont _font;
    private readonly GameLabels _labels;
    private readonly int[] _values;

    /// <param name="values">Initial values of words 0x77944.. (the menu sets all five to 1 before calling it).</param>
    public CustomizeWorldScene(GameAssets assets, UiTheme theme, GameLabels labels, IReadOnlyList<int>? values = null)
    {
        _picture = assets.Picture("Customiz").Image;
        _palette = assets.Palette("Customiz.pik");
        _font = theme.SmallFont;
        _labels = labels;
        _values = [1, 1, 1, 1, 1];
        if (values != null)
            for (int i = 0; i < Math.Min(values.Count, _values.Length); i++) _values[i] = values[i];
        Window = IntuitionWindow.Outer(Content, titled: true);
    }

    public override bool IsOpaque => true;
    public override Palette? Palette => _palette;
    public override IReadOnlyList<ContextAction> ContextActions => Actions;

    /// <summary>The (hidden) window rectangle; its Continue gadget still ends the screen.</summary>
    public Rect Window { get; }

    /// <summary>Column under the keyboard cursor (DAT_00081e1c).</summary>
    public int Cursor { get; private set; }

    /// <summary>True when closed with Esc (FUN_0003591c returns 1: back to the menu).</summary>
    public bool Cancelled { get; private set; }

    /// <summary>Current values of the five option words (only the first four are shown).</summary>
    public IReadOnlyList<int> Values => _values;

    /// <summary>The chosen world (words 0x77944..0x7794c).</summary>
    public WorldOptions Options => new()
    {
        LandMass = _values[0], LandForm = _values[1], Temperature = _values[2], Climate = _values[3], Erosion = _values[4],
    };

    /// <summary>hunk55_start (0x35638): top-left of the picture cell for (column, value).</summary>
    public static (int X, int Y) CellOrigin(int column, int value) => (column * 0x4C + 10, value * 0x3C + 15);

    /// <summary>Cell under a screen point, or null (the click loop at 0x35b9a, FUN_00026eee).</summary>
    public static (int Column, int Value)? CellAt(int x, int y)
    {
        for (int c = 0; c < Columns; c++)
            for (int v = 0; v < Rows; v++)
            {
                var (cx, cy) = CellOrigin(c, v);
                if (x >= cx && x < cx + CellWidth && y >= cy && y < cy + CellHeight) return (c, v);
            }
        return null;
    }

    /// <summary>The hidden Continue gadget (IntuitionWindow.ContinueGadget of the window).</summary>
    public Rect ContinueGadget => IntuitionWindow.ContinueGadget(Window);

    public override void Update(InputState input, TimeSpan dt)
    {
        while (input.TryReadKey(out int key))
        {
            switch (GameKeys.ToKeypad(key))
            {
                case GameKeys.Backspace:
                case '4':
                    Cursor = (Cursor + 3) % Columns;
                    break;
                case GameKeys.Tab:
                case '6':
                    Cursor = (Cursor + 1) % Columns;
                    break;
                case GameKeys.Space:
                case '2':
                    _values[Cursor] = (_values[Cursor] + 1) % Rows;
                    break;
                case '8':
                    _values[Cursor] = (_values[Cursor] + 2) % Rows;
                    break;
                case GameKeys.Enter:
                    Finish();
                    return;
                case GameKeys.Escape:
                    Cancelled = true;
                    Finish();
                    return;
            }
        }
        if (input.WasPressed(MouseButtons.Left))
        {
            if (CellAt(input.MouseX, input.MouseY) is var (c, v))
            {
                Cursor = c;
                _values[c] = v;
            }
            else if (ContinueGadget.Contains(input.MouseX, input.MouseY))
                Finish();
        }
    }

    public override void Render(Surface s)
    {
        s.Clear(0);
        s.Blit(_picture, 0, 0);
        for (int c = 0; c < Columns; c++) DrawSelection(s, c, _values[c]);
    }

    /// <summary>FUN_00035680 for the selected value of a column: frame plus the two outlined labels.</summary>
    private void DrawSelection(Surface s, int column, int value)
    {
        if (value < 0 || value >= Rows) return;
        var (x, y) = CellOrigin(column, value);
        // FUN_000148ec(x-2, y-2, x+0x49, y+0x31): inclusive corners.
        s.DrawRect(x - 2, y - 2, 0x49 + 3, 0x31 + 3, FramePen);
        string title = Label(ColumnMisc + column) + ":";
        int ty = y - _font.Height + 0x17;
        OutlinedCentred(s, title, x, ty);
        OutlinedCentred(s, Label(ValueMisc + column * 3 + value), x, y + 0x19);
    }

    private string Label(int misc) => misc < _labels.Misc.Count ? _labels.Misc[misc] : "";

    /// <summary>FUN_000254f4 ×5: text centred in 0x48 pixels drawn at ±1 in pen 0, then in 0xE5.</summary>
    private void OutlinedCentred(Surface s, string text, int x, int y)
    {
        int tx = x + (CellWidth - _font.Measure(text)) / 2;
        _font.Draw(s, text, tx + 1, y, OutlinePen);
        _font.Draw(s, text, tx - 1, y, OutlinePen);
        _font.Draw(s, text, tx, y - 1, OutlinePen);
        _font.Draw(s, text, tx, y + 1, OutlinePen);
        _font.Draw(s, text, tx, y, FramePen);
    }
}
