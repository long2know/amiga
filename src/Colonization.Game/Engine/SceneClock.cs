namespace Colonization.Game.Engine;

/// <summary>
/// Game time in 50 Hz ticks (PAL vertical blank, the rate at which the original polls input and counts
/// delays). Host-agnostic: the host calls <see cref="SceneStack.Update"/> once per tick and the clock
/// advances by exactly one tick, so behaviour is deterministic in headless runs.
/// </summary>
public sealed class Clock
{
    public const int TicksPerSecond = 50;

    public TimeSpan TickDuration { get; } = TimeSpan.FromSeconds(1.0 / TicksPerSecond);

    /// <summary>Ticks elapsed since start.</summary>
    public long Ticks { get; private set; }

    public TimeSpan Elapsed => TimeSpan.FromTicks(TickDuration.Ticks * Ticks);

    public void Advance(int ticks = 1) => Ticks += ticks;

    /// <summary>Number of ticks for a duration (rounded up).</summary>
    public static int ToTicks(TimeSpan t) => (int)Math.Ceiling(t.TotalSeconds * TicksPerSecond);
}
