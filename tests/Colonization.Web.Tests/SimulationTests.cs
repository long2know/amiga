using System.Text.Json;
using Populous.Game;

namespace Colonization.Web.Tests;

public class SimulationTests
{
    private static Simulation Start(int world = 0)
    {
        var levels = new byte[990];
        byte[] genesis = [10, 10, 0, 63, 3, 0, 3, 3, 99, 2];
        genesis.CopyTo(levels, world / 5 * 10);
        var s = new Simulation();
        s.Start(world, levels);
        return s;
    }

    [Fact]
    public void GenesisSettlesAndResumesFromTheSameRandomState()
    {
        var s = Start();
        Assert.Equal(new[] { 135, 135 }, s.Population);
        Assert.Equal(2, s.Units.Count(u => u.Leader));
        for (int i = 0; i < 64; i++) s.Tick();
        Assert.Contains(s.Towns, t => t.Side == 0);
        Assert.Contains(s.Towns, t => t.Side == 1);
        var copy = JsonSerializer.Deserialize<Simulation>(JsonSerializer.Serialize(s))!;
        for (int i = 0; i < 128; i++)
        {
            s.Tick();
            copy.Tick();
        }
        Assert.Equal(JsonSerializer.Serialize(s), JsonSerializer.Serialize(copy));
    }

    [Fact]
    public void RaisingACornerPropagatesDiagonallyAndChargesForEveryChange()
    {
        var s = Start();
        Array.Clear(s.Heights);
        s.Act(64, 64, "raise");
        Assert.Equal(20, s.Tile(63, 63));
        s.Act(64, 64, "raise");
        Assert.Equal(2, s.Heights[^1]);
        Assert.Equal(1, s.Heights[63 * 65 + 63]);
        Assert.Equal(399 - 14 - 26, s.Mana[0]);
        s.Act(63, 63, "lower");
        Assert.Equal(1, s.Heights[^1]);
    }

    [Fact]
    public void FloodHonorsLevelMaskAndWaterFatality()
    {
        var s = Start();
        Array.Fill(s.Heights, (byte)1);
        s.Mana[0] = 40000;
        s.Powers[0] &= ~16;
        s.Act(20, 20, "flood");
        Assert.Equal(40000, s.Mana[0]);
        Assert.Equal(15, s.Tile(20, 20));
        s.Powers[0] |= 16;
        s.Act(20, 20, "flood");
        Assert.Equal(0, s.Mana[0]);
        s.Tick();
        Assert.Empty(s.Units);
    }

    [Fact]
    public void FullCastleProducesAnArmedPartyWithTheLeader()
    {
        var s = Start();
        Array.Fill(s.Heights, (byte)1);
        Array.Clear(s.Objects);
        s.Units.Clear();
        s.Towns =
        [
            new Follower { Side = 0, X = 10, Y = 10, Population = 3051, Leader = true },
            new Follower { Side = 1, X = 50, Y = 50, Population = 45 }
        ];
        for (int i = 0; i < 8; i++) s.Tick();
        var town = s.Towns[0];
        var party = Assert.Single(s.Units);
        Assert.Equal(10, town.Size);
        Assert.Equal(1530, town.Population);
        Assert.False(town.Leader);
        Assert.True(party.Leader);
        Assert.Equal(20, party.Weapon);
        Assert.Equal(31, s.Farms[10 * 64 + 11]);
        Assert.Equal(423, s.Mana[0]);
        s.Mana[0] = 7500;
        s.Act(0, 0, "knight");
        Assert.True(party.Knight);
        Assert.False(party.Leader);
        Assert.Equal(party.X, s.MagnetX[0]);
        Assert.Equal(party.Y, s.MagnetY[0]);
    }

