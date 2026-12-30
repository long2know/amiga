using Colonization.Formats.Audio;
using Colonization.Game.Engine.Audio;

namespace Colonization.Game.Engine;

/// <summary>
/// Audio requests from the game. Codes are the original sound dispatcher's event codes
/// (FUN_00016182, see <see cref="SoundCatalog"/>): music 0x20–0x3F / 0x8022 / 0x8023, effects 0x40–0x5D.
/// </summary>
public interface IAudio
{
    void PlayMusic(int eventCode);
    void PlaySfx(int eventCode);
    void StopMusic();

    /// <summary>A song is playing (FUN_00016182(8)); false when the output cannot tell.</summary>
    bool IsMusicPlaying => false;
}

/// <summary>Routes requests to the <see cref="SoundBoard"/> (code 2 = stop music).</summary>
public sealed class SoundBoardAudio(SoundBoard board) : IAudio
{
    public void PlayMusic(int eventCode) => board.Dispatch(eventCode);
    public void PlaySfx(int eventCode) => board.Dispatch(eventCode);
    public void StopMusic() => board.Dispatch(2);
    public bool IsMusicPlaying => board.Dispatch(8) != 0;
}

/// <summary>Silent audio (headless runs and tests).</summary>
public sealed class NullAudio : IAudio
{
    public static readonly NullAudio Instance = new();
    public void PlayMusic(int eventCode) { }
    public void PlaySfx(int eventCode) { }
    public void StopMusic() { }
}
