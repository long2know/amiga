using Colonization.Formats.Text;
using Colonization.Game.Engine;

namespace Colonization.Game.Ui.Framework;

/// <summary>One menu item (Intuition MenuItem built from Menu{LANG}.txt).</summary>
public sealed class MenuItem
{
    internal MenuItem(int id, string label, char commandKey)
    {
        Id = id;
        Label = label;
        CommandKey = commandKey;
    }

    /// <summary>Item code delivered to the game (FUN_00019ae0 looks items up by it).</summary>
    public int Id { get; }
    public string Label { get; internal set; }
    /// <summary>Command letter (upper case) shown right of the label and accepted as a plain key, or '\0'.</summary>
    public char CommandKey { get; internal set; }
    /// <summary>FUN_00019e16: a disabled item is drawn in colour 0 with HIGHNONE and cannot be picked.</summary>
    public bool Enabled { get; set; } = true;
    /// <summary>FUN_00019ea4: the item is unlinked from the strip for the current context.</summary>
    public bool Hidden { get; set; }
    /// <summary>Never linked into the strip (the zoom items of the View menu, 0x24..0x29).</summary>
    public bool Unlinked { get; internal set; }
    public bool IsSeparator => Id < 0;

    internal static MenuItem Separator() => new(-1, "", '\0');
}

/// <summary>A menu title with its items.</summary>
public sealed class Menu
{
    internal Menu(string section, string title, List<MenuItem> items)
    {
        Section = section;
        Title = title;
        Items = items;
    }

    public string Section { get; }
    public string Title { get; internal set; }
    public List<MenuItem> Items { get; }

    /// <summary>
    /// The linked items in strip order. Hiding (FUN_00019ea4/FUN_00019a28) also drops a separator that
    /// would directly follow another one.
    /// </summary>
    public IReadOnlyList<MenuItem> Visible
    {
        get
        {
            var list = new List<MenuItem>();
            foreach (var i in Items)
            {
                if (i.Hidden || i.Unlinked) continue;
                if (i.IsSeparator && list.Count > 0 && list[^1].IsSeparator) continue;
                list.Add(i);
            }
            return list;
        }
    }
}

/// <summary>
/// The game's Intuition menu strip (6 Menus at 0x76a94, items at 0x75f9a, texts from Menu{LANG}.txt by
/// FUN_00019f98). Layout is FUN_00019908 → FUN_0001984c (titles) → FUN_0001974a/hunk13_start (items);
/// Intuition draws it, so the look is approximated in the Kickstart 3 style with the game's pens.
/// The strip is only attached in the map loops (FUN_00019bec); popups, commands and other screens
/// detach it (FUN_00019b7c) — see <see cref="Attached"/>.
/// <para>Desktop: hold the right button to show the strip, move to a title and item, release to pick
/// (Amiga style). A plain key equal to an item's command letter picks it (FUN_00019da4). Touch: the
/// <see cref="GameKeys.Menu"/> context action (or a tap on the bar) opens it sticky; tap a title, then
/// an item; tap outside closes. Keyboard: cursor keys move, Enter picks, Esc closes.</para>
/// </summary>
public sealed class MenuBar
{
    /// <summary>Screen title bar: fonttiny 8 + 1 above + 1 below (the bottom row is the bar's trim line).</summary>
    public const int BarHeight = 10;
    /// <summary>Item height = screen font YSize + 1 (FUN_00019908 passes +0x14 + 1).</summary>
    public const int ItemHeight = 9;

    // Item ids per menu in strip order; 0 = separator (the static strip of hunk14, see docs/PORTING.md).
    private static readonly (string Section, int[] Ids, int[] Unlinked)[] Layout =
    [
        ("GAME", [0x01, 0x02, 0, 0x03, 0x04, 0, 0x1a, 0x1b, 0, 0x1c, 0, 0x1e, 0x1f], []),
        ("VIEW", [0x20, 0x21, 0x22, 0, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28, 0x29, 0, 0x2a, 0x2b], [0x24, 0x25, 0x26, 0x27, 0x28, 0x29]),
        ("ORDERS", [0x300, 0x301, 0x302, 0x303, 0x304, 0, 0x310, 0x311, 0x312, 0x313, 0x314, 0x315, 0x316, 0x317, 0,
            0x320, 0x321, 0x322, 0x323, 0, 0x330, 0, 0x331, 0x332], []),
        ("REPORTS", [0x40, 0, 0x41, 0x42, 0x43, 0x44, 0, 0x45, 0x46, 0x47, 0x48, 0, 0x49], []),
        ("TRADE", [0x50, 0x51, 0x52], []),
        ("PEDIA", [0x70, 0x71, 0x72, 0, 0x73, 0x74, 0x75], []),
    ];

