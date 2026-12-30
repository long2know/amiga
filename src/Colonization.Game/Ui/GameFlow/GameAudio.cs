using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.Logic.Game;
using Colonization.Game.State;
using Colonization.Game.Ui.Screens.Woodcuts;

namespace Colonization.Game.Ui.GameFlow;

/// <summary>
/// The sound side of a running game: owns the music manager (<see cref="MusicDirector"/>, hunk65) that the game
/// flow ticks every frame, and turns the <see cref="GameMessage.Music"/> / <see cref="GameMessage.Sound"/> cues
/// into its requests. Sound effects follow the "Sound Effects" option (OptionFlags 8, 0x77DC8).
/// </summary>
public sealed class GameAudio
{
    public const int OptionSoundEffects = 8;
    /// <summary>Europe screen (FUN_000723a8) and colony screen (0x6C4A4) tunes.</summary>
    public const int EuropeMusic = 0x2B, ColonyMusic = 0x2C;

    private readonly IAudio _audio;
    private readonly GameHeader _header;

    public GameAudio(IAudio audio, GameHeader header)
    {
        _audio = audio;
        _header = header;
        Music = new MusicDirector(audio, new GameRandom()) { Header = header };
    }

    public MusicDirector Music { get; }

    /// <summary>FUN_000392de from the main loop. Headless audio cannot report a playing song, so nothing is picked.</summary>
    public void Tick(long now)
    {
        if (_audio is NullAudio) return;
        Music.Tick(_audio.IsMusicPlaying, now);
    }

    public void Sfx(int code)
    {
        if ((_header.OptionFlags & OptionSoundEffects) != 0) _audio.PlaySfx(code);
    }

    /// <summary>
    /// A message's cue: <see cref="GameMessage.Music"/> is a track code (≥ 0x20, FUN_000394b6) or a mood
    /// (FUN_000394fa); <see cref="GameMessage.Sound"/> is an effect (≥ 0x40) or an event number of FUN_0003f4fe
    /// whose music cue is made without the picture.
    /// </summary>
    public void Play(GameMessage m)
    {
        if (m.Music >= 0x20) Music.PlayTrack(m.Music);
        else if (m.Music > 0) Music.SetMood(m.Music);
        else if (m.Sound >= 0x40) Sfx(m.Sound);
        else if (m.Sound >= 0) WoodcutEvents.Music((WoodcutKind)m.Sound).Apply(Music);
    }
}
