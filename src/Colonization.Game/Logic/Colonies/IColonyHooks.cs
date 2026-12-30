using Colonization.Game.State;

namespace Colonization.Game.Logic.Colonies;

/// <summary>
/// Calls the colony code makes into subsystems owned elsewhere (markets, combat, natives, politics, UI). Every
/// member has a sensible headless default in <see cref="ColonyHooks"/>.
/// </summary>
public interface IColonyHooks
{
    /// <summary>hunk96 price refresh at the start of a colony turn.</summary>
    void BeforeColonyTurn(ColonyContext context, int colony);

    /// <summary>FUN_0005f542: the colony's fort fires on adjacent enemy ships.</summary>
    void FortFire(ColonyContext context, int colony);

    /// <summary>FUN_0004f87c: natives claim/release land around the colony.</summary>
    void NativeLandClaim(ColonyContext context, int colony);

    /// <summary>FUN_0006c8bc: unit sale price of goods for the nation (market byte - 1, at least 0).</summary>
    int SalePrice(ColonyContext context, Nation nation, int goods);

    /// <summary>Market reaction to <paramref name="amount"/> of <paramref name="goods"/> being sold.</summary>
    void GoodsSold(ColonyContext context, Nation nation, int goods, int amount);

    /// <summary>FUN_0002f9f4 tail: politics reaction after a colony's bells were added to the nation.</summary>
    void BellsProduced(ColonyContext context, Nation nation, int bells);

    /// <summary>FUN_00027896: visibility update after a unit was created at the colony.</summary>
    void UnitCreated(ColonyContext context, int unit);

    /// <summary>Coronado (father 6): reveal a newly founded colony to <paramref name="nation"/>.</summary>
    void RevealColony(ColonyContext context, int nation, int colony);

    /// <summary>FUN_00040402: reseed the RNG from the timer before the starvation roll.</summary>
    void Reseed(ColonyContext context);
}

/// <summary>Default hooks: market prices from <see cref="NationState.MarketBytes"/>, everything else a no-op.</summary>
public class ColonyHooks : IColonyHooks
{
    public static readonly ColonyHooks Default = new();

    public virtual void BeforeColonyTurn(ColonyContext context, int colony) { }
    public virtual void FortFire(ColonyContext context, int colony) { }
    public virtual void NativeLandClaim(ColonyContext context, int colony) { }

    public virtual int SalePrice(ColonyContext context, Nation nation, int goods)
    {
        if ((int)nation >= GameState.PlayerCount) return 0;
        return Math.Max((sbyte)context.State.Nations[(int)nation].MarketBytes[goods] - 1, 0);
    }

    public virtual void GoodsSold(ColonyContext context, Nation nation, int goods, int amount) { }
    public virtual void BellsProduced(ColonyContext context, Nation nation, int bells) { }
    public virtual void UnitCreated(ColonyContext context, int unit) { }
    public virtual void RevealColony(ColonyContext context, int nation, int colony) { }
    public virtual void Reseed(ColonyContext context) => context.Random.Randomize();
}