    [Fact]
    public void OpponentCanQuakeAnEdgeTownOnlyWhenItsWorldAllowsIt()
    {
        var s = Start();
        Array.Fill(s.Heights, (byte)1);
        Array.Clear(s.Objects);
        s.Towns.Add(new Follower { X = 0, Y = 0, Side = 0, Population = 80 });
        s.Mana[1] = 3500;
        s.Reaction = 1;
        s.Tick();
        Assert.Empty(s.Effects);
        s.Powers[1] = 1;
        s.Tick();
        Assert.Contains(s.Effects, e => e.Kind == "quake" && e.X == 0 && e.Y == 0);
        Assert.Contains((byte)0, s.Heights);
        Assert.Equal(1001, s.Mana[1]);
    }

    [Theory]
    [InlineData(0, 5)]
    [InlineData(493, 494)]
    [InlineData(494, 0)]
    public void ArmageddonSettlesConquestAndStopsTime(int world, int next)
    {
        var s = Start(world);
        s.Units =
        [
            new Follower { Side = 0, X = 10, Y = 10, Population = 200 },
            new Follower { Side = 1, X = 50, Y = 50, Population = 30 }
        ];
        s.Score = 0;
        s.Mana[0] = 80000;
        s.Act(0, 0, "armageddon");
        for (int i = 0; i < 500; i++) s.Tick();
        Assert.Equal(0, s.Winner);
        Assert.Equal(100000, s.Score);
        Assert.Equal(next, s.NextWorld);
        int ticks = s.Ticks;
        s.Tick();
        Assert.Equal(ticks, s.Ticks);
    }

    [Fact]
    public void HotseatOrdersDoNotRunTheOpponentComputerAndSurrenderIsFinal()
    {
        var s = Start();
        s.ComputerEnabled = false;
        s.Mana[1] = 90000;
        s.Powers[1] = 63;
        s.Reaction = 1;
        s.Cast(1, 5, 10, "magnet");
        s.Tick();
        Assert.Equal("gather", s.Orders[1]);
        Assert.Equal("settle", s.Orders[0]);
        Assert.Equal(89801, s.Mana[1]);
        s.Surrender(0);
        int score = s.Score;
        s.Surrender(1);
        Assert.Equal(1, s.Winner);
        Assert.Equal(score, s.Score);
        Assert.False(s.CanCast(1, "raise"));
    }

    [Fact]
    public void ComputerCanControlGoodAndScoreForTheEvilPlayer()
    {
        var s = Start();
        s.ComputerSide = 0;
        s.Powers = [0, 63];
        s.Mana[1] = 10000;
        s.Cast(1, 30, 30, "volcano");
        s.Surrender(0);
        Assert.Equal(1, s.Winner);
        Assert.Equal(1300, s.Score);
        Assert.Equal(1, s.NextWorld);
    }

    [Fact]
    public void DemoAutomatesBothSides()
    {
        var s = Start();
        s.ComputerSide = 2;
        s.Reaction = 1;
        s.Orders = ["gather", "gather"];
        s.Tick();
        Assert.DoesNotContain("gather", s.Orders);
    }

    [Fact]
    public void FightOrderSeesAlongARayButNotAroundACorner()
    {
        var s = Start();
        s.ComputerEnabled = false;
        Array.Fill(s.Heights, (byte)1);
        Array.Clear(s.Objects);
        s.Units =
        [
            new Follower { X = 10, Y = 10, Side = 0, Sight = 3, Population = 120 },
            new Follower { X = 13, Y = 10, Side = 1, Population = 45 },
            new Follower { X = 20, Y = 20, Side = 0, Sight = 3, Population = 45 },
            new Follower { X = 22, Y = 21, Side = 1, Population = 45 }
        ];
        s.Act(0, 0, "fight");
        for (int i = 0; i < 8; i++) s.Tick();
        Assert.Contains(s.Units, u => u.Side == 0 && u.X == 11 && u.Y == 10);
        Assert.Contains(s.Towns, t => t.Side == 0 && t.X == 20 && t.Y == 20);
    }

