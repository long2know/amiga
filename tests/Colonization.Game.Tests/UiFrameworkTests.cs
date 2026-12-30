using Colonization.Formats;
using Colonization.Formats.Graphics;
using Colonization.Formats.Text;
using Colonization.Game.Engine;
using Colonization.Game.Ui.Framework;

namespace Colonization.Game.Tests.Ui;

public sealed class UiDataFactAttribute : FactAttribute
{
    public UiDataFactAttribute()
    {
        if (UiData.ArchivePath == null) Skip = "Colonization_v1.1_AGA_0452.lha not found (set COLONIZATION_LHA).";
    }
}

public sealed class UiDataTheoryAttribute : TheoryAttribute
{
    public UiDataTheoryAttribute()
    {
        if (UiData.ArchivePath == null) Skip = "Colonization_v1.1_AGA_0452.lha not found (set COLONIZATION_LHA).";
    }
}

public static class UiData
{
    public static readonly string? ArchivePath = Locate();
    private static readonly Lazy<GameAssets> LazyAssets = new(() => new GameAssets(GameDataSource.Open(ArchivePath!)));
    private static readonly Lazy<Dialogs> LazyDialogs = new(() => Dialogs.Load(Assets));

    public static GameAssets Assets => LazyAssets.Value;
    public static Dialogs Dialogs => LazyDialogs.Value;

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

    /// <summary>Screenshot folder: $COLONIZATION_SCREENSHOTS or artifacts/screenshots under the repository.</summary>
    public static string ScreenshotDir()
    {
        var env = Environment.GetEnvironmentVariable("COLONIZATION_SCREENSHOTS");
        string dir = env ?? Path.Combine(Path.GetDirectoryName(ArchivePath!)!, "artifacts", "screenshots");
        Directory.CreateDirectory(dir);
        return dir;
    }
}

/// <summary>Framework behaviour that needs no game data.</summary>
public class UiFrameworkTests
{
    [Fact]
    public void SectionReaderMatchesExactHeaderAndTrims()
    {
        var f = new TextFileSections("@ABC\n  hello  \n\n@ABCD\nx");
        Assert.Equal(["hello", "", "@ABCD", "x"], f.Section("abc")!);
        Assert.Null(f.Section("AB"));
    }

    [Fact]
    public void VariablesSubstitute()
    {
        var v = new PopupVariables().SetString(0, "Jamestown").SetNumber(1, 1234);
        v.Year = 1620;
        Assert.Equal("Jamestown pays 1234 in 1620 100%", v.Substitute("%STRING0 pays %NUMBER1 in %YEAR 100%%"));
    }

    [Theory]
    [InlineData("~Yes", 'Y')]
    [InlineData("No ~way", 'W')]
    [InlineData("~F~1 help", GameKeys.F1)]
    [InlineData("plain", 0)]
    public void HotkeyIsCharacterAfterLastTilde(string label, int key) => Assert.Equal(key, PopupMarkup.Hotkey(label));

    [Theory]
    [InlineData("  Join Colony (~B)", "Join Colony", 'B')]
    [InlineData("  ~Move Pieces", "Move Pieces", 'M')]
    [InlineData("  Build ~Road", "Build Road", 'R')]
    [InlineData("  Zoom Out   ~X", "Zoom Out", 'X')]
    [InlineData("  Game Options...", "Game Options...", '\0')]
    public void MenuItemTextFollowsFun19f98(string raw, string label, char key) =>
        Assert.Equal((label, key), MenuBar.ItemText(raw));

    [Fact]
    public void InputTracksDragZoomAndPointerKind()
    {
        var i = new InputState();
        i.BeginTick();
        i.SetPointer(100, 100, MouseButtons.Left, true, PointerKind.Touch);
        Assert.True(i.WasPressed(MouseButtons.Left));
        Assert.False(i.IsDragging);
        i.BeginTick();
        i.MoveMouse(100, 110, PointerKind.Touch);
        Assert.True(i.IsDragging);
        Assert.Equal(10, i.DeltaY);
        Assert.Equal(PointerKind.Touch, i.Pointer);
        i.AddZoom(1);
        Assert.Equal(1, i.Zoom);
        i.BeginTick();
        Assert.Equal(0, i.Zoom);
        Assert.Equal(0, i.DeltaY);
    }
}

/// <summary>Popup engine against the original GameENG.txt / fonts / graphics.</summary>
public class PopupDataTests
{
    private static (SceneStack Stack, InputState Input) NewStack() => (new SceneStack(), new InputState());

