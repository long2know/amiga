using Colonization.App.Input;
using Colonization.Game.Engine;

namespace Colonization.App.Hosting;

/// <summary>
/// The desktop host's side of the Game contract: drives a <see cref="SceneHost"/> at 50 Hz, converts host
/// input events into its <see cref="InputState"/>, and provides the on-screen action-bar buttons (the top
/// scene's <see cref="ContextAction"/>s plus a "Menu" button) and the choice panel (the top scene's
/// <see cref="ChoiceList"/>) for touch / no-keyboard play. Text input
/// requests need no host UI on desktop: typed keys reach the game's key queue as they are pressed.
/// </summary>
public sealed class GameSession
{
    public static readonly ContextAction MenuAction = new("Menu", GameKeys.Menu);

    private readonly GameInputAdapter _adapter = new();

    public GameSession(SceneHost host, bool hasKeyboard)
    {
        Host = host;
        Input = new InputState { HasKeyboard = hasKeyboard };
    }

    public SceneHost Host { get; }
    public InputState Input { get; }
    public Surface Screen => Host.Screen;
    public Formats.Graphics.Palette Palette => Host.Palette;
    public bool QuitRequested => Host.QuitRequested;
    public TextInputRequest? TextInput => Host.TextInput;

    /// <summary>Whether the host shows the action bar (no physical keyboard in use).</summary>
    public bool ShowActionBar => !Input.HasKeyboard;

    /// <summary>Buttons of the action bar: the top scene's actions, then "Menu" unless the scene offers it.</summary>
    public IReadOnlyList<ContextAction> Actions
    {
        get
        {
            var scene = Host.ContextActions;
            return scene.Any(a => a.Key == GameKeys.Menu) ? scene : [.. scene, MenuAction];
        }
    }

    /// <summary>The top scene's choices (popup rows, menu items, lists), or null.</summary>
    public ChoiceList? Choices
    {
        get
        {
            var c = Host.Choices;
            if (!SameEntries(c, _shownChoices)) ChoiceScroll = -1;
            _shownChoices = c;
            return c;
        }
    }

    /// <summary>First entry row the choice panel shows; −1 (reset whenever the entries change) shows the selected one.</summary>
    public int ChoiceScroll { get; set; } = -1;

    private ChoiceList? _shownChoices;

    private static bool SameEntries(ChoiceList? a, ChoiceList? b) =>
        ReferenceEquals(a, b) || a != null && b != null && a.Title == b.Title && a.Items.SequenceEqual(b.Items);

    /// <summary>Picks entry <paramref name="index"/> of the current choices; false if it is not there or disabled.</summary>
    public bool ActivateChoice(int index)
    {
        var c = Host.Choices;
        if (c == null || index < 0 || index >= c.Items.Count || !c.Items[index].Enabled) return false;
        Input.PushKey(GameKeys.Choice(index));
        return true;
    }

    /// <summary>Picks the enabled entry with this label (case-insensitive, or the first that starts with it).</summary>
    public bool ActivateChoice(string label)
    {
        var items = Host.Choices?.Items ?? [];
        int i = Find(l => string.Equals(l, label, StringComparison.OrdinalIgnoreCase));
        if (i < 0) i = Find(l => l.StartsWith(label, StringComparison.OrdinalIgnoreCase));
        return ActivateChoice(i);

        int Find(Func<string, bool> match)
        {
            for (int k = 0; k < items.Count; k++)
                if (items[k].Enabled && match(items[k].Label)) return k;
            return -1;
        }
    }

    /// <summary>Runs one tick with the frame's events, then starts the frame's next tick.</summary>
    public void Tick(InputFrame frame)
    {
        _adapter.Apply(frame, Input);
        Host.Tick(Input);
        frame.NextTick();
    }

    /// <summary>An action-bar button was activated: its key goes into the game's key queue.</summary>
    public void Activate(ContextAction action) => Input.PushKey(action.Key);

    /// <summary>Activates the current action with this label (case-insensitive); false if there is none.</summary>
    public bool Activate(string label)
    {
        var action = Actions.FirstOrDefault(a => string.Equals(a.Label, label, StringComparison.OrdinalIgnoreCase));
        if (action == null) return false;
        Activate(action);
        return true;
    }
}
