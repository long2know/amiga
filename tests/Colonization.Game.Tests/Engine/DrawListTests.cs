using Colonization.Game.Engine;
using Colonization.Game.Engine.Rendering;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.GameFlow;
using Colonization.Game.Ui.Screens.ColonyView;
using Colonization.Game.Ui.Screens.Europe;
using Colonization.Game.Ui.Screens.Map;
using Colonization.Game.Ui.Screens.NewGame;
using Colonization.Game.Ui.Screens.Woodcuts;
using Xunit;
using Xunit.Abstractions;

namespace Colonization.Game.Tests.Engine;

/// <summary>
/// Enhanced mode (docs/ENHANCED.md B): the per-frame draw list recorded by the screen must replay at 1× with the
/// original assets to exactly the indexed frame, on every screen, without any raw repair patch.
/// </summary>
public class DrawListTests(ITestOutputHelper output)
{
    private sealed class Driver
    {
        public readonly SceneStack Stack = new();
        public readonly InputState Input = new();
        public readonly SceneHost Host;
        public int Frames, MaxCommands;
        public string MaxInfo = "";
        public readonly HashSet<string> Screens = [];
        /// <summary>Pack coverage per top scene against the generated test pack (every asset key the game can
        /// draw) and, when present, the real pack (reported only).</summary>
        public readonly Dictionary<string, PackCoverage> Coverage = new(), RealCoverage = new();

        public Driver(int width = Surface.ScreenWidth)
        {
            Host = new SceneHost(Stack, UiData.Assets.Palettes.Aga) { RecordDrawList = true };
            Host.Resize(width);
        }

        public void Tick(Action<InputState>? act = null)
        {
            Input.BeginTick();
            act?.Invoke(Input);
            Host.Tick(Input);
            var list = Host.Screen.CaptureDrawList(repair: false)!;
            DrawListVerifier.Check(list, Host.Screen);
            Assert.All(list.Commands, c => Assert.False(c.Op == DrawOp.Pixels && c.Points!.Length > 64,
                "large per-pixel batches mean a primitive bypasses the recorder"));
            Frames++;
            if (list.Commands.Count > MaxCommands)
                MaxInfo = $"{Stack.Top?.GetType().Name}: " + string.Join(",", list.Commands.GroupBy(c => c.Op).Select(g => $"{g.Key}={g.Count()}"));
            MaxCommands = Math.Max(MaxCommands, list.Commands.Count);
            foreach (var sc in Stack.Scenes) Screens.Add(sc.GetType().Name);
            string top = Stack.Top?.GetType().Name ?? "-";
            AddCoverage(Coverage, top, list, TestPack());
            if (RealPack() is { } real) AddCoverage(RealCoverage, top, list, real);
        }

        public void Key(int key) => Tick(i => i.PushKey(key));

        public void TapChoice(int n)
        {
            var top = Assert.IsType<PopupScene>(Stack.Top);
            var p = top.Popup;
            // Popups lay out on the centred 320×200 view of a wide screen.
            int ox = Stack.IsCentred(top) ? Stack.View.X : 0;
            int x = ox + p.ChoiceX + 10, y = p.ChoiceY + (n - 1) * p.ChoiceRowHeight + 2;
            Tick(i => i.SetPointer(x, y, MouseButtons.Left, true, PointerKind.Touch));
            Tick(i => i.SetPointer(x, y, MouseButtons.Left, false, PointerKind.Touch));
        }

        public void Settle(GameController game, int limit = 400)
        {
            for (int n = 0; n < limit; n++)
            {
                if (Stack.Top == game.Map && !game.Busy) return;
                Key(Stack.Top is EuropeScene or ColonyScene ? GameKeys.Escape : GameKeys.Enter);
            }
            Assert.Fail($"The game did not settle; top scene: {Stack.Top?.GetType().Name}");
        }

        /// <summary>Shows a scene for a few frames (with some input), then closes it with Escape until the map is on top.</summary>
        public void Visit(GameController game, Func<Scene?> open, int frames = 4)
        {
            var scene = open();
            if (scene != null) Stack.Show(scene);
            for (int i = 0; i < frames; i++) Tick(i == 1 ? inp => inp.SetPointer(160, 100, MouseButtons.None, false, PointerKind.Mouse) : null);
            for (int i = 0; i < 40 && Stack.Top != game.Map; i++) Key(GameKeys.Escape);
            Settle(game);
        }
    }

    private static void AddCoverage(Dictionary<string, PackCoverage> d, string scene, DrawList list, HdPack pack)
    {
        if (!d.TryGetValue(scene, out var cov)) d[scene] = cov = new PackCoverage();
        cov.Add(list, pack);
    }

    private static HdPack? _testPack;
    private static Lazy<HdPack?> _realPack = new(() =>
        HdPack.Locate(Path.GetDirectoryName(UiData.ArchivePath!)) is { } dir ? HdPack.Load(dir) : null);
    private static readonly object PackLock = new();

