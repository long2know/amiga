using Colonization.Game.State;

namespace Colonization.Game.Logic.Combat;

/// <summary>
/// What the original shows on the map while it resolves a visible attack (FUN_00052b26 0x532ce..0x534a6), in
/// order: the natives' war cry and the "Indian Raid" woodcut, the combat analysis window, the combat sound, the
/// attacker sliding onto the defender (FUN_000268b8) and the smoke cloud (FUN_00026c9e). Each step is a
/// <see cref="CombatCue"/> (posted as the payload of a <see cref="Game.GameMessageKind.Sound"/> message before the
/// outcome messages); the attack itself is kept in <see cref="CombatResult.Presentation"/>.
/// </summary>
public sealed class CombatPresentation
{
    /// <summary>Sound effect played when the fight starts (hunk66_start): 0x40 musket, 0x41 heavier fire,
    /// 0x42 cannon (ships, artillery), 0x4C cavalry charge; 0 when the war cry stands for it.</summary>
    public const int SfxMusket = 0x40, SfxVolley = 0x41, SfxCannon = 0x42, SfxCavalry = 0x4C;
    /// <summary>War cry of native attackers on a human: 0x3B + the attacker's unit type.</summary>
    public const int SfxWarCryBase = 0x3B;
    /// <summary>FUN_0003f4fe(13): "Indian Raid".</summary>
    public const int RaidWoodcut = 13;

    /// <summary>Animation flag bits of FUN_000268b8's second argument (FUN_00025a02's draw flags): 0xC0 always;
    /// 0x10 = the defender is redrawn over the attacker after the slide; 0x20 = the attacker is not the viewing
    /// nation's.</summary>
    public const int FlagDefenderOver = 0x10, FlagForeign = 0x20;

    /// <summary>War cry (0x3B + type) played before the woodcut, or 0.</summary>
    public int WarCry { get; internal set; }
    /// <summary>The "Indian Raid" woodcut is shown now (first native attack on the human; flag 13 was set).</summary>
    public bool ShowRaidWoodcut { get; internal set; }
    /// <summary>The combat analysis window (hunk87_start) is shown: "Combat Analysis" option (game flag 0x200) and a
    /// human side (or 0x7A47E). Its numbers are those of <see cref="CombatResult"/>.</summary>
    public bool ShowAnalysis { get; internal set; }
    /// <summary>The effect played as the fight starts (<see cref="SfxMusket"/> …), or 0 when none is played (the
    /// war cry was played and the woodcut had already been seen).</summary>
    public int Sound { get; internal set; }

    /// <summary>FUN_000268b8 flags (0xC0 | <see cref="FlagDefenderOver"/> | <see cref="FlagForeign"/>).</summary>
    public int Flags { get; internal set; }
    /// <summary>"Fast Piece Slide" (game flag 0x1000): each slide step waits 8 instead of 10 timer units.</summary>
    public bool FastSlide { get; internal set; }

    public int FromX { get; internal set; }
    public int FromY { get; internal set; }
    public int X { get; internal set; }
    public int Y { get; internal set; }

    /// <summary>Copies of the two units as they were drawn (the logic may delete or change them afterwards).</summary>
    public Unit Attacker { get; internal set; } = new();
    public Unit Defender { get; internal set; } = new();
    /// <summary>1-based Icons.ss frames of the two sprites (the temporary defender's own icon for a colonist or
    /// braves standing in for an undefended colony or dwelling).</summary>
    public int AttackerIcon { get; internal set; }
    public int DefenderIcon { get; internal set; }

    public bool DefenderOver => (Flags & FlagDefenderOver) != 0;
    /// <summary>The defender is drawn on its tile during the slide (FUN_000268b8 def ≥ 0).</summary>
    public bool HasDefender => DefenderIcon != 0;
    /// <summary>The smoke cloud (FUN_00026c9e) follows the slide: true for an attack, false for the winner moving
    /// into a captured colony or onto a beaten ship's tile (0x53db4).</summary>
    public bool Cloud { get; internal set; }

    /// <summary>
    /// FUN_000268b8 timing: the slide moves one pixel per step over a tile (16 &gt;&gt; zoom steps), each step
    /// waiting until FUN_00015fba (vertical blanks × 10) advanced (8 or 10) &lt;&lt; zoom: the number of 50 Hz
    /// ticks per step.
    /// </summary>
    public static int SlideStepTicks(bool fast, int zoom) => (((fast ? 8 : 10) << zoom) + 9) / 10;

    /// <summary>FUN_000268b8: number of one-pixel slide steps at map zoom <paramref name="zoom"/>.</summary>
    public static int SlideSteps(int zoom) => 16 >> zoom;

    /// <summary>FUN_00026c9e: Cloud.ss frames 1..9, each followed by dos.Delay(2) (2 ticks of 50 Hz).</summary>
    public const int CloudFrames = 9, CloudFrameTicks = 2;

    internal static Unit Copy(Unit u) => new()
    {
        X = u.X, Y = u.Y, Type = u.Type, NationByte = u.NationByte, Byte04 = u.Byte04, Byte05 = u.Byte05,
        Home = u.Home, Byte07 = u.Byte07, Orders = u.Orders, DestX = u.DestX, DestY = u.DestY, Byte0B = u.Byte0B,
        HoldCount = u.HoldCount, CargoTypes = (byte[])u.CargoTypes.Clone(),
        CargoAmounts = (byte[])u.CargoAmounts.Clone(), Byte16 = u.Byte16, Specialty = u.Specialty,
    };
}
