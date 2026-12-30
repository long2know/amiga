using Colonization.Formats.Data;
using Colonization.Game.Engine;
using Colonization.Game.Logic.Europe;
using Colonization.Game.Logic.Units;
using Colonization.Game.Rules;
using Colonization.Game.State;
using Colonization.Game.World;
using UnitContext = Colonization.Game.Logic.Units.UnitContext;
using UnitStacks = Colonization.Game.Logic.Europe.UnitStacks;

namespace Colonization.Game.Logic.NewGame;

/// <summary>
/// hunk54 FUN_00034768: builds the state of a new game, in the original order and with the original
/// random-number calls. The UI runs it in three parts because the pick screens (FUN_00033616) sit in the
/// middle: <see cref="Begin"/> (header defaults), <see cref="ApplyPicks"/> (difficulty / nation / leader
/// name), then <see cref="Populate"/> (royal force, world, Europe, routes, site scores, starting units,
/// natives). <see cref="Create"/> runs all three for a known set of choices.
/// </summary>
public sealed class NewGameSetup
{
    /// <summary>Year at new game (0x34a40 move.w #$5d4).</summary>
    public const int StartYear = 1492;

    /// <summary>FUN_00026f5e progress steps posted by FUN_00034768 and hunk91 (out of 30, FUN_00018b2c).</summary>
    public const int ProgressMax = 30;

    private readonly GameAssets? _assets;
    private readonly GameRules _rules;
    private readonly GameRandom _random;
    private readonly Func<long> _ticks;

    /// <param name="assets">Needed for the America map (Amer2.mp, America.mov); may be null for random worlds.</param>
    /// <param name="ticks">The timer read by FUN_00040402 whenever the original re-seeds rand().</param>
    public NewGameSetup(GameAssets? assets, GameRules rules, GameRandom random, Func<long>? ticks = null)
    {
        _assets = assets;
        _rules = rules;
        _random = random;
        _ticks = ticks ?? (() => Environment.TickCount64);
    }

    /// <summary>FUN_00026f5e(step): called after each stage with the progress value (0x19..0x1D at the end).</summary>
    public event Action<int>? Progress;

    /// <summary>Builds a complete new game for <paramref name="options"/> (no screens).</summary>
    public GameState Create(NewGameOptions options)
    {
        var g = new GameState();
        Begin(g, options.America);
        ApplyPicks(g, options.Difficulty, options.HumanNation, options.LeaderName);
        Populate(g, options.World);
        return g;
    }

    /// <summary>
    /// What the rules loader leaves in the player/nation records before a new game: leader names
    /// (@LEADERNAME col 0 → 0x7a4ea + n*0x34), colony names (@COLONYNAME → +0x18), leader traits
    /// (@LEADERNAME cols 1..3 → 0x7a8f2 + n*3) and the @SCENARIO start positions (+0x32/+0x33).
    /// </summary>
    public void LoadRuleDefaults(GameState g)
    {
        for (int n = 0; n < GameState.PlayerCount; n++)
        {
            var info = _rules.Nations[n];
            g.Players[n].LeaderName = info.LeaderName;
            g.Players[n].CountryName = info.ColonyName;
            g.Reports.Data7A8F2[n * 3] = (byte)info.Leader.Trait0;
            g.Reports.Data7A8F2[n * 3 + 1] = (byte)info.Leader.Trait1;
            g.Reports.Data7A8F2[n * 3 + 2] = (byte)info.Leader.Trait2;
            if (n < _rules.Scenario.NationStarts.Count)
            {
                g.Nations[n].EntryX = (byte)_rules.Scenario.NationStarts[n].X;
                g.Nations[n].EntryY = (byte)_rules.Scenario.NationStarts[n].Y;
            }
        }
    }

    /// <summary>
    /// FUN_00034768 0x34768..0x3484a: header defaults, then 16 goods seeds Random(600, 1000), the royal force and
    /// the event flags cleared. Also loads the rule defaults (<see cref="LoadRuleDefaults"/>).
    /// </summary>
    public void Begin(GameState g, bool america)
    {
        LoadRuleDefaults(g);
        var h = g.Header;
        h.StartParameter = (short)(america ? 1 : 0);
        h.CurrentPlayer = 0;
        h.ViewNation = 0;
        h.TradeRouteCount = 0;
        h.Word47E = 0;
        h.Word480 = -1;
        h.GameFlags = 0xC280;
        h.OptionFlags = 0x0E;
        h.HintFlags = 0;
        // DAT_00077dc6/77dc4/77dc8 = 1: the host's sound/music options (on together with OptionFlags 0xE).
        h.Word4AC = 0;
        h.Words4AE = [-1, -1, -1];
        h.Word4B4 = 0;
        h.Words4A4 = [-1, -1, -1, -1];
        for (int i = 0; i < 16; i++) h.GoodsSeeds[i] = (short)_random.Next(600, 1000);
        Array.Clear(h.RoyalForce);
        Array.Clear(h.EventFlags);
    }

