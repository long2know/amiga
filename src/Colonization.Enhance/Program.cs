using System.Diagnostics;
using System.Security.Cryptography;
using Colonization.Enhance;
using Colonization.Formats;

return EnhanceCli.Run(args);

namespace Colonization.Enhance
{
    /// <summary>
    /// <c>Colonization.Enhance build &lt;lha|dir&gt; &lt;out-pack&gt; [--scale 4] [--only glob,glob] [--pipeline raster|vector]
    /// [--routing f.json] [--force] [--set key=value]…</c> and <c>routes &lt;lha|dir&gt; [--routing f.json] [--only …]</c>.
    /// </summary>
    public static class EnhanceCli
    {
        private const string Usage = """
            Colonization.Enhance — builds the HD asset pack (docs/ENHANCED.md) from your own game archive.

              build  <lha|dir> <out-pack> [--scale 4] [--only <glob>[,<glob>…]] [--pipeline raster|vector]
                     [--routing <file.json>] [--force] [--set key=value]…
              routes <lha|dir> [--routing <file.json>] [--only <glob>…]   print which pipeline handles each asset

            --only globs match manifest keys (sheet:Terrain.ss/*, pik:OpenMenu, font:*). Builds are incremental: unchanged
            inputs are skipped unless --force. <out-pack>/routing.json (if present) overrides the routing table.
            """;

        public static int Run(string[] args)
        {
            if (args.Length < 2 || args[0] is "-h" or "--help") { Console.WriteLine(Usage); return args.Length == 0 ? 1 : 0; }
            try
            {
                var o = Options.Parse(args);
                return o.Command switch
                {
                    "build" => Build(o),
                    "routes" => Routes(o),
                    _ => throw new ArgumentException($"Unknown command {o.Command}."),
                };
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or FileNotFoundException or DirectoryNotFoundException or InvalidDataException)
            {
                Console.Error.WriteLine("error: " + e.Message);
                return 2;
            }
        }

        internal sealed class Options
        {
            public string Command = "";
            public List<string> Positional = [];
            public int Scale = 4;
            public List<string> Only = [];
            public string? Pipeline, Routing;
            public bool Force;
            public Dictionary<string, string> Set = new(StringComparer.OrdinalIgnoreCase);

            public static Options Parse(string[] args)
            {
                var o = new Options { Command = args[0] };
                for (int i = 1; i < args.Length; i++)
                {
                    string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException($"{args[i]} needs a value.");
                    switch (args[i])
                    {
                        case "--scale": o.Scale = int.Parse(Next()); break;
                        case "--only": o.Only.AddRange(Next().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)); break;
                        case "--pipeline": o.Pipeline = Next(); break;
                        case "--routing": o.Routing = Next(); break;
                        case "--force": o.Force = true; break;
                        case "--set":
                            var kv = Next().Split('=', 2);
                            o.Set[kv[0]] = kv.Length > 1 ? kv[1] : "1";
                            break;
                        default:
                            if (args[i].StartsWith("--")) throw new ArgumentException($"Unknown option {args[i]}.");
                            o.Positional.Add(args[i]);
                            break;
                    }
                }
                if (o.Scale is < 1 or > 16) throw new ArgumentException("--scale must be 1..16.");
                return o;
            }
        }

        public static IReadOnlyList<IEnhancePipeline> DiscoverPipelines() =>
            typeof(EnhanceCli).Assembly.GetTypes()
                .Where(t => t is { IsClass: true, IsAbstract: false, IsPublic: true } && typeof(IEnhancePipeline).IsAssignableFrom(t)
                            && t.GetConstructor(Type.EmptyTypes) != null)
                .Select(t => (IEnhancePipeline)Activator.CreateInstance(t)!)
                .OrderBy(p => p.Name, StringComparer.Ordinal)
                .ToList();

        public static string DefaultCacheDir() =>
            Environment.GetEnvironmentVariable("COLONIZATION_ENHANCE_CACHE") is { Length: > 0 } c ? c
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache", "colonization-enhance");

