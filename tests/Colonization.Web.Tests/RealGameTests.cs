using Colonization.Game.Engine;
using Colonization.Game.Engine.Hosting;
using Colonization.Web.Protocol;
using Colonization.Web.Sessions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colonization.Web.Tests;

public sealed class RealGameFactAttribute : FactAttribute
{
    public RealGameFactAttribute()
    {
        if (GameDataLocator.Locate(null) == null) Skip = "Original data not found (set COLONIZATION_DATA).";
    }
}

/// <summary>The web session on the real <see cref="SceneHost"/> + <see cref="BootTitleScene"/>.</summary>
public class RealGameTests
{
    [RealGameFact]
    public async Task MainMenuRunsInASessionWithSoundAndTextInput()
    {
        var factory = new OriginalDataGameFactory(new WebHostSettings(), NullLogger<OriginalDataGameFactory>.Instance);
        var game = factory.Create(22050);
        await using var s = new GameSession(game, new WebHostSettings(), NullLogger.Instance, TimeProvider.System, touchClient: true);
        s.StepForTest(5);
        // PICKLANGUAGE over the blank menu screen, with the startup music.
        Assert.Contains(game.Screen.Image.Pixels, p => p != 0);
        Assert.Contains(game.ContextActions, a => a.Key == GameKeys.Enter);
        // The language popup's rows are published as choices.
        Assert.True(s.Choices!.Items.Count >= 2);

        var audio = new short[882 * 2];
        bool sound = false;
        for (int i = 0; i < 50 && !sound; i++)
        {
            game.RenderAudio(audio);
            sound = audio.Any(v => v != 0);
        }
        Assert.True(sound, "menu music should be audible");

        // English → "Start a game in America" → difficulty → nation → LEADERNAME asks for text.
        foreach (int key in (int[])[GameKeys.Enter, '2', GameKeys.Enter, GameKeys.Enter])
        {
            s.Enqueue(new ActionInput(key));
            s.StepForTest(2);
        }
        // The nation by its choice button (the popup's rows are listed without the markup).
        var nations = s.Choices!;
        Assert.Equal(["England", "France", "Spain", "Netherlands"], nations.Items.Select(c => c.Label));
        Assert.Equal("Select a European Power", nations.Title);
        s.Enqueue(new ChoiceInput(nations.Items.ToList().FindIndex(c => c.Label == "Netherlands"), s.ChoicesId));
        s.StepForTest(2);
        Assert.NotNull(s.TextInput);
        s.Enqueue(new TextInput("Hi"));
        s.StepForTest();
        Assert.Equal("Hi", s.TextInput!.Current);
        s.Enqueue(new ActionInput(GameKeys.Enter));
        s.StepForTest();
        Assert.Null(s.TextInput);
    }
}
