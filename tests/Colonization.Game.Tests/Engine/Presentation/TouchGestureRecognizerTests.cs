using Colonization.Game.Engine;
using Colonization.Game.Engine.Presentation;

namespace Colonization.Game.Tests.Engine.Presentation;

public class TouchGestureRecognizerTests
{
    private readonly TouchGestureRecognizer _r = new();
    private readonly List<GestureEvent> _events = [];

    private void Feed(double t, params TouchPoint[] touches) => _r.Update(t, touches, _events);

    [Fact]
    public void TapIsLeftClickAtStartPoint()
    {
        Feed(0, new TouchPoint(1, 10, 20));
        Feed(0.1, new TouchPoint(1, 12, 21));
        Feed(0.2);
        Assert.Equal(
        [
            new GesturePointerMove(10, 20),
            new GestureButton(MouseButtons.Left, true, 10, 20),
            new GestureButton(MouseButtons.Left, false, 10, 20),
        ], _events);
        Assert.False(_r.IsActive);
    }

    [Fact]
    public void JitterWithinScaledSlopStaysATap()
    {
        // Phone portrait: 320 game px over 390 CSS px, so 10 CSS px of finger jitter is ~8 game px.
        _r.Slop = TouchGestureRecognizer.SlopFor(320 / 390.0);
        Feed(0, new TouchPoint(1, 100, 100));
        Feed(0.05, new TouchPoint(1, 106, 104));
        Feed(0.1);
        Assert.Equal(new GestureButton(MouseButtons.Left, false, 100, 100), _events[^1]);
        Assert.Equal(3, _events.Count);
    }

    [Fact]
    public void LongPressIsRightClickOnce()
    {
        Feed(0, new TouchPoint(1, 50, 60));
        Feed(0.3, new TouchPoint(1, 50, 60));
        Assert.Empty(_events);
        Feed(0.6, new TouchPoint(1, 51, 60));
        Feed(0.9, new TouchPoint(1, 51, 60));
        Feed(1.0);
        Assert.Equal(
        [
            new GesturePointerMove(50, 60),
            new GestureButton(MouseButtons.Right, true, 50, 60),
            new GestureButton(MouseButtons.Right, false, 50, 60),
        ], _events);
    }

    [Fact]
    public void DragHoldsLeftButtonWhileMoving()
    {
        Feed(0, new TouchPoint(1, 10, 10));
        Feed(0.1, new TouchPoint(1, 30, 10));
        Feed(0.2, new TouchPoint(1, 40, 15));
        Feed(0.9, new TouchPoint(1, 40, 15));
        Feed(1.0);
        Assert.Equal(
        [
            new GesturePointerMove(10, 10),
            new GestureButton(MouseButtons.Left, true, 10, 10),
            new GesturePointerMove(30, 10),
            new GesturePointerMove(40, 15),
            new GestureButton(MouseButtons.Left, false, 40, 15),
        ], _events);
    }

    [Fact]
    public void PinchReportsZoomAroundMidpoint()
    {
        Feed(0, new TouchPoint(1, 100, 100), new TouchPoint(2, 140, 100));
        Feed(0.1, new TouchPoint(1, 80, 100), new TouchPoint(2, 160, 100));
        Feed(0.2, new TouchPoint(1, 80, 100), new TouchPoint(2, 160.5, 100));
        Feed(0.3, new TouchPoint(1, 100, 100), new TouchPoint(2, 140, 100));
        Feed(0.4);
        Assert.Equal([new GestureZoom(2, 120, 100), new GestureZoom(0.5, 120, 100)], _events);
    }

    [Fact]
    public void SecondFingerDuringDragReleasesButtonAndPinches()
    {
        Feed(0, new TouchPoint(1, 10, 10));
        Feed(0.1, new TouchPoint(1, 30, 10));
        Feed(0.2, new TouchPoint(1, 30, 10), new TouchPoint(2, 70, 10));
        Feed(0.3, new TouchPoint(1, 30, 10), new TouchPoint(2, 110, 10));
        Feed(0.4, new TouchPoint(2, 110, 10));
        Feed(0.5, new TouchPoint(2, 120, 10));
        Feed(0.6);
        Assert.Equal(new GestureButton(MouseButtons.Left, false, 30, 10), _events[3]);
        Assert.Equal(new GestureZoom(2, 70, 10), _events[4]);
        Assert.Equal(5, _events.Count);
    }
}
