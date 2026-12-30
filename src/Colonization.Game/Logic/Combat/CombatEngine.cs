using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Game;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Logic.Politics;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using EuropeStacks = Colonization.Game.Logic.Europe.UnitStacks;
using MapStacks = Colonization.Game.Logic.Units.UnitStacks;

namespace Colonization.Game.Logic.Combat;

/// <summary>
/// The combat module of hunk86/hunk88: FUN_00052b26 (attack resolution and odds), its strength helpers FUN_00055cb4 /
/// FUN_00055dda / FUN_0006490a, the losses FUN_00051d34 / FUN_0005104a, promotion FUN_000526ae, the native raid
/// FUN_00051d84, fortress fire FUN_0005f542 and the attack confirmation of FUN_0002e13e. It works on a
/// <see cref="GameSession"/>; every effect is applied to the session state and the displayed messages are posted to it
/// and collected in a <see cref="CombatResult"/>.
/// </summary>
public sealed partial class CombatEngine
{
    /// <summary>Type of the temporary defender/attacker unit (FUN_00029dc2): its record lives at 0x7A8E4.</summary>
    public const UnitType TempType = (UnitType)23;

    private readonly GameSession _s;
    private readonly ColonyJobs _jobs;
    private CombatResult _result = new();
    private Unit? _ghost;

    public CombatEngine(GameSession session)
    {
        _s = session;
        _jobs = new ColonyJobs(session.Colonies);
    }

    public GameSession Session => _s;

    // ---- combat globals (docs/GLOBALS.md) ---------------------------------------------------------------------------

    /// <summary>0x82708 / 0x8270A: attack / defence modifier flags of the last strength computation.</summary>
    public ushort AttackFlags { get; private set; }
    public ushort DefenceFlags { get; private set; }
    /// <summary>0x8270C / 0x8270E: further combat report flags (liberty bonus, partial move, artillery in a colony).</summary>
    public ushort Flags8270C { get; private set; }
    public ushort Flags8270E { get; private set; }
    /// <summary>0x82710 / 0x82712: unmodified attack / defence values of the last FUN_00055cb4 calls.</summary>
    public int AttackBase { get; private set; }
    public int DefenceBase { get; private set; }
    /// <summary>0x82714: terrain bonus turned into an ambush bonus for the attacker by FUN_00055dda.</summary>
    public int Ambush { get; private set; }
    /// <summary>0x82704: amount of the last cargo slot moved by FUN_000503b4 (used by CARGOCAPTURE).</summary>
    public int CargoAmount { get; private set; }
    /// <summary>0x82718: set by FUN_00050e78 when the capture is reported (cleared when a human picked the cargo).</summary>
    public bool CargoChoice { get; private set; }
    /// <summary>0x7A432: gold stolen by the last raid.</summary>
    public int RaidGold { get; private set; }

    /// <summary>The temporary type record at 0x7A8E4 (type 23), set by hunk40_start and FUN_0005f542.</summary>
    public TempRecord Temp { get; } = new();

    public sealed class TempRecord
    {
        public string Name { get; set; } = "";
        public int Icon { get; set; }
        public int MovesThirds { get; set; }
        public int Attack { get; set; }
        public int Defense { get; set; }
        public int Holds { get; set; }
        public int Pursuit { get; set; }
        public int Evade { get; set; }
    }

    // ---- shorthands -------------------------------------------------------------------------------------------------

    private GameState St => _s.State;
    private GameRules Rules => _s.Rules;
    private GameHeader H => _s.State.Header;
    private WorldMap Map => _s.Map;
    private MapStacks Stacks => _s.MapStacks;
    private EuropeStacks Shared => _s.Units.Shared;
    private NativeContext Natives => _s.Natives;
    private PoliticsContext Politics => _s.Politics;
    private GameRandom Rnd => _s.Random;
    private int Diff => (int)H.Difficulty;
    private bool Declared => (H.GameFlags & GameFlagBits.Declared) != 0;
    private int RefNation => H.Words4AE[0];

    /// <summary>The unit record; the slot just past the table still holds the deleted temporary unit, as in memory.</summary>
    private Unit U(int i) => i >= 0 && i < St.Units.Count ? St.Units[i] : _ghost ?? new Unit { Type = TempType, NationByte = 0 };

    private static int OwnerOf(Unit u) => u.NationByte & 0x0F;
    private int OwnerOf(int unit) => OwnerOf(U(unit));
    private bool IsHuman(int n) => n is >= 0 and < 4 && St.Players[n].Control == PlayerControl.Human;
    private static bool IsShip(int type) => type is >= 13 and <= 18;
    private static bool IsShip(UnitType type) => IsShip((int)type);

    public int AttackOf(int type) => type == (int)TempType ? Temp.Attack : type < Rules.Units.Count ? Rules.Units[type].Attack : 0;
    public int DefenseOf(int type) => type == (int)TempType ? Temp.Defense : type < Rules.Units.Count ? Rules.Units[type].Defense : 0;
    private int HoldsOf(int type) => type == (int)TempType ? Temp.Holds : type < Rules.Units.Count ? (byte)Rules.Units[type].Holds : 0;
    private int PursuitOf(int type) => type == (int)TempType ? Temp.Pursuit : type < Rules.Units.Count ? (byte)Rules.Units[type].Pursuit : 0;
    private int EvadeOf(int type) => type == (int)TempType ? Temp.Evade : type < Rules.Units.Count ? (byte)Rules.Units[type].Evade : 0;
    private string NameOf(int type) => type == (int)TempType ? Temp.Name : type < Rules.Units.Count ? Rules.Units[type].Name : "";

