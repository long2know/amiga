using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine;

/// <summary>
/// One screen or modal dialog. The original is a set of nested modal loops (every popup runs its own
/// loop, e.g. FUN_0001c1a0); the port turns each loop into a scene on a <see cref="SceneStack"/> that is
/// updated once per 50 Hz tick and rendered into the shared 320×200 <see cref="Surface"/>.
/// </summary>
public interface IScene
{
    /// <summary>True if the scene paints the whole screen (scenes below it are not rendered).</summary>
    bool IsOpaque { get; }

    /// <summary>Set when the scene is done; the stack pops it after the update.</summary>
    bool IsFinished { get; }

    /// <summary>Palette this scene wants, or null to keep the one of the scene below.</summary>
    Palette? Palette { get; }

    /// <summary>Non-null while the scene edits text: hosts without a keyboard open the on-screen keyboard
    /// and deliver characters via <see cref="InputState.PushKey"/>.</summary>
    TextInputRequest? TextInput { get; }

    /// <summary>Actions the host may show as on-screen buttons (touch devices with no keyboard).
    /// Activating one pushes its <see cref="ContextAction.Key"/> into the input queue.</summary>
    IReadOnlyList<ContextAction> ContextActions { get; }

    /// <summary>The choices the scene currently shows (popup rows, an open menu drop-down, a list), or null.
    /// Touch hosts render them as large buttons; picking item <c>i</c> pushes <see cref="GameKeys.Choice"/>(i).</summary>
    ChoiceList? Choices { get; }

    /// <summary>Called when pushed onto a stack.</summary>
    void Attach(SceneStack stack);

    /// <summary>Advances one tick. Only the top scene receives input.</summary>
    void Update(InputState input, TimeSpan dt);

    /// <summary>Draws the scene over whatever the scenes below drew.</summary>
    void Render(Surface surface);
}

/// <summary>A scene is editing text (popup name/number fields).</summary>
/// <param name="Current">Text so far.</param>
/// <param name="MaxLength">Maximum characters.</param>
/// <param name="Numeric">Digits only (number input) — hosts can show a numeric keypad.</param>
public sealed record TextInputRequest(string Current, int MaxLength, bool Numeric);

/// <summary>An on-screen action: a label and the key code it injects (see <see cref="GameKeys"/>).</summary>
public sealed record ContextAction(string Label, int Key);

/// <summary>One entry of a <see cref="ChoiceList"/>.</summary>
/// <param name="Label">Plain text (markup stripped, columns joined).</param>
/// <param name="Enabled">False for greyed-out entries, which cannot be picked.</param>
/// <param name="Checked">Checkbox state, or null when the entry is not a checkbox.</param>
public sealed record Choice(string Label, bool Enabled = true, bool? Checked = null);

/// <summary>
/// The choices a scene shows on its 320×200 screen, published so that touch hosts can offer them as large
/// buttons without changing what the game draws. Picking item <c>i</c> (an index into <see cref="Items"/>)
/// pushes the virtual key <see cref="GameKeys.Choice"/>(i); the scene then acts exactly as if that row had
/// been clicked. <see cref="Less"/>/<see cref="More"/> page a list that shows only part of its entries
/// (their keys go into the queue like any <see cref="ContextAction"/>).
/// </summary>
/// <param name="Title">Short heading (the popup's first line, the menu title), or null.</param>
/// <param name="Items">The entries in screen order; at most <see cref="GameKeys.MaxChoices"/>.</param>
/// <param name="Selected">Index of the highlighted entry, or −1.</param>
public sealed record ChoiceList(string? Title, IReadOnlyList<Choice> Items, int Selected = -1,
    ContextAction? Less = null, ContextAction? More = null)
{
    /// <summary>Structural equality (records compare lists by reference); hosts use it to send changes only.</summary>
    public static bool Same(ChoiceList? a, ChoiceList? b) =>
        ReferenceEquals(a, b) || a != null && b != null && a.Title == b.Title && a.Selected == b.Selected &&
        a.Less == b.Less && a.More == b.More && a.Items.SequenceEqual(b.Items);

    /// <summary>Plain label of a popup/menu text: markup ('~', '{', '}') removed, a '|' column joined
    /// with a space, runs of blanks collapsed.</summary>
    public static string Plain(string text)
    {
        var sb = new System.Text.StringBuilder(text.Length);
        foreach (char c in text)
        {
            char d = c is '|' or '\n' or '\t' ? ' ' : c;
            if (d is '~' or '{' or '}') continue;
            if (d == ' ' && (sb.Length == 0 || sb[^1] == ' ')) continue;
            sb.Append(d);
        }
        return sb.ToString().TrimEnd();
    }
}

/// <summary>Convenience base class for scenes.</summary>
public abstract class Scene : IScene
{
    public virtual bool IsOpaque => false;
    public bool IsFinished { get; protected set; }
    public virtual Palette? Palette => null;
    public virtual TextInputRequest? TextInput => null;
    public virtual IReadOnlyList<ContextAction> ContextActions => [];
    public virtual ChoiceList? Choices => null;

