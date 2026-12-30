using Colonization.Game.Engine;

namespace Colonization.Game.Rules;

/// <summary>
/// All rule tables from Names&lt;LANG&gt;.txt, loaded exactly as FUN_00033dbc (hunk54) does, plus the
/// code-defined building upgrade chains and Europe offers set up by FUN_00033a3a.
/// </summary>
public sealed class GameRules
{
    public const int UnitCount = 23;
    public const int BuildingCount = 42;
    public const int JobCount = 28;
    public const int CargoCount = 20;
    public const int MarketCargoCount = 16;
    public const int FatherCount = 25;
    public const int TribeCount = 8;
    public const int NationCount = 4;
    public const int ResourceCount = 14;

    /// <summary>@SEASONS → 0x80584, 0x80586.</summary>
    public required IReadOnlyList<string> Seasons { get; init; }
    /// <summary>Terrain table 0x7a5d2 (29 rows, see <see cref="TerrainIds"/>).</summary>
    public required IReadOnlyList<TerrainType> Terrain { get; init; }
    /// <summary>@OTHER_NAMES → 0x805a2[5]: Forest, River, Major River, Minor River, Unexplored.</summary>
    public required IReadOnlyList<string> OtherNames { get; init; }
    public required IReadOnlyList<ResourceType> Resources { get; init; }
    public required IReadOnlyList<NationInfo> Nations { get; init; }
    /// <summary>@DIFFICULTY → 0x805c8[5].</summary>
    public required IReadOnlyList<string> Difficulties { get; init; }
    public required IReadOnlyList<ColonistClass> Classes { get; init; }
    public required IReadOnlyList<BuildingType> Buildings { get; init; }
    /// <summary>Code-defined Europe purchase offers (0x80502).</summary>
    public required IReadOnlyList<EuropeOffer> EuropeOffers { get; init; }
    public required ScenarioStart Scenario { get; init; }
    public required IReadOnlyList<JobType> Jobs { get; init; }
    public required IReadOnlyList<CargoType> Cargo { get; init; }
    public required IReadOnlyList<UnitTypeInfo> Units { get; init; }
    public required IReadOnlyList<OrderType> Orders { get; init; }
    /// <summary>@ACTIONS → 0x805d2[10] (native village actions).</summary>
    public required IReadOnlyList<string> Actions { get; init; }
    /// <summary>@VALUES → 0x805e6[4] (quality adjectives).</summary>
    public required IReadOnlyList<string> Values { get; init; }
    /// <summary>@ATTITUDE → 0x805ee[5].</summary>
    public required IReadOnlyList<string> Attitudes { get; init; }
    /// <summary>@ATTITUDINAL → 0x805f8[5].</summary>
    public required IReadOnlyList<string> Attitudinals { get; init; }
    public required IReadOnlyList<TribeLevel> Levels { get; init; }
    public required IReadOnlyList<TribeInfo> Tribes { get; init; }
    public required IReadOnlyList<ExtraTribeName> ExtraTribeNames { get; init; }
    /// <summary>@FOUNDING → 0x80466[6]: father categories.</summary>
    public required IReadOnlyList<string> FoundingTypes { get; init; }
    public required IReadOnlyList<FoundingFatherInfo> Fathers { get; init; }
    public required UiColors Colors { get; init; }

    /// <summary>Loads Names&lt;Language&gt;.txt from the game data.</summary>
    /// <summary>
    /// The live nation colour table 0x76cda (nations 0-3, @COUNTRY) / 0x76cde (tribes, @TRIBES), as a remap pen
    /// (drawn through <c>Remap.dat</c>, 0x799e8). The table is runtime state: FUN_0003a544 (hunk70) restores
    /// 12, 9, 14, 13 and FUN_0003a532 sets the withdrawn/Tory nation 0x7a4ae to pen 15 (white). FUN_0003b68a
    /// calls the latter at the declaration (0x3b894) and the loader picks one by 0x7a45f bit 0 (0x335a0/0x335a8),
    /// so the override applies whenever independence has been declared. Pass the game header to apply it.
    /// </summary>
    public int NationColour(int owner, State.GameHeader? header = null)
    {
        if (owner >= NationCount) return Tribes[(owner - NationCount) & 7].ColorIndex;
        if (header != null && (header.GameFlags & 1) != 0 && owner == header.Words4AE[0]) return 0xF;
        return Nations[owner].ColorIndex;
    }

