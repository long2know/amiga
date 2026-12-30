using Colonization.Game.State;
using Colonization.Game.World;

namespace Colonization.Game.Logic.NewGame;

/// <summary>
/// The choices made on the start-up screens before FUN_00034768 builds the new world.
/// </summary>
/// <param name="America">OpenMenu choice 2 ("Start a Game in AMERICA"): the new-game parameter stored in
/// 0x7A464 (<see cref="GameHeader.StartParameter"/>).</param>
/// <param name="Difficulty">DIFFICULTY pick (0x7A482).</param>
/// <param name="HumanNation">PICKNATION pick (0x7A474).</param>
/// <param name="LeaderName">LEADERNAME text (player record +0, at most 23 characters).</param>
/// <param name="World">Words 0x77944..0x7794C: land mass, land form, temperature, climate, erosion.</param>
public sealed record NewGameOptions(bool America, Difficulty Difficulty, Nation HumanNation, string LeaderName,
    WorldOptions World)
{
    /// <summary>LEADERNAME max length passed to FUN_0001d172 (0x33736 moveq #$17).</summary>
    public const int MaxLeaderName = 23;

    /// <summary>
    /// FUN_00034c4a 0x34f30..0x34f5c (menu choices 1–3): the five world words are rolled with
    /// Random(0, 3) (hi pushed as 3, so the quirky value 3 is possible). Choice 3 then overwrites them with 1.
    /// </summary>
    public static WorldOptions RandomWorld(GameRandom random)
    {
        int a = random.Next(0, 3), b = random.Next(0, 3), c = random.Next(0, 3), d = random.Next(0, 3), e = random.Next(0, 3);
        return new WorldOptions { LandMass = a, LandForm = b, Temperature = c, Climate = d, Erosion = e };
    }
}
