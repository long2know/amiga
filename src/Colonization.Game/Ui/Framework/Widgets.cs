using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Framework;

/// <summary>
/// A scrolling list in the popup style (choice rows drawn like FUN_0001b768: selection bar in the
/// selection pen, text in the popup font) for lists longer than a popup can show. Operable by every
/// input: tap/click a row to select and activate it; drag (finger or mouse) or the wheel scrolls; the
/// ▲/▼ buttons on the right page; keys 8/2 (cursor keys) move, PgUp/PgDn page, Enter/Space activate,
/// Esc cancels.
/// </summary>
public sealed class ScrollList
{
    public const int ArrowWidth = 9;

    private readonly PopupRenderer _renderer;
    private int _dragAccum;
    private bool _dragged;
    private int _armed = -1;

    public ScrollList(PopupRenderer renderer, Rect bounds, IReadOnlyList<string> items, BitmapFont? font = null)
    {
        _renderer = renderer;
        Bounds = bounds;
        Items = items;
        Font = font ?? renderer.Theme.Font;
    }

    public Rect Bounds { get; set; }
    public IReadOnlyList<string> Items { get; set; }
    public BitmapFont Font { get; }
    public int RowHeight => Font.Height + 2;
    public int VisibleRows => Math.Max(1, (Bounds.H - 4) / RowHeight);
    public int Selected { get; set; }
    public int Top { get; private set; }
    public bool Framed { get; set; } = true;

    /// <summary>Raised with the index when a row is activated.</summary>
    public event Action<int>? Activated;
    /// <summary>Raised on Esc.</summary>
    public event Action? Cancelled;

    private Rect ListArea => new(Bounds.X + 3, Bounds.Y + 2, Bounds.W - 6 - ArrowWidth, Bounds.H - 4);
    public Rect UpArrow => new(Bounds.Right - 3 - ArrowWidth, Bounds.Y + 3, ArrowWidth, ArrowWidth);
    public Rect DownArrow => new(Bounds.Right - 3 - ArrowWidth, Bounds.Bottom - 3 - ArrowWidth, ArrowWidth, ArrowWidth);

    public void ScrollTo(int top) => Top = Math.Clamp(top, 0, Math.Max(0, Items.Count - VisibleRows));

    public void EnsureVisible(int index)
    {
        if (index < Top) ScrollTo(index);
        else if (index >= Top + VisibleRows) ScrollTo(index - VisibleRows + 1);
    }

    public int RowAt(int x, int y)
    {
        if (!ListArea.Contains(x, y)) return -1;
        int i = Top + (y - ListArea.Y) / RowHeight;
        return i < Items.Count ? i : -1;
    }

    /// <summary>Processes pointer, wheel and keys; returns true when the input was over the list.</summary>
    public bool Update(InputState input, bool readKeys = true)
    {
        int x = input.MouseX, y = input.MouseY;
        bool over = Bounds.Contains(x, y);
        if (over && input.Scroll != 0) ScrollTo(Top + input.Scroll);
        if (input.WasPressed(MouseButtons.Left) && over)
        {
            _dragged = false;
            _dragAccum = 0;
            if (UpArrow.Contains(x, y)) ScrollTo(Top - VisibleRows);
            else if (DownArrow.Contains(x, y)) ScrollTo(Top + VisibleRows);
            else
            {
                _armed = RowAt(x, y);
                if (_armed >= 0) Selected = _armed;
            }
        }
        if (_armed >= 0 && input.IsHeld(MouseButtons.Left) && input.IsDragging)
        {
            _dragged = true;
            _dragAccum -= input.DeltaY;
            int rows = _dragAccum / RowHeight;
            if (rows != 0)
            {
                ScrollTo(Top + rows);
                _dragAccum -= rows * RowHeight;
            }
        }
        if (input.WasReleased(MouseButtons.Left) && _armed >= 0)
        {
            int row = RowAt(x, y);
            if (!_dragged && row == _armed) Activated?.Invoke(row);
            _armed = -1;
        }
        if (readKeys)
            while (input.TryReadKey(out int key))
                HandleKey(key);
        return over;
    }

