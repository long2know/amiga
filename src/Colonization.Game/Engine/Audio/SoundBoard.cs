using Colonization.Formats.Audio;

namespace Colonization.Game.Engine.Audio;

/// <summary>
/// Plays the game's sound event codes through a <see cref="Mixer"/>, following the dispatcher in
/// hunk09 (FUN_00016182): 0 stops everything, 2 stops the music, 8 queries "music playing",
/// 0x20-0x3F / 0x8022 / 0x8023 start a song (<see cref="SoundCatalog.MusicEvents"/>) and 0x40-0x5D
/// play an effect on Paula channel 2 (<see cref="SoundCatalog.EffectEvents"/>).
/// Requesting the song that is already playing does not restart it (the dispatcher compares the
/// requested "Col%d" name with the loaded one before loading).
/// </summary>
public sealed class SoundBoard
{
    private readonly GameAssets _assets;
    private int _currentSong = -1;

    public Mixer Mixer { get; }

    public SoundBoard(GameAssets assets, Mixer mixer)
    {
        _assets = assets;
        Mixer = mixer;
    }

    /// <summary>Executes an event code; returns the "music playing" state for code 8, otherwise 0.</summary>
    public int Dispatch(int code)
    {
        switch (code)
        {
            case 0:
                Mixer.StopAll();
                _currentSong = -1;
                return 0;
            case 2:
                Mixer.StopMusic();
                _currentSong = -1;
                return 0;
            case 8:
                return Mixer.IsMusicPlaying ? 1 : 0;
        }
        if (SoundCatalog.MusicEvents.TryGetValue(code, out int song)) PlaySong(song);
        else if (SoundCatalog.EffectEvents.TryGetValue(code, out int effect)) Mixer.PlayEffect(_assets.Effect(effect));
        return 0;
    }

    /// <summary>Plays Col&lt;n&gt;.mod unless it is already playing.</summary>
    public void PlaySong(int number)
    {
        if (_currentSong == number && Mixer.IsMusicPlaying) return;
        Mixer.PlayMusic(_assets.Song(number));
        _currentSong = number;
    }
}
