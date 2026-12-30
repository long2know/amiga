namespace Colonization.Game.State;

/// <summary>Result codes of the original loader FUN_00032b02 (shown with LOADERROR/LOADNOT/LOADOLD/LOADSIZE).</summary>
public enum SaveLoadResult
{
    Ok = 0,
    /// <summary>I/O failure or truncated file.</summary>
    Error = 1,
    /// <summary>Magic is not "COLONIZE" or the version is newer than 0x49.</summary>
    NotASave = 2,
    /// <summary>Version older than 0x49.</summary>
    OldVersion = 3,
    /// <summary>Map width*height differs from the already allocated map (DAT_0007705a).</summary>
    MapSizeMismatch = 4,
}

public sealed class SaveGameException(SaveLoadResult result, string message, Exception? inner = null)
    : IOException(message, inner)
{
    public SaveLoadResult Result { get; } = result;
}

/// <summary>Information shown for one slot in the LOAD/SAVE lists (FUN_00026fd6).</summary>
public sealed record SaveSlotInfo(string LeaderName, short Year, Season Season, Nation Nation, Difficulty Difficulty);

/// <summary>
/// Reader/writer for the original COLONYnn.SAV format.
/// FUN_00031d30 (hunk54) = save, FUN_00032b02 (hunk54) = load, FUN_00032966 (hunk54) = header-only read.
/// The Amiga writes the same little-endian layout as the PC version by byte-swapping the listed fields
/// before writing (FUN_000138f6 / FUN_00013930) and back afterwards.
/// </summary>
public static class SaveGame
{
    /// <summary>DAT_00076c64.</summary>
    public const ushort CurrentVersion = 0x0049;

    /// <summary>DAT_00077950, written with its NUL and a 0x1A byte by FUN_00015c7a.</summary>
    public const string Magic = "COLONIZE";

    /// <summary>Tag of the port's trailing <see cref="GameState.Extension"/> block (ignored by the original loader).</summary>
    public const string ExtensionMagic = "PORTEXT1";

    /// <summary>Size of everything before the colony records.</summary>
    public const int FixedHeaderSize = 0x186;

    public static GameState Read(string path) => Read(File.ReadAllBytes(path));