    public void HandleKey(int key)
    {
        if (Items.Count == 0) return;
        switch (GameKeys.ToKeypad(key))
        {
            case '2': Selected = Math.Min(Items.Count - 1, Selected + 1); break;
            case '8': Selected = Math.Max(0, Selected - 1); break;
            case '3': Selected = Math.Min(Items.Count - 1, Selected + VisibleRows); break;
            case '9': Selected = Math.Max(0, Selected - VisibleRows); break;
            case '7': Selected = 0; break;
            case '1': Selected = Items.Count - 1; break;
            case GameKeys.Enter or GameKeys.Space: Activated?.Invoke(Selected); return;
            case GameKeys.Escape: Cancelled?.Invoke(); return;
            default: return;
        }
        EnsureVisible(Selected);
    }

    public void Render(Surface s)
    {
        var theme = _renderer.Theme;
        if (Framed) _renderer.DrawFrame(s, Bounds.X - 1, Bounds.Y - 1, Bounds.W + 2, Bounds.H + 2, UiPens.WoodBackground);
        var area = ListArea;
        var old = s.Clip;
        s.Clip = old.Intersect(area);
        for (int r = 0; r < VisibleRows && Top + r < Items.Count; r++)
        {
            int i = Top + r;
            int y = area.Y + r * RowHeight;
            if (i == Selected) s.FillRect(area.X, y, area.W, RowHeight, theme.Color(theme.Pens.Selection));
            _renderer.DrawMarkup(s, Font, Items[i], area.X + 2, y + 1, false);
        }
        s.Clip = old;
        DrawArrow(s, UpArrow, up: true, Top > 0);
        DrawArrow(s, DownArrow, up: false, Top + VisibleRows < Items.Count);
    }

    private void DrawArrow(Surface s, Rect r, bool up, bool enabled)
    {
        var theme = _renderer.Theme;
        byte c = theme.Color(enabled ? theme.Pens.Text : theme.Pens.Disabled);
        s.DrawRect(r.X, r.Y, r.W, r.H, theme.Color(theme.Pens.FrameDark));
        for (int i = 0; i < 4; i++)
        {
            int y = up ? r.Y + 2 + i : r.Bottom - 3 - i;
            s.HLine(r.X + 1 + (3 - i), y, 1 + 2 * i, c);
        }
    }
}

/// <summary>
/// A numeric value with tappable −/+ buttons, typed digits and the keypad: '+'/'6' increase, '-'/'4'
/// decrease, digits replace the value, Backspace removes a digit. Requests a numeric keyboard while
/// focused.
/// </summary>
public sealed class NumberSpinner
{
    private readonly PopupRenderer _renderer;
    private bool _typing;

    public NumberSpinner(PopupRenderer renderer, int x, int y, int min, int max, int value)
    {
        _renderer = renderer;
        X = x;
        Y = y;
        Min = min;
        Max = max;
        Value = Math.Clamp(value, min, max);
    }

    public int X { get; set; }
    public int Y { get; set; }
    public int Min { get; }
    public int Max { get; }
    public int Value { get; set; }
    public int Step { get; set; } = 1;
    public bool Focused { get; set; } = true;

    private BitmapFont Font => _renderer.Theme.Font;
    private int ValueWidth => Font.Measure(new string('0', Max.ToString(System.Globalization.CultureInfo.InvariantCulture).Length)) + 6;
    public Rect MinusButton => new(X, Y, 11, Font.Height + 4);
    public Rect ValueBox => new(X + 13, Y, ValueWidth, Font.Height + 4);
    public Rect PlusButton => new(X + 15 + ValueWidth, Y, 11, Font.Height + 4);
    public Rect Bounds => new(X, Y, 26 + ValueWidth + 2, Font.Height + 4);

    public event Action<int>? Changed;

    public TextInputRequest? TextInput => Focused
        ? new TextInputRequest(Value.ToString(System.Globalization.CultureInfo.InvariantCulture), Max.ToString(System.Globalization.CultureInfo.InvariantCulture).Length, true)
        : null;

    private void Set(int v)
    {
        v = Math.Clamp(v, Min, Max);
        if (v == Value) return;
        Value = v;
        Changed?.Invoke(v);
    }

