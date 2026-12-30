namespace Colonization.Game.Logic.Natives;

/// <summary>A message raised by the native logic: a GameENG.txt section key plus its main parameters.</summary>
/// <param name="Key">GameENG.txt section key (e.g. "INDIANBURN").</param>
/// <param name="Nation">European nation concerned, −1 if none.</param>
/// <param name="Tribe">Tribe index 0..7, −1 if none.</param>
/// <param name="Value">Message number (gold, goods, …) when the text has one.</param>
public sealed record NativeMessage(string Key, int Nation = -1, int Tribe = -1, int Value = 0);

/// <summary>The village menu entries of FUN_0005abde, numbered as in the original popup.</summary>
public enum VillageAction
{
    None = 0,
    Trade = 1,
    Gift = 2,
    EstablishMission = 3,
    DenounceMission = 4,
    LiveAmongNatives = 5,
    SpeakWithChief = 6,
    InciteNatives = 7,
    DemandTribute = 8,
    Attack = 9,
    Cancel = 10,
}

/// <summary>Outcome of a unit entering a native settlement.</summary>
public sealed class VillageResult
{
    public VillageResult(string key) => MessageKey = key;

    /// <summary>GameENG.txt key of the message shown to a human player ("" when nothing is shown).</summary>
    public string MessageKey { get; set; }
    /// <summary>The acting unit was removed (killed, became a mission, …).</summary>
    public bool UnitLost { get; set; }
    /// <summary>Gold received (positive) or paid (negative) by the nation.</summary>
    public int Gold { get; set; }
    /// <summary>Skill taught / offered (Job value), −1 if none.</summary>
    public int Skill { get; set; } = -1;
    /// <summary>Goods involved (tribute goods, wanted goods …), −1 if none.</summary>
    public int Goods { get; set; } = -1;
    /// <summary>Goods amount involved.</summary>
    public int Amount { get; set; }
    /// <summary>Colony that received goods / is named in the message, −1 if none.</summary>
    public int Colony { get; set; } = -1;
    /// <summary>The chief revealed the surrounding lands (CHIEFAREA).</summary>
    public bool RevealArea { get; set; }
    /// <summary>The scout became a seasoned scout (CHIEFGUIDES + WELLSEASONED).</summary>
    public bool BecameSeasoned { get; set; }
    /// <summary>Further message keys shown after the main one (in order).</summary>
    public List<string> FollowUps { get; } = new();
    /// <summary>Goods the chief wants most (CHIEFHOWDY), most wanted first.</summary>
    public List<int> WantedGoods { get; } = new();
    /// <summary>Nation the missionary incited the tribe against (NOCONTACT, ALREADYSMITE, INDIANWARFARE), −1 if none.</summary>
    public int Target { get; set; } = -1;
}

/// <summary>Outcome of a Lost City Rumour (hunk45_start).</summary>
public sealed class RumourResult
{
    /// <summary>LOSTCITY1..9 outcome number: 1 fountain, 2 Cibola, 3 treasure-trove gold, 4 burial mounds, 5 lost, 6 nothing, 7 small gold, 8 angry tribe, 9 colonist.</summary>
    public int Outcome { get; set; }
    /// <summary>"LOSTCITY{n}".</summary>
    public string MessageKey => "LOSTCITY" + Outcome;
    /// <summary>Burial-mound follow-up ("BURIAL1..3"), null when none.</summary>
    public string? BurialKey { get; set; }
    /// <summary>The mounds were desecrated: "SCREWED" was shown and the tribe is at full tension.</summary>
    public bool Desecrated { get; set; }
    public int Gold { get; set; }
    /// <summary>Treasure train created (index), −1 if none.</summary>
    public int TreasureUnit { get; set; } = -1;
    /// <summary>Treasure amount in gold.</summary>
    public int TreasureAmount { get; set; }
    /// <summary>Free colonist created (index), −1 if none.</summary>
    public int NewUnit { get; set; } = -1;
    /// <summary>The exploring unit vanished.</summary>
    public bool UnitLost { get; set; }
    /// <summary>Number of immigrants the Fountain of Youth offers (FUN_00071580 hook in the Europe code).</summary>
    public int FountainImmigrants { get; set; }
    /// <summary>Tribe angered by the rumour (outcome 8) or the burial mounds, −1 if none.</summary>
    public int AngeredTribe { get; set; } = -1;
    /// <summary>Hernando de Soto made the exploration (all tiles in a radius are revealed by the map code).</summary>
    public bool DeSoto { get; set; }
    /// <summary>The surroundings should be revealed (hunk26_start call at the end of hunk45_start).</summary>
    public bool RevealArea { get; set; }
}