    /// <summary>
    /// FUN_00033616 after its three pick screens: difficulty 0 sets game flag 0x80 (0x33640), the leader name
    /// is stored, every player becomes a computer player with byte +0x30 cleared and no gold, and the
    /// chosen nation becomes the human player (0x33864..0x33940).
    /// </summary>
    public static void ApplyPicks(GameState g, Difficulty difficulty, Nation nation, string leaderName)
    {
        var h = g.Header;
        h.Difficulty = difficulty;
        if (difficulty == Difficulty.Discoverer) h.GameFlags |= 0x80;
        int n = (int)nation;
        if (n > 3) n = 0;
        h.HumanNation = (short)n;
        if (leaderName.Length > NewGameOptions.MaxLeaderName) leaderName = leaderName[..NewGameOptions.MaxLeaderName];
        g.Players[n].LeaderName = leaderName;
        for (int i = 0; i < GameState.PlayerCount; i++)
        {
            g.Players[i].Control = PlayerControl.Computer;
            g.Players[i].Byte30 = 0;
            g.Nations[i].Gold = 0;
        }
        g.Players[n].Control = PlayerControl.Human;
    }

    /// <summary>
    /// FUN_00034768 from 0x3484e: the royal expeditionary force by difficulty, the world (random:
    /// FUN_00030668 on a 58×72 map; America: Amer2.mp FUN_0003c4b6 then FUN_00030668's tail), the owner
    /// layer cleared (FUN_0003d7b0), Europe (FUN_0007302a), the route maps (FUN_000279a8 / America.mov
    /// FUN_00027c98), the site scores (hunk48_start), the date, the starting units and the natives
    /// (hunk91_start).
    /// </summary>
    public void Populate(GameState g, WorldOptions world)
    {
        var h = g.Header;
        int d = (int)h.Difficulty;
        h.RoyalForce[0] = (short)(d * 8 + 15);
        h.RoyalForce[1] = (short)(d * 5 + 5);
        h.RoyalForce[2] = (short)(d * 3 + 2);
        h.RoyalForce[3] = (short)(d * 6 + 2);
        bool america = h.StartParameter != 0;
        Step(0);                                                      // 0x348e0
        Step(5);                                                      // 0x3491c (map allocated: 58x72)
        Step(6);                                                      // 0x3499c (America: Amer2.mp loaded)

        _random.Randomize(_ticks());                                  // FUN_00040402 (0x349a6)
        GeneratedWorld generated;
        if (america)
        {
            if (_assets == null) throw new InvalidOperationException("The America map needs the game assets.");
            generated = AmericaMap.Create(_assets, _random, h.HumanNation);
        }
        else generated = WorldGenerator.Generate(world, _random, h.HumanNation);
        generated.Apply(g);                                           // FUN_00030668
        Step(0x0B);

        var map = WorldMap.FromGame(g);
        for (int y = 0; y < map.Height; y++)                          // FUN_0003d7b0
            for (int x = 0; x < map.Width; x++)
                map.SetOwner(x, y, -1);
        Step(0x0C);

        ClearNationRecords(g);
        var stacks = new UnitStacks(g, map);
        var market = new EuropeMarket(g, _rules, _random);
        new EuropeDocks(market, stacks, _random).InitializeNations(); // FUN_0007302a
        // America: FUN_00027c98 reads America.mov; when that fails the routes are computed (0x349ec).
        if (america && _assets!.Data.Contains("Exe/" + AmericaMap.RoutesAsset))
            AmericaMap.ApplyRoutes(AmericaMov.Parse(_assets.Bytes(AmericaMap.RoutesAsset)), g.Map, g.Tail);
        else
        {
            var finder = new PathFinder(new UnitContext(g, map, _rules, _random));
            RouteMaps.Compute(map, finder.RouteLength, g.Tail);       // FUN_000279a8
        }
        Step(0x17);
        SiteScores.Compute(map, _rules);                              // hunk48_start
        Step(0x18);

        Array.Fill(h.FatherOwners, (byte)0xFF);
        h.Byte483 = 0;
        h.Byte484 = (byte)_random.Next(1, 8);
        h.Turn = 0;
        h.Year = StartYear;
        h.Season = 0;
        h.CurrentPlayer = h.HumanNation;
        h.ViewNation = h.Word480 >= 0 ? h.Word480 : h.HumanNation;
        _random.Randomize(_ticks());                                  // FUN_00040402 (0x34a66)

        CreateStartingUnits(g, stacks);
        Step(0x19);
        new NativeSetup(g, map, _rules, _random, _ticks, america ? TribeSites.Load(_assets!) : null)
        {
            Progress = Step,
        }.Run();                                                      // hunk91_start (0x5bd38)
        Step(0x1E);
        // hunk56_start (0x35ce8) is an empty routine.
    }