    public static GameState Read(Stream stream)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return Read(ms.ToArray());
    }

    /// <summary>
    /// FUN_00032b02. <paramref name="allocatedMapSize"/> mirrors DAT_0007705a: when non-zero the file's
    /// map must have exactly that many tiles.
    /// </summary>
    public static GameState Read(byte[] data, int allocatedMapSize = 0)
    {
        try
        {
            return ReadCore(data, allocatedMapSize);
        }
        catch (SaveGameException)
        {
            throw;
        }
        catch (InvalidDataException ex)
        {
            throw new SaveGameException(SaveLoadResult.Error, ex.Message, ex);
        }
    }

    public static SaveLoadResult TryRead(byte[] data, out GameState? state, int allocatedMapSize = 0)
    {
        try
        {
            state = Read(data, allocatedMapSize);
            return SaveLoadResult.Ok;
        }
        catch (SaveGameException ex)
        {
            state = null;
            return ex.Result;
        }
    }

    private static GameState ReadCore(byte[] data, int allocatedMapSize)
    {
        var r = new SaveReader(data);
        var state = new GameState();
        ReadPrologue(r, state, allocatedMapSize, out var width, out var height);

        state.Header = GameHeader.Read(r);
        for (var i = 0; i < GameState.PlayerCount; i++) state.Players[i] = Player.Read(r);
        for (var i = 0; i < GameState.PlayerCount; i++) state.PlayerViews[i] = PlayerView.Read(r);

        var h = state.Header;
        state.Colonies = ReadList(r, h.ColonyCount, Colony.Read);
        state.Units = ReadList(r, h.UnitCount, Unit.Read);
        for (var i = 0; i < GameState.PlayerCount; i++) state.Nations[i] = NationState.Read(r);
        state.Settlements = ReadList(r, h.DwellingCount, Settlement.Read);
        for (var i = 0; i < GameState.TribeCount; i++) state.Tribes[i] = TribeState.Read(r);
        state.Reports = ReportState.Read(r);

        var map = new MapState(width, height);
        map.Terrain = r.Bytes(width * height);
        map.Mask = r.Bytes(width * height);
        map.Path = r.Bytes(width * height);
        map.Visibility = r.Bytes(width * height);
        map.SeaRoutes = r.Bytes(MapState.RouteMapSize);
        map.LandRoutes = r.Bytes(MapState.RouteMapSize);
        state.Map = map;

        state.Tail = new TailState
        {
            Words80752 = r.SWords(16),
            Words80D82 = r.SWords(16),
            Padding = r.Long(),
            Long826C2 = r.SLong(),
            Word7706A = r.SWord(),
        };

        for (var i = 0; i < GameState.TradeRouteSlots; i++) state.TradeRoutes[i] = TradeRoute.Read(r);
        if (r.Remaining >= ExtensionMagic.Length + 4 && SaveText.Decode(r.Bytes(ExtensionMagic.Length)) == ExtensionMagic)
        {
            var length = r.SLong();
            if (length < 0 || length > r.Remaining) throw new InvalidDataException("Invalid extension block.");
            state.Extension = r.Bytes(length);
        }
        return state;
    }

    private static void ReadPrologue(SaveReader r, GameState state, int allocatedMapSize, out int width, out int height)
    {
        // FUN_00015c42: string up to NUL, then one more byte (0x1A).
        var magic = r.Bytes(Magic.Length + 1);
        if (SaveText.Decode(magic) != Magic || magic[^1] != 0)
            throw new SaveGameException(SaveLoadResult.NotASave, "Not a Colonization save file.");
        state.MagicTrailer = r.U8();

        // A raw 0x49,0x00 version means the swapped (little-endian) layout; otherwise native big-endian.
        var hi = r.U8();
        var lo = r.U8();
        r.LittleEndian = hi == 0x49 && lo == 0x00;
        var version = r.LittleEndian ? (ushort)(hi | (lo << 8)) : (ushort)((hi << 8) | lo);
        if (version > CurrentVersion)
            throw new SaveGameException(SaveLoadResult.NotASave, $"Save version 0x{version:X} is newer than 0x{CurrentVersion:X}.");
        if (version < CurrentVersion)
            throw new SaveGameException(SaveLoadResult.OldVersion, $"Save version 0x{version:X} is older than 0x{CurrentVersion:X}.");
        state.Version = version;

        width = r.SWord();
        height = r.SWord();
        if (width <= 0 || height <= 0)
            throw new SaveGameException(SaveLoadResult.Error, $"Invalid map size {width}x{height}.");
        if (allocatedMapSize != 0 && width * height != allocatedMapSize)
            throw new SaveGameException(SaveLoadResult.MapSizeMismatch, $"Map {width}x{height} does not match the allocated map.");
    }

    private static List<T> ReadList<T>(SaveReader r, short count, Func<SaveReader, T> read)
    {
        if (count < 0) throw new InvalidDataException($"Negative record count {count}.");
        var list = new List<T>(count);
        for (var i = 0; i < count; i++) list.Add(read(r));
        return list;
    }

    /// <summary>FUN_00032966: reads only the fixed header (globals + players) for the slot list.</summary>
    public static SaveSlotInfo ReadSlotInfo(byte[] data)
    {
        var r = new SaveReader(data);
        var state = new GameState();
        try
        {
            ReadPrologue(r, state, 0, out _, out _);
            state.Header = GameHeader.Read(r);
            for (var i = 0; i < GameState.PlayerCount; i++) state.Players[i] = Player.Read(r);
        }
        catch (SaveGameException) { throw; }
        catch (InvalidDataException ex) { throw new SaveGameException(SaveLoadResult.Error, ex.Message, ex); }

        var p = state.SlotPlayerIndex();
        return new SaveSlotInfo(state.Players[p].LeaderName, state.Header.Year, state.Header.Season, (Nation)p, state.Header.Difficulty);
    }

    public static void Write(GameState state, string path) => File.WriteAllBytes(path, Write(state));

    public static void Write(GameState state, Stream stream) => stream.Write(Write(state));

    /// <summary>
    /// FUN_00031d30. Record counts in the header are taken from the collections. Output is the original
    /// little-endian layout unless <paramref name="littleEndian"/> is false (unswapped Amiga memory order,
    /// which the loader also accepts).
    /// </summary>
    public static byte[] Write(GameState state, bool littleEndian = true)
    {
        Validate(state);
        var h = state.Header;
        h.ColonyCount = (short)state.Colonies.Count;
        h.UnitCount = (short)state.Units.Count;
        h.DwellingCount = (short)state.Settlements.Count;

        var w = new SaveWriter(littleEndian);
        foreach (var c in Magic) w.U8((byte)c);
        w.U8(0);
        w.U8(state.MagicTrailer);
        w.Word(state.Version);
        w.SWord((short)state.Map.Width);
        w.SWord((short)state.Map.Height);

        h.Write(w);
        foreach (var p in state.Players) p.Write(w);
        foreach (var v in state.PlayerViews) v.Write(w);
        foreach (var c in state.Colonies) c.Write(w);
        foreach (var u in state.Units) u.Write(w);
        foreach (var n in state.Nations) n.Write(w);
        foreach (var s in state.Settlements) s.Write(w);
        foreach (var t in state.Tribes) t.Write(w);
        state.Reports.Write(w);

        var map = state.Map;
        var tiles = map.Width * map.Height;
        w.Bytes(map.Terrain, tiles, "Map.Terrain");
        w.Bytes(map.Mask, tiles, "Map.Mask");
        w.Bytes(map.Path, tiles, "Map.Path");
        w.Bytes(map.Visibility, tiles, "Map.Visibility");
        w.Bytes(map.SeaRoutes, MapState.RouteMapSize, "Map.SeaRoutes");
        w.Bytes(map.LandRoutes, MapState.RouteMapSize, "Map.LandRoutes");

        var tail = state.Tail;
        w.SWords(tail.Words80752, 16, "Tail.Words80752");
        w.SWords(tail.Words80D82, 16, "Tail.Words80D82");
        w.Long(tail.Padding);
        w.SLong(tail.Long826C2);
        w.SWord(tail.Word7706A);

        foreach (var t in state.TradeRoutes) t.Write(w);
        if (state.Extension != null)
        {
            foreach (var c in ExtensionMagic) w.U8((byte)c);
            w.SLong(state.Extension.Length);
            w.Bytes(state.Extension, state.Extension.Length, "Extension");
        }
        return w.ToArray();
    }

    private static void Validate(GameState state)
    {
        if (state.Players.Length != GameState.PlayerCount || state.PlayerViews.Length != GameState.PlayerCount
            || state.Nations.Length != GameState.PlayerCount)
            throw new InvalidOperationException("Players, PlayerViews and Nations must have 4 entries.");
        if (state.Tribes.Length != GameState.TribeCount)
            throw new InvalidOperationException("Tribes must have 8 entries.");
        if (state.TradeRoutes.Length != GameState.TradeRouteSlots)
            throw new InvalidOperationException("TradeRoutes must have 12 entries.");
        if (state.Colonies.Count > GameState.MaxColonies)
            throw new InvalidOperationException($"At most {GameState.MaxColonies} colonies are supported.");
        if (state.Units.Count > GameState.MaxUnits)
            throw new InvalidOperationException($"At most {GameState.MaxUnits} units are supported.");
        if (state.Settlements.Count > GameState.MaxSettlements)
            throw new InvalidOperationException($"At most {GameState.MaxSettlements} settlements are supported.");
    }
}

