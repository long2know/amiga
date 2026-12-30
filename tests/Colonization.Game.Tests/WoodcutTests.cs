using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Logic;
using Colonization.Game.State;
using Colonization.Game.Tests.Ui;
using Colonization.Game.Ui.Framework;
using Colonization.Game.Ui.Screens.Woodcuts;

namespace Colonization.Game.Tests;

public class WoodcutTests
{
    private sealed class RecordingAudio : IAudio
    {
        public readonly List<int> Music = [];
        public int Stops;
        public void PlayMusic(int eventCode) => Music.Add(eventCode);
        public void PlaySfx(int eventCode) { }
        public void StopMusic() => Stops++;
    }

    private static void Tick(SceneStack stack, InputState input, Action<InputState>? act = null)
    {
        input.BeginTick();
        act?.Invoke(input);
        stack.Update(input);
    }

    [UiDataFact]
    public void CaptionsAndSheetsFollowTheWoodcutNumbers()
    {
        var a = UiData.Assets;
        Assert.Equal("DISCOVERY OF THE NEW WORLD", WoodcutScene.Caption(a, WoodcutKind.DiscoveryOfTheNewWorld));
        Assert.Equal("THE INCA NATION", WoodcutScene.Caption(a, WoodcutKind.TheIncaNation));
        Assert.Equal("DECLARE INDEPENDENCE", WoodcutScene.Caption(a, WoodcutKind.DeclareIndependence));
        Assert.False(WoodcutScene.HasPicture(a, WoodcutKind.NewWorld));
        Assert.False(WoodcutScene.HasPicture(a, (WoodcutKind)15));
        for (int n = 1; n <= 14; n++)
        {
            Assert.True(WoodcutScene.HasPicture(a, (WoodcutKind)n));
            var f = a.Sheet(WoodcutScene.SheetName((WoodcutKind)n)).Frames[0];
            Assert.Equal((63, 40, 192, 113), (f.X, f.Y, f.Image.Width, f.Image.Height));
        }
    }

    [UiDataFact]
    public void TriggerShowsEachWoodcutOnceAndClosesOnKey()
    {
        var header = new GameHeader();
        var stack = new SceneStack();
        int closed = 0;
        var scene = WoodcutEvents.Trigger(stack, UiData.Assets, UiData.Dialogs.Theme, header,
            WoodcutKind.CargoFromTheNewWorld, closed: () => closed++);
        Assert.NotNull(scene);
        Assert.True(header.GetEventFlag(9));
        var input = new InputState();
        Tick(stack, input);
        Assert.False(scene.IsFinished);
        Tick(stack, input, i => i.PushKey(GameKeys.Enter));
        Assert.True(scene.IsFinished);
        Assert.Equal(1, closed);

        Assert.Null(WoodcutEvents.Trigger(stack, UiData.Assets, UiData.Dialogs.Theme, header,
            WoodcutKind.CargoFromTheNewWorld, closed: () => closed++));
        Assert.Equal(2, closed);
        // Declaring independence has no once-guard.
        Assert.NotNull(WoodcutEvents.DeclareIndependence(stack, UiData.Assets, UiData.Dialogs.Theme));
        Assert.NotNull(WoodcutEvents.DeclareIndependence(stack, UiData.Assets, UiData.Dialogs.Theme));
    }

    [Fact]
    public void MusicCuesFollowTheJumpTable()
    {
        Assert.Equal(new WoodcutMusic(WoodcutMusicKind.Track, 0x35), WoodcutEvents.Music(WoodcutKind.TheAztecEmpire));
        Assert.Equal(new WoodcutMusic(WoodcutMusicKind.Mood, 2), WoodcutEvents.Music(WoodcutKind.CargoFromTheNewWorld));
        Assert.Equal(WoodcutMusicKind.None, WoodcutEvents.Music(WoodcutKind.IndianRaid).Kind);
        Assert.Equal(WoodcutKind.TheIncaNation, WoodcutEvents.ForNativeContact(0));
        Assert.Equal(WoodcutKind.TheAztecEmpire, WoodcutEvents.ForNativeContact(1));
        Assert.Equal(WoodcutKind.MeetingTheNatives, WoodcutEvents.ForNativeContact(5));
    }

    [Fact]
    public void MusicDirectorPlaysTracksAndMoods()
    {
        var audio = new RecordingAudio();
        // Option bit 4 only: event music (the ticker runs only after a request).
        var m = new MusicDirector(audio, new GameRandom(1234)) { Header = new GameHeader { OptionFlags = 4 } };
        m.Tick(false, 0);
        Assert.Empty(audio.Music);

        m.PlayTrack(0x36);
        Assert.Equal(1, audio.Stops);
        m.Tick(true, 1);
        Assert.Empty(audio.Music);
        m.Tick(false, 2);
        Assert.Equal([0x36], audio.Music);

        m.SetMood(2);
        m.Tick(false, 3);
        Assert.Contains(audio.Music[^1], new[] { 0x24, 0x25, 0x26, 0x27, 0x39 });
        Assert.Equal(2, m.LastMood);
        Assert.Equal(0, m.Mood);

        Assert.Equal(0x38, MusicDirector.SongCode(7));
        Assert.Equal(0x31, MusicDirector.SongCode(22));
    }

    [UiDataFact]
    public void RendersTheWoodcutWindow()
    {
        var a = UiData.Assets;
        var theme = UiData.Dialogs.Theme;
        var renderer = new PopupRenderer(theme);
        foreach (var kind in new[] { WoodcutKind.DiscoveryOfTheNewWorld, WoodcutKind.DeclareIndependence })
        {
            var scene = new WoodcutScene(a, theme, kind);
            var s = new Surface();
            renderer.FillBackground(s, 0, 0, Surface.ScreenWidth, Surface.ScreenHeight, UiPens.WoodBackground);
            scene.Render(s);
            var f = a.Sheet(WoodcutScene.SheetName(kind)).Frames[0];
            Assert.Equal(f.Image.Pixels[f.Image.Width * 50 + 90], s.Image[63 + 90, 40 + 50]);
            PngWriter.WriteIndexed(Path.Combine(UiData.ScreenshotDir(), $"woodcut-{(int)kind:00}.png"), s.Image,
                a.Palettes.Viceroy.Colors);
        }
    }
}