    /// <summary>The stack the scene lives on (null until pushed).</summary>
    protected SceneStack? Stack { get; private set; }

    /// <summary>Raised once when the scene finishes (before it is popped).</summary>
    public event Action<Scene>? Finished;

    public virtual void Attach(SceneStack stack) => Stack = stack;

    public abstract void Update(InputState input, TimeSpan dt);
    public abstract void Render(Surface surface);

    /// <summary>Marks the scene finished and raises <see cref="Finished"/>.</summary>
    protected void Finish()
    {
        if (IsFinished) return;
        IsFinished = true;
        Finished?.Invoke(this);
    }
}

/// <summary>
/// Stack of active scenes. Update drives only the top scene; finished scenes are popped. Render paints
/// from the topmost opaque scene upwards so modal dialogs draw over the screen that opened them.
/// </summary>
public sealed class SceneStack
{
    private readonly List<IScene> _scenes = [];

    public SceneStack(IAudio? audio = null, Clock? clock = null)
    {
        Audio = audio ?? NullAudio.Instance;
        Clock = clock ?? new Clock();
    }

    public IAudio Audio { get; }
    public Clock Clock { get; }

    public int Count => _scenes.Count;
    public IScene? Top => _scenes.Count == 0 ? null : _scenes[^1];
    public IReadOnlyList<IScene> Scenes => _scenes;

    /// <summary>
    /// Width of the screen the scenes render into (320, or wider in a widescreen layout; the height is always 200).
    /// <see cref="IWideScene"/>s lay out for this width; every other scene renders into the centred <see cref="View"/>.
    /// </summary>
    public int ScreenWidth { get; set; } = Surface.ScreenWidth;

    /// <summary>The centred 320×200 area of the screen that classic (non-<see cref="IWideScene"/>) scenes draw into.</summary>
    public Rect View => WideScreen.CentredView(ScreenWidth);

    /// <summary>True when <paramref name="scene"/> renders into the centred <see cref="View"/> rather than the whole screen.</summary>
    public bool IsCentred(IScene scene) => ScreenWidth != Surface.ScreenWidth && scene is not IWideScene;

    private readonly WideBackdrop _backdrop = new();

    /// <summary>Set by a scene to ask the host to exit ("Exit to DOS").</summary>
    public bool QuitRequested { get; set; }

    /// <summary>Text-input request of the top scene (null = hide the on-screen keyboard).</summary>
    public TextInputRequest? TextInput => Top?.TextInput;

    /// <summary>Context actions of the top scene.</summary>
    public IReadOnlyList<ContextAction> ContextActions => Top?.ContextActions ?? [];

    /// <summary>Choices of the top scene.</summary>
    public ChoiceList? Choices => Top?.Choices;

    /// <summary>Palette of the topmost scene that defines one.</summary>
    public Palette? Palette
    {
        get
        {
            for (int i = _scenes.Count - 1; i >= 0; i--)
                if (_scenes[i].Palette is { } p) return p;
            return null;
        }
    }

    public void Push(IScene scene)
    {
        _scenes.Add(scene);
        scene.Attach(this);
    }

    /// <summary>Pushes a scene and calls <paramref name="onFinished"/> when it completes.</summary>
    public T Show<T>(T scene, Action<T>? onFinished = null) where T : Scene
    {
        if (onFinished != null) scene.Finished += _ => onFinished(scene);
        Push(scene);
        return scene;
    }

    public IScene? Pop()
    {
        if (_scenes.Count == 0) return null;
        var s = _scenes[^1];
        _scenes.RemoveAt(_scenes.Count - 1);
        return s;
    }

    /// <summary>Replaces the top scene (or pushes when empty).</summary>
    public void Replace(IScene scene)
    {
        Pop();
        Push(scene);
    }

    public void Clear() => _scenes.Clear();

    /// <summary>Raised after every <see cref="Update"/> (whatever scene is on top), e.g. for a music manager.</summary>
    public event Action? Ticked;

    /// <summary>One tick: advances the clock, updates the top scene, pops finished scenes.</summary>
    public void Update(InputState input)
    {
        Clock.Advance();
        if (Top is { } top)
        {
            if (IsCentred(top))
                using (input.BeginView(View))
                    top.Update(input, Clock.TickDuration);
            else top.Update(input, Clock.TickDuration);
        }
        RemoveFinished();
        Ticked?.Invoke();
    }

    private void RemoveFinished()
    {
        for (int i = _scenes.Count - 1; i >= 0; i--)
            if (_scenes[i].IsFinished) _scenes.RemoveAt(i);
    }

    /// <summary>Renders the visible scenes bottom-up into <paramref name="surface"/>.</summary>
    public void Render(Surface surface)
    {
        if (Rendering.DrawListVerifier.Enabled && !surface.IsRecording)
        {
            Rendering.DrawListVerifier.Verify(surface, RenderScenes);
            return;
        }
        RenderScenes(surface);
    }

