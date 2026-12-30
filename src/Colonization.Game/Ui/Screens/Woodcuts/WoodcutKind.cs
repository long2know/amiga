namespace Colonization.Game.Ui.Screens.Woodcuts;

/// <summary>
/// The woodcut pictures of FUN_0003f4fe / FUN_00035d06. The value is the woodcut number: the event flag
/// (<see cref="State.GameHeader.GetEventFlag"/>, bitset 0x7A4E6) that makes it a once-per-game picture, the sheet
/// WdCut&lt;nn&gt;.ss and line nn of @WOODCUT in WoodCut&lt;LANG&gt;.txt. Sheets exist for 1-14 only; numbers
/// without a sheet show nothing (FUN_00035d06 returns 1).
/// </summary>
public enum WoodcutKind
{
    /// <summary>"A NEW WORLD": no sheet, never shown (no call site uses 0).</summary>
    NewWorld = 0,

    /// <summary>"DISCOVERY OF THE NEW WORLD": the human's first landfall, before LANDHO (0x1d366, hunk15, from
    /// FUN_00036be0 land ho at 0x36e3a).</summary>
    DiscoveryOfTheNewWorld = 1,

    /// <summary>"BUILDING A COLONY": the human founds a colony (0x37936, hunk62); sound effect 0x54 is played first.</summary>
    BuildingAColony = 2,

    /// <summary>"MEETING THE NATIVES": first contact of the human with a tribe other than the Inca/Aztec (0x61828,
    /// hunk94), before the tribe's greeting popup.</summary>
    MeetingTheNatives = 3,

    /// <summary>"THE AZTEC EMPIRE": first contact with the Aztecs (tribe 1; 0x61828).</summary>
    TheAztecEmpire = 4,

    /// <summary>"THE INCA NATION": first contact with the Incas (tribe 0; 0x61828).</summary>
    TheIncaNation = 5,

    /// <summary>"DISCOVERY OF THE PACIFIC OCEAN": a human unit sees Pacific Ocean water (0x27804, hunk34).</summary>
    DiscoveryOfThePacificOcean = 6,

    /// <summary>"ENTERING INDIAN VILLAGE": a human unit enters a native village (0x5ae8a, hunk89).</summary>
    EnteringIndianVillage = 7,

    /// <summary>"THE FOUNTAIN OF YOUTH": rumour result "fountain of youth" (0x2c276, hunk45), after track 0x37
    /// (FUN_000394b6(0x37)).</summary>
    TheFountainOfYouth = 8,

    /// <summary>"CARGO FROM THE NEW WORLD": a human ship with cargo arrives in Europe (0x38d82, hunk63).</summary>
    CargoFromTheNewWorld = 9,

    /// <summary>"MEETING FELLOW EUROPEANS": first contact of the human with another European nation (0x62cf2, hunk94).</summary>
    MeetingFellowEuropeans = 10,

    /// <summary>"COLONY BURNING": a human colony is burned by natives (0x53c9c after mood 1, FUN_000394fa(1);
    /// 0x542ac INDIANBURNCOLONY after effect 0x53 and track 0x32; hunk86).</summary>
    ColonyBurning = 11,

    /// <summary>"COLONY DESTROYED": shown only by the demo's woodcut cycle (0x39162, hunk64).</summary>
    ColonyDestroyed = 12,

    /// <summary>"INDIAN RAID": natives attack a human unit or colony (0x5331c, hunk86) after the attack's sound effect.</summary>
    IndianRaid = 13,

    /// <summary>"DECLARE INDEPENDENCE": FUN_0003b68a calls FUN_00035d06(14) directly (0x3b680, via 0x3b6e0) after
    /// mood 3 (FUN_000394fa(3)) and before INDEPENDENCE; no once-guard, use <see cref="WoodcutEvents.DeclareIndependence"/>.</summary>
    DeclareIndependence = 14,
}