    public static GameRules Load(GameAssets assets) => Parse(RulesTextReader.FromBytes(assets.Bytes($"Names{assets.Language}.txt")));

    public static GameRules Parse(string namesText) => Parse(new RulesTextReader(namesText));

    public static GameRules Parse(RulesTextReader r)
    {
        r.Require("SEASONS", fromStart: true);
        var seasons = new string[2];
        for (int i = 0; i < 2; i++) { r.ReadLine(); seasons[i] = r.Field(); }

        var terrainRows = new TerrainRow[TerrainIds.Count];
        r.Require("UNFORESTED");
        for (int i = 0; i < 8; i++) terrainRows[i] = TerrainRow.Read(r);
        r.Require("FORESTED");
        for (int i = 8; i < 16; i++)
        {
            terrainRows[i] = TerrainRow.Read(r);
            terrainRows[i + 8] = terrainRows[i]; // first 16 bytes copied to row i+8
        }
        r.Require("OTHER");
        for (int i = 24; i < 29; i++) terrainRows[i] = TerrainRow.Read(r);

        var otherNames = new string[5];
        r.Require("OTHER_NAMES");
        for (int i = 0; i < 5; i++) { r.ReadLine(); otherNames[i] = r.Field(); }

        var resources = new ResourceType[ResourceCount];
        r.Require("RESOURCE");
        for (int i = 0; i < resources.Length; i++) { r.ReadLine(); resources[i] = new(i, r.Field(), r.SByte()); }

        var country = new string[4];
        var colors = new byte[4];
        r.Require("COUNTRY");
        for (int i = 0; i < 4; i++) { r.ReadLine(); country[i] = r.Field(); colors[i] = (byte)r.SByte(); }
        var nationality = ReadLines(r, "NATIONALITY", 4);
        var abbrev = ReadLines(r, "NATIONABBREV", 4);
        var homeport = ReadLines(r, "HOMEPORT", 4);
        var colonyName = ReadLines(r, "COLONYNAME", 4);
        // @INDEPENDENT is not read here; FUN_000105d4 fetches line n on demand. Its position (between
        // COLONYNAME and LEADERNAME) does not disturb the forward scan, so read it with a separate pass.
        var leaders = new (string Name, LeaderTraits Traits)[4];
        r.Require("LEADERNAME");
        for (int i = 0; i < 4; i++)
        {
            r.ReadLine();
            leaders[i] = (r.Field(), new LeaderTraits(r.SByte(), r.SByte(), r.SByte()));
        }
        var mission = ReadLines(r, "MISSION", 4);
        var difficulties = ReadLines(r, "DIFFICULTY", 5);

        var classes = new ColonistClass[8];
        r.Require("CLASS");
        for (int i = 0; i < classes.Length; i++) { r.ReadLine(); classes[i] = new(i, r.Field(), (short)r.Int()); }

        var buildings = new BuildingType[BuildingCount];
        r.Require("BUILDING");
        for (int i = 0; i < buildings.Length; i++)
        {
            r.ReadLine();
            string name = r.Field();
            short hammers = (short)r.Int();
            sbyte tools = r.SByte(), layout = r.SByte(), pop = r.SByte(), c5 = r.SByte();
            var chain = BuildingChains[i];
            buildings[i] = new(i, name, hammers, tools, layout, pop, c5, chain.Prev, chain.Next, chain.Group);
        }

        r.Require("SCENARIO");
        r.ReadLine();
        string scenarioName = r.Field();
        var starts = new (sbyte, sbyte)[4];
        for (int i = 0; i < 4; i++) starts[i] = (r.SByte(), r.SByte());

        var jobs = new JobType[JobCount];
        r.Require("JOB");
        for (int i = 0; i < jobs.Length; i++)
        {
            r.ReadLine();
            jobs[i] = new(i, r.Field(), r.Field(), (byte)r.SByte(), (short)r.Int());
        }

        var cargo = new CargoType[CargoCount];
        r.Require("CARGO");
        for (int i = 0; i < cargo.Length; i++)
        {
            r.ReadLine();
            string name = r.Field();
            CargoMarket? m = i < MarketCargoCount
                ? new(r.SByte(), r.SByte(), r.SByte(), r.SByte(), r.SByte(), r.SByte(), r.SByte(), r.SByte(), r.SByte())
                : null;
            cargo[i] = new(i, name, m);
        }

        // Loader post-pass: terrain +6 = max over c=1..8 of (sbyte)cargo[c].InitialBidMax * (byte)yield[c].
        var terrain = new TerrainType[TerrainIds.Count];
        for (int t = 0; t < terrain.Length; t++)
        {
            var row = terrainRows[t];
            short best = 0;
            for (int c = 1; c < 9; c++)
            {
                short v = (short)(cargo[c].Market!.InitialBidMax * row.Yields[c]);
                if (best < v) best = v;
            }
            terrain[t] = new(t, row.Name, row.Move, row.Defense, row.Work, row.Site, unchecked((sbyte)best),
                row.Yields.Select(y => unchecked((sbyte)y)).ToArray());
        }

        var units = new UnitTypeInfo[UnitCount];
        r.Require("UNIT");
        for (int i = 0; i < units.Length; i++)
        {
            r.ReadLine();
            string name = r.Field();
            sbyte icon = r.SByte();
            sbyte moves = unchecked((sbyte)(r.SByte() * 3));
            sbyte attack = r.SByte(), defense = r.SByte(), holds = r.SByte(), size = r.SByte();
            sbyte hammers = r.SByte(), tools = r.SByte(), pursuit = r.SByte(), evade = r.SByte();
            units[i] = new(i, name, icon, moves, attack, defense, holds, size, hammers, tools, pursuit, evade, (UnitFlags)r.Bits());
        }

        // FUN_00033dbc re-opens the NAMES file for @ORDERS.
        var orders = new OrderType[13];
        r.Require("ORDERS", fromStart: true);
        for (int i = 0; i < orders.Length; i++)
        {
            string name, key;
            do
            {
                r.ReadLine();
                name = r.Field();
                key = r.Field();
            } while (key.Length > 0 && key[0] == ' ');
            orders[i] = new(i, name, key.Length > 0 ? key[0] : '\0');
        }
        var actions = ReadLines(r, "ACTIONS", 10);
        var values = ReadLines(r, "VALUES", 4);
        var attitudes = ReadLines(r, "ATTITUDE", 5);
        var attitudinals = ReadLines(r, "ATTITUDINAL", 5);

        var levels = new TribeLevel[5];
        r.Require("LEVELS");
        for (int i = 0; i < levels.Length; i++) { r.ReadLine(); levels[i] = new(i, r.Field(), r.Field(), r.Field()); }

        var tribes = new TribeInfo[TribeCount];
        r.Require("TRIBES");
        for (int i = 0; i < tribes.Length; i++)
        {
            r.ReadLine();
            tribes[i] = new(i, r.Field(), r.Field(), r.Field(), r.Int(), (byte)r.SByte());
        }

        var founding = ReadLines(r, "FOUNDING", 6);
        var fathers = new FoundingFatherInfo[FatherCount];
        r.Require("FATHERS");
        for (int i = 0; i < fathers.Length; i++)
        {
            r.ReadLine();
            fathers[i] = new(i, r.Field(), r.SByte(), [r.SByte(), r.SByte(), r.SByte()]);
        }

        var ui = UiColors.Defaults;
        if (r.Seek("COLORS"))
        {
            r.ReadLine();
            byte b() => (byte)r.SByte();
            ui = new(b(), b(), b(), b(), b(), b(), UiColors.Defaults.C6Unloaded, b(), b(), b());
        }

        var independent = new string[4];
        for (int i = 0; i < 4; i++) independent[i] = r.SectionLine("INDEPENDENT", i) ?? "";

        // Lines after the 8 tribes ("name, adjective"); never read by the original.
        var extra = new List<ExtraTribeName>();
        r.Require("TRIBES", fromStart: true);
        for (int i = 0; i < TribeCount; i++) r.ReadLine();
        for (string? line = r.ReadLine(); line != null && !line.StartsWith('@'); line = r.ReadLine())
        {
            if (line.Length == 0 || line[0] == ';') continue;
            extra.Add(new(r.Field(), r.Field()));
        }

        var nations = new NationInfo[4];
        for (int i = 0; i < 4; i++)
            nations[i] = new(i, country[i], colors[i], nationality[i], abbrev[i], homeport[i], colonyName[i],
                independent[i], leaders[i].Name, leaders[i].Traits, mission[i]);

        return new GameRules
        {
            Seasons = seasons,
            Terrain = terrain,
            OtherNames = otherNames,
            Resources = resources,
            Nations = nations,
            Difficulties = difficulties,
            Classes = classes,
            Buildings = buildings,
            EuropeOffers = EuropeOffer.Defaults,
            Scenario = new ScenarioStart(scenarioName, starts),
            Jobs = jobs,
            Cargo = cargo,
            Units = units,
            Orders = orders,
            Actions = actions,
            Values = values,
            Attitudes = attitudes,
            Attitudinals = attitudinals,
            Levels = levels,
            Tribes = tribes,
            ExtraTribeNames = extra,
            FoundingTypes = founding,
            Fathers = fathers,
            Colors = ui,
        };
    }