    public void Update(InputState input, bool readKeys = true)
    {
        if (input.WasReleased(MouseButtons.Left))
        {
            if (MinusButton.Contains(input.MouseX, input.MouseY)) Set(Value - Step);
            else if (PlusButton.Contains(input.MouseX, input.MouseY)) Set(Value + Step);
            else if (ValueBox.Contains(input.MouseX, input.MouseY)) Focused = true;
            _typing = false;
        }
        if (!readKeys || !Focused) return;
        while (input.TryReadKey(out int key)) HandleKey(key);
    }

    public void HandleKey(int key)
    {
        if (key is >= '0' and <= '9')
        {
            int baseValue = _typing ? Value : 0;
            _typing = true;
            Set((int)Math.Min(int.MaxValue, baseValue * 10L + (key - '0')));
            return;
        }
        switch (key)
        {
            case '+' or GameKeys.Right or GameKeys.Up: Set(Value + Step); _typing = false; break;
            case '-' or GameKeys.Left or GameKeys.Down: Set(Value - Step); _typing = false; break;
            case GameKeys.Backspace: _typing = true; Set(Value / 10); break;
        }
    }

    public void Render(Surface s)
    {
        var theme = _renderer.Theme;
        byte ink = theme.Color(theme.Pens.Text);
        foreach (var (r, label) in new[] { (MinusButton, "-"), (PlusButton, "+") })
        {
            _renderer.DrawFrame(s, r.X, r.Y, r.W, r.H, theme.Pens.Selection);
            _renderer.DrawText(s, Font, label, r.X + (r.W - Font.Measure(label)) / 2, r.Y + 1, theme.Pens.Text);
        }
        var v = ValueBox;
        s.DrawRect(v.X, v.Y, v.W, v.H, ink);
        _renderer.FillBackground(s, v.X + 1, v.Y + 1, v.W - 2, v.H - 2, UiPens.WoodBackground);
        string text = Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _renderer.DrawText(s, Font, text, v.Right - 3 - Font.Measure(text), v.Y + 1, theme.Pens.Text);
    }
}

/// <summary>
/// An inline text box in the popup field style (FUN_0001b9b4): tap/click focuses it and requests the
/// on-screen keyboard; typing edits; Enter commits; Esc cancels.
/// </summary>
public sealed class TextField
{
    private readonly PopupRenderer _renderer;

    public TextField(PopupRenderer renderer, int x, int y, int maxLength, string text = "")
    {
        _renderer = renderer;
        X = x;
        Y = y;
        MaxLength = maxLength;
        Text = text.Length > maxLength ? text[..maxLength] : text;
    }

    public int X { get; set; }
    public int Y { get; set; }
    public int MaxLength { get; }
    public string Text { get; set; }
    public bool Focused { get; set; }
    private BitmapFont Font => _renderer.Theme.Font;
    public Rect Bounds => new(X, Y, Font.Measure("W") * MaxLength + 6, Font.Height + 5);

    public event Action<string>? Committed;
    public event Action? Cancelled;

    public TextInputRequest? TextInput => Focused ? new TextInputRequest(Text, MaxLength, false) : null;

    public void Update(InputState input)
    {
        if (input.WasReleased(MouseButtons.Left)) Focused = Bounds.Contains(input.MouseX, input.MouseY);
        if (!Focused) return;
        while (input.TryReadKey(out int key))
        {
            switch (key)
            {
                case GameKeys.Backspace:
                    if (Text.Length > 0) Text = Text[..^1];
                    break;
                case GameKeys.Enter:
                    Focused = false;
                    Committed?.Invoke(Text);
                    return;
                case GameKeys.Escape:
                    Focused = false;
                    Cancelled?.Invoke();
                    return;
                default:
                    if (GameKeys.IsCharacter(key) && Text.Length < MaxLength) Text += (char)key;
                    break;
            }
        }
    }

    public void Render(Surface s)
    {
        var theme = _renderer.Theme;
        var b = Bounds;
        s.DrawRect(b.X, b.Y, b.W, b.H, theme.Color(theme.Pens.Text));
        _renderer.FillBackground(s, b.X + 2, b.Y + 2, b.W - 4, b.H - 4, UiPens.WoodBackground);
        string shown = Focused && Text.Length < MaxLength ? Text + "_" : Text;
        _renderer.DrawText(s, Font, shown, b.X + 3, b.Y + 3, theme.Pens.Text);
    }
}
