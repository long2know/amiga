using Colonization.Formats;
using Colonization.Formats.Archive;
using Colonization.Formats.Audio;
using Colonization.Formats.Compression;
using Colonization.Formats.Graphics;
using Colonization.Formats.Text;

namespace Colonization.Formats.Tests;

/// <summary>Runs only when the original archive is available (it is not redistributable).</summary>
public sealed class GameDataFactAttribute : FactAttribute
{
    public GameDataFactAttribute()
    {
        if (GameData.ArchivePath == null) Skip = "Colonization_v1.1_AGA_0452.lha not found (set COLONIZATION_LHA).";
    }
}

public static class GameData
{
    public static readonly string? ArchivePath = Locate();
    private static readonly Lazy<GameDataSource> Source = new(() => GameDataSource.Open(ArchivePath!));
    public static GameDataSource Data => Source.Value;

    private static string? Locate()
    {
        var env = Environment.GetEnvironmentVariable("COLONIZATION_LHA");
        if (env != null && File.Exists(env)) return env;
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var f = Path.Combine(d.FullName, "Colonization_v1.1_AGA_0452.lha");
            if (File.Exists(f)) return f;
        }
        return null;
    }
}

public class ArchiveAndCompressionTests
{
    [GameDataFact]
    public void Lha_extracts_every_entry_with_valid_crc()
    {
        var lha = LhaArchive.Open(GameData.ArchivePath!);
        Assert.Equal(201, lha.Entries.Count);
        foreach (var e in lha.Entries) Assert.Equal(e.OriginalSize, lha.Extract(e).Length);
        Assert.Contains(lha.Entries, e => e.Path.EndsWith("data/Français"));
    }

    [GameDataFact]
    public void Rnc_unpacks_all_packed_files()
    {
        int packed = 0;
        foreach (var f in GameData.Data.Files)
        {
            var raw = GameData.Data.ReadRaw(f);
            if (!RncDecompressor.IsRnc(raw)) continue;
            packed++;
            Assert.Equal((int)IO.BigEndian.U32(raw, 4), RncDecompressor.Unpack(raw).Length);
        }
        Assert.Equal(133, packed);
    }

    [GameDataFact]
    public void Rnc_rejects_corrupted_stream()
    {
        var raw = GameData.Data.ReadRaw("Exe/Terrain.ss");
        raw[100] ^= 0xFF;
        Assert.Throws<InvalidDataException>(() => RncDecompressor.Unpack(raw));
    }
}

public class GraphicsTests
{
    [GameDataFact]
    public void Terrain_sheet_has_full_tiles_and_overlays_within_the_tile_cell()
    {
        var sheet = SpriteSheet.Parse("Terrain", GameData.Data.Read("Exe/Terrain.ss"));
        Assert.Equal(108, sheet.Frames.Count);
        Assert.All(sheet.Frames.Take(12), f => Assert.Equal((16, 16, false), (f.Width, f.Height, f.HasMask)));
        Assert.All(sheet.Frames.Skip(12), f => Assert.True(f.HasMask && f.X + f.Width <= 16 && f.Y + f.Height <= 16));
    }

    [GameDataFact]
    public void Constant_plane_modes_resolve_parchment_colour()
    {
        // Parch.ss stores no planes: planes 2 and 4 are "all ones", the rest "all zeros" -> index 20.
        var frame = SpriteSheet.Parse("Parch", GameData.Data.Read("Exe/Parch.ss")).Frames.Single();
        Assert.All(frame.Image.Pixels, p => Assert.Equal(20, p));
        Assert.Equal(new Rgb(0xCC, 0xBB, 0x99), GameData.Data.ReadPalette("Exe/Viceroy.pal")[20]);
    }

    [GameDataFact]
    public void Masked_sprites_have_transparent_pixels()
    {
        var frame = SpriteSheet.Parse("CC-00", GameData.Data.Read("Exe/CC-00.ss")).Frames.Single();
        Assert.True(frame.HasMask);
        Assert.Contains(IndexedImage.Transparent, frame.Image.Pixels);
        Assert.Contains(frame.Image.Pixels, p => p != IndexedImage.Transparent);
    }