/// <summary>Save slot naming (hunk33_start) and slot counts (FUN_00027262 SAVEGAME, FUN_00027444 LOADGAME).</summary>
public static class SaveSlots
{
    /// <summary>Slots offered by SAVEGAME.</summary>
    public const int SaveSlotCount = 8;
    /// <summary>Slots offered by LOADGAME; slots 8 and 9 are the automatic saves.</summary>
    public const int LoadSlotCount = 10;
    public const int FirstAutoSaveSlot = 8;

    /// <summary>"COLONIZATIONSAVES:Colony" at DAT_000771a8 (used when the assign exists, DAT_00073340 == 0).</summary>
    public const string AssignPrefix = "COLONIZATIONSAVES:Colony";
    /// <summary>"Colony" at DAT_000771a0 (fallback, current directory).</summary>
    public const string LocalPrefix = "Colony";
    /// <summary>DAT_000771c2.</summary>
    public const string Extension = ".sav";

    /// <summary>
    /// hunk33_start: prefix + slot number as 2 zero-padded digits (hunk19_start with D1 = 2) + ".sav".
    /// </summary>
    public static string FileName(int slot, bool assignAvailable = true)
    {
        if (slot is < 0 or > 99) throw new ArgumentOutOfRangeException(nameof(slot));
        return (assignAvailable ? AssignPrefix : LocalPrefix) + slot.ToString("D2") + Extension;
    }

    /// <summary>Host-side path for a slot inside a save directory (stands in for the COLONIZATIONSAVES: assign).</summary>
    public static string HostPath(string saveDirectory, int slot) =>
        Path.Combine(saveDirectory, FileName(slot, assignAvailable: false));

    public static bool IsAutoSave(int slot) => slot >= FirstAutoSaveSlot && slot < LoadSlotCount;
}
