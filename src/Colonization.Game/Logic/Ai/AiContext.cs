using Colonization.Game.Logic.Colonies;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Natives;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using EuropeStacks = Colonization.Game.Logic.Europe.UnitStacks;
using MapStacks = Colonization.Game.Logic.Units.UnitStacks;

namespace Colonization.Game.Logic.Ai;

/// <summary>
/// Everything the computer-player routines (hunk83, hunk92 FUN_0005c9a8, hunk36 FUN_00027d44) read or call. The
/// subsystem objects are the ports of the routines the original AI calls directly; the <see cref="Services"/> are
/// the same <see cref="IUnitServices"/> the human unit code uses (combat FUN_00052b26, villages, rumours…).
/// </summary>
public sealed class AiContext
{
    public AiContext(GameState state, GameRules rules, GameRandom random, IUnitServices? services = null,
        WorldMap? map = null, AiState? ai = null, Func<long>? ticks = null, ColonyNames? colonyNames = null)
    {
        ColonyNames = colonyNames;
        State = state;
        Rules = rules;
        Random = random;
        Map = map ?? WorldMap.FromGame(state);
        Ai = ai ?? new AiState();
        Ticks = ticks ?? (() => Environment.TickCount64);
        Units = new UnitContext(state, Map, rules, random);
        Stacks = new MapStacks(Units);
        Shared = Units.Shared;
        Path = new PathFinder(Units);
        Colonies = new ColonyContext(state, rules, random, Map);
        Founding = new ColonyFounding(Colonies);
        Jobs = new ColonyJobs(Colonies);
        Natives = NativeContext.FromRules(state, Map, rules, random, Ticks);
        Market = new EuropeMarket(state, rules, random);
        Docks = new EuropeDocks(Market, Shared, random);
        Transit = new EuropeTransit(state, rules, Shared, random);
        Services = services ?? new AiUnitServices(this);
        Sight = new UnitSight(Units, Stacks, Services);
        Mover = new UnitMover(Units, Stacks, Sight, Services);
        GoTo = new GoTo(Units, Stacks, Path, Mover, Services);
        Pioneer = new PioneerWork(Units, Stacks, Services);
        Combat = new AiCombatEstimate(this);
    }

    /// <summary>FUN_00052b26 evaluation mode; replace with the combat module's when available.</summary>
    public IAiCombat Combat { get; set; }

    public GameState State { get; }
    /// <summary>Colony.txt names for colonies the computer founds (hunk62_start); null leaves them unnamed.</summary>
    public ColonyNames? ColonyNames { get; }
    public GameRules Rules { get; }
    public GameRandom Random { get; }
    public WorldMap Map { get; }
    public AiState Ai { get; }
    public Func<long> Ticks { get; }
    public UnitContext Units { get; }
    public MapStacks Stacks { get; }
    public EuropeStacks Shared { get; }
    public PathFinder Path { get; }
    public ColonyContext Colonies { get; }
    public ColonyFounding Founding { get; }
    public ColonyJobs Jobs { get; }
    public NativeContext Natives { get; }
    public EuropeMarket Market { get; }
    public EuropeDocks Docks { get; }
    public EuropeTransit Transit { get; }
    public IUnitServices Services { get; }
    public UnitSight Sight { get; }
    public UnitMover Mover { get; }
    public GoTo GoTo { get; }
    public PioneerWork Pioneer { get; }

    public GameHeader Header => State.Header;
    public ReportState Reports => State.Reports;
    public int Difficulty => (int)State.Header.Difficulty;
    public Unit Unit(int i) => State.Units[i];
    public Colony Colony(int i) => State.Colonies[i];
    public UnitTypeInfo TypeInfo(UnitType t) => Rules.Units[(int)t];
    public UnitTypeInfo TypeInfo(Unit u) => Rules.Units[(int)u.Type];
    public NationState Nation(int n) => State.Nations[n];

    /// <summary>0x7A51B + n*0x34: player control is human.</summary>
    public bool IsHuman(int n) => n >= 0 && n < 4 && State.Players[n].Control == PlayerControl.Human;

    /// <summary>0x7A8F3 + n*3: the leader's second trait byte (signed), used by the colony-growth formulas.</summary>
    public int Trait1(int n) => (sbyte)Reports.Data7A8F2[n * 3 + 1];

