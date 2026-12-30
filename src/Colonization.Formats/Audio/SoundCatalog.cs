namespace Colonization.Formats.Audio;

/// <summary>
/// Sound command table recovered from the game's sound dispatcher (hunk09, FUN_00016182 @ 0x16182).
/// The game calls it with a 16-bit event code:
/// <list type="bullet">
/// <item>0 stop all, 1/3 set music volume, 2 stop music, 8 query playing.</item>
/// <item>0x20-0x3F and 0x8022/0x8023: play music "Col&lt;n&gt;.mod" (n from <see cref="MusicEvents"/>).</item>
/// <item>0x40-0x5D: play sound effect "&lt;n&gt;.8" on Paula channel 2 (n from <see cref="EffectEvents"/>).</item>
/// </list>
/// Effects are raw signed 8-bit PCM played by Snd.bin (The Player 4.1A) at period 428
/// (PAL 3546895 / 428 = 8287 Hz), volume 64, one-shot.
/// </summary>
public static class SoundCatalog
{
    public const int EffectPeriod = 428;
    public static int EffectSampleRate => (int)Math.Round(ModPlayer.PalClock / EffectPeriod);

    public static readonly IReadOnlyDictionary<int, int> MusicEvents = new SortedDictionary<int, int>
    {
        [0x20] = 6, [0x21] = 6, [0x22] = 13, [0x23] = 10, [0x24] = 22, [0x25] = 3, [0x26] = 25, [0x27] = 19,
        [0x28] = 7, [0x29] = 7, [0x2A] = 20, [0x2B] = 20, [0x2C] = 23, [0x2D] = 14, [0x2E] = 26, [0x2F] = 11,
        [0x30] = 16, [0x31] = 21, [0x32] = 8, [0x33] = 5, [0x35] = 12, [0x36] = 17, [0x37] = 4, [0x38] = 4,
        [0x39] = 24, [0x3A] = 6, [0x3B] = 6, [0x3C] = 24, [0x3D] = 24, [0x3E] = 24, [0x3F] = 24,
        [0x8022] = 32, [0x8023] = 30,
    };

    /// <summary>Event code -> effect file number (events 0x46,0x47,0x59,0x5A are silent).</summary>
    public static readonly IReadOnlyDictionary<int, int> EffectEvents = BuildEffects();

    private static SortedDictionary<int, int> BuildEffects()
    {
        var d = new SortedDictionary<int, int>();
        for (int e = 0x40; e < 0x5E; e++)
        {
            if (e is 0x46 or 0x47 or 0x59 or 0x5A) continue;
            d[e] = e switch { 0x41 => 0x40, 0x50 or 0x51 => 0x4F, _ => e };
        }
        return d;
    }

    public static string MusicFile(int song) => $"Col{song}.mod";
    public static string EffectFile(int number) => $"{number}.8";
}
