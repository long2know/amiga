using Colonization.Game.Engine;
using Colonization.Game.Engine.Presentation;

namespace Colonization.App.Input;

/// <summary>Feeds touch contacts (game coordinates) through the gesture recognizer into an input frame.</summary>
public sealed class TouchInput
{
    private readonly TouchGestureRecognizer _recognizer = new();
    private readonly List<GestureEvent> _events = [];

    public bool IsActive => _recognizer.IsActive;

    /// <summary>Logical screen width the contacts are clamped to (wider than 320 in the widescreen layout).</summary>
    public int ScreenWidth { get; set; } = Surface.ScreenWidth;

    /// <param name="gamePerPoint">Game pixels per logical screen pixel (scales the drag slop); 0 keeps the current slop.</param>
    public void Update(double time, ReadOnlySpan<TouchPoint> touches, InputFrame frame, double gamePerPoint = 0)
    {
        if (gamePerPoint > 0 && !_recognizer.IsActive) _recognizer.Slop = TouchGestureRecognizer.SlopFor(gamePerPoint);
        _events.Clear();
        _recognizer.Update(time, touches, _events);
        foreach (var e in _events)
            switch (e)
            {
                case GesturePointerMove m:
                    var (mx, my) = Clamp(m.X, m.Y);
                    frame.Add(new MouseMoveEvent(mx, my, PointerKind.Touch));
                    break;
                case GestureButton b:
                    var (bx, by) = Clamp(b.X, b.Y);
                    var button = b.Button switch
                    {
                        MouseButtons.Right => MouseButton.Right,
                        MouseButtons.Middle => MouseButton.Middle,
                        _ => MouseButton.Left,
                    };
                    frame.Add(new MouseButtonEvent(button, b.Pressed, bx, by, PointerKind.Touch));
                    break;
                case GestureZoom z:
                    var (zx, zy) = Clamp(z.X, z.Y);
                    frame.Add(new ZoomEvent(z.Factor, zx, zy, PointerKind.Touch));
                    break;
            }
    }

    private (int, int) Clamp(double x, double y) =>
        (Math.Clamp((int)Math.Floor(x), 0, ScreenWidth - 1), Math.Clamp((int)Math.Floor(y), 0, Surface.ScreenHeight - 1));
}
