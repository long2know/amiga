using Colonization.Game.State;

namespace Colonization.Game.World;

/// <summary>Resource ("special") index returned by <see cref="WorldMap.ResourceAt"/>; matches the @RESOURCE rows.</summary>
public enum MapResource
{
    None = -1,
    DepletedMine = 0, Oasis = 1, Wheat = 2, Cotton = 3, Tobacco = 4, Sugar = 5, Minerals = 6, Fishery = 7,
    Beaver = 8, Game = 9, Timber = 10, Timber2 = 11, Silver = 12, Ore = 13,
}

/// <summary>
/// The four map layers plus the map seed, with the original accessor semantics (hunk18/hunk28 helpers).
/// Wraps a <see cref="MapState"/> so the same arrays are saved/loaded by the save-game code.
/// </summary>
public sealed class WorldMap
{
    /// <summary>0x7706c: resource per effective terrain type (0 is read as 6 = minerals).</summary>
    private static readonly short[] ResourceTable =
        [6, 1, 2, 3, 4, 5, 6, 6, 9, 1, 8, 9, 10, 10, 6, 6, 9, 1, 8, 9, 10, 10, 6, 6, -1, 7, -1, 12, 13];

    public WorldMap(MapState state) => State = state;

    public WorldMap(int width = MapState.StandardWidth, int height = MapState.StandardHeight)
        : this(new MapState(width, height)) { }

    public MapState State { get; }
    public int Width => State.Width;
    public int Height => State.Height;
    /// <summary>Layer 0 (0x77036).</summary>
    public byte[] Terrain => State.Terrain;
    /// <summary>Layer 1 (0x7703A).</summary>
    public byte[] Flags => State.Mask;
    /// <summary>Layer 2 (0x7703E): area id (low nibble) and owner (high nibble).</summary>
    public byte[] Areas => State.Path;
    /// <summary>Layer 3 (0x77042).</summary>
    public byte[] Visibility => State.Visibility;

    /// <summary>0x7706A: per-map seed of the resource and rumour hashes (0 disables both). Saved as
    /// <see cref="TailState.Word7706A"/>.</summary>
    public ushort Seed { get; set; }

    /// <summary>0x77068: terrain display filter (0 normal, 2 show forests by base type, 3 hide forests).</summary>
    public int DisplayMode { get; set; }

    public static WorldMap FromGame(GameState g) => new(g.Map) { Seed = (ushort)g.Tail.Word7706A };

    public int Index(int x, int y) => y * Width + x;

    /// <summary>hunk18_start: 1 &lt;= x &lt; W-1 and 1 &lt;= y &lt; H-1 (the outer ring is never "on the map").</summary>
    public bool InBounds(int x, int y) => x >= 1 && y >= 1 && x < Width - 1 && y < Height - 1;

    /// <summary>FUN_00020f22: raw terrain byte, no bounds check (the original reads neighbouring memory; we return 0
    /// outside the array).</summary>
    public byte Raw(int x, int y) => Get(Terrain, x, y);
    public void SetRaw(int x, int y, byte v) => Set(Terrain, x, y, v);
    /// <summary>FUN_00020f4e.</summary>
    public byte FlagsAt(int x, int y) => Get(Flags, x, y);
    public void SetFlags(int x, int y, byte v) => Set(Flags, x, y, v);
    public byte VisibilityAt(int x, int y) => Get(Visibility, x, y);

    /// <summary>FUN_0002513a: <see cref="TerrainCodes.EffectiveType"/> of the tile, ocean when not <see cref="InBounds"/>.</summary>
    public int EffectiveType(int x, int y) => InBounds(x, y) ? TerrainCodes.EffectiveType(Raw(x, y)) : TerrainCodes.Ocean;

    /// <summary>FUN_00025176: ocean or sea lane (raw low 5 bits; no bounds check).</summary>
    public bool IsWater(int x, int y) => TerrainCodes.IsWaterType(Raw(x, y) & TerrainCodes.TypeMask);

    /// <summary>FUN_00020fba: area id (0..15).</summary>
    public int Area(int x, int y) => Get(Areas, x, y) & TerrainCodes.AreaMask;

    /// <summary>FUN_00021098: area id of an in-bounds land tile, else -1.</summary>
    public int LandArea(int x, int y) => InBounds(x, y) && !IsWater(x, y) ? Area(x, y) : -1;

