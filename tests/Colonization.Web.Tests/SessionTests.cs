using Colonization.Game.Engine;
using Colonization.Web.Protocol;
using Colonization.Web.Sessions;
using Microsoft.Extensions.Logging.Abstractions;

namespace Colonization.Web.Tests;

public class SessionTests
{
    private static readonly WebHostSettings Settings = new() { MaxSessions = 2, IdleTimeout = TimeSpan.FromMinutes(1), InactivityTimeout = TimeSpan.FromMinutes(5) };

    private static (GameSession, FakeGame) NewSession(bool touch = false)
    {
        var game = new FakeGame();
        return (new GameSession(game, Settings, NullLogger.Instance, TimeProvider.System, touch), game);
    }

    [Fact]
    public void TapWithinOneMessageBatchStillShowsAPressAndARelease()
    {
        var (s, game) = NewSession(touch: true);
        s.Enqueue(new PointerInput(PointerAction.Move, PointerKind.Touch, MouseButtons.Left, 10, 20));
        s.Enqueue(new PointerInput(PointerAction.Down, PointerKind.Touch, MouseButtons.Left, 10, 20));
        s.Enqueue(new PointerInput(PointerAction.Up, PointerKind.Touch, MouseButtons.Left, 10, 20));
        s.StepForTest(2);
        Assert.Equal("press Left Touch 10,20", game.Ticks[0]);
        Assert.Equal("release Left", game.Ticks[1]);
        Assert.False(s.HasKeyboard);
    }

    [Fact]
    public void KeysTextActionsAndZoomReachTheGame()
    {
        var (s, game) = NewSession(touch: true);
        s.Enqueue(new ActionInput('8'));
        s.Enqueue(new ZoomInput(2));
        s.StepForTest();
        Assert.Equal("key 38; zoom 2", game.Ticks[0]);
        Assert.False(s.HasKeyboard);

        s.Enqueue(new KeyInput(true, false, InputModifiers.None, "KeyB", "b"));
        s.Enqueue(new KeyInput(false, false, InputModifiers.None, "KeyB", "b"));
        s.Enqueue(new TextInput("hi"));
        s.StepForTest(2);
        Assert.Equal("key 62", game.Ticks[1]);
        Assert.Equal("key 68; key 69", game.Ticks[2]);
        Assert.True(s.HasKeyboard);
    }

    [Fact]
    public void ChoicePicksReachTheGameOnlyForTheCurrentList()
    {
        var (s, game) = NewSession(touch: true);
        game.Choices = new ChoiceList("Pick", [new Choice("A"), new Choice("B", Enabled: false), new Choice("C")]);
        s.StepForTest();
        uint id = s.ChoicesId;
        Assert.NotEqual(0u, id);
        s.Enqueue(new ChoiceInput(2, id));
        s.StepForTest();
        Assert.Equal($"key {GameKeys.Choice(2):x}", game.Ticks[^1]);
        s.Enqueue(new ChoiceInput(1, id)); // disabled
        s.Enqueue(new ChoiceInput(3, id)); // out of range
        s.Enqueue(new ChoiceInput(0, id + 1)); // another list
        s.StepForTest(3);
        Assert.All(game.Ticks[^3..], t => Assert.Equal("", t));

        // Only the highlight moved: same id; new items: new id, and the old id is stale.
        game.Choices = game.Choices with { Selected = 1 };
        s.StepForTest();
        Assert.Equal(id, s.ChoicesId);
        game.Choices = new ChoiceList("Pick", [new Choice("D")]);
        s.StepForTest();
        Assert.NotEqual(id, s.ChoicesId);
        s.Enqueue(new ChoiceInput(0, id));
        s.StepForTest();
        Assert.Equal("", game.Ticks[^1]);
    }

    [Fact]
    public void KeyBurstsAreSpreadOverTicks()
    {
        var (s, game) = NewSession();
        foreach (char c in "abcdefg") s.Enqueue(new KeyInput(true, false, InputModifiers.None, "", c.ToString()));
        s.StepForTest(2);
        Assert.Equal("key 61; key 62; key 63; key 64", game.Ticks[0]);
        Assert.Equal("key 65; key 66; key 67", game.Ticks[1]);
    }

    [Fact]
    public void PublishesFramesOnlyWhenTheScreenChanges()
    {
        var (s, game) = NewSession();
        s.StepForTest();
        long v = s.FrameVersion;
        game.Animate = false;
        s.StepForTest(3);
        Assert.Equal(v, s.FrameVersion);
        game.Animate = true;
        s.StepForTest();
        Assert.Equal(v + 1, s.FrameVersion);
    }

    [Fact]
    public async Task ManagerResumesEvictsAndSweeps()
    {
        var time = new ManualTime();
        var factory = new FakeGameFactory();
        await using var m = new SessionManager(factory, Settings, NullLoggerFactory.Instance, time);

        var a = m.Acquire(null, start: false);
        Assert.False(a.Resumed);
        var again = m.Acquire(a.Session!.Token, start: false);
        Assert.True(again.Resumed);
        Assert.Same(a.Session, again.Session);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.False(m.Acquire("bogus-token", start: false).Resumed);
        Assert.Equal(2, m.Sessions.Count);

        // Full: the longest-disconnected session is evicted for a newcomer.
        time.Advance(TimeSpan.FromSeconds(1));
        var c = m.Acquire(null, start: false);
        Assert.NotNull(c.Session);
        Assert.Equal(2, m.Sessions.Count);
        Assert.Null(m.Find(a.Session.Token));

        // Idle sessions are swept after the timeout.
        time.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(2, m.Sweep());
        Assert.Empty(m.Sessions);

        factory.Fail = true;
        Assert.Equal("unavailable", m.Acquire(null, start: false).Error);
    }

    [Fact]
    public async Task QuittingEndsTheSession()
    {
        var factory = new FakeGameFactory();
        await using var m = new SessionManager(factory, Settings, NullLoggerFactory.Instance, TimeProvider.System);
        var s = m.Acquire(null, start: false).Session!;
        factory.Created[0].QuitRequested = true;
        s.StepForTest();
        Assert.True(s.IsEnded);
        m.Sweep();
        Assert.Empty(m.Sessions);
    }
}

internal sealed class ManualTime : TimeProvider
{
    private DateTimeOffset _now = DateTimeOffset.UnixEpoch;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}