    /// <summary>The test pack (TestPackGenerator), generated once per run.</summary>
    private static HdPack TestPack()
    {
        lock (PackLock)
        {
            if (_testPack != null) return _testPack;
            string dir = Path.Combine(Path.GetDirectoryName(UiData.ArchivePath!)!, "artifacts", "gameflow-tests", "drawlist-testpack");
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
            TestPackGenerator.Generate(UiData.Assets, dir);
            return _testPack = HdPack.Load(dir);
        }
    }

    private static HdPack? RealPack() => _realPack.Value;

    private static string WorkDir()
    {
        string dir = Path.Combine(Path.GetDirectoryName(UiData.ArchivePath!)!, "artifacts", "gameflow-tests", "drawlist");
        if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        Directory.CreateDirectory(dir);
        return dir;
    }

    [UiDataTheory]
    [InlineData(Surface.ScreenWidth)]
    [InlineData(432)] // widescreen: the map widens, every other screen is centred over a backdrop
    public void EveryScreenReplaysPixelExactly(int width)
    {
        UiData.Assets.Language = "ENG";
        var d = new Driver(width);
        var launcher = GameLauncher.Start(d.Stack, UiData.Assets, WorkDir(), inlineWork: true);
        d.Tick();
        d.Tick();
        d.TapChoice(1); // English
        d.Tick();
        d.TapChoice((int)MainMenuScene.MenuChoice.America);
        d.TapChoice(1); // difficulty
        d.TapChoice(2); // France
        for (int i = 0; i < 4 && launcher.Game == null; i++) d.Key(GameKeys.Enter);
        for (int i = 0; i < 5 && launcher.Game == null; i++) d.Tick();
        var game = Assert.IsType<GameController>(launcher.Game);
        try
        {
            d.Settle(game);
            foreach (int zoom in new[] { 1, 2, 3, 0 })
            {
                game.Map.SetZoom(zoom);
                for (int i = 0; i < 3; i++) d.Tick();
            }
            // Map menu bar with a highlighted (complemented) item.
            d.Tick(i => i.SetPointer(20, 2, MouseButtons.Right, true, PointerKind.Mouse));
            d.Tick(i => i.SetPointer(20, 20, MouseButtons.Right, true, PointerKind.Mouse));
            d.Tick(i => i.SetPointer(20, 20, MouseButtons.None, false, PointerKind.Mouse));
            d.Settle(game);

            for (var c = MapCommand.PediaCargo; c <= MapCommand.PediaFathers; c++)
            {
                var cmd = c;
                d.Visit(game, () => game.Execute(cmd, game.ActiveUnit));
            }
            for (var c = MapCommand.ReligiousAdviser; c <= MapCommand.ColonizationScore; c++)
            {
                var cmd = c;
                d.Visit(game, () => game.Execute(cmd, game.ActiveUnit));
            }
            d.Visit(game, () => game.Execute(MapCommand.TerrainInformation, game.ActiveUnit));
            d.Visit(game, () => game.Execute(MapCommand.EuropeanStatus, game.ActiveUnit), 8);
            d.Visit(game, () => game.Execute(MapCommand.GameOptions, game.ActiveUnit));

            // A few turns (popups, woodcuts, end-of-turn animations).
            int year = game.State.Header.Year;
            for (int n = 0; n < 60 && game.State.Header.Year < year + 2; n++)
            {
                d.Key(game.EndOfTurn ? GameKeys.Enter : ' ');
                d.Settle(game);
            }
        }
        finally
        {
            game.Dispose();
        }
        Assert.True(d.Frames > 100, $"{d.Frames} frames");
        string seen = string.Join(",", d.Screens);
        foreach (string screen in new[] { "MainMenuScene", "MapScene", "EuropeScene", "PediaScene", "ScoreScene", "ColonyReportScene" })
            Assert.True(d.Screens.Contains(screen), $"{screen} not visited: {seen}");
        Assert.True(d.MaxCommands < 10000, $"{d.MaxCommands} commands ({d.MaxInfo})");
        // The widescreen backdrop beside centred screens is a generated (raw) bitmap.
        if (width == Surface.ScreenWidth) AssertCoverage(d.Coverage, d.RealCoverage);
    }

    /// <summary>
    /// Every asset-backed draw must reach the pack: no tagged key unknown to the test pack (key mismatch) and no
    /// raw bitmaps (asset identity lost through an offscreen buffer). The real pack's misses are reported.
    /// </summary>
    private void AssertCoverage(Dictionary<string, PackCoverage> test, Dictionary<string, PackCoverage> real)
    {
        foreach (var (scene, cov) in real.OrderBy(kv => kv.Key)) output.WriteLine($"real pack, {scene}: {cov.Describe(20)}");
        foreach (var (scene, cov) in test.OrderBy(kv => kv.Key))
        {
            output.WriteLine($"test pack, {scene}: {cov.Describe(20)}");
            Assert.True(cov.Misses == 0, $"{scene}: {cov.Describe()}");
            Assert.True(cov.RawPixels == 0, $"{scene}: {cov.Describe()}");
        }
    }