    /// <summary>
    /// The nation-record fields FUN_0007302a (0x7302a..0x73220) clears that <see cref="EuropeDocks.InitializeNations"/>
    /// does not: +0x0C..+0x12 (0, 0, 0, -1), +0x14 father count, +0x07..+0x0A father bits, +0x48/+0x49, +0x4A,
    /// +0x46, +0x18, +0x19, +0x1A..+0x1C and +0x16.
    /// </summary>
    public static void ClearNationRecords(GameState g)
    {
        foreach (var n in g.Nations)
        {
            n.Words0C[0] = 0;
            n.Words0C[1] = 0;
            n.Words0C[2] = 0;
            n.Words0C[3] = -1;
            n.FatherCount = 0;
            Array.Clear(n.FatherBits);
            n.Byte48 = 0;
            n.Byte49 = 0;
            n.Word4A = 0;
            n.Word46 = 0;
            n.Byte18 = 0;
            n.RebelPercent = 0;
            n.Bytes1A[0] = 0;
            n.Bytes1A[1] = 0;
            n.Bytes1A[2] = 0;
            n.Word16 = 0;
        }
    }

    /// <summary>
    /// 0x34a6e..0x34bc8: for each nation not withdrawn, clear its 12 relation bytes and create a caravel
    /// (Netherlands: merchantman), a pioneer (France: specialty 0x14 = hardy pioneer) and a soldier (specialty
    /// 0x15 = veteran for Spain, and for the human player at difficulty ≤ 1) at the off-map tile (0x80+n, 0x80+n).
    /// The ship has no orders, the colonists orders 1 (sentry, on board); all head for the nation's entry tile,
    /// which also becomes the view position.
    /// </summary>
    public void CreateStartingUnits(GameState g, UnitStacks stacks)
    {
        var h = g.Header;
        for (int n = 0; n < GameState.PlayerCount; n++)
        {
            var p = g.Players[n];
            if (p.Control == PlayerControl.Withdrawn) continue;
            bool human = p.Control == PlayerControl.Human;
            var nation = g.Nations[n];
            Array.Clear(nation.Relations);
            int pos = n + 0x80;

            var ship = g.Units[stacks.Create(_rules, UnitType.Caravel, n, pos, pos)];
            ship.Orders = UnitOrders.None;
            ship.DestX = nation.EntryX;
            ship.DestY = nation.EntryY;
            if (n == 3) ship.Type = UnitType.Merchantman;

            var pioneer = g.Units[stacks.Create(_rules, UnitType.Pioneer, n, pos, pos)];
            pioneer.Orders = (UnitOrders)1;
            pioneer.DestX = nation.EntryX;
            pioneer.DestY = nation.EntryY;
            if (n == 1) pioneer.Specialty = (Job)0x14;

            var soldier = g.Units[stacks.Create(_rules, UnitType.Soldier, n, pos, pos)];
            soldier.Orders = (UnitOrders)1;
            soldier.DestX = nation.EntryX;
            soldier.DestY = nation.EntryY;
            if ((human && (int)h.Difficulty <= 1) || n == 2) soldier.Specialty = (Job)0x15;

            g.Reports.ViewX = nation.EntryX;
            g.Reports.ViewY = nation.EntryY;
            g.Reports.Word80B7A = nation.EntryX;
            g.Reports.Word80B7C = nation.EntryY;
            p.Word32 = 0;
        }
    }

    private void Step(int value) => Progress?.Invoke(value);
}
