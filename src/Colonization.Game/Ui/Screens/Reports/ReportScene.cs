using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.Reports;

/// <summary>
/// Common frame of the advisor reports. hunk82_start (0x42cb8) copies the woodtile buffer over the screen
/// (FUN_0001503e) and opens the report window FUN_0001891e(title, 0, 0x14, 0x138, 0xaa) with a Continue
/// gadget. Each page is drawn in screen coordinates into the woodtile buffer 0x76c76, which FUN_000144fc(0, 0,
/// 0x140, 0xc8) copies to the screen; FUN_00014284 clips the copy to each open window's interior, so the window
/// border, title bar and gadget stay on top. A page waits for a key (code ≤ 0xff) or a click, then the next page
/// is drawn; the last one closes the report.
/// <para>
/// The hunk77 screens (score, rating) use an untitled window whose frame the full-screen blit covers, as the
/// Hall of Fame does (<c>title == null</c>: no chrome, the gadget still answers clicks).
/// </para>
/// </summary>
public abstract class ReportScene : Scene
{
    /// <summary>Content rectangle of the report window: 0x138 × 0xaa at (0, 0x14), plus the Continue gadget.</summary>
    public static readonly Rect Content = new(0, 0x14, 0x138, 0xaa + IntuitionWindow.FontHeight + 4);

    private static readonly ContextAction[] Actions = [new("Continue", GameKeys.Enter)];

    private readonly Surface _buffer = new();
    private bool _pressed;

    protected ReportScene(ReportContext context, string? title)
    {
        Context = context;
        Draw = new ReportDraw(context);
        Title = title;
        Window = IntuitionWindow.Outer(Content, titled: title != null);
    }

    public ReportContext Context { get; }
    public ReportDraw Draw { get; }

    /// <summary>Window title (the report name); null for the chrome-less hunk77 screens.</summary>
    public string? Title { get; }

    public Rect Window { get; }
    public Rect Inner => IntuitionWindow.Inner(Window, Title != null);
    public Rect ContinueGadget => IntuitionWindow.ContinueGadget(Window);

    /// <summary>Current page (0-based).</summary>
    public int Page { get; protected set; }

    /// <summary>Number of pages; at least 1.</summary>
    public abstract int PageCount { get; }

    public override bool IsOpaque => true;
    public override Palette? Palette => Context.Assets.Palettes.Viceroy;
    public override IReadOnlyList<ContextAction> ContextActions => Actions;

    /// <summary>Small-font height (fh).</summary>
    protected int Fh => Context.Small.Height;

    /// <summary>Intro-font height (fh2).</summary>
    protected int Fh2 => Context.Intro.Height;

    protected string Misc(int i) => Context.Misc(i);

    /// <summary>Draws the page in screen coordinates on the woodtile background.</summary>
    protected abstract void DrawPage(Surface s, int page);

    /// <summary>A click on the page at (x, y) outside the gadget; return true when the page handled it.</summary>
    protected virtual bool Click(int x, int y) => false;

    /// <summary>A key (≤ 0xff) pressed on the page; return true when the page handled it instead of advancing.</summary>
    protected virtual bool Key(int key) => false;

    /// <summary>Called when the scene opens (music etc.).</summary>
    protected virtual void Opened() { }

    public override void Attach(SceneStack stack)
    {
        base.Attach(stack);
        Opened();
    }

    /// <summary>Goes to the next page or closes the report after the last one.</summary>
    public void Advance()
    {
        if (IsFinished) return;
        if (Page + 1 < PageCount) Page++;
        else Finish();
    }

    public override void Update(InputState input, TimeSpan dt)
    {
        while (input.TryReadKey(out int key))
            if (key <= 0xff)
            {
                if (!Key(key)) Advance();
                return;
            }
        int mx = input.MouseX, my = input.MouseY;
        if (input.WasPressed(MouseButtons.Left))
        {
            if (ContinueGadget.Contains(mx, my)) _pressed = true;
            else if (Title != null && IntuitionWindow.CloseGadget(Window).Contains(mx, my)) Finish();
            else if (!Click(mx, my)) Advance();
        }
        if (_pressed && input.WasReleased(MouseButtons.Left))
        {
            _pressed = false;
            if (ContinueGadget.Contains(mx, my)) Advance();
        }
    }

    public override void Render(Surface s)
    {
        RenderPage(_buffer, Page);
        s.CopyFrom(_buffer);
        if (Title == null) return;
        var theme = Context.Theme;
        IntuitionWindow.Draw(s, Window, theme.ScreenPens, theme.MenuFont, Title, closeGadget: true, depthGadget: true,
            active: true);
        // FUN_00014284: the content rectangle of the buffer (from y 0x14) goes to (BorderLeft, BorderTop) of the
        // window, which FUN_00017a80 clamped into the screen (x 0, y 5): the page appears 4 pixels right and 4 up
        // of its buffer position, and the buffer rows above 0x14 (most of the subtitle at fh + 6) are not shown.
        var inner = Inner;
        int w = Math.Min(inner.W, Content.W), h = Math.Min(inner.H, Surface.ScreenHeight - Content.Y);
        s.CopyRect(_buffer, new Rect(Content.X, Content.Y, w, h), inner.X, inner.Y);
        IntuitionWindow.DrawContinue(s, ContinueGadget, IntuitionWindow.ContinueLabel(theme.Language), theme.ScreenPens,
            theme.MenuFont, _pressed);
    }

    /// <summary>Renders one page into a full-screen buffer (no window chrome); used by tests and hosts.</summary>
    public void RenderPage(Surface s, int page)
    {
        var clip = s.Clip;
        Context.Renderer.FillBackground(s, 0, 0, Surface.ScreenWidth, Surface.ScreenHeight, UiPens.WoodBackground);
        DrawPage(s, page);
        s.Clip = clip;
    }
}
