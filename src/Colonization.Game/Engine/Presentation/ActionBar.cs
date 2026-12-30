namespace Colonization.Game.Engine.Presentation;

/// <summary>
/// Layout of the on-screen action bar that touch/no-keyboard hosts show along the bottom of the window:
/// one button per <see cref="ContextAction"/> (plus host buttons such as "Menu"). Host-agnostic, in the
/// same physical window pixels as <see cref="Viewport"/>. The bar uses the letterbox space below the
/// game when there is enough; otherwise the game viewport is fitted into the space above the bar.
/// While the top scene publishes a <see cref="ChoiceList"/>, a choice panel (<see cref="Choices"/>) shows its
/// entries as rows as tall as the bar: in the right letterbox when it is wide enough, else below the game
/// (portrait), else in a column to the right of the game, moved left (and narrowed if need be).
/// </summary>
public sealed record ActionBarLayout(Viewport Viewport, PixelRect Bar, IReadOnlyList<PixelRect> Buttons)
{
    /// <summary>Narrowest choice panel, in multiples of the row height.</summary>
    public const double MinPanelAspect = 2.5;

    /// <summary>The choice panel (null when no choices are shown).</summary>
    public ChoicePanelLayout? Choices { get; init; }

    /// <summary>
    /// As <see cref="Compute(int, int, int, ViewportOptions?)"/>, plus a choice panel for <paramref name="choices"/>
    /// scrolled to <paramref name="scroll"/> (the first row shown; −1 brings the selected entry into view).
    /// </summary>
    public static ActionBarLayout Compute(int windowWidth, int windowHeight, int buttonCount, ViewportOptions? options,
        ChoiceList? choices, int scroll = -1)
    {
        var l = Compute(windowWidth, windowHeight, buttonCount, options);
        if (choices == null || choices.Items.Count == 0 && choices.Less == null && choices.More == null ||
            windowWidth <= 0 || windowHeight <= 0) return l;
        int row = BarHeight(windowWidth, windowHeight);
        int gap = Math.Max(2, row / 8);
        int bottom = l.Bar.IsEmpty ? windowHeight : l.Bar.Y;
        int minWidth = (int)(row * MinPanelAspect);
        var dest = l.Viewport.Dest;
        var viewport = l.Viewport;
        PixelRect panel;
        if (windowWidth - dest.Right - 2 * gap >= minWidth)
            panel = new PixelRect(dest.Right + gap, gap, windowWidth - dest.Right - 2 * gap, bottom - 2 * gap);
        else if (bottom - dest.Bottom - 2 * gap >= 3 * row)
            panel = new PixelRect(gap, dest.Bottom + gap, windowWidth - 2 * gap, bottom - dest.Bottom - 2 * gap);
        else
        {
            // The game keeps its size when it can and only moves left to free the panel's minimum width.
            viewport = Viewport.Compute(Math.Max(1, windowWidth - minWidth - 2 * gap), bottom, options);
            int x = viewport.Dest.Right + gap;
            panel = new PixelRect(x, gap, windowWidth - x - gap, bottom - 2 * gap);
        }
        return l with { Viewport = viewport, Choices = ChoicePanelLayout.Compute(panel, row, choices, scroll) };
    }

    /// <summary>Bar height as a fraction of the window's shorter side, clamped to the pixel limits.</summary>
    public const double HeightFraction = 0.09;
    public const int MinHeight = 28;
    public const int MaxHeight = 160;
    /// <summary>Widest a button gets, in multiples of the bar height.</summary>
    public const double MaxButtonAspect = 4;

    /// <summary>Lays out the game viewport and a bar with <paramref name="buttonCount"/> buttons (no bar when 0).</summary>
    public static ActionBarLayout Compute(int windowWidth, int windowHeight, int buttonCount, ViewportOptions? options = null)
    {
        var full = Viewport.Compute(windowWidth, windowHeight, options);
        if (buttonCount <= 0 || windowWidth <= 0 || windowHeight <= 0) return new(full, default, []);

        int h = BarHeight(windowWidth, windowHeight);
        var bar = new PixelRect(0, windowHeight - h, windowWidth, h);
        var viewport = windowHeight - full.Dest.Bottom >= h ? full : Viewport.Compute(windowWidth, windowHeight - h, options);
        return new(viewport, bar, LayoutButtons(bar, buttonCount));
    }

    public static int BarHeight(int windowWidth, int windowHeight) =>
        Math.Clamp((int)Math.Round(Math.Min(windowWidth, windowHeight) * HeightFraction), MinHeight, MaxHeight);

