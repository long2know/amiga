using Colonization.Formats.Audio;

namespace Colonization.Game.Engine.Audio;

/// <summary>
/// Software mixer producing the game's audio as interleaved 16-bit stereo PCM (44.1 kHz by default).
/// Emulates the Amiga setup: the music replayer ("The Player 4.1A", via <see cref="ModPlayer"/>) drives
/// the four Paula channels (0/3 left, 1/2 right) and sound effects are one-shot signed 8-bit samples
/// at period 428 played on Paula channel 2, which they own while playing (the music voice on that
/// channel is silenced meanwhile and a new effect cuts off the previous one).
/// Pure C#: the host pulls samples with <see cref="Render"/>; thread-safe so it may be called from an
/// audio callback while the game thread starts/stops sounds.
/// </summary>
public sealed class Mixer
{
    public const int DefaultSampleRate = 44100;
    /// <summary>Paula channel used for sound effects (dispatcher hunk09 FUN_00016182).</summary>
    public const int EffectChannel = 2;
    /// <summary>Paula channel volume range (0-64).</summary>
    public const int MaxChannelVolume = 64;

    private readonly object _lock = new();
    private readonly double _separation;
    private ModPlayer? _music;
    private short[] _scratch = [];
    private int[] _accum = [];

    private byte[]? _effect;
    private double _effectPos, _effectStep;
    private int _effectVolume;

    private float _master = 1f, _musicVolume = 1f, _effectsVolume = 1f;

    public int SampleRate { get; }

    public Mixer(int sampleRate = DefaultSampleRate, double stereoSeparation = 0.6)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        SampleRate = sampleRate;
        _separation = Math.Clamp(stereoSeparation, 0, 1);
    }

    /// <summary>Overall output volume 0..1.</summary>
    public float MasterVolume { get => _master; set => _master = Math.Clamp(value, 0f, 1f); }
    /// <summary>Music volume 0..1.</summary>
    public float MusicVolume { get => _musicVolume; set => _musicVolume = Math.Clamp(value, 0f, 1f); }
    /// <summary>Sound-effect volume 0..1.</summary>
    public float EffectsVolume { get => _effectsVolume; set => _effectsVolume = Math.Clamp(value, 0f, 1f); }
    /// <summary>Silences the output; playback keeps advancing so sound resumes in time when unmuted.</summary>
    public bool Muted { get; set; }

    /// <summary>The module currently playing (null when none or finished).</summary>
    public ProTrackerModule? CurrentSong { get; private set; }

    public bool IsMusicPlaying
    {
        get { lock (_lock) return _music != null && !_music.Ended; }
    }

    public bool IsEffectPlaying
    {
        get { lock (_lock) return _effect != null; }
    }

    /// <summary>
    /// Starts a song from the beginning, replacing the current one. With <paramref name="loop"/> the
    /// song repeats when its order list wraps or jumps back (as the original replayer does); an F00
    /// command always ends it.
    /// </summary>
    public void PlayMusic(ProTrackerModule song, bool loop = true)
    {
        var player = new ModPlayer(song, SampleRate, _separation) { StopOnLoop = !loop, HonourStopCommand = true };
        lock (_lock)
        {
            _music = player;
            CurrentSong = song;
            UpdateEffectChannelMute();
        }
    }

    public void StopMusic()
    {
        lock (_lock)
        {
            _music = null;
            CurrentSong = null;
        }
    }

    /// <summary>
    /// Plays a one-shot signed 8-bit PCM effect on <see cref="EffectChannel"/> at
    /// <see cref="SoundCatalog.EffectSampleRate"/> (period 428) and Paula volume 64 unless given.
    /// </summary>
    public void PlayEffect(byte[] signedPcm, int period = SoundCatalog.EffectPeriod, int volume = MaxChannelVolume)
    {
        ArgumentNullException.ThrowIfNull(signedPcm);
        if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
        lock (_lock)
        {
            if (signedPcm.Length == 0) { _effect = null; UpdateEffectChannelMute(); return; }
            _effect = signedPcm;
            _effectPos = 0;
            _effectStep = ModPlayer.PalClock / period / SampleRate;
            _effectVolume = Math.Clamp(volume, 0, MaxChannelVolume);
            UpdateEffectChannelMute();
        }
    }

    public void StopEffects()
    {
        lock (_lock)
        {
            _effect = null;
            UpdateEffectChannelMute();
        }
    }

    public void StopAll()
    {
        lock (_lock)
        {
            _music = null;
            CurrentSong = null;
            _effect = null;
        }
    }

    private void UpdateEffectChannelMute()
    {
        if (_music != null) _music.MutedChannels = _effect != null ? 1 << EffectChannel : 0;
    }

    /// <summary>
    /// Fills <paramref name="stereo"/> (interleaved L,R) completely — silence where nothing plays —
    /// and returns the number of frames rendered.
    /// </summary>
    public int Render(Span<short> stereo)
    {
        int frames = stereo.Length / 2;
        lock (_lock)
        {
            if (_accum.Length < frames * 2) _accum = new int[frames * 2];
            var acc = _accum.AsSpan(0, frames * 2);
            acc.Clear();
            MixMusic(acc, frames);
            MixEffect(acc, frames);

            float master = Muted ? 0f : _master;
            for (int i = 0; i < frames * 2; i++)
                stereo[i] = (short)Math.Clamp((int)MathF.Round(acc[i] * master), short.MinValue, short.MaxValue);
            if ((stereo.Length & 1) != 0) stereo[^1] = 0;
        }
        return frames;
    }

    private void MixMusic(Span<int> acc, int frames)
    {
        if (_music == null) return;
        if (_scratch.Length < frames * 2) _scratch = new short[frames * 2];
        var buf = _scratch.AsSpan(0, frames * 2);
        int done = 0;
        while (done < frames && !_music.Ended)
        {
            int n = _music.Render(buf[(done * 2)..]);
            if (n == 0) break;
            done += n;
        }
        if (_music.Ended)
        {
            _music = null;
            CurrentSong = null;
        }
        float v = _musicVolume;
        for (int i = 0; i < done * 2; i++) acc[i] += (int)MathF.Round(buf[i] * v);
    }

    // Same voice scaling and LRRL panning as ModPlayer so effects sit at the music's level.
    private void MixEffect(Span<int> acc, int frames)
    {
        if (_effect == null) return;
        var data = _effect;
        const bool left = false; // Paula channels 1 and 2 are on the right
        double gainSame = (1 + _separation) / 2, gainOther = (1 - _separation) / 2;
        double scale = _effectVolume * 2 * _effectsVolume;
        double gl = scale * (left ? gainSame : gainOther), gr = scale * (left ? gainOther : gainSame);
        for (int i = 0; i < frames; i++)
        {
            int ip = (int)_effectPos;
            if (ip >= data.Length) { _effect = null; break; }
            double fr = _effectPos - ip;
            int s0 = (sbyte)data[ip], s1 = ip + 1 < data.Length ? (sbyte)data[ip + 1] : s0;
            double s = s0 * (1 - fr) + s1 * fr;
            acc[i * 2] += (int)Math.Round(s * gl);
            acc[i * 2 + 1] += (int)Math.Round(s * gr);
            _effectPos += _effectStep;
        }
        if (_effect != null && (int)_effectPos >= data.Length) _effect = null;
        UpdateEffectChannelMute();
    }
}