    /// <summary>FUN_00020fee: owner nation in the high nibble, -1 when 0xF.</summary>
    public int Owner(int x, int y)
    {
        int o = Get(Areas, x, y) >> TerrainCodes.OwnerShift;
        return o == TerrainCodes.NoOwner ? -1 : o;
    }

    /// <summary>FUN_00021016 (without the "Illegal entry into village" debug check).</summary>
    public void SetOwner(int x, int y, int owner)
    {
        int i = Index(x, y);
        if ((uint)i >= (uint)Areas.Length) return;
        Areas[i] = (byte)(((owner & 0xF) << 4) | (Areas[i] & 0xF));
    }

    /// <summary>FUN_00021188: tribe owning a native settlement on this tile (owner &gt;= 4 with flag 2), else -1.</summary>
    public int SettlementTribe(int x, int y)
    {
        if (!InBounds(x, y) || (FlagsAt(x, y) & TerrainCodes.FlagSettlement) == 0) return -1;
        int o = (sbyte)Owner(x, y);
        return o < 4 ? -1 : o;
    }

    /// <summary>Hash cell selector shared by resources and rumours: (x&amp;3)*4 + (y&amp;3).</summary>
    private static int CellPos(int x, int y) => (x & 3) * 4 + (y & 3);

    private int CellHash(int x, int y) => Seed + 17 * (x >> 2) + 19 * (y >> 2);

    /// <summary>
    /// FUN_000212c2: the tile's resource. In every 4×4 block exactly two cells (hash and hash^10) carry one; which
    /// resource depends on the effective terrain. Flag 4 turns silver into a depleted mine and removes others.
    /// </summary>
    public MapResource ResourceAt(int x, int y)
    {
        if (Seed == 0 || SettlementTribe(x, y) >= 0) return MapResource.None;
        int b = Raw(x, y) & 0x3F;
        int forest = b >= 8 && b < 24 ? 1 : 0;
        int hash = (CellHash(x, y) + 31 * forest) & 0xF;
        int pos = CellPos(x, y);
        if (pos != hash && pos != (hash ^ 10)) return MapResource.None;
        int r = ResourceTable[EffectiveType(x, y)];
        if (r == 0) r = 6;
        if ((FlagsAt(x, y) & TerrainCodes.FlagResourceGone) != 0) r = r == 12 ? 0 : -1;
        return (MapResource)r;
    }

    /// <summary>FUN_000213a6: Lost City Rumour on an unowned land tile (one cell per 4×8 hash period).</summary>
    public bool HasRumour(int x, int y)
    {
        if (Seed == 0) return false;
        int t = EffectiveType(x, y);
        if (t is TerrainCodes.Ocean or TerrainCodes.SeaLane or TerrainCodes.Arctic) return false;
        if ((sbyte)Owner(x, y) >= 0) return false;
        return CellPos(x, y) == ((CellHash(x, y) + 8) & 0x1F);
    }

    /// <summary>FUN_00021430: terrain type as shown under the current <see cref="DisplayMode"/>.</summary>
    public int DisplayType(int raw)
    {
        int t = raw & TerrainCodes.TypeMask;
        return DisplayMode switch
        {
            2 when t >= 8 && t < 0x18 => (t & 7) | 8,
            3 when t < 0x18 => t & 7,
            _ => t,
        };
    }

    /// <summary>True if <paramref name="player"/> (0..3) has explored the tile; negative players see everything.</summary>
    public bool IsExplored(int x, int y, int player) =>
        player < 0 || (VisibilityAt(x, y) & TerrainCodes.VisibleBit(player)) != 0;

    public WorldMap Clone()
    {
        var s = new MapState(Width, Height)
        {
            Terrain = (byte[])Terrain.Clone(), Mask = (byte[])Flags.Clone(),
            Path = (byte[])Areas.Clone(), Visibility = (byte[])Visibility.Clone(),
            SeaRoutes = (byte[])State.SeaRoutes.Clone(), LandRoutes = (byte[])State.LandRoutes.Clone(),
        };
        return new WorldMap(s) { Seed = Seed, DisplayMode = DisplayMode };
    }

    private byte Get(byte[] layer, int x, int y)
    {
        int i = Index(x, y);
        return (uint)i < (uint)layer.Length ? layer[i] : (byte)0;
    }

    private void Set(byte[] layer, int x, int y, byte v)
    {
        int i = Index(x, y);
        if ((uint)i < (uint)layer.Length) layer[i] = v;
    }
}