    private static void Tick(SceneStack stack, InputState input, Action<InputState>? act = null)
    {
        input.BeginTick();
        act?.Invoke(input);
        stack.Update(input);
    }

    private static void Tap(SceneStack stack, InputState input, int x, int y)
    {
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, true, PointerKind.Touch));
        Tick(stack, input, i => i.SetPointer(x, y, MouseButtons.Left, false, PointerKind.Touch));
    }

    [UiDataFact]
    public void DosPopupLayout()
    {
        var p = UiData.Dialogs.Create(new PopupRequest { Section = "DOS" })!;
        Assert.Equal(2, p.Choices.Count);
        Assert.Equal(2, p.Selected!.Index); // @DEFAULT=2
        Assert.Equal((86, 46), (p.Width, p.Height));
        Assert.Equal((160 - 43, 100 - 23), (p.X, p.Y));
    }

    [UiDataFact]
    public void KeysMoveAndActivate()
    {
        var (stack, input) = NewStack();
        PopupResult? result = null;
        UiData.Dialogs.Show(stack, "DOS", r => result = r);
        Tick(stack, input, i => i.PushKey(GameKeys.Up));
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(1, result!.Choice);
        Assert.Equal(0, stack.Count);

        UiData.Dialogs.Show(stack, "DOS", r => result = r);
        Tick(stack, input, i => i.PushKey(GameKeys.Escape));
        Assert.True(result.Cancelled);
    }

    [UiDataFact]
    public void TapSelectsAndActivatesRow()
    {
        var (stack, input) = NewStack();
        PopupResult? result = null;
        var scene = UiData.Dialogs.Show(stack, "DOS", r => result = r)!;
        var p = scene.Popup;
        Assert.Contains(stack.ContextActions, a => a.Key == GameKeys.Escape);
        // Tapping the text above the choices does nothing.
        Tap(stack, input, p.X + p.Width / 2, p.TextY + 1);
        Assert.Null(result);
        Tap(stack, input, p.ChoiceX + 10, p.ChoiceY + 2);
        Assert.Equal(1, result!.Choice);
    }

    [UiDataFact]
    public void CheckboxTogglesByTapAndKeepsMask()
    {
        const string section = "GAMEOPTIONS";
        var (stack, input) = NewStack();
        PopupResult? result = null;
        var scene = UiData.Dialogs.Checkbox(stack, section, 0b10, r => result = r)!;
        var p = scene.Popup;
        Assert.False(p.Choices[0].Checked);
        Assert.True(p.Choices[1].Checked);
        Tap(stack, input, p.ChoiceX + 10, p.ChoiceY + 2);
        Assert.True(p.Choices[0].Checked);
        Assert.Null(result);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.True(result!.IsChecked(1));
        Assert.True(result.IsChecked(2));
    }

    [UiDataFact]
    public void TextInputRequestsKeyboardAndEdits()
    {
        var (stack, input) = NewStack();
        PopupResult? result = null;
        UiData.Dialogs.TextInput(stack, "LANDHO", "Jamestown", 23, r => result = r);
        var req = stack.TextInput;
        Assert.NotNull(req);
        Assert.Equal("Jamestown", req!.Current);
        Tick(stack, input, i => i.PushText("Plymouth"));
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal("Plymouth", result!.Text);
        Assert.Null(stack.TextInput);
    }

    [UiDataFact]
    public void NumberInputParses()
    {
        var (stack, input) = NewStack();
        PopupResult? result = null;
        var section = UiData.Dialogs.Text.Names.First(n => n == "HOWMUCH1");
        UiData.Dialogs.NumberInput(stack, section, 100, r => result = r);
        Assert.True(stack.TextInput!.Numeric);
        Tick(stack, input, i => i.PushText("4x2"));
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.Equal(42, result!.Number);
    }

    [UiDataFact]
    public void PopupPublishesChoicesAndPicksExactRow()
    {
        var (stack, input) = NewStack();
        PopupResult? result = null;
        var scene = UiData.Dialogs.Show(stack, "DOS", r => result = r)!;
        var list = stack.Choices!;
        Assert.Equal(scene.Popup.Choices.Select(c => ChoiceList.Plain(c.Label)), list.Items.Select(c => c.Label));
        Assert.Equal(scene.Popup.Choices.IndexOf(scene.Popup.Selected!), list.Selected);
        Assert.NotNull(list.Title);
        Assert.DoesNotContain(list.Items, c => c.Label.IndexOfAny(['~', '{', '}', '|']) >= 0);
        // The non-default row: the popup closes with exactly that choice.
        int pick = list.Selected == 0 ? 1 : 0;
        Tick(stack, input, i => i.PushKey(GameKeys.Choice(pick)));
        Assert.Equal(scene.Popup.Choices[pick].Index, result!.Choice);
        Assert.Null(stack.Choices);
    }

    [UiDataFact]
    public void CheckboxChoiceToggles()
    {
        var (stack, input) = NewStack();
        PopupResult? result = null;
        UiData.Dialogs.Checkbox(stack, "GAMEOPTIONS", 0b10, r => result = r);
        Assert.Equal([false, true], stack.Choices!.Items.Take(2).Select(c => c.Checked));
        Tick(stack, input, i => i.PushKey(GameKeys.Choice(0)));
        Assert.Null(result);
        Assert.Equal(true, stack.Choices!.Items[0].Checked);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.True(result!.IsChecked(1));
    }

    [UiDataFact]
    public void NumberInputOffersQuickAmounts()
    {
        var (stack, input) = NewStack();
        PopupResult? result = null;
        UiData.Dialogs.NumberInput(stack, "HOWMUCH1", 100, r => result = r);
        var list = stack.Choices!;
        Assert.Equal(["100", "50", "25", "10", "1"], list.Items.Select(c => c.Label));
        Assert.NotNull(stack.TextInput);
        Tick(stack, input, i => i.PushKey(GameKeys.Choice(2)));
        Assert.Equal(25, result!.Number);
    }

    [UiDataFact]
    public void MenuBarPublishesItemsAndPicksByChoice()
    {
        var bar = MenuBar.Load(UiData.Assets, UiData.Dialogs.Theme);
        MenuItem? picked = null;
        bar.Selected += m => picked = m;
        var input = new InputState { HasKeyboard = false };
        void Key(int k)
        {
            input.BeginTick();
            input.PushKey(k);
            bar.Update(input);
        }
        Assert.Null(bar.Choices);
        Key(GameKeys.Menu);
        var list = bar.Choices!;
        Assert.Equal("GAME", list.Title);
        Assert.Equal("\u25C0 COLONIZOPEDIA", list.Less!.Label);
        Assert.Equal("VIEW \u25B6", list.More!.Label);
        Key(list.More!.Key);
        list = bar.Choices!;
        Assert.Equal("VIEW", list.Title);
        Assert.Equal(bar.Menus[1].Visible.Where(i => i.Id >= 0).Select(i => i.Label), list.Items.Select(c => c.Label));
        Key(GameKeys.Choice(0));
        Assert.Equal(bar.Menus[1].Visible[0].Id, picked!.Id);
        Assert.False(bar.IsOpen);
        Assert.Null(bar.Choices);
    }

    [Fact]
    public void ChoiceKeysRoundTrip()
    {
        Assert.Equal(5, GameKeys.ChoiceIndex(GameKeys.Choice(5)));
        Assert.Equal(-1, GameKeys.ChoiceIndex(GameKeys.Menu));
        Assert.Equal(-1, GameKeys.ChoiceIndex('5'));
        Assert.Throws<ArgumentOutOfRangeException>(() => GameKeys.Choice(GameKeys.MaxChoices));
        Assert.Equal("Sons of Liberty 50%", ChoiceList.Plain("~Sons {of} Liberty|  50%\n"));
    }

    [UiDataFact]
    public void MenuParsesStrip()
    {
        var bar = MenuBar.Load(UiData.Assets, UiData.Dialogs.Theme);
        Assert.Equal(["GAME", "VIEW", "ORDERS", "REPORTS", "TRADE", "COLONIZOPEDIA"], bar.Menus.Select(m => m.Title));
        Assert.Equal("Join Colony", bar.Find(0x311)!.Label);
        Assert.Equal("Exit to DOS", bar.Find(0x1f)!.Label);
        Assert.True(bar.Find(0x24)!.Unlinked);
        Assert.Equal("Move Pieces", bar.Menus[1].Visible[0].Label);
        Assert.Equal(8, bar.Menus[1].Visible.Count);
        MenuItem? picked = null;
        bar.Selected += m => picked = m;
        var input = new InputState { HasKeyboard = false };
        input.BeginTick();
        input.PushKey(GameKeys.Menu);
        bar.Update(input);
        Assert.True(bar.IsOpen);
        // Tap REPORTS, then its first item.
        var t = bar.TitleBounds[3];
        foreach (bool down in new[] { true, false })
        {
            input.BeginTick();
            input.SetPointer(t.X + 2, 3, MouseButtons.Left, down, PointerKind.Touch);
            bar.Update(input);
        }
        var d = bar.DropDownBounds(3);
        foreach (bool down in new[] { true, false })
        {
            input.BeginTick();
            input.SetPointer(d.X + 5, d.Y + 4, MouseButtons.Left, down, PointerKind.Touch);
            bar.Update(input);
        }
        Assert.Equal(0x40, picked!.Id);
        Assert.False(bar.IsOpen);
    }

    [UiDataFact]
    public void MenuContextHidesDisablesAndCollapsesSeparators()
    {
        var bar = MenuBar.Load(UiData.Assets, UiData.Dialogs.Theme);
        var orders = bar.Menus[2];
        // A colonist on plains next to no colony: Plow shown, Clear Forest/Join/ship items/cargo items hidden.
        MenuContexts.UnitOrders(bar, new UnitMenuFacts(Terrain: 0x02, UnitType: 0, CanBuildColony: true,
            CanImproveTerrain: true, ColonyAtTile: false, BuildColonyBlocked: false, HasCargoHold: false,
            CanLoadUnload: false, CarriesCargo: false));
        var ids = orders.Visible.Select(i => i.Id).ToList();
        Assert.Contains(MenuContexts.PlowFields, ids);
        Assert.DoesNotContain(MenuContexts.ClearForest, ids);
        Assert.DoesNotContain(MenuContexts.JoinColony, ids);
        Assert.DoesNotContain(MenuContexts.ReturnToEurope, ids);
        Assert.DoesNotContain(MenuContexts.DumpCargo, ids);
        // Go to Port/Return/Trade Route hidden: "Go to Place" stays, so no double separators anywhere.
        for (int i = 1; i < ids.Count; i++) Assert.False(ids[i] < 0 && ids[i - 1] < 0);

        // View mode: Wait disabled, so neither a tap nor its command key picks it.
        MenuContexts.ViewMode(bar);
        Assert.False(bar.Find(MenuContexts.Wait)!.Enabled);
        MenuItem? picked = null;
        bar.Selected += m => picked = m;
        Assert.False(bar.TryShortcut('w'));
        Assert.True(bar.TryShortcut('a')); // Activate unit
        Assert.Equal(MenuContexts.ActivateUnit, picked!.Id);

        bar.Detach();
        Assert.False(bar.TryShortcut('a'));
        bar.Open();
        Assert.False(bar.IsOpen);
    }

    [UiDataFact]
    public void LongMenuSplitsIntoColumnsInsideTheScreen()
    {
        var bar = MenuBar.Load(UiData.Assets, UiData.Dialogs.Theme);
        var d = bar.ComputeDropDown(2);
        Assert.Equal(bar.Menus[2].Visible.Count, d.Items.Count);
        Assert.True(d.Box.Bottom <= Surface.ScreenHeight);
        Assert.True(d.Box.Right <= Surface.ScreenWidth);
        Assert.All(d.Items, i => Assert.True(i.Bounds.Bottom <= Surface.ScreenHeight));
    }

    [UiDataFact]
    public void ContinueAndCloseGadgetsDismiss()
    {
        var (stack, input) = NewStack();
        PopupResult? result = null;
        var scene = UiData.Dialogs.Show(stack, "INDIANBRIBE", r => result = r)!;
        var p = scene.Popup;
        Assert.True(p.HasContinue);
        Assert.True(p.ContinueGadget.Y >= p.Y + p.Height);
        var g = p.ContinueGadget;
        Tap(stack, input, g.X + g.W / 2, g.Y + g.H / 2);
        Assert.Equal(0, result!.Choice);

        result = null;
        scene = UiData.Dialogs.Show(stack, "DOS", r => result = r)!;
        Assert.False(scene.Popup.HasContinue);
        var c = scene.Popup.CloseGadget;
        Tap(stack, input, c.X + 3, c.Y + 3);
        Assert.Equal(0, result!.Choice); // the @DEFAULT selection is dropped
    }

    [UiDataFact]
    public void PicturesFollowB19aLayout()
    {
        var d = UiData.Dialogs;
        var mss = d.Create(new PopupRequest { Section = "NOPORT", Picture = PopupPicture.Mss(3) })!;
        Assert.True(mss.PictureShown);
        Assert.NotNull(mss.PictureWindow);
        // Picture centred horizontally above the popup window.
        var pw = mss.PictureWindow!.Value;
        Assert.InRange(pw.X + pw.W / 2 - 160, -1, 1);
        Assert.True(pw.Y < mss.Window.Y);

        // Tribe 0 stands left of the text, tribe 1 right.
        var left = d.Create(new PopupRequest { Section = "INDIANBRIBE", Picture = PopupPicture.Indian(0, 0) })!;
        var right = d.Create(new PopupRequest { Section = "INDIANBRIBE", Picture = PopupPicture.Indian(1, 90) })!;
        Assert.True(left.PictureX < left.X);
        Assert.True(right.PictureX > right.X);
        Assert.Equal("Ind1a3", right.Picture!.SheetName);
        Assert.Null(PopupPicture.Mss(-1).SheetName);
        Assert.Null(PopupPicture.Indian(8, 0).SheetName);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(30, 0)]
    [InlineData(60, 3)]
    [InlineData(90, 3)]
    public void IndianMoodBands(int alarm, int mood) => Assert.Equal(mood, PopupPicture.IndianMood(alarm));

    [UiDataFact]
    public void ScreenshotsRender()
    {
        var assets = UiData.Assets;
        var dialogs = UiData.Dialogs;
        var bg = assets.Picture("Colony").Image;
        var palette = assets.Palettes.Viceroy;
        string dir = UiData.ScreenshotDir();

        void Shot(string name, Action<Surface> draw)
        {
            var s = new Surface();
            s.Blit(bg, 0, 0);
            draw(s);
            PngWriter.WriteIndexed(Path.Combine(dir, name + ".png"), s.Image, palette.Colors);
        }

        dialogs.Variables.SetString(0, "Jamestown").SetString(1, "English").SetNumber(0, 1000);
        foreach (var section in new[] { "DOS", "GAMEOPTIONS", "NOPORT", "FULL" })
        {
            var p = dialogs.Create(new PopupRequest { Section = section });
            if (p == null) continue;
            Shot("popup-" + section, s => dialogs.Renderer.Draw(s, p));
        }
        foreach (var (name, req) in new (string, PopupRequest)[]
        {
            ("popup-INDIANBRIBE-tribe0", new PopupRequest { Section = "INDIANBRIBE", Picture = PopupPicture.Indian(0, 0) }),
            ("popup-INDIANBRIBE-tribe1-angry", new PopupRequest { Section = "INDIANBRIBE", Picture = PopupPicture.Indian(1, 80) }),
            ("popup-NOPORT-MSS3", new PopupRequest { Section = "NOPORT", Picture = PopupPicture.Mss(3) }),
            ("popup-TRADENOCARGO-MYR0", new PopupRequest { Section = "TRADENOCARGO", Picture = PopupPicture.Myr(0) }),
        })
        {
            var p = dialogs.Create(req);
            Assert.NotNull(p);
            Shot(name, s => dialogs.Renderer.Draw(s, p!));
        }
        var land = dialogs.Create(new PopupRequest { Section = "LANDHO", TextInput = true, DefaultText = "Jamestown", MaxLength = 23 });
        Assert.NotNull(land);
        Shot("popup-LANDHO", s => dialogs.Renderer.Draw(s, land!));

        var bar = MenuBar.Load(assets, dialogs.Theme);
        bar.Open();
        var input = new InputState();
        input.PushKey(GameKeys.Right);
        input.PushKey(GameKeys.Right);
        input.PushKey(GameKeys.Down);
        input.PushKey(GameKeys.Down);
        bar.Update(input);
        Shot("menu-ORDERS", bar.Render);
        MenuContexts.UnitOrders(bar, new UnitMenuFacts(0x02, 0, true, true, false, false, false, false, false));
        bar.Close();
        bar.Open();
        input = new InputState();
        input.PushKey(GameKeys.Right);
        input.PushKey(GameKeys.Right);
        bar.Update(input);
        Shot("menu-ORDERS-colonist", bar.Render);

        var pad = new ToolPad(dialogs.Theme.PadIcons, 260, 140);
        var list = new ScrollList(dialogs.Renderer, new Rect(20, 20, 120, 80),
            Enumerable.Range(1, 20).Select(i => $"Item {i} {{x}}").ToList());
        list.Selected = 2;
        var spin = new NumberSpinner(dialogs.Renderer, 160, 30, 0, 100, 42);
        var field = new TextField(dialogs.Renderer, 160, 60, 12, "Plymouth") { Focused = true };
        Shot("widgets", s =>
        {
            pad.Render(s);
            list.Render(s);
            spin.Render(s);
            field.Render(s);
        });
        Assert.True(File.Exists(Path.Combine(dir, "popup-DOS.png")));
    }
}
