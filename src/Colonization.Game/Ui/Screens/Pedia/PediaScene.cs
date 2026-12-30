using Colonization.Game.Engine;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.Pedia;

/// <summary>
/// The Colonizopedia, FUN_00042a60 (hunk81). In list mode it shows the sorted entries of one category (or of
/// all of them) in three columns of sixteen; a press highlights the entry under the pointer, the release opens
/// it. The left half of the top strip is "(More)" (next three columns, wrapping), the right half closes the
/// pedia. Enter/Space open the selection, Esc closes. An open entry page (FUN_00040a74..FUN_000425f6) stays
/// until a character key or a click (FUN_000407d8), then the list restarts at its first entry.
/// <para>
/// <see cref="ForTopic(PediaContent, PediaTopic, int)"/> opens one page directly and finishes when that page
/// is dismissed (the right-click help of the other screens).
/// </para>
/// </summary>
public sealed class PediaScene : Scene
{
    private readonly PediaContent _content;
    private readonly PediaPages _pages;
    private readonly bool _topicOnly;
    private int _pending;
    private bool _pressSeen;
    private bool _pageWaitsForRelease;

    /// <summary>Opens the list of <paramref name="category"/> (<see cref="PediaCategory.All"/> = every entry).</summary>
    /// <param name="nation">Nation whose colours the unit-page figures carry (the current player).</param>
    public PediaScene(PediaContent content, PediaCategory category = PediaCategory.All, int nation = 0)
    {
        _content = content;
        _pages = new PediaPages(content);
        Nation = nation;
        List = new PediaList(content, category);
        // 0x42aa6: an empty list closes immediately.
        if (List.Count == 0) Finish();
    }

    public PediaScene(GameAssets assets, PediaCategory category = PediaCategory.All, int nation = 0)
        : this(PediaContent.Load(assets), category, nation)
    {
    }

    private PediaScene(PediaContent content, PediaTopic topic, int nation)
        : this(content, topic.Category, nation)
    {
        if (!content.IsValid(topic))
            throw new ArgumentOutOfRangeException(nameof(topic), topic, "No Colonizopedia entry for this topic.");
        _topicOnly = true;
        CurrentTopic = topic;
    }

    /// <summary>Shows the page of <paramref name="topic"/> alone; the scene finishes when the page is dismissed.</summary>
    public static PediaScene ForTopic(PediaContent content, PediaTopic topic, int nation = 0) => new(content, topic, nation);

    public static PediaScene ForTopic(GameAssets assets, PediaTopic topic, int nation = 0) =>
        ForTopic(PediaContent.Load(assets), topic, nation);

    public PediaList List { get; }
    public int Nation { get; }

    /// <summary>The list selection (d5 of FUN_00042a60).</summary>
    public int Selected { get; private set; }

    /// <summary>The entry being shown, or null while the list is up.</summary>
    public PediaTopic? CurrentTopic { get; private set; }

    /// <summary>What the last drawn page requested (section, name, text y).</summary>
    public PediaPageInfo? LastPage { get; private set; }

    public override bool IsOpaque => true;

    // DEVIATION: touch hosts have no keyboard, so the "(More)"/exit strip and the page dismissal also appear
    // as context actions.
    public override IReadOnlyList<ContextAction> ContextActions => CurrentTopic != null
        ? [new ContextAction(_topicOnly ? "Close" : "Index", GameKeys.Escape)]
        : List.HasMore
            ? [new ContextAction(_content.Misc(109), GameKeys.PageDown), new ContextAction("Exit", GameKeys.Escape)]
            : [new ContextAction("Exit", GameKeys.Escape)];

    /// <summary>First and end (exclusive) index of the entries the list shows (three columns from <see cref="PediaList.Page"/>).</summary>
    private (int First, int End) Window =>
        (List.Page * PediaList.Rows, Math.Min(List.Count, (List.Page + PediaList.VisibleColumns) * PediaList.Rows));

    /// <summary>The visible entries as touch choices (with "(More)" as <see cref="ChoiceList.More"/>);
    /// <see cref="GameKeys.Choice"/>(i) opens the i-th visible entry.</summary>
    public override ChoiceList? Choices
    {
        get
        {
            if (IsFinished || CurrentTopic != null) return null;
            var (first, end) = Window;
            var items = new List<Choice>(end - first);
            for (int i = first; i < end; i++) items.Add(new Choice(List.Label(i)));
            return new ChoiceList("Colonizopedia", items, Selected >= first && Selected < end ? Selected - first : -1,
                More: List.HasMore ? new ContextAction(_content.Misc(109), GameKeys.PageDown) : null);
        }
    }

    /// <summary>Opens <paramref name="topic"/>'s page from the list (the jump table at 0x42c2c).</summary>
    public void Open(PediaTopic topic) => CurrentTopic = topic;