    /// <summary>0x7A8F4 + n*3: the leader's third trait byte (signed).</summary>
    public int Trait2(int n) => (sbyte)Reports.Data7A8F2[n * 3 + 2];

    /// <summary>0x7A8F2 + n*3: the leader's first trait byte (signed).</summary>
    public int Trait0(int n) => (sbyte)Reports.Data7A8F2[n * 3];

    public bool HasFather(int n, FoundingFather f) => n >= 0 && n < 4 && State.Nations[n].HasFather(f);

    /// <summary>hunk74_start(n1, n2): relation byte between two nations.</summary>
    public int Relation(int n1, int n2) => Natives.Relation(n1, n2);

    /// <summary>FUN_00025742.</summary>
    public static int Distance(int x0, int y0, int x1, int y1) => PathFinder.Distance(x0, y0, x1, y1);

    /// <summary>Ships: unit types 13..18.</summary>
    public static bool IsShip(UnitType t) => (byte)t >= 13 && (byte)t <= 18;

    /// <summary>FUN_000249bc: land area of the unit's tile (-1 on water or off the map).</summary>
    public int UnitArea(int unit)
    {
        var u = Unit(unit);
        return Map.InBounds(u.X, u.Y) ? Map.LandArea(u.X, u.Y) : -1;
    }

    /// <summary>FUN_00055cb4(unit, attacking): combat strength × 8.</summary>
    public int Strength(int unit, bool attack)
    {
        var u = Unit(unit);
        var rule = TypeInfo(u);
        int v = (byte)(attack ? rule.Attack : rule.Defense);
        if (u.Type == UnitType.Artillery && (u.Byte04 & 0x80) != 0) v = (ushort)(v - 2);
        short s = (short)(v * 8);
        if (u.Type is UnitType.Soldier or UnitType.Dragoon && u.Specialty == Job.Soldier) s = (short)((s >> 1) + s);
        if (u.Type == UnitType.Privateer && HasFather((int)u.Owner, FoundingFather.FrancisDrake))
            s = (short)((s >> 1) + s);
        if (IsShip(u.Type)) s = (short)(s - u.HoldCount);
        return s;
    }

    /// <summary>
    /// FUN_00024790(unit, mode): a count or sum over the whole stack of <paramref name="unit"/> (hunk27_start =
    /// its head). Modes: 0 hammers, 2 units, 3 pioneers, 4 soldiers/scouts, 5 missionaries, 6 armed land units,
    /// 10 land units with attack &gt; 1, 11 attack strength of units on water, 12 artillery, 13 holds of ships,
    /// 14 largest ship hold count of an undamaged ship.
    /// </summary>
    public int StackCount(int unit, int mode)
    {
        int r = 0;
        if (unit < 0) return 0;
        for (int i = Stacks.Head(unit); i >= 0; i = Stacks.Next(i))
        {
            var u = Unit(i);
            int t = (int)u.Type;
            var info = TypeInfo(u);
            switch (mode)
            {
                case 0: r += (byte)info.HammersRaw; break;
                case 2: r++; break;
                case 3: if (t == 2) r++; break;
                case 4:
                    if (t is 1 or 4) r++;
                    if (t is 6 or 7 or 8 or 9) r++;
                    break;
                case 5: if (t == 5) r++; break;
                case 6:
                    if (t is 4 or 1 || (byte)u.Specialty == 0x15) r++;
                    if (t is 6 or 7 or 8 or 9) r++;
                    break;
                case 10: if (!IsShip(u.Type) && (byte)info.Attack > 1) r++; break;
                case 11: if (Map.IsWater(u.X, u.Y)) r += Strength(i, true); break;
                case 12: if (t == 11) r++; break;
                case 13: if (IsShip(u.Type)) r += (byte)info.Holds; break;
                case 14:
                    if (IsShip(u.Type) && ((u.Byte04 & 0x80) == 0 || t == 11) && r <= (byte)info.Holds) r = (byte)info.Holds;
                    break;
            }
        }
        return (short)r;
    }

    /// <summary>Units owned by <paramref name="nation"/> (low nibble of +3).</summary>
    public bool Owns(int nation, int unit) => (Unit(unit).NationByte & 0x0F) == nation;
}
