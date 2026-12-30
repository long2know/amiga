namespace Colonization.Game.Logic.Combat;

/// <summary>How an attack (FUN_00052b26) ended.</summary>
public enum CombatOutcome
{
    /// <summary>Not resolved: a computer unit with less than a full move, or the human declined HALF.</summary>
    Aborted,
    /// <summary>"Bad defense" (0x549EA): nothing could defend the tile; its units and colony/dwelling are removed.</summary>
    NoDefender,
    /// <summary>Evaluation mode (real = 0): only <see cref="CombatResult.Odds"/> is set.</summary>
    Odds,
    /// <summary>The defending ship evaded (EVASIVE); the attacker went back to its tile.</summary>
    Evaded,
    AttackerWon,
    DefenderWon,
}

/// <summary>What a native raid (FUN_00051d84) did to a colony.</summary>
public enum RaidKind
{
    Nothing = 0,
    Stores = 1,
    Building = 2,
    Ship = 3,
    Gold = 4,
}

/// <summary>
/// The structured outcome of one combat routine call, for the UI: the numbers it used, the effects it applied and the
/// GameENG.txt keys it displayed (in the order shown; the full messages were also posted to the session).
/// </summary>
public sealed class CombatResult
{
    public CombatOutcome Outcome { get; internal set; }
    public int Attacker { get; internal set; } = -1;
    public int Defender { get; internal set; } = -1;
    public int AttackerNation { get; internal set; } = -1;
    public int DefenderNation { get; internal set; } = -1;
    /// <summary>The defender was a temporary unit standing in for an unguarded colony or a dwelling (type 23).</summary>
    public bool TemporaryDefender { get; internal set; }
    public int Colony { get; internal set; } = -1;
    public int Settlement { get; internal set; } = -1;

    public int AttackStrength { get; internal set; }
    public int DefenceStrength { get; internal set; }
    /// <summary>Next(1, attack + defence); the attacker wins when the roll ≤ attack.</summary>
    public int Roll { get; internal set; }
    /// <summary>Evaluation mode: (attack &lt;&lt; 3) / (defence + 1).</summary>
    public int Odds { get; internal set; }
    /// <summary>The flag words 0x82708 (attack), 0x8270A (defence), 0x8270C and 0x8270E the combat report reads.</summary>
    public ushort AttackFlags { get; internal set; }
    public ushort DefenceFlags { get; internal set; }
    public ushort Flags8270C { get; internal set; }
    public ushort Flags8270E { get; internal set; }
    /// <summary>0x82714: terrain bonus that became an ambush bonus for the attacker.</summary>
    public int Ambush { get; internal set; }

    public bool ColonyCaptured { get; internal set; }
    public bool ColonyBurned { get; internal set; }
    public bool SettlementBurned { get; internal set; }
    /// <summary>The burnt dwelling was the tribe's last one.</summary>
    public bool TribeExtinct { get; internal set; }
    /// <summary>Tribe index (0..7) of the burnt dwelling, else -1.</summary>
    public int Tribe { get; internal set; } = -1;
    /// <summary>Natives killed a colonist of a colony defended by nobody.</summary>
    public bool ColonistKilled { get; internal set; }
    /// <summary>Winning braves took the beaten unit's horses / muskets (INDIANWIN2 / INDIANWIN1).</summary>
    public bool AttackerMounted { get; internal set; }
    public bool AttackerArmed { get; internal set; }
    public bool AttackerPromoted { get; internal set; }
    public bool DefenderPromoted { get; internal set; }
    /// <summary>Converts joined the attacker after a mission village was destroyed (INDIANSLAVES).</summary>
    public bool Converted { get; internal set; }
    /// <summary>Treasure found in a burnt village (LOOT).</summary>
    public int Treasure { get; internal set; }
    /// <summary>Gold taken with a captured colony (CAPTURED*).</summary>
    public int Plunder { get; internal set; }
    public RaidKind Raid { get; internal set; }
    /// <summary>Raid details: goods stolen (RAIDSTORES), building destroyed (RAIDBURN), amount of goods or gold.</summary>
    public int RaidGoods { get; internal set; } = -1;
    public int RaidBuilding { get; internal set; } = -1;
    public int RaidAmount { get; internal set; }
    /// <summary>Goods taken from a beaten ship (CARGOCAPTURE).</summary>
    public int CargoCaptured { get; internal set; }
    /// <summary>A beaten ship was damaged and sent for repair (SHIPDAMAGE) rather than sunk.</summary>
    public bool ShipDamaged { get; internal set; }
    /// <summary>Units deleted by the combat (lost units; the temporary defender is not counted).</summary>
    public int UnitsLost { get; internal set; }

    /// <summary>GameENG.txt keys displayed, in order.</summary>
    public List<string> Messages { get; } = [];

    /// <summary>The attack as drawn on the map (visible fights only; null otherwise).</summary>
    public CombatPresentation? Presentation { get; internal set; }
    /// <summary>Sounds, music, woodcuts and map animations of the fight, in the order the original plays them. Each
    /// was also posted as a <see cref="Game.GameMessageKind.Sound"/> message whose payload is the cue.</summary>
    public List<CombatCue> Cues { get; } = [];
}

/// <summary>Kinds of <see cref="CombatCue"/>.</summary>
public enum CombatCueKind
{
    /// <summary>hunk66_start(code): a sound effect (0x40..0x5B).</summary>
    Effect,
    /// <summary>FUN_000394fa(code): music mood.</summary>
    Mood,
    /// <summary>FUN_0003952e(code): music mood, changed at once only when event music alone is on.</summary>
    QuietMood,
    /// <summary>FUN_000394ea(code): mood of the next song pick; the playing song is not changed.</summary>
    NextMood,
    /// <summary>FUN_000394b6(code): music track.</summary>
    Track,
    /// <summary>FUN_0003f4fe(code): woodcut (its event flag was already set by the logic).</summary>
    Woodcut,
    /// <summary>FUN_000268b8 (+ FUN_00026c9e for an attack): unit slide (and smoke cloud) of
    /// <see cref="CombatCue.Animation"/>.</summary>
    Animation,
}

/// <summary>One presentation step of a fight (see <see cref="CombatResult.Cues"/>).</summary>
public sealed record CombatCue(CombatCueKind Kind, int Code, CombatPresentation? Animation = null);
