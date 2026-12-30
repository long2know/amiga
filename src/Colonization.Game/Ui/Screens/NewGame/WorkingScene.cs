using Colonization.Game.Engine;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.NewGame;

/// <summary>
/// hunk15 FUN_00018bd6 / FUN_00018b2c: the "Creating a new world" / "Populating America" window shown while
/// FUN_00034768 builds the game. A 160×60 Intuition window at (80, 70) with a recessed bar (Shine on the
/// bottom/right edges, Shadow on the top/left), "0" and "100" above its ends and "Working...." centred.
/// Each progress post n (FUN_00026f5e, out of 30) fills the bar to 141·n/30 pixels with the Fill pen.
/// The work runs on a background task; the scene finishes when it is done.
/// </summary>
public sealed class WorkingScene : Scene
{
    /// <summary>Window rectangle (FUN_00018bd6: 160×60 centred at (80, 70)).</summary>
    public static readonly Rect Window = new(80, 70, 160, 60);
    /// <summary>Bar width DAT_00079eb6.</summary>
    public const int BarWidth = 141;
    public const int BarX = 9, BarTop = 28, BarBottom = 53;

    private readonly UiTheme _theme;
    private readonly string _title;
    private readonly string _working;
    private readonly Action<Action<int>> _work;
    private readonly bool _inline;
    private Task? _task;
    private volatile int _progress;

    /// <param name="america">Selects the "Populating America" title instead of "Creating a new world".</param>
    /// <param name="work">The work; receives the progress callback (values 0..30).</param>
    /// <param name="runInline">Run the work on the first update instead of a background task (tests, single-threaded hosts).</param>
    public WorkingScene(UiTheme theme, bool america, Action<Action<int>> work, bool runInline = false)
    {
        _theme = theme;
        _work = work;
        _inline = runInline;
        _title = Title(theme.Language, america);
        _working = WorkingText(theme.Language);
    }

    /// <summary>Last progress value posted (DAT_00079eb8), 0..30.</summary>
    public int Progress => _progress;

    /// <summary>Exception thrown by the work, if any.</summary>
    public Exception? Error { get; private set; }

    /// <summary>Window titles (0x73f5e.. per language).</summary>
    public static string Title(string language, bool america) => (language, america) switch
    {
        ("FRE", true) => "Population de l'Amérique",
        ("FRE", false) => "Crée un nouveau monde",
        ("GER", true) => "Besiedeln von Amerika",
        ("GER", false) => "Kreiere Neue Welt",
        (_, true) => "Populating America",
        _ => "Creating a new world",
    };

    /// <summary>The centred IntuiText of the window.</summary>
    public static string WorkingText(string language) => language switch
    {
        "FRE" => "Actif....",
        "GER" => "Bitte warten....",
        _ => "Working....",
    };

    /// <summary>FUN_00018b2c: filled bar width for a progress value (clamped to 30).</summary>
    public static int FillWidth(int progress) => BarWidth * Math.Clamp(progress, 0, 30) / 30;

    public void Report(int step) => _progress = Math.Clamp(step, 0, 30);

    public override void Update(InputState input, TimeSpan dt)
    {
        if (_inline)
        {
            if (!IsFinished) Run();
            Finish();
            return;
        }
        _task ??= Task.Run(Run);
        if (_task.IsCompleted) Finish();
    }

    private void Run()
    {
        try
        {
            _work(Report);
        }
        catch (Exception e)
        {
            Error = e;
        }
    }

    public override void Render(Surface s)
    {
        var p = _theme.ScreenPens;
        var font = _theme.MenuFont;
        IntuitionWindow.Draw(s, Window, p, font, _title, closeGadget: false, depthGadget: false, active: true);
        int ox = Window.X, oy = Window.Y;
        s.HLine(ox + 8, oy + 54, 151 - 8 + 1, p.Shine);
        s.VLine(ox + 151, oy + 27, 54 - 27 + 1, p.Shine);
        s.HLine(ox + 8, oy + 27, 151 - 8 + 1, p.Shadow);
        s.VLine(ox + 8, oy + 27, 54 - 27 + 1, p.Shadow);
        font.Draw(s, "0", ox + 8, oy + 18, p.Pen1);
        font.Draw(s, "100", ox + 156 - font.Measure("100") - 3, oy + 18, p.Pen1);
        font.Draw(s, _working, ox + 80 - font.Measure(_working) / 2, oy + 14, p.Pen1);
        int w = FillWidth(_progress);
        if (w > 0) s.FillRect(ox + BarX, oy + BarTop, w, BarBottom - BarTop + 1, p.Fill);
    }
}