    private readonly UiTheme _theme;
    private int _hotTitle = -1;
    private int _hotItem = -1;
    private bool _sticky;
    private bool _rightMode;

    /// <summary>Width of the screen the bar spans (wider than 320 in a widescreen layout).</summary>
    public int ScreenWidth { get; set; } = Surface.ScreenWidth;

    public MenuBar(UiTheme theme, IReadOnlyList<Menu> menus)
    {
        _theme = theme;
        Menus = menus;
        // FUN_0001984c: titles start at x 2, Width = TextLength + 1, the next one 2·TextLength("n") further.
        var font = theme.MenuFont;
        int x = 2;
        foreach (var m in menus)
        {
            int w = font.Measure(m.Title) + 1;
            TitleBounds.Add(new Rect(x, 0, w, BarHeight - 1));
            x += w + 2 * CharWidth;
        }
    }

    private int CharWidth => _theme.MenuFont.Measure("n");

    /// <summary>Builds the strip from Menu{LANG}.txt (@CUP, the debug menu, is not attached).</summary>
    public static MenuBar Load(GameAssets assets, UiTheme theme) =>
        new(theme, Parse(new TextFileSections(GameText.Decode(assets.Bytes($"Menu{assets.Language}.txt")))));

    public static List<Menu> Parse(TextFileSections file)
    {
        var menus = new List<Menu>();
        foreach (var (section, ids, unlinked) in Layout)
        {
            var lines = file.Section(section);
            if (lines == null) continue;
            var nonEmpty = lines.TakeWhile(l => !l.StartsWith('@')).Where(l => l.Length > 0).ToList();
            if (nonEmpty.Count == 0) continue;
            var items = new List<MenuItem>();
            int line = 1;
            foreach (int id in ids)
            {
                if (id == 0)
                {
                    items.Add(MenuItem.Separator());
                    continue;
                }
                if (line >= nonEmpty.Count) break;
                var (label, key) = ItemText(nonEmpty[line++]);
                items.Add(new MenuItem(id, label, key) { Unlinked = unlinked.Contains(id) });
            }
            // FUN_0001a0d8: '(' ')' '~' are stripped from titles.
            string title = new([.. nonEmpty[0].Where(c => c is not ('(' or ')' or '~'))]);
            menus.Add(new Menu(section, title.Trim(), items));
        }
        return menus;
    }

    /// <summary>
    /// FUN_00019f98: strips '(' and ')'; every '~' is removed and the character after it becomes the
    /// command key (the last one wins, upper-cased). That character is removed too when it stands alone
    /// (followed by blank/end) or when the text had parentheses — "Join Colony (~B)" → "Join Colony", B.
    /// </summary>
    public static (string Label, char Key) ItemText(string text)
    {
        var s = new System.Text.StringBuilder(text.Trim());
        bool parens = false;
        for (int i = s.Length - 1; i >= 0; i--)
            if (s[i] is '(' or ')')
            {
                s.Remove(i, 1);
                parens = true;
            }
        char key = '\0';
        int t;
        while ((t = IndexOf(s, '~')) >= 0)
        {
            s.Remove(t, 1);
            char c = t < s.Length ? s[t] : '\0';
            key = char.IsAsciiLetterLower(c) ? (char)(c - 0x20) : c;
            if (t < s.Length)
            {
                char next = t + 1 < s.Length ? s[t + 1] : '\0';
                if (next is ' ' or '\n' or '\0' || parens) s.Remove(t, 1);
            }
        }
        return (s.ToString().TrimEnd(), key);
    }

    private static int IndexOf(System.Text.StringBuilder s, char c)
    {
        for (int i = 0; i < s.Length; i++)
            if (s[i] == c) return i;
        return -1;
    }

    public IReadOnlyList<Menu> Menus { get; }

    /// <summary>Title hit/draw boxes in the bar.</summary>
    public List<Rect> TitleBounds { get; } = [];

    /// <summary>
    /// The strip is attached to the screen (FUN_00019bec, map loops only). Detached (FUN_00019b7c: popups,
    /// commands, other screens) it neither opens nor takes command keys.
    /// </summary>
    public bool Attached { get; private set; } = true;

    public void Attach() => Attached = true;

    public void Detach()
    {
        Close();
        Attached = false;
    }

