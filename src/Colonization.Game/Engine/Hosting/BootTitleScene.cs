using System.Text;
using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine.Hosting;

/// <summary>
/// Boot scene on the Game scene contract, shown by hosts until the ported start-up flow is wired in:
/// the original title picture (OpenMenu.pik) with the startup music (event 0x38 → Col4.mod, issued first
/// thing by the startup routine hunk54 FUN_00035220). Pointer presses play a sound effect and are
/// reported with their device (mouse/touch/pen), zoom steps are counted, and tapping the text field at the
/// bottom right requests text input (<see cref="Scene.TextInput"/>) whose characters are echoed there
/// (Enter ends text entry), and Enter/Esc are published as <see cref="Scene.ContextActions"/>. Escape quits.
/// Lets hosts check scaling, input, touch mapping, on-screen keyboard/buttons and audio.
/// </summary>
public sealed class BootTitleScene : Scene
{
    public const int StartupMusicEvent = 0x38;
    public const int ClickEffectEvent = 0x40;
    private const int MaxTextLength = 24;

    /// <summary>Text field (screen coordinates) that requests text input when tapped.</summary>
    public static readonly Rect TextField = new(164, 186, 154, 13);

    // Pointer pens 17-19 (Palette.RuntimeSlotDefaults); '1' = 17, '2' = 18, '3' = 19.
    private static readonly string[] PointerShape =
    [
        "33..........",
        "313.........",
        "3113........",
        "31113.......",
        "311113......",
        "3111113.....",
        "31111113....",
        "311111113...",
        "3111111113..",
        "31111133333.",
        "3113113.....",
        "313.3113....",
        "33..3113....",
        ".....3113...",
        ".....3113...",
        "......33....",
    ];

    private readonly IndexedImage _title;
    private readonly BitmapFont _font;
    private readonly Palette _palette;
    private readonly StringBuilder _typed = new();
    private bool _started;
    private string _status = "";
    private int _zoom;
    private int _mouseX, _mouseY;

    public BootTitleScene(GameAssets assets)
    {
        _title = assets.Picture("OpenMenu").Image;
        _palette = assets.Palette("OpenMenu.pik");
        _font = assets.Font("fonttiny", 8);
    }

    public override bool IsOpaque => true;
    public override Palette? Palette => _palette;
    private static readonly ContextAction[] Actions = [new("Enter", GameKeys.Enter), new("Esc", GameKeys.Escape)];

    public bool WantsTextInput { get; private set; }
    public override TextInputRequest? TextInput => WantsTextInput ? new TextInputRequest(_typed.ToString(), MaxTextLength, false) : null;
    public override IReadOnlyList<ContextAction> ContextActions => Actions;
    public string TypedText => _typed.ToString();
    public string Status => _status;

    public override void Update(InputState input, TimeSpan dt)
    {
        if (!_started)
        {
            Stack?.Audio.PlayMusic(StartupMusicEvent);
            _started = true;
        }
        _mouseX = input.MouseX;
        _mouseY = input.MouseY;
        if (input.Pressed != MouseButtons.None)
        {
            Stack?.Audio.PlaySfx(ClickEffectEvent);
            _status = $"{input.Pointer} {input.Pressed} {input.MouseX},{input.MouseY}";
            if (input.WasPressed(MouseButtons.Left)) WantsTextInput = TextField.Contains(input.MouseX, input.MouseY);
        }
        else if (input.WasReleased(MouseButtons.Left) && input.IsDragging)
            _status = $"{input.Pointer} drag {input.DragStartX},{input.DragStartY} to {input.MouseX},{input.MouseY}";
        if (input.Zoom != 0)
        {
            _zoom += input.Zoom;
            _status = $"{input.Pointer} zoom {_zoom:+0;-0;0}";
        }
        while (input.TryReadKey(out int key))
        {
            switch (key)
            {
                case GameKeys.Escape:
                    if (Stack != null) Stack.QuitRequested = true;
                    break;
                case GameKeys.Backspace when WantsTextInput && _typed.Length > 0:
                    _typed.Length--;
                    break;
                case GameKeys.Enter:
                    WantsTextInput = false;
                    _status = "key Enter";
                    break;
                case GameKeys.Menu:
                    _status = "key Menu";
                    break;
                default:
                    if (WantsTextInput && GameKeys.IsCharacter(key)) { if (_typed.Length < MaxTextLength) _typed.Append((char)key); }
                    else _status = GameKeys.IsCharacter(key) ? $"key '{(char)key}'" : $"key 0x{key:X}";
                    break;
            }
        }
    }

    public override void Render(Surface screen)
    {
        screen.Clear(0);
        screen.Blit(_title, 0, 0);
        if (WantsTextInput) screen.DrawRect(TextField.X - 2, TextField.Y - 1, TextField.W + 2, TextField.H + 1, 1);
        if (_status.Length > 0) _font.Draw(screen, _status, 4, Surface.ScreenHeight - _font.Height - 2, 1);
        if (_typed.Length > 0) _font.Draw(screen, _typed.ToString(), TextField.X + 2, Surface.ScreenHeight - _font.Height - 2, 1);
        for (int y = 0; y < PointerShape.Length; y++)
            for (int x = 0; x < PointerShape[y].Length; x++)
                if (PointerShape[y][x] is >= '1' and <= '3')
                    screen.SetPixel(_mouseX + x, _mouseY + y, (byte)(16 + PointerShape[y][x] - '0'));
    }
}
