using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Colonization.Formats;
using Colonization.Formats.Amiga;
using Colonization.Formats.Audio;
using Colonization.Formats.Compression;
using Colonization.Formats.Data;
using Colonization.Formats.Graphics;
using Colonization.Formats.Text;

namespace Colonization.Extract;

/// <summary>Converts every Colonization (Amiga AGA) asset into modern, port-ready files.</summary>
public sealed class AssetExporter(GameDataSource data, string outDir, bool renderMusic, TextWriter log)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly PaletteResolver _palettes = new(data);
    private readonly List<object> _manifest = [];

    public void ExportAll(string sourceDescription)
    {
        Directory.CreateDirectory(outDir);
        ExportRaw();
        ExportPalettes();
        ExportScreens();
        ExportSprites();
        ExportFonts();
        ExportToolIcons();
        ExportMusic();
        ExportEffects();
        ExportText();
        ExportData();
        ExportExecutable();
        WriteJson("manifest.json", new
        {
            game = "Sid Meier's Colonization (Amiga AGA, MicroProse 1995)",
            source = sourceDescription,
            generatedUtc = DateTime.UtcNow,
            outputs = _manifest,
        });
    }

    private string P(params string[] parts)
    {
        var path = Path.Combine([outDir, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return path;
    }

    private void Record(string kind, string source, string output, object? info = null) =>
        _manifest.Add(new { kind, source, output = Path.GetRelativePath(outDir, output).Replace('\\', '/'), info });

    private void WriteJson(string rel, object value) => File.WriteAllText(P(rel), JsonSerializer.Serialize(value, Json));

    private IEnumerable<string> Exe(string pattern) =>
        data.Files.Where(f => f.StartsWith("Exe/", StringComparison.OrdinalIgnoreCase) &&
                              System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern, f.AsSpan(4)));

    private void ExportRaw()
    {
        foreach (var f in data.Files)
        {
            byte[] raw = data.ReadRaw(f);
            File.WriteAllBytes(P("original", f), raw);
            if (RncDecompressor.IsRnc(raw)) File.WriteAllBytes(P("unpacked", f), RncDecompressor.Unpack(raw));
        }
        log.WriteLine($"original files: {data.Files.Count()}");
    }

    private void ExportPalettes()
    {
        var pals = new List<Palette>
        {
            data.ReadPalette("Exe/Viceroy.pal"),
            data.ReadPalette("Exe/AGA.pal"),
            PikImage.Parse("Ccbkgd", data.Read("Exe/Ccbkgd.pik")).EmbeddedPalette!,
            PikImage.Parse("Customiz", data.Read("Exe/Customiz.pik")).EmbeddedPalette!,
        };
        foreach (var pal in pals)
        {
            var resolved = pal.ResolveRuntimeSlots();
            string json = P("palettes", pal.Name + ".json");
            File.WriteAllText(json, JsonSerializer.Serialize(new
            {
                name = pal.Name,
                format = "32 x 0x00RRGGBB big-endian",
                reservedSlots = Palette.ReservedSlots,
                original = pal.Colors.Select(c => c.ToString()),
                resolved = resolved.Colors.Select(c => c.ToString()),
            }, Json));
            var swatch = new IndexedImage(32 * 8, 8);
            for (int i = 0; i < swatch.Pixels.Length; i++) swatch.Pixels[i] = (byte)(i % 256 / 8);
            PngWriter.WriteIndexed(P("palettes", pal.Name + ".png"), swatch, resolved.Colors);
            Record("palette", pal.Name, json);
        }
        var remap = data.Read("Exe/Remap.dat");
        WriteJson("palettes/Remap.json", new { description = "256-entry colour remap table (PC VGA index -> Amiga 32-colour index)", table = remap.Select(b => (int)b) });
    }

    private void ExportScreens()
    {
        foreach (var f in Exe("*.pik"))
        {
            var pik = PikImage.Parse(f, data.Read(f));
            var pal = _palettes.ForAsset(f);
            string name = Path.GetFileNameWithoutExtension(f);
            string png = P("graphics", "screens", name + ".png");
            PngWriter.WriteIndexed(png, pik.Image, pal.Colors);
            Record("screen", f, png, new { pik.Image.Width, pik.Image.Height, palette = pal.Name, hasEmbeddedPalette = pik.EmbeddedPalette != null });
            if (pik.RemapTable != null)
                WriteJson($"graphics/screens/{name}.remap.json", pik.RemapTable.Select(b => (int)b));
        }
    }

    private void ExportSprites()
    {
        int frames = 0, sheets = 0;
        foreach (var f in Exe("*.ss"))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            var sheet = SpriteSheet.Parse(name, data.Read(f));
            var pal = _palettes.ForAsset(f);
            foreach (var fr in sheet.Frames)
                PngWriter.WriteIndexed(P("graphics", "sprites", name, $"{name}_{fr.Index:D3}.png"), fr.Image, pal.Colors);
            var (atlas, pos) = sheet.BuildAtlas();
            string atlasPng = P("graphics", "sprites", name + ".atlas.png");
            PngWriter.WriteIndexed(atlasPng, atlas, pal.Colors);
            WriteJson($"graphics/sprites/{name}.json", new
            {
                sheet = name,
                palette = pal.Name,
                atlas = name + ".atlas.png",
                transparentIndex = IndexedImage.Transparent,
                frames = sheet.Frames.Select(fr => new
                {
                    index = fr.Index,
                    file = $"{name}/{name}_{fr.Index:D3}.png",
                    atlasX = pos[fr.Index].X,
                    atlasY = pos[fr.Index].Y,
                    width = fr.Width,
                    height = fr.Height,
                    x = fr.X,
                    y = fr.Y,
                    masked = fr.HasMask,
                    storedPlanes = fr.StoredPlanes,
                    planeMap = fr.PlaneMap.Select(m => $"{m.Source}:{m.Plane}"),
                }),
            });
            Record("spritesheet", f, atlasPng, new { frames = sheet.Frames.Count, palette = pal.Name });
            frames += sheet.Frames.Count;
            sheets++;
        }
        log.WriteLine($"sprite sheets: {sheets}, frames: {frames}");
    }

    private void ExportFonts()
    {
        foreach (var f in data.Files.Where(f => f.StartsWith("Fonts/", StringComparison.OrdinalIgnoreCase) && !f.EndsWith(".font", StringComparison.OrdinalIgnoreCase)))
        {
            var font = AmigaFont.Parse(data.Read(f));
            string baseName = f[6..].Replace('/', '_');
            string png = P("graphics", "fonts", baseName + ".png");
            PngWriter.WriteIndexed(png, font.Strike, [new Rgb(0, 0, 0), new Rgb(255, 255, 255)]);
            WriteJson($"graphics/fonts/{baseName}.json", new
            {
                font.Name, font.YSize, font.XSize, font.Baseline, font.Style, font.Flags, font.Proportional,
                font.LoChar, font.HiChar, strike = baseName + ".png", strikeWidth = font.Modulo * 8,
                glyphs = font.Glyphs.Select(g => new { code = g.Code, ch = g.Code >= 32 ? ((char)g.Code).ToString() : null, g.BitOffset, g.BitWidth, g.Spacing, g.Kerning }),
            });
            Record("font", f, png, new { font.YSize, glyphs = font.Glyphs.Count });
        }
    }

    private void ExportToolIcons()
    {
        var pal = _palettes.Viceroy.Colors.Take(4).ToArray();
        foreach (var set in new[] { "ToolIcons", "ToolIcons2" })
        {
            var icons = ToolIcons.Parse(data.Read($"Exe/{set}.dat"));
            for (int i = 0; i < icons.Count; i++)
            {
                string png = P("graphics", "toolicons", $"{set}_{i:D2}.png");
                PngWriter.WriteIndexed(png, icons[i], pal);
                Record("toolicon", $"Exe/{set}.dat", png, new { index = i });
            }
        }
    }

    private void ExportMusic()
    {
        foreach (var f in Exe("Col*.mod"))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            byte[] p41 = data.Read(f);
            File.WriteAllBytes(P("audio", "music", name + ".p41a"), p41);
            byte[] mod = P41AConverter.ToProTracker(p41, name);
            string modPath = P("audio", "music", name + ".mod");
            File.WriteAllBytes(modPath, mod);
            object info = new { format = "ProTracker M.K. (converted from The Player 4.1A)" };
            if (renderMusic)
            {
                var player = new ModPlayer(ProTrackerModule.Parse(mod));
                short[] pcm = player.RenderAll(maxSeconds: 480);
                string wav = P("audio", "music", name + ".wav");
                WavWriter.WriteStereo16(wav, pcm, 44100);
                info = new { format = "ProTracker M.K. (converted from The Player 4.1A)", renderedSeconds = Math.Round(pcm.Length / 2 / 44100.0, 1) };
            }
            Record("music", f, modPath, info);
            log.WriteLine($"music {name}");
        }
        File.WriteAllBytes(P("audio", "player", "Snd.bin"), data.Read("Exe/Snd.bin"));
    }

    private void ExportEffects()
    {
        int rate = SoundCatalog.EffectSampleRate;
        foreach (var f in Exe("*.8"))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            string wav = P("audio", "sfx", name + ".wav");
            byte[] pcm = data.Read(f);
            WavWriter.WriteSigned8Mono(wav, pcm, rate);
            Record("sfx", f, wav, new { sampleRate = rate, samples = pcm.Length });
        }
        WriteJson("audio/catalog.json", new
        {
            description = "Sound event codes passed to the game's sound dispatcher (hunk09 FUN_00016182).",
            effectSampleRate = rate,
            effectPeriod = SoundCatalog.EffectPeriod,
            music = SoundCatalog.MusicEvents.Select(kv => new { eventCode = $"0x{kv.Key:X2}", file = $"music/Col{kv.Value}.mod" }),
            effects = SoundCatalog.EffectEvents.Select(kv => new { eventCode = $"0x{kv.Key:X2}", file = $"sfx/{kv.Value}.wav" }),
        });
    }

    private void ExportText()
    {
        foreach (var f in data.Files.Where(f => f.StartsWith("Exe/") && f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase)))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            string text = GameText.Decode(data.Read(f));
            string txt = P("text", name + ".txt");
            File.WriteAllText(txt, text, new UTF8Encoding(false));
            var sections = GameText.ParseSections(text);
            if (sections.Count > 0) WriteJson($"text/{name}.json", sections);
            Record("text", f, txt, new { sections = sections.Count });
        }
        foreach (var f in Exe("*.cat"))
        {
            string name = Path.GetFileNameWithoutExtension(f);
            WriteJson($"text/{name}.cat.json", TextCatalog.Parse(data.Read(f)));
        }
        foreach (var f in new[] { "English", "Deutsch", "Français", "Install Colonization" }.Where(data.Contains))
            File.WriteAllText(P("text", "scripts", f + ".txt"), GameText.Decode(data.Read(f)), new UTF8Encoding(false));
        foreach (var f in new[] { "Package/Manual", "Package/Hints", "Package/ReadMe" }.Where(data.Contains))
            File.WriteAllText(P("text", "docs", f[8..] + ".txt"), GameText.Decode(data.Read(f)), new UTF8Encoding(false));
    }

    private void ExportData()
    {
        var map = MapFile.Parse(data.Read("Exe/Amer2.mp"));
        WriteJson("data/Amer2.json", new
        {
            map.Width, map.Height, map.HeaderValue3,
            layers = map.Layers.Select(l => Enumerable.Range(0, map.Height).Select(y => Convert.ToHexString(l, y * map.Width, map.Width))),
        });
        var preview = new IndexedImage(map.Width, map.Height, map.Layers[0].Select(b => (byte)(b & 31)).ToArray());
        PngWriter.WriteIndexed(P("data", "Amer2.terrain.png"), preview, _palettes.Viceroy.Colors);
        var mov = AmericaMov.Parse(data.Read("Exe/America.mov"));
        WriteJson("data/America.mov.json", new { record1 = Convert.ToHexString(mov.Record1), record2 = Convert.ToHexString(mov.Record2), record3 = Convert.ToHexString(mov.Record3) });
        Record("map", "Exe/Amer2.mp", P("data", "Amer2.json"));
    }

    private void ExportExecutable()
    {
        byte[] exe = data.Read("Colonization");
        var hunks = HunkExecutable.Parse(exe);
        const uint baseAddress = 0x10000;
        File.WriteAllBytes(P("executable", "Colonization.flat.bin"), hunks.Flatten(baseAddress));
        var addr = hunks.Layout(baseAddress);
        WriteJson("executable/hunks.json", new
        {
            baseAddress = $"0x{baseAddress:X}",
            sha256 = Convert.ToHexString(SHA256.HashData(exe)).ToLowerInvariant(),
            hunks = hunks.Hunks.Select(h => new { h.Index, kind = h.Kind.ToString(), address = $"0x{addr[h.Index]:X}", size = h.AllocSize, relocs = h.Relocs32.Count }),
        });
    }
}

public static class Program
{
    public static int Main(string[] args)
    {
        var positional = args.Where(a => !a.StartsWith("--")).ToArray();
        if (positional.Length != 2)
        {
            Console.Error.WriteLine("usage: Colonization.Extract <Colonization.lha | extracted dir> <output dir> [--no-music-render]");
            return 2;
        }
        var data = GameDataSource.Open(positional[0]);
        new AssetExporter(data, positional[1], renderMusic: !args.Contains("--no-music-render"), Console.Out)
            .ExportAll(Path.GetFileName(positional[0]));
        Console.WriteLine($"done -> {Path.GetFullPath(positional[1])}");
        return 0;
    }
}
