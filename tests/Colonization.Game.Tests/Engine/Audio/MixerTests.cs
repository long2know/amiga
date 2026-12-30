using Colonization.Formats.Audio;
using Colonization.Game.Engine.Audio;

namespace Colonization.Game.Tests.Engine.Audio;

public class MixerTests
{
    private const int Rate = 44100;

    /// <summary>One looping square-ish sample (constant 100) triggered on <paramref name="channel"/> at row 0.</summary>
    private static ProTrackerModule Song(int channel, bool stopAtRow1)
    {
        var pattern = new ModNote[64 * 4];
        pattern[channel] = new ModNote(1, 428, 0, 0);
        if (stopAtRow1) pattern[4] = new ModNote(0, 0, 0xF, 0);
        var data = Enumerable.Repeat((sbyte)100, 256).ToArray();
        return new ProTrackerModule
        {
            Samples = [new ModSample("s", data, 0, 64, 0, 256)],
            Orders = [0],
            Patterns = [pattern],
        };
    }

    private static byte[] Pcm(int length, sbyte value) => Enumerable.Repeat((byte)value, length).ToArray();

    private static short[] Render(Mixer m, int frames)
    {
        var buf = new short[frames * 2];
        m.Render(buf);
        return buf;
    }

    [Fact]
    public void EffectPlaysOnRightPaulaChannelAtPeriod428ForItsLength()
    {
        var m = new Mixer(Rate, stereoSeparation: 1);
        m.PlayEffect(Pcm(SoundCatalog.EffectSampleRate / 10, 50)); // 0.1 s
        var first = Render(m, Rate / 20);
        Assert.All(Enumerable.Range(0, Rate / 20), i => Assert.Equal(0, first[i * 2]));
        Assert.Equal(50 * 64 * 2, first[1]);
        Assert.True(m.IsEffectPlaying);
        Render(m, Rate / 20 + 10);
        Assert.False(m.IsEffectPlaying);
    }

    [Fact]
    public void EffectTakesOverMusicChannel2AndMusicResumesAfterwards()
    {
        var m = new Mixer(Rate, stereoSeparation: 1);
        m.PlayMusic(Song(channel: 2, stopAtRow1: false));
        Assert.Equal(100 * 64 * 2, Render(m, 100)[1]);
        m.PlayEffect(Pcm(830, 0)); // ~0.1 s of silence on channel 2
        var during = Render(m, 2000);
        Assert.All(during, s => Assert.Equal(0, s));
        Render(m, Rate / 10);
        Assert.False(m.IsEffectPlaying);
        Assert.Equal(100 * 64 * 2, Render(m, 100)[1]);
    }

    [Fact]
    public void MusicStopsOnF00AndLoopsOtherwise()
    {
        var stopping = new Mixer(Rate);
        stopping.PlayMusic(Song(0, stopAtRow1: true));
        Render(stopping, Rate);
        Assert.False(stopping.IsMusicPlaying);
        Assert.Null(stopping.CurrentSong);

        var looping = new Mixer(Rate);
        looping.PlayMusic(Song(0, stopAtRow1: false));
        Render(looping, Rate * 10); // one 64-row pattern at speed 6 lasts 7.68 s
        Assert.True(looping.IsMusicPlaying);
    }

    [Fact]
    public void VolumeAndMuteScaleOutputWhilePlaybackAdvances()
    {
        var m = new Mixer(Rate, stereoSeparation: 1) { MasterVolume = 0.5f, EffectsVolume = 0.5f };
        m.PlayEffect(Pcm(SoundCatalog.EffectSampleRate, 64));
        Assert.Equal(64 * 64 * 2 / 4, Render(m, 10)[1]);
        m.Muted = true;
        Assert.All(Render(m, Rate / 2), s => Assert.Equal(0, s));
        m.Muted = false;
        Render(m, Rate / 2);
        Assert.False(m.IsEffectPlaying);
    }
}
