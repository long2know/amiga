using System.Text.Json.Nodes;
using Colonization.Enhance.Raster;

namespace Colonization.Enhance.Tests;

public sealed class ManifestTests : IDisposable
{
    private readonly string _dir = Path.Combine(AppContext.BaseDirectory, "manifest-test-" + Guid.NewGuid().ToString("N"));

    public ManifestTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void ConcurrentWritersKeepEachOthersEntries()
    {
        var raster = PackManifest.Open(_dir, 4);
        var vector = PackManifest.Open(_dir, 4);
        raster.Set("sheet:Terrain.ss/0", new ManifestEntry { File = "sheets/Terrain/0.png", Method = "esrgan-4x", InputHash = "a" });
        vector.Set("font:fonttiny/8", new ManifestEntry { File = "fonts/fonttiny-8.ttf", Kind = "ttf", Extra = new JsonObject { ["em"] = 8 } });
        raster.Save();
        vector.Save();

        var reread = PackManifest.Open(_dir, 4);
        Assert.Equal("sheets/Terrain/0.png", reread.Get("sheet:Terrain.ss/0")!.File);
        Assert.Equal("ttf", reread.Get("font:fonttiny/8")!.Kind);

        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(_dir, "manifest.json")))!;
        Assert.Equal(4, (int)json["scale"]!);
        var font = json["entries"]!["font:fonttiny/8"]!;
        Assert.Equal(8, (int)font["em"]!);                         // Extra is flattened into the entry
        Assert.True(font.AsObject().ContainsKey("remap"));         // contract: file and remap always present
    }

    [Fact]
    public void RemoveIsMergedAndScaleMismatchIsRejected()
    {
        var a = PackManifest.Open(_dir, 4);
        a.Set("pik:Win", new ManifestEntry { File = "pictures/Win.png" });
        a.Set("pik:Europe", new ManifestEntry { File = "pictures/Europe.png" });
        a.Save();
        var b = PackManifest.Open(_dir, 4);
        b.Remove("pik:Win");
        b.Save();
        Assert.Null(PackManifest.Open(_dir, 4).Get("pik:Win"));
        Assert.NotNull(PackManifest.Open(_dir, 4).Get("pik:Europe"));

        Assert.ThrowsAny<Exception>(() => PackManifest.Open(_dir, 2));
        Assert.Empty(PackManifest.Open(_dir, 2, resetOnScaleChange: true).Entries);
    }
}

public sealed class RoutingTests
{
    [Theory]
    [InlineData("pik:OpenMenu", "raster")]
    [InlineData("sheet:Terrain.ss/12", "raster")]
    [InlineData("sheet:Icons.ss/0", "raster")]      // units stay raster
    [InlineData("sheet:Icons.ss/17", "raster")]
    [InlineData("sheet:Icons.ss/18", "vector")]     // goods/flat icons go to the vector pipeline
    [InlineData("sheet:Icons.ss/54", "vector")]
    [InlineData("sheet:Icons.ss/58", "raster")]
    [InlineData("sheet:Icons.ss/122", "raster")]
    [InlineData("sheet:Icons.ss/124", "vector")]
    [InlineData("font:fonttiny/8", "vector")]
    [InlineData("ui:toolicon/1/3", "vector")]
    [InlineData("other:thing", "none")]
    public void DefaultRoutes(string key, string pipeline) => Assert.Equal(pipeline, AssetRouting.Default.Route(key));

    [Fact]
    public void OverrideFilesAppendRulesAndCanReplaceDefaults()
    {
        string dir = Path.Combine(AppContext.BaseDirectory, "routing-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string a = Path.Combine(dir, "a.json"), b = Path.Combine(dir, "b.json");
            File.WriteAllText(a, """
                { // comments and trailing commas are allowed
                  "rules": [ { "match": "sheet:Icons.ss/1[0-7]", "pipeline": "vector" }, { "match": "pik:Win", "pipeline": "none" }, ]
                }
                """);
            var r = AssetRouting.Load(a, Path.Combine(dir, "missing.json"));
            Assert.Equal("vector", r.Route("sheet:Icons.ss/12"));
            Assert.Equal("raster", r.Route("sheet:Icons.ss/9"));
            Assert.Equal("none", r.Route("pik:Win"));
            Assert.Equal("raster", r.Route("pik:Europe"));

            File.WriteAllText(b, """{ "replaceDefaults": true, "rules": [ { "match": "SHEET:*", "pipeline": "raster" } ] }""");
            r = AssetRouting.Load(a, b);
            Assert.Equal("raster", r.Route("sheet:Icons.ss/12"));   // last file wins, glob is case-insensitive
            Assert.Equal("none", r.Route("pik:Europe"));            // defaults dropped
        }
        finally { Directory.Delete(dir, true); }
    }
}

public sealed class RasterSettingsTests
{
    private static string SettingsFile()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var p = Path.Combine(d.FullName, "tools", "enhance", "raster", "settings.json");
            if (File.Exists(p)) return p;
        }
        throw new FileNotFoundException("tools/enhance/raster/settings.json");
    }

    [Theory]
    [InlineData("pik:OpenMenu", "picture")]
    [InlineData("sheet:Terrain.ss/0", "terrain-tile")]
    [InlineData("sheet:Terrain.ss/11", "terrain-tile")]
    [InlineData("sheet:Terrain.ss/12", "terrain-overlay")]
    [InlineData("sheet:Phys0.ss/3", "terrain-feature")]
    [InlineData("sheet:Phys0.ss/80", "terrain-resource")]
    [InlineData("sheet:Phys0.ss/148", "terrain-tile")]
    [InlineData("sheet:WdCut03.ss/0", "woodcut")]
    [InlineData("sheet:CC-04.ss/0", "portrait")]
    [InlineData("sheet:Ind2a3.ss/0", "portrait")]
    [InlineData("sheet:Parch.ss/0", "texture")]
    [InlineData("sheet:Building.ss/7", "sprite-building")]
    [InlineData("sheet:Icons.ss/113", "sprite-face")]
    [InlineData("sheet:Icons.ss/75", "sprite")]
    [InlineData("sheet:Cloud.ss/1", "sprite-soft")]
    public void Classification(string key, string cls)
    {
        var s = RasterSettings.Load(SettingsFile());
        Assert.Equal(cls, s.Classify(key));
        Assert.NotNull(s.Class(cls)["model"]);
    }

    [Fact]
    public void OverridesMergePerClassAndClassifyFirst()
    {
        var s = RasterSettings.Load(SettingsFile());
        string model = (string)s.Class("sprite")["model"]!;
        s.Merge(JsonNode.Parse("""
            { "classify": [ { "match": "sheet:Building.ss/*", "class": "portrait" } ],
              "classes": { "picture": { "colorFix": 0 } }, "remappable": [17] }
            """)!.AsObject());
        Assert.Equal("portrait", s.Classify("sheet:Building.ss/7"));
        Assert.Equal("sprite", s.Classify("sheet:Icons.ss/0"));
        Assert.Equal(0, (double)s.Class("picture")["colorFix"]!);
        Assert.NotNull(s.Class("picture")["model"]);               // untouched keys survive
        Assert.Equal(model, (string)s.Class("sprite")["model"]!);
        Assert.Equal([17], s.Remappable);
    }
}