    [UiDataFact]
    public void ColonyAndWoodcutScreensReplayPixelExactly()
    {
        var (scene, stack, input) = ColonyScreenTests.Open(ColonyScreenTests.MakeColony());
        var host = new SceneHost(stack, UiData.Assets.Palettes.Aga) { RecordDrawList = true };
        var coverage = new Dictionary<string, PackCoverage>();
        var realCoverage = new Dictionary<string, PackCoverage>();
        void Frame(Action<InputState>? act = null)
        {
            input.BeginTick();
            act?.Invoke(input);
            host.Tick(input);
            var list = host.Screen.CaptureDrawList(repair: false)!;
            DrawListVerifier.Check(list, host.Screen);
            string top = stack.Top?.GetType().Name ?? "-";
            AddCoverage(coverage, top, list, TestPack());
            if (RealPack() is { } real) AddCoverage(realCoverage, top, list, real);
        }
        Frame();
        Assert.Contains(host.Screen.CaptureDrawList()!.Commands, c => c.Op == DrawOp.Magnify);
        for (int panel = 0; panel < 3; panel++)
        {
            scene.View.Mode = (short)panel;
            Frame();
        }
        scene.View.SelectedColonist = 2;
        Frame(i => i.SetPointer(250, 60, MouseButtons.None, false, PointerKind.Mouse));
        Frame(i => i.SetPointer(20, 2, MouseButtons.Right, true, PointerKind.Mouse));
        Frame(i => i.SetPointer(20, 30, MouseButtons.Right, true, PointerKind.Mouse));
        Frame(i => i.SetPointer(20, 30, MouseButtons.None, false, PointerKind.Mouse));

        var theme = UiData.Dialogs.Theme;
        foreach (var kind in Enum.GetValues<WoodcutKind>())
        {
            WoodcutScene woodcut;
            try { woodcut = new WoodcutScene(UiData.Assets, theme, kind); }
            catch (ArgumentException) { continue; }
            stack.Show(woodcut);
            Frame();
            Frame();
            Assert.IsType<WoodcutScene>(stack.Top);
            stack.Pop();
        }
        AssertCoverage(coverage, realCoverage);
    }

    [UiDataFact]
    public void OffscreenBuffersAreFlattenedIntoTheScreenList()
    {
        var screen = new Surface();
        screen.EnableRecording();
        var tile = UiData.Assets.Sheet("Terrain").Frames[3];
        using (Surface.BeginRecordingScope())
        {
            var buffer = new Surface(80, 80);
            buffer.Clear(5);
            buffer.DrawFrame(tile, 10, 10);
            screen.Clear(1);
            screen.BlitMagnified(buffer, new Rect(10, 10, 120, 120));
            var page = new Surface();
            page.FillRect(0, 0, 320, 200, 7);
            page.DrawFrame(tile, 50, 50);
            screen.CopyRect(page, new Rect(40, 40, 60, 60), 200, 100);
            var under = screen.Crop(0, 0, 50, 50);
            screen.FillRect(0, 0, 100, 100, 9);
            screen.CopyRect(under, new Rect(0, 0, 50, 50), 0, 0);
            screen.XorRect(5, 5, 30, 30, 31);
        }
        var list = screen.CaptureDrawList(repair: false)!;
        DrawListVerifier.Check(list, screen);
        Assert.DoesNotContain(list.Commands, c => c.Op == DrawOp.Copy && c.Tag == null && c.Clip.W * c.Clip.H > 1);
        Assert.Contains(list.Commands, c => c.Op == DrawOp.Magnify);
        Assert.Contains(list.Commands, c => c.Tag?.Key == "sheet:Terrain.ss/3" && c.X == 200 + 50 - 40 + tile.X);
    }

    [Fact]
    public void UnrecordedWritesAreRepaired()
    {
        var screen = new Surface();
        screen.EnableRecording();
        screen.Clear(3);
        screen.Image.Pixels[1000] = 7;
        var list = screen.CaptureDrawList()!;
        Assert.Equal(1, list.RepairedPixels);
        Assert.Equal(screen.Image.Pixels, DrawListReplayer.Replay(list).Pixels);
    }

    [UiDataFact]
    public void CompactionDropsOverdrawnCommands()
    {
        var screen = new Surface();
        screen.EnableRecording();
        var font = UiData.Assets.Font("fonttiny", 8);
        for (int i = 0; i < 1000; i++)
        {
            screen.FillRect(0, 0, 320, 200, (byte)(i % 32));
            font.Draw(screen, "Hello", 10, 10, 1);
        }
        var list = screen.CaptureDrawList(repair: false)!;
        Assert.Equal(2, list.Commands.Count);
        Assert.Equal(DrawOp.Text, list.Commands[1].Op);
    }
}