    /// <summary>
    /// Widescreen: the centred view when the bottom visible (opaque) scene is a centred 320-wide screen whose side areas
    /// got the generated <see cref="WideBackdrop"/>; null otherwise (classic width, the wide map, a custom backdrop).
    /// GPU hosts paint a smooth backdrop over those side areas (docs/ARCHITECTURE.md).
    /// </summary>
    public Rect? BackdropView { get; private set; }

    private void RenderScenes(Surface surface)
    {
        BackdropView = null;
        int first = 0;
        for (int i = _scenes.Count - 1; i >= 0; i--)
            if (_scenes[i].IsOpaque)
            {
                first = i;
                break;
            }
        for (int i = first; i < _scenes.Count; i++)
        {
            var scene = _scenes[i];
            if (!IsCentred(scene))
            {
                scene.Render(surface);
                continue;
            }
            var view = View;
            using (surface.BeginView(view))
                scene.Render(surface);
            if (i == first) RenderBackdrop(surface, scene, view);
        }
    }

    /// <summary>Widescreen: fills the side areas beside a centred screen (the scene's own backdrop, else
    /// <see cref="WideBackdrop"/>).</summary>
    private void RenderBackdrop(Surface surface, IScene scene, Rect view)
    {
        var palette = Palette ?? DefaultPalette;
        if (palette == null) return;
        if (scene is IWideBackdrop custom)
            custom.RenderBackdrop(surface, new Rect(0, 0, view.X, surface.Height),
                new Rect(view.Right, 0, surface.Width - view.Right, surface.Height), palette);
        else
        {
            _backdrop.Render(surface, view, palette);
            BackdropView = view;
        }
    }

    /// <summary>Palette used when no scene defines one (set by <see cref="SceneHost"/>).</summary>
    public Palette? DefaultPalette { get; set; }
}

/// <summary>
/// What a platform host (desktop Colonization.App, browser Colonization.Web) drives: a screen, its palette,
/// a 50 Hz tick fed with input, a quit flag, plus the top scene's text-input request and context
/// actions for touch UIs. Supersedes the host-side IHostedGame. Pure C#; the host owns windowing,
/// scaling, on-screen controls and audio output.
/// </summary>
public sealed class SceneHost
{
    public SceneHost(SceneStack stack, Palette defaultPalette)
    {
        Stack = stack;
        DefaultPalette = defaultPalette;
    }

    /// <summary>The screen: 320×200, or wider in a widescreen layout (<see cref="Resize"/>). Replaced on a resize.</summary>
    public Surface Screen { get; private set; } = new();
    public SceneStack Stack { get; }
    public Palette DefaultPalette
    {
        get => Stack.DefaultPalette!;
        set => Stack.DefaultPalette = value;
    }

    /// <summary>Logical screen width (see <see cref="Resize"/>).</summary>
    public int Width => Screen.Width;

    /// <summary>
    /// Widescreen: sets the logical screen width (clamped to 320..<see cref="WideScreen.MaxWidth"/>; the height stays
    /// 200). The map screen widens; every other screen stays 320 wide, centred. Takes effect on the next tick.
    /// </summary>
    public void Resize(int width)
    {
        width = WideScreen.Clamp(width);
        if (width == Screen.Width) return;
        bool recording = Screen.IsRecording;
        Screen = new Surface(width, Surface.ScreenHeight);
        if (recording) Screen.EnableRecording();
        Stack.ScreenWidth = width;
    }
    public Palette Palette => Stack.Palette ?? DefaultPalette;
    public bool QuitRequested => Stack.QuitRequested || Stack.Count == 0;
    public TextInputRequest? TextInput => Stack.TextInput;
    public IReadOnlyList<ContextAction> ContextActions => Stack.ContextActions;
    public ChoiceList? Choices => Stack.Choices;
    /// <summary>Widescreen: the centred view beside which the side areas show the generated backdrop (see
    /// <see cref="SceneStack.BackdropView"/>), as of the last tick; null when there is none.</summary>
    public Rect? Backdrop => Stack.BackdropView;

    /// <summary>Runs one tick (call <see cref="InputState.BeginTick"/> and feed events first) and redraws.</summary>
    public void Tick(InputState input)
    {
        input.ScreenWidth = Screen.Width;
        if (!Screen.IsRecording)
        {
            Stack.Update(input);
            Stack.Render(Screen);
            return;
        }
        using (Surface.BeginRecordingScope())
        {
            Stack.Update(input);
            Stack.Render(Screen);
        }
    }

    /// <summary>Enhanced mode: whether <see cref="Screen"/> records the draw list of every frame.</summary>
    public bool RecordDrawList
    {
        get => Screen.IsRecording;
        set
        {
            if (value) Screen.EnableRecording();
            else Screen.DisableRecording();
        }
    }

    /// <summary>The draw list of the current frame with its palette (null unless <see cref="RecordDrawList"/>).</summary>
    public Rendering.DrawList? CaptureDrawList()
    {
        var list = Screen.CaptureDrawList();
        if (list != null) list.Palette = Palette;
        return list;
    }
}