    /// <summary>FUN_00010580 × n after a section seek (whole lines).</summary>
    private static string[] ReadLines(RulesTextReader r, string section, int count)
    {
        r.Require(section);
        var a = new string[count];
        for (int i = 0; i < count; i++) a[i] = r.ReadLineString();
        return a;
    }

    /// <summary>
    /// Building upgrade chains as set by FUN_00033a3a via FUN_000339b6(building, prev, next, group)
    /// (+3 previous, +4 next, +6 group). Reproduced call by call; note building 9 (first Town Hall) has
    /// no "next" although 10 names 9 as previous.
    /// </summary>
    private static readonly (sbyte Prev, sbyte Next, sbyte Group)[] BuildingChains = MakeChains();

    private static (sbyte, sbyte, sbyte)[] MakeChains()
    {
        var c = new (sbyte, sbyte, sbyte)[BuildingCount];
        void Set(int b, int prev, int next, int group) => c[b] = ((sbyte)prev, (sbyte)next, (sbyte)group);
        Set(0, -1, 1, 0); Set(1, 0, 2, 0); Set(2, 1, -1, 0);
        Set(3, -1, 4, 1); Set(4, 3, 5, 1); Set(5, 4, -1, 1);
        Set(6, -1, 7, 2); Set(7, 6, 8, 2); Set(8, 7, -1, 2);
        Set(9, -1, -1, 3); Set(10, 9, 11, 3); Set(11, 10, -1, 3); Set(30, 11, 31, 3); Set(31, 30, -1, 3);
        Set(12, -1, 13, 4); Set(13, 12, 14, 4); Set(14, 13, -1, 4);
        Set(15, -1, 16, 5); Set(16, 15, -1, 5); Set(17, -1, -1, 5);
        Set(18, -1, -1, 6);
        Set(19, -1, 20, 7); Set(20, 19, -1, 7);
        Set(21, -1, 22, 8); Set(22, 21, 23, 8); Set(23, 22, -1, 8);
        Set(24, -1, 25, 9); Set(25, 24, 26, 9); Set(26, 25, -1, 9);
        Set(27, -1, 28, 10); Set(28, 27, 29, 10); Set(29, 28, -1, 10);
        Set(32, -1, 33, 11); Set(33, 32, 34, 11); Set(34, 33, -1, 11);
        Set(35, -1, 36, 12); Set(36, 35, -1, 12);
        Set(37, -1, 38, 13); Set(38, 37, -1, 13);
        Set(39, -1, 40, 14); Set(40, 39, 41, 14); Set(41, 40, -1, 14);
        return c;
    }

    /// <summary>FUN_00033954: one terrain line (name + 4 bytes + 9 yields).</summary>
    private readonly record struct TerrainRow(string Name, sbyte Move, sbyte Defense, sbyte Work, sbyte Site, int[] Yields)
    {
        public static TerrainRow Read(RulesTextReader r)
        {
            r.ReadLine();
            string name = r.Field();
            sbyte move = r.SByte(), def = r.SByte(), work = r.SByte(), site = r.SByte();
            var y = new int[9];
            for (int i = 0; i < 9; i++) y[i] = (byte)r.SByte();
            return new(name, move, def, work, site, y);
        }
    }
}