    [Fact]
    public void DirectedTravelSkirtsRockAndKnightAvoidsSwamp()
    {
        var s = Start();
        s.ComputerEnabled = false;
        Array.Fill(s.Heights, (byte)1);
        Array.Clear(s.Objects);
        s.Units =
        [
            new Follower { X = 10, Y = 10, Side = 0, Knight = true, Population = 120 },
            new Follower { X = 13, Y = 10, Side = 1, Population = 45 }
        ];
        s.Objects[10 * 64 + 11] = 47;
        s.Objects[9 * 64 + 11] = 53;
        for (int i = 0; i < 8; i++) s.Tick();
        Assert.Equal((11, 11), (s.Units[0].X, s.Units[0].Y));
    }

    [Fact]
    public void CombatResumesFromSaveAndResolvesEveryTick()
    {
        var s = Start();
        s.ComputerEnabled = false;
        Array.Fill(s.Heights, (byte)1);
        Array.Clear(s.Objects);
        s.Units =
        [
            new Follower { X = 10, Y = 10, Side = 0, Population = 120 },
            new Follower { X = 11, Y = 10, Side = 1, Population = 25 }
        ];
        s.Act(0, 0, "fight");
        for (int i = 0; i < 8; i++) s.Tick();
        s = JsonSerializer.Deserialize<Simulation>(JsonSerializer.Serialize(s))!;
        s.Tick();
        Assert.Equal(new[] { 110, 15 }, s.Population);
        s.Tick();
        s.Tick();
        Assert.Equal(0, s.Winner);
        Assert.Equal(1, s.Battles[0]);
    }

    [Fact]
    public void DiskPackRunsWithoutBootFilesOrProgram()
    {
        Assert.Throws<InvalidDataException>(() => GameData.FromAdf(new byte[901120]));
        if (Environment.GetEnvironmentVariable("POPULOUS_ADF") is not { Length: > 0 } path) return;
        var original = File.ReadAllBytes(path);
        var data = GameData.FromAdf(original);
        string pack = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".zip");
        try
        {
            data.WritePack(pack);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(pack))
                Assert.DoesNotContain(zip.Entries, e => e.Name.ToLowerInvariant() is "dad" or "populous.prg" or "startup-sequence");
            var restored = GameData.FromZip(pack);
            Assert.Equal(data.Worlds, restored.Worlds);
            Assert.Equal("WEAVUSPERT", restored.Worlds[494]);
            var board = new Board();
            board.Begin(325, restored);
            Assert.Equal(2, board.Game.Theme);
            var pixels = new uint[64000];
            new Renderer(restored).Draw(board, pixels);
            Assert.True(pixels.Distinct().Count() >= 12);
            var sounds = Audio.Decode(restored.Read);
            Assert.All(sounds.Values, wav => Assert.True(wav.AsSpan().StartsWith("RIFF"u8)));
            Assert.True(sounds["music"].Length > 8000000);
            original[960 * 512 + 20] ^= 1;
            Assert.Throws<InvalidDataException>(() => GameData.FromAdf(original));
        }
        finally { File.Delete(pack); }
    }

    [Fact]
    public void DiskWorldsStartWithBothSidesAndValidSlopes()
    {
        if (Environment.GetEnvironmentVariable("POPULOUS_ADF") is not { Length: > 0 } path) return;
        var data = GameData.FromAdf(File.ReadAllBytes(path));
        var s = new Simulation();
        for (int world = 0; world < data.Worlds.Length; world++)
        {
            s.Start(world, data.Levels);
            int record = world / 5 * 10;
            Assert.Equal(45 * data.Levels[record + 6], s.Population[0]);
            Assert.Equal(45 * data.Levels[record + 7], s.Population[1]);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    int p = y * 65 + x;
                    int a = s.Heights[p], b = s.Heights[p + 1], c = s.Heights[p + 65], d = s.Heights[p + 66];
                    int max = Math.Max(Math.Max(a, b), Math.Max(c, d));
                    int min = Math.Min(Math.Min(a, b), Math.Min(c, d));
                    Assert.True(max <= 8 && max - min <= 1);
                }
        }
    }
}
