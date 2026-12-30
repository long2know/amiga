namespace Colonization.Game.State;

/// <summary>
/// Complete persistent game state: everything FUN_00031d30 (save, hunk54) writes and FUN_00032b02 (load) reads.
/// See docs/SAVEFORMAT.md for addresses and evidence.
/// </summary>
public sealed class GameState
{
    public const int PlayerCount = 4;
    public const int TribeCount = 8;
    public const int TradeRouteSlots = 12;
    public const int MaxColonies = 48;
    public const int MaxUnits = 300;
    public const int MaxSettlements = 84;

    /// <summary>Save format version DAT_00076c64 (0x0049). Loading a different version fails (codes 2/3).</summary>
    public ushort Version { get; set; } = SaveGame.CurrentVersion;

    /// <summary>Byte after "COLONIZE\0": always 0x1A when written by FUN_00015c7a, ignored by the reader FUN_00015c42.</summary>
    public byte MagicTrailer { get; set; } = 0x1A;

    public GameHeader Header { get; set; } = new();

    /// <summary>0x7A4EA, 4 × 0x34.</summary>
    public Player[] Players { get; set; } = NewArray<Player>(PlayerCount);

    /// <summary>0x7A5BA, 4 × 6.</summary>
    public PlayerView[] PlayerViews { get; set; } = NewArray<PlayerView>(PlayerCount);

    /// <summary>0x7A8FE; count saved in <see cref="GameHeader.ColonyCount"/>.</summary>
    public List<Colony> Colonies { get; set; } = [];

    /// <summary>0x7CEDE; count saved in <see cref="GameHeader.UnitCount"/>.</summary>
    public List<Unit> Units { get; set; } = [];

    /// <summary>0x7EFCA, indexed by <see cref="Nation"/> 0..3.</summary>
    public NationState[] Nations { get; set; } = NewArray<NationState>(PlayerCount);

    /// <summary>0x7F870; count saved in <see cref="GameHeader.DwellingCount"/>.</summary>
    public List<Settlement> Settlements { get; set; } = [];

    /// <summary>0x7FE58, indexed by <see cref="Tribe"/>.</summary>
    public TribeState[] Tribes { get; set; } = NewArray<TribeState>(TribeCount);

    public ReportState Reports { get; set; } = new();

    public MapState Map { get; set; } = new();

    public TailState Tail { get; set; } = new();

    /// <summary>0x7F4DA, always 12 slots; <see cref="GameHeader.TradeRouteCount"/> says how many are used.</summary>
    public TradeRoute[] TradeRoutes { get; set; } = NewArray<TradeRoute>(TradeRouteSlots);

    /// <summary>
    /// Port extension, not part of the original format: the running session's state that the original only kept in
    /// RAM (random seed 0x79268, the AI planning globals, the rumour counters), so that a reloaded game continues
    /// exactly like the one that was saved. Opaque here (see <c>Logic.Game.SessionRuntime</c>); null for original
    /// saves. Written after the trade routes, where the original loader FUN_00032b02 stops reading.
    /// </summary>
    public byte[]? Extension { get; set; }

    public NationState Nation(Nation n) => (int)n < PlayerCount
        ? Nations[(int)n]
        : throw new ArgumentOutOfRangeException(nameof(n), "Only European nations have a nation record.");

    public TribeState Tribe(Tribe t) => Tribes[(int)t];

    /// <summary>
    /// The player shown in the save-slot list (FUN_00026fd6): the first with <see cref="PlayerControl.Human"/>, else player 0.
    /// </summary>
    public int SlotPlayerIndex()
    {
        for (var i = 0; i < Players.Length; i++)
            if (Players[i].Control == PlayerControl.Human) return i;
        return 0;
    }

    private static T[] NewArray<T>(int count) where T : new()
    {
        var a = new T[count];
        for (var i = 0; i < count; i++) a[i] = new T();
        return a;
    }
}
