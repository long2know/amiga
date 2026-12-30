using Colonization.Game.Engine;
using Colonization.Game.State;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Ui.Screens.Woodcuts;

/// <summary>Music request made before a woodcut (jump table 0x3f53a of FUN_0003f4fe).</summary>
public enum WoodcutMusicKind
{
    None,
    /// <summary>FUN_000394b6(code): play a specific track.</summary>
    Track,
    /// <summary>FUN_000394fa(mood).</summary>
    Mood,
    /// <summary>FUN_0003952e(mood): the mood only restarts the music when event music alone is on.</summary>
    QuietMood,
    /// <summary>Woodcuts 0/1: FUN_000394fa(mood) only when 0x77DC4 is set and 0x77DC6 clear.</summary>
    MoodIfEventMusic,
}

/// <summary>Music cue of a woodcut (<see cref="WoodcutMusicKind"/> and its track code or mood).</summary>
public readonly record struct WoodcutMusic(WoodcutMusicKind Kind, int Value)
{
    /// <summary>Applies the cue to the music manager.</summary>
    public void Apply(MusicDirector music)
    {
        switch (Kind)
        {
            case WoodcutMusicKind.Track: music.PlayTrack(Value); break;
            case WoodcutMusicKind.Mood: music.SetMood(Value); break;
            case WoodcutMusicKind.QuietMood: music.SetMoodQuiet(Value); break;
            case WoodcutMusicKind.MoodIfEventMusic:
                if (music.MusicEnabled && !music.BackgroundMusic) music.SetMood(Value);
                break;
        }
    }
}

/// <summary>
/// FUN_0003f4fe (hunk78): the game's entry point for woodcuts. Woodcuts above 0 are shown once per game: when
/// event flag n (0x7A4E6) is already set nothing happens (result 1), otherwise the flag is set. Then the music
/// cue of <see cref="Music"/> is made and FUN_00035d06 shows the picture (<see cref="WoodcutScene"/>).
/// The victory picture (Win.pik) is not a woodcut; see <c>Reports.VictoryScene</c>.
/// </summary>
public static class WoodcutEvents
{
    /// <summary>Jump table 0x3f53a: 0/1 → mood 2 if event music only; 2 → FUN_0003952e(2); 3/4/5/6 → tracks
    /// 0x33/0x35/0x36/0x39; 9 → mood 2; others none.</summary>
    public static WoodcutMusic Music(WoodcutKind kind) => (int)kind switch
    {
        0 or 1 => new(WoodcutMusicKind.MoodIfEventMusic, 2),
        2 => new(WoodcutMusicKind.QuietMood, 2),
        3 => new(WoodcutMusicKind.Track, 0x33),
        4 => new(WoodcutMusicKind.Track, 0x35),
        5 => new(WoodcutMusicKind.Track, 0x36),
        6 => new(WoodcutMusicKind.Track, 0x39),
        9 => new(WoodcutMusicKind.Mood, 2),
        _ => new(WoodcutMusicKind.None, 0),
    };

    /// <summary>0x6180a: the first-contact woodcut for a tribe (word 0x82724): Inca (0) → 5, Aztec (1) → 4, others → 3.</summary>
    public static WoodcutKind ForNativeContact(int tribe) => tribe switch
    {
        0 => WoodcutKind.TheIncaNation,
        1 => WoodcutKind.TheAztecEmpire,
        _ => WoodcutKind.MeetingTheNatives,
    };

    /// <summary>
    /// The once-guard of FUN_0003f4fe: false when woodcut <paramref name="kind"/> (&gt; 0) was already shown,
    /// otherwise marks it shown and returns true. Call it when the game logic decides the woodcut (it is part of
    /// the game state and saved with it).
    /// </summary>
    public static bool Claim(GameHeader header, WoodcutKind kind)
    {
        int n = (int)kind;
        if (n <= 0) return true;
        if (header.GetEventFlag(n)) return false;
        header.SetEventFlag(n, true);
        return true;
    }

    /// <summary>
    /// FUN_0003f4fe(n): once-guard, music cue, picture. Returns the scene, or null when nothing is shown (already
    /// seen, or no picture); <paramref name="closed"/> is called when the woodcut closes (immediately when nothing
    /// is shown).
    /// </summary>
    /// <param name="alreadyClaimed">The event flag was already set by the game logic for this occurrence (e.g.
    /// <c>SessionServices.LandHo</c> / <c>PacificSighted</c> / colony founding set flags 1, 6 and 2), so the
    /// guard is skipped.</param>
    public static WoodcutScene? Trigger(SceneStack stack, GameAssets assets, UiTheme theme, GameHeader header,
        WoodcutKind kind, MusicDirector? music = null, Action? closed = null, bool alreadyClaimed = false)
    {
        if (!alreadyClaimed && !Claim(header, kind))
        {
            closed?.Invoke();
            return null;
        }
        if (music != null) Music(kind).Apply(music);
        var scene = WoodcutScene.Show(stack, assets, theme, kind, closed);
        if (scene == null) closed?.Invoke();
        return scene;
    }

    /// <summary>
    /// FUN_0003b68a (0x3b6d4-0x3b6e0): the declaration of independence sets mood 3 (FUN_000394fa(3)) and shows
    /// woodcut 14 through FUN_0003b67a (FUN_00035d06 directly: no once-guard, no flag); INDEPENDENCE follows.
    /// </summary>
    public static WoodcutScene? DeclareIndependence(SceneStack stack, GameAssets assets, UiTheme theme,
        MusicDirector? music = null, Action? closed = null)
    {
        music?.SetMood(3);
        var scene = WoodcutScene.Show(stack, assets, theme, WoodcutKind.DeclareIndependence, closed);
        if (scene == null) closed?.Invoke();
        return scene;
    }
}
