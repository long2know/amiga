using Colonization.Game.State;

namespace Colonization.Game.Logic.Colonies;

/// <summary>Messages and notable outcomes of the colony code (the original shows these as dialogs/reports).</summary>
public enum ColonyEventKind
{
    /// <summary>"COMPLETED": a building or unit finished (Value = production code).</summary>
    BuildCompleted,
    /// <summary>The selected building already exists (Value = production code).</summary>
    AlreadyBuilt,
    /// <summary>Hammers are complete but tools are short (Value = tools needed).</summary>
    NeedTools,
    /// <summary>Warehouse expansion when already at the maximum level.</summary>
    WarehouseAtMaximum,
    /// <summary>A wagon train cannot be completed (one per colony).</summary>
    WagonTrainLimit,
    /// <summary>200 food turned into a new free colonist (Value = unit index).</summary>
    NewColonist,
    /// <summary>A colonist starved.</summary>
    ColonistStarved,
    /// <summary>Food shortage this turn but nobody starved.</summary>
    Famine,
    /// <summary>Food is running out (Value = turns of food left, &lt; 4).</summary>
    FoodWarning,
    /// <summary>The colony starved to death and was removed.</summary>
    ColonyStarvedOut,
    /// <summary>Sons of Liberty membership crossed 50% (Flags 4) or 100% (Flags 2); Value = new SoL.</summary>
    SolBonusGained,
    /// <summary>A Sons of Liberty bonus was lost; Value = new SoL.</summary>
    SolBonusLost,
    /// <summary>SoL moved to another 10% band without a bonus change; Value = new SoL.</summary>
    SolChanged,
    /// <summary>The Tory penalty (Flags 8) became active.</summary>
    ToryPenalty,
    /// <summary>The Tory penalty (Flags 8) ended.</summary>
    ToryPenaltyLifted,
    /// <summary>A factory stopped for lack of its raw material (Goods = the input).</summary>
    InputShortage,
    /// <summary>Human colony stock passed another hundred (Goods, Value = new stock).</summary>
    StockThreshold,
    /// <summary>A teacher finished; Colonist = student index, Value = new specialty.</summary>
    ColonistTaught,
    /// <summary>A teacher finished but nobody could be taught (Value = teacher index).</summary>
    NoStudents,
    /// <summary>On-the-job training; Colonist = index, Value = new specialty.</summary>
    ColonistTrained,
    /// <summary>The custom house sold goods (Goods, Value = amount sold).</summary>
    CustomHouseSale,
    /// <summary>Goods beyond the warehouse capacity were lost (Goods, Value = amount lost).</summary>
    GoodsSpoiled,
    /// <summary>A computer player sold its excess goods (Goods, Value = amount).</summary>
    ExcessSold,
    /// <summary>A mine/silver resource near the colony was exhausted.</summary>
    ResourceDepleted,
    /// <summary>A new colony was founded.</summary>
    ColonyFounded,
    /// <summary>The colony could not be founded (colony table full).</summary>
    TooManyColonies,
}

/// <summary>
/// One colony event: <paramref name="Colony"/> is the colony index at the time of the event; <paramref name="Owner"/>
/// and <paramref name="Name"/> are the colony's owner and name then (still valid after the colony was removed).
/// <paramref name="Extra"/> is a second number of some events: the Sons of Liberty flag gained or lost (4 or 2), the
/// tools available (NeedTools), the warehouse capacity (StockThreshold), the number of goods thrown away
/// (GoodsSpoiled) and the student's former specialty (ColonistTaught).
/// </summary>
public sealed record ColonyEvent(ColonyEventKind Kind, int Colony, Goods? Goods = null, int Value = 0, int Colonist = -1,
    int Owner = -1, string? Name = null, int Extra = 0);
