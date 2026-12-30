using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.State;

namespace Colonization.Game.Ui.Screens.Woodcuts;

/// <summary>
/// The in-game music manager of hunk65 (0x39230-0x39554). It keeps a pending track (0x77DB4), the playing track
/// (0x77DB6), the requested mood (0x77DBA), the mood after that (0x77DB8), the mood of the last pick (0x77DBC) and a
/// "start now" flag (0x77DBE). Requests stop the playing song (hunk66_start(1)); <see cref="Tick"/> (FUN_000392de,
/// called from the main loop) starts the pending track or picks one of the mood's songs once the player is idle.
/// <para>
/// Option bits of 0x7A462 (<see cref="GameHeader.OptionFlags"/>), copied to the globals on load: bit 2 → 0x77DC6
/// (background music: the ticker always runs), bit 4 → 0x77DC4 (music enabled: hunk66_start plays codes with
/// bit 0x20 only when set).
/// </para>
/// </summary>
public sealed class MusicDirector
{
    private readonly IAudio _audio;
    private readonly GameRandom _random;
    private long _lastStart = -1;

    /// <param name="random">The music's random stream (the original reseeds rand() from its own saved seed
    /// 0x80B8A around the pick, FUN_00040402 at 0x3935e/0x39438, so the pick does not disturb the game's stream).</param>
    public MusicDirector(IAudio audio, GameRandom random)
    {
        _audio = audio;
        _random = random;
    }

    /// <summary>Game header supplying the option bits and the declaration flag (null = all options on).</summary>
    public GameHeader? Header { get; set; }

    /// <summary>0x76C72: demo mode (every song is a candidate).</summary>
    public bool Demo { get; set; }

    /// <summary>0x77DB6: dispatcher code of the playing song (−1 = none).</summary>
    public int Current { get; private set; } = -1;

    /// <summary>0x77DB4: track requested by <see cref="PlayTrack"/> (−1 = pick from the mood).</summary>
    public int Pending { get; private set; } = -1;

    /// <summary>0x77DBA: mood of the next pick (0 = any).</summary>
    public int Mood { get; private set; }

    /// <summary>0x77DB8: mood restored after the next pick (FUN_000394f2).</summary>
    public int NextMood { get; set; }

    /// <summary>0x77DBC: mood of the last picked song.</summary>
    public int LastMood { get; private set; }

    /// <summary>0x77DBE: start a song at the next tick even without background music.</summary>
    public bool PlayNow { get; private set; }

    private ushort Options => Header?.OptionFlags ?? 0x0E;
    /// <summary>0x77DC4: music enabled (option bit 4).</summary>
    public bool MusicEnabled => (Options & 4) != 0;
    /// <summary>0x77DC6: background music (option bit 2).</summary>
    public bool BackgroundMusic => (Options & 2) != 0;

    /// <summary>
    /// hunk65_start (0x39230): song number 1-26 → dispatcher code. 1-4 → 0x20-0x23, 5 → 0x3A, 6 → 0x3B, 7 → 0x38,
    /// 8-11 → 0x24-0x27, 12 → 0x39, 13-22 → song + 0x1B, 23 → 0x33, 24 → 0x32, 25 → 0x35, 26 → 0x36; else 0x25.
    /// </summary>
    public static int SongCode(int song) => song switch
    {
        >= 1 and <= 4 => 0x1F + song,
        5 => 0x3A,
        6 => 0x3B,
        7 => 0x38,
        >= 8 and <= 11 => 0x1C + song,
        12 => 0x39,
        >= 13 and <= 22 => song + 0x1B,
        23 => 0x33,
        24 => 0x32,
        25 => 0x35,
        26 => 0x36,
        _ => 0x25,
    };

    /// <summary>Jump table 0x393c6: first song and song count of moods 1-4; moods 5-7 are the single songs 23/25/26.</summary>
    public static (int First, int Count) MoodSongs(int mood) => mood switch
    {
        1 => (1, 7),
        2 => (8, 5),
        3 => (13, 6),
        4 => (19, 4),
        5 => (23, 1),
        6 => (25, 1),
        7 => (26, 1),
        _ => (0, 0),
    };

    /// <summary>FUN_000394b6: request a specific track (dispatcher code).</summary>
    public void PlayTrack(int code)
    {
        if (Current == code) return;
        Pending = code;
        if (MusicEnabled && !BackgroundMusic) PlayNow = true;
        if (code >= 0) Dispatch(1);
    }

    /// <summary>FUN_000394fa: set the mood and, when it differs from the last pick's, stop the song so the next
    /// tick picks from it.</summary>
    public void SetMood(int mood)
    {
        Mood = mood;
        if (LastMood == mood) return;
        if (MusicEnabled && !BackgroundMusic) PlayNow = true;
        Dispatch(1);
    }

    /// <summary>FUN_000394ea: the mood of the next pick; the playing song is not changed.</summary>
    public void SelectMood(int mood) => Mood = mood;

    /// <summary>FUN_0003952e: <see cref="SetMood"/> when only event music is on, otherwise just remember the mood.</summary>
    public void SetMoodQuiet(int mood)
    {
        if (MusicEnabled && !BackgroundMusic) SetMood(mood);
        else Mood = mood;
    }

    /// <summary>
    /// FUN_000392de: every 9000 ticks (FUN_00015faa) the playing song is stopped; once the player is idle
    /// (FUN_00016182(8) == 0) and background music or <see cref="PlayNow"/> is on, the pending track starts or a
    /// song of the mood is picked (never the one just played).
    /// </summary>
    /// <param name="playing">The player is still playing a song.</param>
    /// <param name="now">Time in ticks (FUN_00015faa).</param>
    public void Tick(bool playing, long now)
    {
        if (_lastStart >= 0 && now - _lastStart > 9000)
        {
            _lastStart = now;
            Dispatch(1);
            return;
        }
        if ((!BackgroundMusic && !PlayNow) || playing) return;
        _lastStart = now;
        int code = Pending;
        PlayNow = false;
        if (code < 0)
            code = Pick();
        else
            Pending = -1;
        Current = code;
        Dispatch(code);
    }

    private int Pick()
    {
        int first, count;
        bool declared = (Header?.GameFlags & 1) == 1;
        if (!declared)
        {
            (first, count) = (1, 12);
            if (_random.Next(0, 8) == 0) (first, count) = (13, 11);
        }
        else
        {
            (first, count) = (13, 6);
            if (_random.Next(0, 4) == 0) (first, count) = (1, 12);
        }
        if (Demo) (first, count) = (1, 24);
        if (Mood is >= 1 and <= 4) (first, count) = MoodSongs(Mood);
        else if (Mood is >= 5 and <= 7 && SongCode(MoodSongs(Mood).First) != Current) (first, count) = MoodSongs(Mood);

        int song, code;
        do
        {
            song = first + _random.Next(0, count - 1);
            code = SongCode(song);
        } while (code == Current);

        if (Mood == 0)
            Mood = song < 7 ? 1 : song < 13 ? 2 : song < 19 ? 3 : song < 23 ? 4 : song < 25 ? 5 : song < 26 ? 6 : 7;
        LastMood = Mood;
        Mood = NextMood;
        NextMood = 0;
        return code;
    }

    /// <summary>hunk66_start (0x39558): codes below 0x10 always reach the player; music codes (bit 0x20) only
    /// when music is enabled. Code 1 stops the song.</summary>
    private void Dispatch(int code)
    {
        if (code == 1) _audio.StopMusic();
        else if ((code & 0x20) != 0 && MusicEnabled) _audio.PlayMusic(code);
    }
}