        /// <summary><c>$COLONIZATION_ENHANCE_TOOLS</c>, else the nearest <c>tools/enhance</c> above the executable or working directory.</summary>
        public static string FindToolsDir()
        {
            if (Environment.GetEnvironmentVariable("COLONIZATION_ENHANCE_TOOLS") is { Length: > 0 } t) return t;
            foreach (var start in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
                for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                    if (Directory.Exists(Path.Combine(d.FullName, "tools", "enhance"))) return Path.Combine(d.FullName, "tools", "enhance");
            throw new DirectoryNotFoundException("tools/enhance not found; set COLONIZATION_ENHANCE_TOOLS.");
        }

        internal static List<(AssetRef Asset, string Pipeline)> Plan(EnhanceContext ctx, IReadOnlyList<IEnhancePipeline> pipelines, AssetRouting routing, IReadOnlyList<string> only)
        {
            var assets = new Dictionary<string, AssetRef>(StringComparer.OrdinalIgnoreCase);
            foreach (var a in AssetCatalog.Enumerate(ctx.Data)) assets.TryAdd(a.Key, a);
            foreach (var p in pipelines)
                foreach (var a in p.ExtraAssets(ctx)) assets.TryAdd(a.Key, a);
            var filters = only.Select(g => new RoutingRule(g, "")).ToList();
            return assets.Values
                .Where(a => filters.Count == 0 || filters.Any(f => f.IsMatch(a.Key)))
                .Select(a => (a, routing.Route(a.Key)))
                .ToList();
        }

        private static EnhanceContext Context(Options o, string source, string pack, bool openManifest)
        {
            var data = GameDataSource.Open(source);
            var manifest = PackManifest.Open(pack, o.Scale, resetOnScaleChange: o.Force);
            if (File.Exists(source))
            {
                manifest.SourceArchive = Path.GetFileName(source);
                manifest.SourceSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(source)));
            }
            else manifest.SourceArchive = Path.GetFileName(Path.GetFullPath(source).TrimEnd('/', '\\'));
            return new EnhanceContext
            {
                Data = data,
                Palettes = new PaletteResolver(data),
                PackDir = Path.GetFullPath(pack),
                Scale = o.Scale,
                Force = o.Force,
                CacheDir = DefaultCacheDir(),
                ToolsDir = openManifest ? FindToolsDir() : "",
                Manifest = manifest,
                Options = o.Set,
            };
        }

        private static int Build(Options o)
        {
            if (o.Positional.Count != 2) throw new ArgumentException("build needs <lha|dir> <out-pack>.");
            var sw = Stopwatch.StartNew();
            var ctx = Context(o, o.Positional[0], o.Positional[1], true);
            var routing = AssetRouting.Load(Path.Combine(ctx.PackDir, "routing.json"), o.Routing);
            var pipelines = DiscoverPipelines();
            var plan = Plan(ctx, pipelines, routing, o.Only);
            foreach (var p in pipelines)
            {
                if (o.Pipeline != null && !o.Pipeline.Equals(p.Name, StringComparison.OrdinalIgnoreCase)) continue;
                var mine = plan.Where(x => x.Pipeline.Equals(p.Name, StringComparison.OrdinalIgnoreCase)).Select(x => x.Asset).ToList();
                if (mine.Count == 0) continue;
                ctx.Log.WriteLine($"[{p.Name}] {mine.Count} assets");
                var t = Stopwatch.StartNew();
                p.Build(ctx, mine);
                ctx.Manifest.Save();
                ctx.Log.WriteLine($"[{p.Name}] done in {t.Elapsed:hh\\:mm\\:ss}");
            }
            foreach (var g in plan.GroupBy(x => x.Pipeline).Where(g => !pipelines.Any(p => p.Name.Equals(g.Key, StringComparison.OrdinalIgnoreCase)) && g.Key != AssetRouting.None))
                ctx.Log.WriteLine($"warning: {g.Count()} assets routed to unknown pipeline '{g.Key}'");
            ctx.Manifest.Save();
            ctx.Log.WriteLine($"pack: {ctx.PackDir} ({ctx.Manifest.Entries.Count} entries) in {sw.Elapsed:hh\\:mm\\:ss}");
            return 0;
        }

        private static int Routes(Options o)
        {
            if (o.Positional.Count != 1) throw new ArgumentException("routes needs <lha|dir>.");
            var data = GameDataSource.Open(o.Positional[0]);
            var routing = AssetRouting.Load(o.Routing);
            foreach (var a in AssetCatalog.Enumerate(data))
            {
                var f = o.Only.Select(g => new RoutingRule(g, "")).ToList();
                if (f.Count > 0 && !f.Any(r => r.IsMatch(a.Key))) continue;
                Console.WriteLine($"{a.Key,-32} {routing.Route(a.Key)}");
            }
            return 0;
        }
    }
}
