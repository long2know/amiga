using System.IO.Compression;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Colonization.Web.Tests;

public sealed class AssetArchivesTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    public void Dispose() => _root.Delete(recursive: true);

    private void Write(string name, params (string path, string content)[] files)
    {
        using var file = File.Create(Path.Combine(_root.FullName, $"colonization-{name}.zip"));
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        foreach (var (path, content) in files)
        {
            using var writer = new StreamWriter(zip.CreateEntry(path).Open());
            writer.Write(content);
        }
    }

    private WebHostSettings Start()
    {
        var settings = new WebHostSettings { AssetDirectory = _root.FullName };
        AssetArchives.Load(settings);
        return settings;
    }

    [Fact]
    public void ReusesPacksRepairsMissingFilesAndWorksWithoutZips()
    {
        Write("amiga", ("Exe/Viceroy.pal", "palette"), ("Exe/Col4.mod", "music"));
        Assert.Null(Start().HdPackPath);
        Write("hybrid-hd", ("manifest.json", """{"entries":{"icon":{"file":"icon.png"}}}"""), ("icon.png", "art"));
        var settings = Start();
        Assert.Equal(Path.Combine(_root.FullName, "amiga", "colonization"), settings.DataPath);
        Assert.Equal(Path.Combine(settings.DataPath!, "hybrid-hd"), settings.HdPackPath);
        string icon = Path.Combine(settings.HdPackPath!, "icon.png");
        File.SetLastWriteTimeUtc(icon, DateTime.UnixEpoch);
        string song = Path.Combine(settings.DataPath!, "Exe/Col4.mod");
        File.Delete(song);
        Start();
        Assert.Equal("music", File.ReadAllText(song));
        Assert.Equal(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(icon));
        foreach (var zip in _root.GetFiles("*.zip")) zip.Delete();
        var restarted = Start();
        Assert.Equal(settings.DataPath, restarted.DataPath);
        Assert.Equal(settings.HdPackPath, restarted.HdPackPath);
        Assert.Equal(Path.Combine(_root.FullName, "saves"), restarted.SaveDirectory);
    }

    [Fact]
    public void FailedReplacementPreservesWorkingPackAndSaves()
    {
        Write("amiga", ("Exe/Viceroy.pal", "old"));
        var settings = Start();
        string palette = Path.Combine(settings.DataPath!, "Exe/Viceroy.pal");
        string save = Path.Combine(Directory.CreateDirectory(settings.SaveDirectory!).FullName, "Colony01.sav");
        File.WriteAllText(save, "saved");
        Write("amiga", ("unrelated", "invalid"));
        Assert.Throws<InvalidOperationException>(() => Start());
        Assert.Equal("old", File.ReadAllText(palette));
        Write("amiga", ("Exe/Viceroy.pal", "new"));
        Start();
        Assert.Equal("new", File.ReadAllText(palette));
        Assert.Equal("saved", File.ReadAllText(save));
    }

    [Fact]
    public void ReplacingBasePackPreservesNestedInputsAndExtractedHdWithoutItsZip()
    {
        string game = _root.CreateSubdirectory("amiga/colonization").FullName;
        string archive = Path.Combine(game, "colonization-amiga.zip");
        Write("amiga", ("Exe/Viceroy.pal", "old"));
        File.Move(Path.Combine(_root.FullName, "colonization-amiga.zip"), archive);
        Write("hybrid-hd", ("manifest.json", """{"entries":{}}"""));
        File.Move(Path.Combine(_root.FullName, "colonization-hybrid-hd.zip"), Path.Combine(game, "colonization-hybrid-hd.zip"));
        var settings = Start();
        File.Delete(Path.Combine(game, "colonization-hybrid-hd.zip"));
        Write("amiga", ("Exe/Viceroy.pal", "new"));
        File.Move(Path.Combine(_root.FullName, "colonization-amiga.zip"), archive, overwrite: true);

        var restarted = Start();
        Assert.Equal("new", File.ReadAllText(Path.Combine(game, "Exe/Viceroy.pal")));
        Assert.True(File.Exists(archive));
        Assert.Equal(settings.HdPackPath, restarted.HdPackPath);
        Assert.True(File.Exists(Path.Combine(restarted.HdPackPath!, "manifest.json")));
    }

    [Theory]
    [InlineData("amiga")]
    [InlineData("amiga.previous")]
    public void MigratesOldManagedPacksWithoutZipsOrMovingOtherGames(string oldName)
    {
        string amiga = _root.CreateSubdirectory("amiga").FullName;
        var legacy = _root.CreateSubdirectory(oldName);
        string hd = _root.CreateSubdirectory("hybrid-hd").FullName;
        foreach (string path in new[] { legacy.FullName, hd }) File.WriteAllText(Path.Combine(path, ".archive-sha256"), "old");
        File.WriteAllText(Path.Combine(hd, "manifest.json"), """{"entries":{}}""");
        File.WriteAllText(Path.Combine(legacy.CreateSubdirectory("Exe").FullName, "Viceroy.pal"), "palette");
        File.WriteAllText(Path.Combine(legacy.CreateSubdirectory("Fonts").FullName, "test"), "font");
        string other = Path.Combine(_root.CreateSubdirectory("amiga/populous").FullName, "level.dat");
        File.WriteAllText(other, "worlds");
        Start();
        var settings = Start();
        Assert.Equal(Path.Combine(amiga, "colonization"), settings.DataPath);
        Assert.Equal("font", File.ReadAllText(Path.Combine(settings.DataPath!, "Fonts/test")));
        Assert.Equal(Path.Combine(amiga, "colonization", "hybrid-hd"), settings.HdPackPath);
        Assert.Equal("worlds", File.ReadAllText(other));
        Assert.False(File.Exists(Path.Combine(amiga, ".archive-sha256")));
        Assert.False(Directory.Exists(hd));
    }

    [Theory]
    [InlineData("/colonization", true)]
    [InlineData("", false)]
    [InlineData("/amiga", false)]
    public async Task ImportsPopulousRegardlessOfLandingPage(string prefix, bool withColonization)
    {
        if (withColonization) Write("amiga", ("Exe/Viceroy.pal", "palette"));
        // Empty image planes are enough to exercise real host startup without proprietary data.
        string drop = prefix == "" ? _root.CreateSubdirectory("amiga/populous").FullName : _root.FullName;
        string archive = Path.Combine(drop, "populous-amiga.zip");
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            foreach (var (file, size) in new[] {
                ("level.dat", 990), ("font.dat", 4400), ("sprites0.dat", 23520), ("spr_320.dat", 8320),
                ("land0", 33714), ("land1", 33714), ("land2", 33714), ("land3", 33714),
                ("popsam", 114718), ("gmusic1", 90534), ("gwords", 79076),
                ("load.pic", 40064), ("lord.pic", 32032), ("demo.pic", 32000), ("qaz.pic", 32000), ("mouths.pic", 5040)
            })
            {
                using var stream = zip.CreateEntry(file).Open();
                stream.Write(new byte[size]);
            }
            using var words = new StreamWriter(zip.CreateEntry("syllables.txt").Open());
            words.Write(string.Join('\n', Enumerable.Repeat("A", 96)));
        }

        using var factory = new WebApplicationFactory<Program>();
        using var app = factory.WithWebHostBuilder(builder => builder
            .UseSetting("BASE_URL", prefix)
            .UseSetting("POPULOUS_ADF", "")
            .UseSetting("Colonization:AssetDirectory", _root.FullName));
        using var client = app.CreateClient();
        string folder = Path.Combine(_root.FullName, "amiga", "populous");
        Assert.True(File.Exists(archive));
        Assert.True(File.Exists(Path.Combine(folder, "level.dat")));
        Assert.Contains("GENESIS", await client.GetStringAsync(prefix + "/populous/worlds"));
        if (withColonization)
            Assert.Contains("<title>Colonization</title>", await client.GetStringAsync(prefix + "/"));
    }
}