    /// <summary>The strip is shown.</summary>
    public bool IsOpen { get; private set; }
    public int OpenMenu => _hotTitle;
    public int HotItem => _hotItem;

    /// <summary>Raised with the item when an item is picked.</summary>
    public event Action<MenuItem>? Selected;

    public MenuItem? Find(int id) => Menus.SelectMany(m => m.Items).FirstOrDefault(i => i.Id == id);

    /// <summary>FUN_00019e16: enables or disables an item (unknown ids are ignored, like FUN_00019ae0 failing).</summary>
    public void SetDisabled(int id, bool disabled = true)
    {
        if (Find(id) is { } i) i.Enabled = !disabled;
    }

    /// <summary>FUN_00019ea4: unlinks an item from (or relinks it into) the strip.</summary>
    public void SetHidden(int id, bool hidden = true)
    {
        if (Find(id) is { } i) i.Hidden = hidden;
    }

    /// <summary>FUN_00019d3e: enables every item.</summary>
    public void ResetDisabled()
    {
        foreach (var i in Menus.SelectMany(m => m.Items)) i.Enabled = true;
    }

    /// <summary>FUN_00019cda: relinks every item (the zoom items stay unlinked).</summary>
    public void ResetHidden()
    {
        foreach (var i in Menus.SelectMany(m => m.Items)) i.Hidden = false;
    }

    public void Open(bool sticky = true)
    {
        if (!Attached) return;
        IsOpen = true;
        _sticky = sticky;
        _hotItem = -1;
        if (_hotTitle < 0) _hotTitle = sticky ? 0 : -1;
    }

    public void Close()
    {
        IsOpen = false;
        _sticky = false;
        _rightMode = false;
        _hotTitle = -1;
        _hotItem = -1;
    }

    /// <summary>
    /// The open drop-down for touch hosts: its items (separators left out) with their enabled state, the
    /// highlighted one, and the neighbouring menus as <see cref="ChoiceList.Less"/>/<see cref="ChoiceList.More"/>
    /// (keypad 4/6, as the cursor keys switch menus). Null while closed or tracking the right button.
    /// </summary>
    public ChoiceList? Choices
    {
        get
        {
            if (!IsOpen || _rightMode || _hotTitle < 0 || _hotTitle >= Menus.Count) return null;
            var vis = Menus[_hotTitle].Visible;
            var items = new List<Choice>();
            int selected = -1;
            for (int i = 0; i < vis.Count && items.Count < GameKeys.MaxChoices; i++)
            {
                if (vis[i].IsSeparator) continue;
                if (i == _hotItem) selected = items.Count;
                items.Add(new Choice(vis[i].Label, vis[i].Enabled));
            }
            int n = Menus.Count;
            return new ChoiceList(Menus[_hotTitle].Title, items, selected,
                new ContextAction("\u25C0 " + Menus[(_hotTitle - 1 + n) % n].Title, '4'),
                new ContextAction(Menus[(_hotTitle + 1) % n].Title + " \u25B6", '6'));
        }
    }

    /// <summary>Geometry of an open menu: the box and one select box per visible item.</summary>
    public sealed record DropDown(Rect Box, IReadOnlyList<(MenuItem Item, Rect Bounds)> Items, int TextColumn);

    /// <summary>
    /// FUN_0001974a / hunk13_start: text column = max(TextLength + LeftEdge 2 + charW); the command text
    /// stands at charW + column; Width = max over all texts of TextLength + LeftEdge + charW; items are
    /// ItemHeight apart. When menuX + Width + 7 passes the screen width the items move left by the excess.
    /// DEVIATION: Intuition clips a menu taller than the screen (the full Orders menu is 216 pixels); here
    /// it continues in further columns to the right so every item stays reachable.
    /// </summary>
    public DropDown ComputeDropDown(int menu)
    {
        var font = _theme.MenuFont;
        int cw = CharWidth;
        var vis = Menus[menu].Visible;
        int col = 0;
        foreach (var i in vis)
            if (!i.IsSeparator && i.Label.Length > 0) col = Math.Max(col, font.Measure(i.Label) + 2 + cw);
        int w = col;
        foreach (var i in vis)
        {
            if (i.IsSeparator) continue;
            if (i.Label.Length > 0) w = Math.Max(w, font.Measure(i.Label) + 2 + cw);
            if (i.CommandKey != '\0') w = Math.Max(w, font.Measure(i.CommandKey.ToString()) + cw + col + cw);
        }
        const int top = BarHeight + 2;
        int rowsPerColumn = Math.Max(1, (Surface.ScreenHeight - top - 2) / ItemHeight);
        int columns = Math.Max(1, (vis.Count + rowsPerColumn - 1) / rowsPerColumn);
        int rows = Math.Min(vis.Count, rowsPerColumn);
        int menuX = TitleBounds[menu].X;
        int totalW = w * columns + 4 * (columns - 1);
        int left = menuX;
        if (menuX + totalW + 7 > ScreenWidth) left = ScreenWidth - totalW - 7;
        left = Math.Max(left, 2);
        var items = new List<(MenuItem, Rect)>();
        for (int n = 0; n < vis.Count; n++)
        {
            int c = n / rowsPerColumn, r = n % rowsPerColumn;
            items.Add((vis[n], new Rect(left + c * (w + 4), top + r * ItemHeight, w, ItemHeight)));
        }
        var box = new Rect(left - 2, top - 1, totalW + 4, rows * ItemHeight + 2);
        return new DropDown(box, items, col);
    }

