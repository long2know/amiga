using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.Woodcuts;

/// <summary>
/// FUN_00035d06 (hunk56): one woodcut. The sheet WdCut&lt;nn&gt;.ss is loaded (FUN_0002a116, after the map sheets
/// are freed by FUN_00015abc); its frame 0 (192 × 113 at its stored position 63, 40; colours 16-31 of the
/// Viceroy palette, no palette change) is drawn into the back buffer 0x76C76 (FUN_00035cea). FUN_0001891e(caption,
/// 0x3f, 0x28, 0xc0, 0x71) opens a titled window with close/depth gadgets and a Continue gadget, and hunk71_start
/// (0x3c370 → FUN_000144d8) copies the buffer into the window interiors. The caption is line nn of @WOODCUT (the
/// "year: text" string built first is overwritten by the text alone). The window waits until it is closed
/// (0x74536) or a key ≤ 0xff is read (FUN_00013362), then FUN_0001890a closes it and the map is redrawn
/// (FUN_0002a154, FUN_000363ca).
/// <para>
/// The scene is drawn over the scene below it (the map): the window interior shows what lies beneath, with the
/// picture over it.
/// </para>
/// </summary>
public sealed class WoodcutScene : Scene
{
    /// <summary>Content rectangle of FUN_0001891e(…, 0x3f, 0x28, 0xc0, 0x71), plus the Continue gadget row.</summary>
    public static readonly Rect Content = new(0x3f, 0x28, 0xc0, 0x71 + IntuitionWindow.FontHeight + 4);

    private static readonly ContextAction[] Actions = [new("Continue", GameKeys.Enter)];

    private readonly GameAssets _assets;
    private readonly UiTheme _theme;
    private readonly SpriteFrame _picture;
    private bool _pressed;

    /// <exception cref="ArgumentException">The woodcut has no picture (see <see cref="HasPicture"/>).</exception>
    public WoodcutScene(GameAssets assets, UiTheme theme, WoodcutKind kind)
    {
        if (!HasPicture(assets, kind)) throw new ArgumentException($"Woodcut {(int)kind} has no picture.", nameof(kind));
        _assets = assets;
        _theme = theme;
        Kind = kind;
        _picture = assets.Sheet(SheetName(kind)).Frames[0];
        Title = Caption(assets, kind);
        Window = IntuitionWindow.Outer(Content, titled: true);
    }

    public WoodcutKind Kind { get; }
    public string Title { get; }
    public Rect Window { get; }
    public Rect Inner => IntuitionWindow.Inner(Window, true);
    public Rect ContinueGadget => IntuitionWindow.ContinueGadget(Window);

    public override Palette? Palette => _assets.Palettes.Viceroy;
    public override IReadOnlyList<ContextAction> ContextActions => Actions;

    /// <summary>Sheet name of a woodcut ("WdCut01" .. "WdCut14").</summary>
    public static string SheetName(WoodcutKind kind) => $"WdCut{(int)kind:00}";

    /// <summary>FUN_0002a116 succeeds only for the woodcuts with a sheet (1-14).</summary>
    public static bool HasPicture(GameAssets assets, WoodcutKind kind) =>
        (int)kind is >= 0 and <= 99 && assets.Data.Contains("Exe/" + SheetName(kind) + ".ss");

    /// <summary>Line <paramref name="kind"/> (0-based) of @WOODCUT in WoodCut&lt;LANG&gt;.txt.</summary>
    public static string Caption(GameAssets assets, WoodcutKind kind)
    {
        var lines = assets.Text("WoodCut")["WOODCUT"].Body.Split('\n');
        int n = (int)kind;
        return n >= 0 && n < lines.Length ? lines[n].TrimEnd('\r') : "";
    }

    /// <summary>
    /// FUN_00035d06: pushes the woodcut. Returns null (nothing shown, the original's result 1) when the woodcut
    /// has no picture; <paramref name="closed"/> is then not called.
    /// </summary>
    public static WoodcutScene? Show(SceneStack stack, GameAssets assets, UiTheme theme, WoodcutKind kind,
        Action? closed = null)
    {
        if (!HasPicture(assets, kind)) return null;
        return stack.Show(new WoodcutScene(assets, theme, kind), closed == null ? null : _ => closed());
    }

    /// <summary>Closes the woodcut (Continue).</summary>
    public void Close()
    {
        if (!IsFinished) Finish();
    }

    public override void Update(InputState input, TimeSpan dt)
    {
        while (input.TryReadKey(out int key))
            if (key <= 0xff)
            {
                Close();
                return;
            }
        int mx = input.MouseX, my = input.MouseY;
        if (input.WasPressed(MouseButtons.Left))
        {
            if (ContinueGadget.Contains(mx, my)) _pressed = true;
            else if (IntuitionWindow.CloseGadget(Window).Contains(mx, my)) Close();
        }
        if (_pressed && input.WasReleased(MouseButtons.Left))
        {
            _pressed = false;
            if (ContinueGadget.Contains(mx, my)) Close();
        }
    }

    public override void Render(Surface s)
    {
        var inner = Inner;
        var under = s.Crop(inner.X, inner.Y, inner.W, inner.H);
        IntuitionWindow.Draw(s, Window, _theme.ScreenPens, _theme.MenuFont, Title, closeGadget: true, depthGadget: true,
            active: true);
        s.CopyRect(under, new Rect(0, 0, inner.W, inner.H), inner.X, inner.Y);
        var clip = s.Clip;
        s.Clip = clip.Intersect(inner);
        s.DrawFrame(_picture, 0, 0);
        s.Clip = clip;
        IntuitionWindow.DrawContinue(s, ContinueGadget, IntuitionWindow.ContinueLabel(_theme.Language), _theme.ScreenPens,
            _theme.MenuFont, _pressed);
    }
}