    /// <summary>Equal-width buttons centred in the bar with small gaps.</summary>
    public static PixelRect[] LayoutButtons(PixelRect bar, int count)
    {
        if (count <= 0 || bar.IsEmpty) return [];
        int gap = Math.Max(2, bar.Height / 8);
        int width = Math.Min((bar.Width - gap * (count + 1)) / count, (int)(bar.Height * MaxButtonAspect));
        width = Math.Max(1, width);
        int total = width * count + gap * (count - 1);
        int x = bar.X + (bar.Width - total) / 2;
        var buttons = new PixelRect[count];
        for (int i = 0; i < count; i++)
            buttons[i] = new PixelRect(x + i * (width + gap), bar.Y + gap, width, bar.Height - 2 * gap);
        return buttons;
    }

    /// <summary>True if the point is on the bar or the choice panel (including the gaps between buttons).</summary>
    public bool OnBar(double x, double y) => Bar.Contains(x, y) || Choices != null && Choices.Panel.Contains(x, y);

    /// <summary>
    /// Index of the button under (x, y), or −1. Choice-panel targets follow the bar buttons:
    /// index <c>Buttons.Count + k</c> is <c>Choices.Targets[k]</c>.
    /// </summary>
    public int HitTest(double x, double y)
    {
        for (int i = 0; i < Buttons.Count; i++)
            if (Buttons[i].Contains(x, y)) return i;
        if (Choices != null)
            for (int k = 0; k < Choices.Targets.Count; k++)
                if (Choices.Targets[k].Rect.Contains(x, y)) return Buttons.Count + k;
        return -1;
    }
}

public enum ChoiceTargetKind { Item, ScrollUp, ScrollDown, Less, More }

/// <summary>A tappable part of the choice panel: entry <see cref="Item"/> of the list, or a pager button.</summary>
public readonly record struct ChoiceTarget(ChoiceTargetKind Kind, int Item, PixelRect Rect);

/// <summary>
/// Rows of the choice panel: an optional title, the visible entries from <see cref="First"/>, and a pager row
/// with host-side scroll buttons (▲/▼, when the entries don't fit) and the list's own Less/More.
/// </summary>
public sealed record ChoicePanelLayout(PixelRect Panel, PixelRect Title, int First, int Visible, IReadOnlyList<ChoiceTarget> Targets)
{
    /// <summary>Entry rows needed before a title row is shown as well.</summary>
    public const int RowsForTitle = 4;

    public static ChoicePanelLayout Compute(PixelRect panel, int row, ChoiceList list, int scroll)
    {
        int gap = Math.Max(2, row / 8), count = list.Items.Count;
        int rows = Math.Max(1, (panel.Height + gap) / (row + gap));
        bool gamePager = list.Less != null || list.More != null;
        bool scrolls = count > rows - (gamePager ? 1 : 0);
        int pagerRows = gamePager || scrolls ? 1 : 0;
        int itemRows = Math.Max(1, rows - pagerRows);
        var title = default(PixelRect);
        int y = panel.Y;
        if (list.Title != null && itemRows > RowsForTitle && count < itemRows)
        {
            title = new PixelRect(panel.X, y, panel.Width, row);
            y += row + gap;
            itemRows--;
        }
        int visible = Math.Min(count, itemRows);
        int max = Math.Max(0, count - visible);
        int first = scroll >= 0 ? scroll : list.Selected >= 0 ? list.Selected - visible / 2 : 0;
        first = Math.Clamp(first, 0, max);
        var targets = new List<ChoiceTarget>();
        for (int i = 0; i < visible; i++)
            targets.Add(new(ChoiceTargetKind.Item, first + i, new PixelRect(panel.X, y + i * (row + gap), panel.Width, row)));
        if (pagerRows > 0)
        {
            var kinds = new List<ChoiceTargetKind>();
            if (scrolls) kinds.AddRange([ChoiceTargetKind.ScrollUp, ChoiceTargetKind.ScrollDown]);
            if (list.Less != null) kinds.Add(ChoiceTargetKind.Less);
            if (list.More != null) kinds.Add(ChoiceTargetKind.More);
            int py = panel.Bottom - row;
            int w = (panel.Width - gap * (kinds.Count - 1)) / kinds.Count;
            for (int i = 0; i < kinds.Count; i++)
                targets.Add(new(kinds[i], -1, new PixelRect(panel.X + i * (w + gap), py, w, row)));
        }
        return new(panel, title, first, visible, targets);
    }

    /// <summary>First row after scrolling a page up (−1) or down (+1).</summary>
    public int Scrolled(int direction, int count) =>
        Math.Clamp(First + direction * Math.Max(1, Visible - 1), 0, Math.Max(0, count - Visible));
}