    [GameDataFact]
    public void Pik_variants_decode()
    {
        var bg = PikImage.Parse("Background", GameData.Data.Read("Exe/Background.pik"));
        Assert.Equal((320, 256), (bg.Image.Width, bg.Image.Height));
        Assert.Null(bg.EmbeddedPalette);
        var cc = PikImage.Parse("Ccbkgd", GameData.Data.Read("Exe/Ccbkgd.pik"));
        Assert.NotNull(cc.EmbeddedPalette);
        Assert.Equal(256, cc.RemapTable!.Length);
    }

    [GameDataFact]
    public void Reserved_palette_slots_are_resolved()
    {
        var pal = GameData.Data.ReadPalette("Exe/Viceroy.pal");
        Assert.All(Palette.ReservedSlots, s => Assert.Equal(Palette.Placeholder, pal[s]));
        var resolved = pal.ResolveRuntimeSlots();
        Assert.DoesNotContain(Palette.Placeholder, resolved.Colors);
    }

    [GameDataFact]
    public void Diskfont_and_tool_icons_parse()
    {
        var font = AmigaFont.Parse(GameData.Data.Read("Fonts/fonttiny/8"));
        Assert.Equal(8, font.YSize);
        Assert.Equal(font.HiChar - font.LoChar + 2, font.Glyphs.Count);
        Assert.Equal(18, ToolIcons.Parse(GameData.Data.Read("Exe/ToolIcons.dat")).Count);
    }

    [Fact]
    public void Png_writer_emits_palette_and_transparency_chunks()
    {
        var img = new IndexedImage(2, 1, [1, IndexedImage.Transparent]);
        using var ms = new MemoryStream();
        PngWriter.WriteIndexed(ms, img, [new Rgb(0, 0, 0), new Rgb(255, 0, 0)]);
        var bytes = ms.ToArray();
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, bytes[..4]);
        var text = System.Text.Encoding.ASCII.GetString(bytes);
        Assert.Contains("PLTE", text);
        Assert.Contains("tRNS", text);
    }
}

public class AudioAndTextTests
{
    [GameDataFact]
    public void Sound_catalog_matches_shipped_files()
    {
        foreach (var song in SoundCatalog.MusicEvents.Values.Distinct())
            Assert.True(GameData.Data.Contains("Exe/" + SoundCatalog.MusicFile(song)), $"Col{song}.mod");
        var effects = SoundCatalog.EffectEvents.Values.ToHashSet();
        var shipped = GameData.Data.Files.Where(f => f.EndsWith(".8")).Select(f => int.Parse(Path.GetFileNameWithoutExtension(f))).ToHashSet();
        Assert.Equal(shipped, effects);
        Assert.Equal(8287, SoundCatalog.EffectSampleRate);
    }

    [GameDataFact]
    public void P41a_converts_to_protracker_and_stops_at_F00()
    {
        var mod = P41AConverter.ToProTracker(GameData.Data.Read("Exe/Col32.mod"));
        Assert.Equal("M.K."u8.ToArray(), mod[1080..1084]);
        var parsed = ProTrackerModule.Parse(mod);
        Assert.Equal(2, parsed.Orders.Length);
        var pcm = new ModPlayer(parsed).RenderAll();
        double seconds = pcm.Length / 2 / 44100.0;
        Assert.InRange(seconds, 9.0, 9.4); // pattern 0 (64 rows) + 3 rows at speed 7, then F00
        Assert.Contains(pcm, s => Math.Abs((int)s) > 1000);
    }

    [GameDataFact]
    public void Text_catalog_offsets_point_at_section_bodies()
    {
        var txt = GameData.Data.Read("Exe/GameENG.txt");
        var cat = TextCatalog.Parse(GameData.Data.Read("Exe/GameENG.cat"));
        Assert.NotEmpty(cat);
        foreach (var e in cat.Take(50))
        {
            string header = "@" + e.Name + "\n";
            Assert.Equal(header, GameText.Encoding.GetString(txt, e.Offset - header.Length, header.Length));
        }
        var sections = GameText.ParseSections(GameText.Decode(txt));
        Assert.Contains(sections, s => s.Name == "LOADGAME");
    }
}
