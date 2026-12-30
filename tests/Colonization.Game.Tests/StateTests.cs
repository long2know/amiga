using Colonization.Game.State;

namespace Colonization.Game.Tests;

public class StateTests
{
    private static GameState BuildState(int seed)
    {
        var rng = new Random(seed);
        byte B() => (byte)rng.Next(256);
        short W() => (short)rng.Next(short.MinValue, short.MaxValue + 1);
        byte[] Bytes(int n) { var a = new byte[n]; rng.NextBytes(a); return a; }
        short[] Words(int n) => Enumerable.Range(0, n).Select(_ => W()).ToArray();

        var s = new GameState();
        var h = s.Header;
        h.Year = 1623; h.Season = Season.Autumn; h.Turn = 262; h.Difficulty = Difficulty.Governor;
        h.HumanNation = 2; h.ActiveUnit = 7; h.GameFlags = 0xC2A0; h.FatherOwners = Bytes(25);
        h.RoyalForce = Words(8); h.GoodsSeeds = Words(16); h.EventFlags = Bytes(4); h.Words49E = Words(3);
        h.TradeRouteCount = 2;

        string[] leaders = ["Walter Raleigh", "Jacques Cartier", "Hernan Cortes", "Michiel de Ruyter"];
        for (var i = 0; i < 4; i++)
        {
            s.Players[i].LeaderName = leaders[i];
            s.Players[i].CountryName = ((Nation)i).ToString();
            s.Players[i].Control = i == 2 ? PlayerControl.Human : PlayerControl.Computer;
            s.Players[i].Word32 = W();
            s.PlayerViews[i] = new PlayerView { X = W(), Y = W(), Mode = W() };

            var n = s.Nations[i];
            n.TaxRate = B(); n.Gold = rng.Next(); n.Word16 = W(); n.Relations = Bytes(12);
            n.MarketBytes = Bytes(16); n.MarketWords = Words(16);
            n.TradeTotals = Enumerable.Range(0, 48).Select(_ => rng.Next(int.MinValue, int.MaxValue)).ToArray();
            n.SetFather(FoundingFather.PeterMinuit, true);
        }

        for (var i = 0; i < 3; i++)
        {
            var c = new Colony { X = B(), Y = B(), Owner = (Nation)(i % 4), Population = 3, Hammers = W(), Bells = rng.Next() };
            c.Name = $"Colony {i}";
            c.NameBuffer[20] = 0x5A; // junk after the terminator must survive
            c.Occupations = Bytes(32); c.Specialties = Bytes(32); c.Stock = Words(16);
            c.SetBuilding(Building.Docks, true);
            s.Colonies.Add(c);
        }

        for (var i = 0; i < 5; i++)
        {
            var u = new Unit { X = B(), Y = B(), Type = UnitType.Galleon, Orders = UnitOrders.GoTo, Link18 = W(), Link1A = W() };
            u.NationByte = B();
            u.CargoAmounts = Bytes(6);
            u.SetCargoType(3, Goods.Muskets);
            s.Units.Add(u);
        }

        for (var i = 0; i < 4; i++)
            s.Settlements.Add(new Settlement { X = B(), Y = B(), Owner = (Nation)(4 + i), Population = B(), Alarm = Words(4) });

        for (var t = 0; t < 8; t++)
            s.Tribes[t] = new TribeState { Bytes00 = Bytes(10), Words0A = Words(22), Bytes36 = Bytes(16), Tension = Words(4) };

        s.Reports.Data806D8 = Bytes(0x4C);
        s.Reports.Data8092A = Bytes(0x80);
        s.Reports.ViewX = W();
        s.Map.Terrain = Bytes(s.Map.Terrain.Length);
        s.Map.Visibility = Bytes(s.Map.Visibility.Length);
        s.Map.SeaRoutes = Bytes(MapState.RouteMapSize);
        s.Tail.Padding = 0xDEADBEEF;
        s.Tail.Long826C2 = rng.Next();
        s.TradeRoutes[0].Name = "Sugar run";
        s.TradeRoutes[0].Stops[1].Colony = 2;
        return s;
    }

    [Fact]
    public void WriteReadWrite_IsByteIdentical()
    {
        var first = SaveGame.Write(BuildState(1));
        var reread = SaveGame.Read(first);
        var second = SaveGame.Write(reread);
        Assert.Equal(first, second);
    }

    [Fact]
    public void FileSize_MatchesRecordLayout()
    {
        var s = BuildState(2);
        var data = SaveGame.Write(s);
        var expected = SaveGame.FixedHeaderSize
            + 3 * Colony.Size + 5 * Unit.Size + 4 * NationState.Size + 4 * Settlement.Size + 8 * TribeState.Size
            + ReportState.Size + 4 * 58 * 72 + 2 * MapState.RouteMapSize + 74 + 12 * TradeRoute.Size;
        Assert.Equal(expected, data.Length);
    }