    /// <summary>Screen rectangle of a menu's drop-down box.</summary>
    public Rect DropDownBounds(int menu) => ComputeDropDown(menu).Box;

    private MenuItem? ItemAt(int menu, int x, int y, out int index)
    {
        index = -1;
        if (menu < 0) return null;
        var d = ComputeDropDown(menu);
        for (int i = 0; i < d.Items.Count; i++)
            if (d.Items[i].Bounds.Contains(x, y))
            {
                index = i;
                return d.Items[i].Item;
            }
        return null;
    }

    private int TitleAt(int x, int y)
    {
        if (y >= BarHeight) return -1;
        for (int i = 0; i < TitleBounds.Count; i++)
        {
            // The whole bar width between titles belongs to the title on its left (Intuition hit-tests
            // a title box padded by charW on both sides).
            var r = TitleBounds[i];
            if (x >= r.X - CharWidth && x < r.Right + CharWidth) return i;
        }
        return -1;
    }

    // FUN_00019f36: items with HIGHNONE (flags & 0xc0 == 0xc0, i.e. disabled) and separators are not picked.
    private static bool Pickable(MenuItem? i) => i is { IsSeparator: false, Enabled: true };

    /// <summary>
    /// Processes input; returns true when the menu consumed it (the scene should then ignore the input).
    /// </summary>
    public bool Update(InputState input)
    {
        if (!Attached) return false;
        if (!IsOpen)
        {
            if (input.WasPressed(MouseButtons.Right) && input.Pointer == PointerKind.Mouse)
            {
                Open(sticky: false);
                _rightMode = true;
            }
            else if (input.PeekKey() == GameKeys.Menu)
            {
                input.TryReadKey(out _);
                Open(sticky: true);
                return true;
            }
            else if (input.WasPressed(MouseButtons.Left) && input.MouseY < BarHeight && input.Pointer != PointerKind.Mouse)
            {
                Open(sticky: true);
                int t0 = TitleAt(input.MouseX, input.MouseY);
                if (t0 >= 0) _hotTitle = t0;
                return true;
            }
            else if (input.PeekKey() is int k and > 0 && TryShortcut(k))
            {
                input.TryReadKey(out _);
                return true;
            }
            if (!IsOpen) return false;
        }

        int mx = input.MouseX, my = input.MouseY;
        if (_rightMode)
        {
            // Amiga: track while the right button is held, pick on release.
            int t = TitleAt(mx, my);
            if (t >= 0) _hotTitle = t;
            var item = ItemAt(_hotTitle, mx, my, out int idx);
            _hotItem = Pickable(item) ? idx : -1;
            if (!input.IsHeld(MouseButtons.Right))
            {
                var pick = _hotItem >= 0 ? item : null;
                Close();
                if (pick != null) Selected?.Invoke(pick);
            }
            return true;
        }

        if (input.WasPressed(MouseButtons.Left) || input.WasReleased(MouseButtons.Left))
        {
            int t = TitleAt(mx, my);
            var item = ItemAt(_hotTitle, mx, my, out int idx);
            if (t >= 0)
            {
                _hotTitle = t;
                _hotItem = -1;
            }
            else if (item != null)
            {
                _hotItem = Pickable(item) ? idx : -1;
                if (input.WasReleased(MouseButtons.Left) && _hotItem >= 0)
                {
                    Close();
                    Selected?.Invoke(item);
                }
            }
            else if (input.WasPressed(MouseButtons.Left) && (_hotTitle < 0 || !DropDownBounds(_hotTitle).Contains(mx, my))) Close();
        }
        else if (input.IsHeld(MouseButtons.Left))
        {
            var item = ItemAt(_hotTitle, mx, my, out int idx);
            if (item != null) _hotItem = Pickable(item) ? idx : -1;
        }

        while (IsOpen && input.TryReadKey(out int key))
        {
            key = GameKeys.ToKeypad(key);
            var vis = _hotTitle >= 0 ? Menus[_hotTitle].Visible : [];
            if (GameKeys.ChoiceIndex(key) is var choice and >= 0)
            {
                // A touch host's choice button: the n-th item without the separators.
                var pick = vis.Where(i => !i.IsSeparator).ElementAtOrDefault(choice);
                if (Pickable(pick))
                {
                    Close();
                    Selected?.Invoke(pick!);
                }
                continue;
            }
            switch (key)
            {
                case GameKeys.Escape or GameKeys.Menu:
                    Close();
                    break;
                case '4':
                    _hotTitle = (_hotTitle - 1 + Menus.Count) % Menus.Count;
                    _hotItem = -1;
                    break;
                case '6':
                    _hotTitle = (_hotTitle + 1) % Menus.Count;
                    _hotItem = -1;
                    break;
                case '2' or '8':
                    for (int n = 0, i = _hotItem; n < vis.Count; n++)
                    {
                        i = ((key == '2' ? i + 1 : (i < 0 ? vis.Count : i) - 1) % vis.Count + vis.Count) % vis.Count;
                        if (Pickable(vis[i]))
                        {
                            _hotItem = i;
                            break;
                        }
                    }
                    break;
                case GameKeys.Enter or GameKeys.Space:
                    if (_hotItem >= 0 && _hotItem < vis.Count)
                    {
                        var pick = vis[_hotItem];
                        Close();
                        Selected?.Invoke(pick);
                    }
                    break;
            }
        }
        return true;
    }