    public override void Update(InputState input, TimeSpan dt)
    {
        if (IsFinished) return;
        if (CurrentTopic != null) UpdatePage(input);
        else UpdateList(input);
    }

    /// <summary>0x42484: a character key or a click closes the page.</summary>
    private void UpdatePage(InputState input)
    {
        bool close = false;
        while (input.TryReadKey(out int key))
            if (key <= 0xff) close = true;
        if (input.WasPressed(MouseButtons.Left)) close = true;
        if (!close) return;
        // The click that closed the page must not reach the list as a release.
        _pageWaitsForRelease = input.IsHeld(MouseButtons.Left);
        _pressSeen = false;
        if (_topicOnly)
        {
            Finish();
            return;
        }
        // 0x42aae: back to the list, at its first entry.
        CurrentTopic = null;
        Selected = 0;
        _pending = 0;
        List.Page = 0;
    }

    private void UpdateList(InputState input)
    {
        bool run = true, open = true;
        while (input.TryReadKey(out int key))
        {
            if (GameKeys.ChoiceIndex(key) is var pick and >= 0)
            {
                var (first, end) = Window;
                if (first + pick >= end) continue;
                Selected = first + pick;
                run = false;
                break;
            }
            switch (key)
            {
                case GameKeys.Enter or GameKeys.Space:
                    run = false;
                    break;
                case GameKeys.Escape:
                    run = false;
                    open = false;
                    break;
                // DEVIATION: the original list has no keyboard navigation; arrows move the selection and
                // PageDown is "(More)".
                case GameKeys.Up:
                    Selected = Math.Max(0, Selected - 1);
                    break;
                case GameKeys.Down:
                    Selected = Math.Min(List.Count - 1, Selected + 1);
                    break;
                case GameKeys.Left:
                    Selected = Math.Max(0, Selected - PediaList.Rows);
                    break;
                case GameKeys.Right:
                    Selected = Math.Min(List.Count - 1, Selected + PediaList.Rows);
                    break;
                case GameKeys.PageDown when List.HasMore:
                    Selected = List.NextPage();
                    break;
            }
            if (!run) break;
        }
        _pending = Selected;
        if (run)
        {
            // 0x42b30: keep the selection in a visible column.
            List.Reveal(Selected);
            if (_pageWaitsForRelease)
            {
                if (!input.IsHeld(MouseButtons.Left)) _pageWaitsForRelease = false;
            }
            else if (input.IsHeld(MouseButtons.Left) || input.WasReleased(MouseButtons.Left))
            {
                if (input.WasPressed(MouseButtons.Left)) _pressSeen = true;
                int hit = List.HitTest(input.MouseX, input.MouseY);
                // 0x42b68: a press moves the highlight (also onto "(More)").
                if (hit != -1 && hit != Selected) _pending = hit;
                if (input.WasReleased(MouseButtons.Left) && _pressSeen)
                {
                    _pressSeen = false;
                    if (hit == PediaList.HitMore)
                    {
                        // 0x42b82: "(More)" pages on; with 48 entries or fewer it does nothing.
                        if (List.HasMore) _pending = List.NextPage();
                    }
                    else
                    {
                        run = false;
                        if (hit < 0) open = false;
                    }
                }
            }
            if (_pending >= 0) Selected = _pending;
        }
        if (run) return;
        if (!open)
        {
            Finish();
            return;
        }
        Open(List.Items[Selected]);
    }

    public override void Render(Surface surface)
    {
        if (CurrentTopic is { } topic) LastPage = _pages.Draw(surface, topic, Nation);
        else DrawList(surface, _pending < 0 ? _pending : Selected);
    }

    /// <summary>
    /// FUN_0004273a: the woodtile, the visible three columns (the highlighted entry on a C5 bar in C1, the
    /// others in C0) and, for long lists, "(More)" at the top left over the first entry.
    /// </summary>
    public void DrawList(Surface s, int highlight)
    {
        var theme = _content.Theme;
        var colors = _content.Rules.Colors;
        _pages.DrawBackground(s);
        int last = Math.Min(List.Count, (List.Page + PediaList.VisibleColumns) * PediaList.Rows);
        for (int i = List.Page * PediaList.Rows; i < last; i++)
        {
            if (!List.TryGetPosition(i, out int x, out int y)) continue;
            string label = List.Label(i);
            int pen = colors.C0;
            if (i == highlight)
            {
                s.FillRect(x, y, theme.Font.Measure(label) + 4, theme.Font.Height + 1, theme.Color(colors.C5));
                pen = colors.C1;
            }
            _content.Dialogs.Renderer.DrawText(s, theme.Font, label, x + 2, y + 1, pen);
        }
        if (List.HasMore)
            _content.Dialogs.Renderer.DrawText(s, theme.SmallFont, _content.Misc(109), 5, 5,
                highlight == PediaList.HitMore ? colors.C1 : colors.C0);
    }
}