    /// <summary>FUN_00023fca: movement allowance in thirds (the temporary record's for type 23).</summary>
    private int MovesThirds(int unit) => U(unit).Type == TempType ? (byte)Temp.MovesThirds : Stacks.MovesThirds(unit);

    private string Adj(int n) => Politics.NationAdjective(n);
    private string Plural(int n) => Politics.NationPlural(n);
    private string Misc(int i) => Politics.Labels is { } l && i < l.Misc.Count ? l.Misc[i] : "";
    private string JobName(int job) => job >= 0 && job < Rules.Jobs.Count ? Rules.Jobs[job].Name : "";
    private string GoodsName(int g) => g >= 0 && g < Rules.Cargo.Count ? Rules.Cargo[g].Name : "";

    private int ColonyIndexAt(int x, int y) =>
        TileOwners.ColonyOwner(Map, x, y) < 0 ? -1 : Shared.ColonyAt(x, y);

    /// <summary>FUN_0005b6e0(x, y): dwelling on the tile.</summary>
    private int SettlementAt(int x, int y)
    {
        for (int i = 0; i < St.Settlements.Count; i++)
            if (St.Settlements[i].X == x && St.Settlements[i].Y == y) return i;
        return -1;
    }

    /// <summary>Posts a message (FUN_0001d106) to the nation that sees it and records its key.</summary>
    private GameMessage Show(GameMessage m)
    {
        _s.Post(m);
        if (m.Key != null) _result.Messages.Add(m.Key);
        return m;
    }

    /// <summary>Re-issues a message built with <see cref="Info"/> under <paramref name="key"/> and shows it to the
    /// human side of the fight (<paramref name="a"/> first, then <paramref name="b"/>, else the viewing nation).</summary>
    private GameMessage ShowKey(GameMessage m, string key, int a, int b)
    {
        int viewer = IsHuman(a) ? a : IsHuman(b) ? b : H.ViewNation;
        var r = new GameMessage(m.Kind, key, viewer) { Unit = m.Unit, Colony = m.Colony, X = m.X, Y = m.Y };
        for (int i = 0; i < m.Strings.Length; i++) r.Strings[i] = m.Strings[i];
        for (int i = 0; i < m.Numbers.Length; i++) r.Numbers[i] = m.Numbers[i];
        return Show(r);
    }

    private GameMessage Info(string key, int nation, int unit = -1) =>
        new(GameMessageKind.Info, key, Viewer(nation)) { Unit = unit };

    /// <summary>The player a message is shown to: the nation itself when human, else the viewing nation.</summary>
    private int Viewer(int nation) => IsHuman(nation) ? nation : H.ViewNation;

    /// <summary>Records a sound / music / woodcut / animation step and posts it (Kind Sound, the cue as payload) to
    /// <paramref name="viewer"/>.</summary>
    private void Cue(CombatCueKind kind, int code, int viewer, CombatPresentation? animation = null)
    {
        var cue = new CombatCue(kind, code, animation);
        _result.Cues.Add(cue);
        _s.Post(new GameMessage(GameMessageKind.Sound, null, viewer)
        {
            Payload = cue,
            Sound = kind is CombatCueKind.Effect or CombatCueKind.Woodcut ? code : -1,
            Music = kind is CombatCueKind.Mood or CombatCueKind.Track ? code : -1,
        });
    }

    /// <summary>hunk66_start(code), heard by the human side of the fight.</summary>
    private void Sfx(int code, int a, int b) => Cue(CombatCueKind.Effect, code, Viewer2(a, b));

    /// <summary>FUN_0003f4fe(kind): the woodcut is shown once per game (event flag <paramref name="kind"/>).</summary>
    private void Woodcut(int kind, int viewer)
    {
        if (H.GetEventFlag(kind)) return;
        H.SetEventFlag(kind, true);
        Cue(CombatCueKind.Woodcut, kind, viewer);
    }

    // ---- temporary unit ---------------------------------------------------------------------------------------------

    /// <summary>
    /// FUN_00029dc2(icon, x, y, nation, strength) + hunk40_start: fills the temporary type record (attack = defence =
    /// <paramref name="strength"/>, no moves, holds or pursuit) and creates a unit of type 23 on top of (x, y).
    /// </summary>
    private int CreateTemp(int icon, int x, int y, int nation, int strength, string name = "")
    {
        Temp.Name = name;
        Temp.Icon = icon;
        Temp.Attack = Temp.Defense = strength;
        Temp.Holds = Temp.MovesThirds = Temp.Pursuit = Temp.Evade = 0;
        var u = new Unit
        {
            Type = TempType, NationByte = (byte)nation, Home = 0xFF, Byte07 = 0x2D, HoldCount = 0,
        };
        St.Units.Add(u);
        H.UnitCount = (short)St.Units.Count;
        // DEVIATION: FUN_00024766 is approximated by counting the unit like any other so that FUN_000241ba's
        // decrement on deletion balances.
        if (nation < 4) St.Reports.UnitsPerNation[nation]++;
        int index = St.Units.Count - 1;
        Stacks.Place(index, x, y);
        _ghost = null;
        return index;
    }

    /// <summary>FUN_00029e82: deletes the last unit when it is the temporary one; its record stays readable.</summary>
    private void DeleteTemp()
    {
        int last = St.Units.Count - 1;
        if (last < 0 || St.Units[last].Type != TempType) return;
        var u = St.Units[last];
        Shared.Delete(last);
        _ghost = u;
    }
}
