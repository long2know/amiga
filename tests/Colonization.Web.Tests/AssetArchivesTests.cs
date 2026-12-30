using System.IO.Compression;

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
}