    [Fact]
    public void Header_UsesOriginalOffsetsAndLittleEndian()
    {
        var data = SaveGame.Write(BuildState(3));
        Assert.Equal("COLONIZE\0\u001A"u8.ToArray(), data[..10]);
        Assert.Equal(new byte[] { 0x49, 0x00, 58, 0, 72, 0 }, data[10..16]);
        Assert.Equal(1623, BitConverter.ToInt16(data, 0x10 + 0x0A)); // 0x7A466 year
        Assert.Equal(1, BitConverter.ToInt16(data, 0x10 + 0x0C)); // season
        Assert.Equal(4, BitConverter.ToInt16(data, 0x2A)); // dwellings (PC docs: 0x2A)
        Assert.Equal(5, BitConverter.ToInt16(data, 0x2C)); // units
        Assert.Equal(3, BitConverter.ToInt16(data, 0x2E)); // colonies
        Assert.Equal((byte)Difficulty.Governor, data[0x10 + 0x26]); // 0x7A482
        Assert.Equal((byte)'H', data[0x9E + 2 * Player.Size]); // leader of player 2
        Assert.Equal((byte)PlayerControl.Human, data[0x9E + 2 * Player.Size + 0x31]);
    }

    [Fact]
    public void Records_DecodeKnownFields()
    {
        var s = SaveGame.Read(SaveGame.Write(BuildState(4)));
        Assert.Equal("Colony 1", s.Colonies[1].Name);
        Assert.Equal(0x5A, s.Colonies[1].NameBuffer[20]);
        Assert.True(s.Colonies[0].HasBuilding(Building.Docks));
        Assert.False(s.Colonies[0].HasBuilding(Building.Drydock));
        Assert.Equal(Goods.Muskets, s.Units[0].GetCargoType(3));
        Assert.True(s.Nations[3].HasFather(FoundingFather.PeterMinuit));
        Assert.Equal("Sugar run", s.TradeRoutes[0].Name);
        Assert.Equal(0xDEADBEEF, s.Tail.Padding);
    }

    [Fact]
    public void BigEndianFile_IsAcceptedAndConvertsToLittleEndian()
    {
        var state = BuildState(5);
        var le = SaveGame.Write(state);
        var be = SaveGame.Write(state, littleEndian: false);
        Assert.NotEqual(le, be);
        Assert.Equal(new byte[] { 0x00, 0x49 }, be[10..12]);
        Assert.Equal(le, SaveGame.Write(SaveGame.Read(be)));
    }

    [Fact]
    public void Read_ReportsOriginalErrorCodes()
    {
        var data = SaveGame.Write(BuildState(6));

        var bad = (byte[])data.Clone();
        bad[0] = (byte)'X';
        Assert.Equal(SaveLoadResult.NotASave, SaveGame.TryRead(bad, out _));

        var newer = (byte[])data.Clone();
        newer[10] = 0x4A;
        Assert.Equal(SaveLoadResult.NotASave, SaveGame.TryRead(newer, out _));

        var older = (byte[])data.Clone();
        older[10] = 0x00; older[11] = 0x48; // big-endian 0x0048
        Assert.Equal(SaveLoadResult.OldVersion, SaveGame.TryRead(older, out _));

        Assert.Equal(SaveLoadResult.MapSizeMismatch, SaveGame.TryRead(data, out _, allocatedMapSize: 1000));
        Assert.Equal(SaveLoadResult.Error, SaveGame.TryRead(data[..^1], out _));
        Assert.Equal(SaveLoadResult.Ok, SaveGame.TryRead(data, out var ok, allocatedMapSize: 58 * 72));
        Assert.NotNull(ok);
    }

    [Fact]
    public void SlotInfo_PicksFirstHumanPlayer()
    {
        var state = BuildState(7);
        var info = SaveGame.ReadSlotInfo(SaveGame.Write(state));
        Assert.Equal("Hernan Cortes", info.LeaderName);
        Assert.Equal(Nation.Spain, info.Nation);
        Assert.Equal(1623, info.Year);

        foreach (var p in state.Players) p.Control = PlayerControl.Computer;
        Assert.Equal("Walter Raleigh", SaveGame.ReadSlotInfo(SaveGame.Write(state)).LeaderName);
    }

    [Theory]
    [InlineData(0, true, "COLONIZATIONSAVES:Colony00.sav")]
    [InlineData(7, true, "COLONIZATIONSAVES:Colony07.sav")]
    [InlineData(9, false, "Colony09.sav")]
    public void SlotFileNames_MatchOriginal(int slot, bool assign, string expected)
    {
        Assert.Equal(expected, SaveSlots.FileName(slot, assign));
    }
}
