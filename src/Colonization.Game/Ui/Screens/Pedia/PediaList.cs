namespace Colonization.Game.Ui.Screens.Pedia;

/// <summary>
/// The Colonizopedia index list (hunk81): items added by FUN_000404b6 through the category filter
/// FUN_00042912, sorted by FUN_00040554, laid out in three 16-row columns by FUN_0004060c and hit-tested by
/// FUN_0004066a. <see cref="Page"/> is the first visible column (0x81ea6).
/// </summary>
public sealed class PediaList
{
    /// <summary>Capacity of the item arrays at 0x7810c/0x78110/0x78114.</summary>
    public const int MaxItems = 144;
    public const int Rows = 16;
    public const int VisibleColumns = 3;
    public const int ColumnWidth = 100;
    public const int RowHeight = 10;
    public const int Left = 5, Top = 5;

    /// <summary>Hit-test result for the left half of the header strip (the "(More)" label).</summary>
    public const int HitMore = -2;
    /// <summary>Hit-test result for the right half of the header strip (closes the list).</summary>
    public const int HitExit = -3;

    private readonly List<PediaTopic> _items = [];
    private readonly PediaContent _content;

    public PediaList(PediaContent content, PediaCategory category)
    {
        _content = content;
        Category = category;
        // FUN_00042a60: category 7 adds every category, 0..6 in turn.
        if (category == PediaCategory.All)
            for (int c = 0; c < 7; c++) Add((PediaCategory)c);
        else Add(category);
        Sort();
    }

    public PediaCategory Category { get; }
    public IReadOnlyList<PediaTopic> Items => _items;
    public int Count => _items.Count;

    /// <summary>First visible column (0x81ea6).</summary>
    public int Page { get; set; }

    /// <summary>The list has more than 48 entries, so "(More)" pages through it (0x428a6).</summary>
    public bool HasMore => Count > Rows * VisibleColumns;

    /// <summary>FUN_000406d8: the text drawn for item <paramref name="i"/>.</summary>
    public string Label(int i) => _content.DisplayName(_items[i]);

    /// <summary>FUN_00042912: adds the entries of one category in table order.</summary>
    private void Add(PediaCategory c)
    {
        int n = c switch
        {
            PediaCategory.Cargo => 16,
            PediaCategory.Unit => 23,
            PediaCategory.Terrain => 29,
            PediaCategory.Skill => 28,
            PediaCategory.Building => 42,
            PediaCategory.FoundingFather => 25,
            _ => _content.Labels.PediaMiscellaneous.Count,
        };
        for (int i = 0; i < n; i++)
        {
            var t = new PediaTopic(c, i);
            // FUN_000404b6 stops adding at 144 entries.
            if (_content.IsValid(t) && _items.Count < MaxItems) _items.Add(t);
        }
    }

    /// <summary>
    /// FUN_00040554: exchange sort by name (FUN_00010894, ASCII case-insensitive). After each swap the scan
    /// restarts one position earlier, so equal names keep their table order.
    /// </summary>
    private void Sort()
    {
        int start = 0;
        bool swapped;
        do
        {
            swapped = false;
            for (int i = start; i < _items.Count - 1; i++)
            {
                if (Compare(_content.SortName(_items[i]), _content.SortName(_items[i + 1])) > 0)
                {
                    (_items[i], _items[i + 1]) = (_items[i + 1], _items[i]);
                    start = Math.Max(0, i - 1);
                    swapped = true;
                    break;
                }
            }
        } while (swapped);
    }

    /// <summary>FUN_00010894: byte compare with only 'a'..'z' folded to upper case.</summary>
    public static int Compare(string a, string b)
    {
        for (int i = 0; ; i++)
        {
            int ca = i < a.Length ? a[i] : 0, cb = i < b.Length ? b[i] : 0;
            if (ca is >= 'a' and <= 'z') ca -= 0x20;
            if (cb is >= 'a' and <= 'z') cb -= 0x20;
            if (ca != cb || cb == 0) return ca - cb;
        }
    }

    /// <summary>FUN_0004060c: top-left of item <paramref name="i"/>, or false when its column is not visible.</summary>
    public bool TryGetPosition(int i, out int x, out int y)
    {
        int col = i / Rows - Page;
        if (col < 0 || col >= VisibleColumns)
        {
            x = y = -1;
            return false;
        }
        x = col * ColumnWidth + Left;
        y = i % Rows * RowHeight + Top;
        return true;
    }

    /// <summary>
    /// FUN_0004066a: the item under the pointer; otherwise <see cref="HitMore"/>/<see cref="HitExit"/> in the
    /// top 16 lines (left/right half), else −1. Items are 100×10 cells (FUN_00026eee, inclusive bounds).
    /// </summary>
    public int HitTest(int mx, int my)
    {
        int hit = -1;
        if (my <= 15) hit = mx < 160 ? HitMore : HitExit;
        for (int i = 0; i < Count; i++)
        {
            if (!TryGetPosition(i, out int x, out int y)) continue;
            if (mx >= x && mx <= x + ColumnWidth - 1 && my >= y && my <= y + RowHeight - 1) return i;
        }
        return hit;
    }

    /// <summary>0x42b30..0x42b60: scrolls so that <paramref name="selected"/> is in a visible column.</summary>
    public bool Reveal(int selected)
    {
        bool changed = false;
        while (selected < Page * Rows)
        {
            Page--;
            changed = true;
        }
        while (selected >= (Page + VisibleColumns) * Rows)
        {
            Page++;
            changed = true;
        }
        return changed;
    }

    /// <summary>0x42b88: "(More)" advances three columns, wrapping to the start; returns the new first visible item.</summary>
    public int NextPage()
    {
        Page = (Page + VisibleColumns) * Rows < Count ? Page + VisibleColumns : 0;
        return Page * Rows;
    }
}