    /// <summary>
    /// FUN_00019da4: a plain key (letters upper-cased) picks the linked, enabled item whose command text
    /// is that key. The map loop FUN_0002090e tries this before its own key handling.
    /// </summary>
    public bool TryShortcut(int key)
    {
        if (!Attached || key <= 0 || key > 0xff) return false;
        if (key is >= 'a' and <= 'z') key -= 0x20;
        foreach (var m in Menus)
            foreach (var i in m.Visible)
                if (Pickable(i) && i.CommandKey != '\0' && i.CommandKey == key)
                {
                    Selected?.Invoke(i);
                    return true;
                }
        return false;
    }

    /// <summary>
    /// Draws the strip and the open menu. Item texts are JAM2 in the darker of colours 1/2 on the
    /// lighter one (pen table DAT_000737ac), command letters in colour 3, disabled items in colour 0
    /// (FUN_00019e16; no ghosting). HIGHCOMP complements the item's select box (XOR 31 on 5 planes).
    /// </summary>
    public void Render(Surface s)
    {
        if (!IsOpen) return;
        var pens = _theme.ScreenPens;
        var font = _theme.MenuFont;
        s.FillRect(0, 0, ScreenWidth, BarHeight - 1, pens.Shine);
        s.HLine(0, BarHeight - 1, ScreenWidth, pens.Shadow);
        for (int i = 0; i < Menus.Count; i++)
        {
            var r = TitleBounds[i];
            font.Draw(s, Menus[i].Title, r.X, 1, pens.Shadow);
            if (i == _hotTitle) Complement(s, new Rect(r.X - CharWidth / 2, 0, r.W + CharWidth, BarHeight - 1));
        }
        if (_hotTitle < 0) return;
        var d = ComputeDropDown(_hotTitle);
        var b = d.Box;
        s.FillRect(b.X, b.Y, b.W, b.H, pens.Shine);
        s.DrawRect(b.X, b.Y, b.W, b.H, pens.Shadow);
        for (int n = 0; n < d.Items.Count; n++)
        {
            var (item, r) = d.Items[n];
            if (item.IsSeparator) continue;
            byte ink = item.Enabled ? pens.Shadow : pens.Disabled;
            font.Draw(s, item.Label, r.X + 2, r.Y + 1, ink);
            if (item.CommandKey != '\0')
                font.Draw(s, item.CommandKey.ToString(), r.X + CharWidth + d.TextColumn, r.Y + 1, item.Enabled ? pens.CommandKey : pens.Disabled);
            if (n == _hotItem && item.Enabled) Complement(s, r);
        }
    }

    private static void Complement(Surface s, Rect r)
    {
        s.XorRect(r.X, r.Y, r.W, r.H, 31);
    }
}
