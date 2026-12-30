namespace Colonization.Game.Logic;

/// <summary>
/// The game's only random number generator: the C runtime rand()/srand() pair in hunk00 plus the
/// range helper in hunk80 that every game system calls. All arithmetic is 16-bit like the original.
/// The whole state is the 16-bit <see cref="Seed"/> (global word 0x79268, initially 0), so saving and
/// restoring it reproduces the sequence exactly.
/// </summary>
public sealed class GameRandom
{
    /// <summary>Largest value returned by <see cref="Rand"/>.</summary>
    public const int RandMax = 0x7FFF;

    /// <summary>Global word 0x79268 (A4-0x2070).</summary>
    public ushort Seed { get; set; }

    public GameRandom() { }

    public GameRandom(ushort seed) => Seed = seed;

    /// <summary>
    /// rand(), FUN_00011b18: r = (3677 * seed + 3680) &amp; 0x7FFF; seed = r - 1; returns r (0..0x7FFF).
    /// </summary>
    public int Rand()
    {
        int r = (ushort)(Seed * 3677 + 0xE60) & 0x7FFF;
        Seed = (ushort)(r - 1);
        return r;
    }

    /// <summary>srand(n), FUN_00011b46: seed = n - 1 (16-bit).</summary>
    public void Srand(int n) => Seed = (ushort)(n - 1);

    /// <summary>FUN_000403ec(long n): srand(n &amp; 0x7FFF). Used for reproducible per-turn reseeding (FUN_0004e5b6).</summary>
    public void SeedFrom(int n) => Srand(n & 0x7FFF);

    /// <summary>
    /// FUN_000403d4 / FUN_00040402: srand(timer &amp; 0x7FFF), where the timer is the long at 0x79e20 read by
    /// FUN_00015fb4 (a tick counter). Callers pass their own tick value.
    /// </summary>
    public void Randomize(long ticks) => Srand((int)(ticks & 0x7FFF));

    /// <summary>Randomizes from the environment tick count (the port's equivalent of the original timer).</summary>
    public void Randomize() => Randomize(Environment.TickCount64);

    /// <summary>
    /// FUN_00040406(lo, hi): lo + (short)(rand() * (hi - lo + 1) / 0x7FFF), 32-bit signed multiply and
    /// truncating divide, 16-bit result. Note the original quirk: rand() == 0x7FFF yields hi + 1.
    /// </summary>
    public int Next(int lo, int hi)
    {
        short l = (short)lo;
        int range = (short)((short)hi - l + 1);
        int q = unchecked(Rand() * range) / 0x7FFF;
        return (short)(q + l);
    }

    /// <summary>Convenience for Next(0, n - 1), the common "pick one of n" pattern (also returns n when rand() == 0x7FFF).</summary>
    public int Below(int n) => Next(0, n - 1);

    public GameRandom Clone() => new(Seed);
}
