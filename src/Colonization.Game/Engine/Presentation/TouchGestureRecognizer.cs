namespace Colonization.Game.Engine.Presentation;

/// <summary>One active touch contact (coordinates in any consistent unit, normally game pixels).</summary>
public readonly record struct TouchPoint(int Id, double X, double Y);

public abstract record GestureEvent;
/// <summary>Pointer moves to (X,Y).</summary>
public sealed record GesturePointerMove(double X, double Y) : GestureEvent;
/// <summary>Mouse button press/release synthesised from a touch gesture.</summary>
public sealed record GestureButton(MouseButtons Button, bool Pressed, double X, double Y) : GestureEvent;
/// <summary>Pinch: zoom by <paramref name="Factor"/> (&gt;1 = spread/zoom in) around (X,Y).</summary>
public sealed record GestureZoom(double Factor, double X, double Y) : GestureEvent;

/// <summary>
/// Turns raw touch contacts into the game's pointer input so everything is playable by touch:
/// tap → left click, long-press → right click (secondary action), drag → left button held while the
/// pointer moves, two-finger pinch → zoom. Host-agnostic and deterministic (time is supplied by the
/// host), so desktop and web hosts behave the same and it can be unit-tested.
/// </summary>
public sealed class TouchGestureRecognizer
{
    private enum Phase { Idle, Pending, Dragging, LongPressed, Pinching, Ignoring }

    private Phase _phase = Phase.Idle;
    private int _id;
    private double _startX, _startY, _startTime, _lastX, _lastY, _pinchDistance;

    /// <summary>Hold time without moving that counts as a long-press.</summary>
    public double LongPressSeconds { get; init; } = 0.5;
    /// <summary>Movement (in touch coordinate units) before a touch becomes a drag.</summary>
    public double Slop { get; set; } = 4;

    /// <summary>
    /// Finger jitter tolerated by a tap or long-press, in logical (CSS) pixels. Hosts convert it to game pixels with
    /// <see cref="SlopFor"/> so a 320×200 frame shown small (phone portrait) or large (tablet) is equally forgiving.
    /// </summary>
    public const double SlopPoints = 10;

    /// <summary><see cref="SlopPoints"/> in touch units for a display showing <paramref name="unitsPerPoint"/> game px per logical px (never below 2).</summary>
    public static double SlopFor(double unitsPerPoint) => Math.Max(2, SlopPoints * unitsPerPoint);
    /// <summary>Smallest relative distance change reported as a zoom step.</summary>
    public double MinZoomStep { get; init; } = 0.02;

    public bool IsActive => _phase != Phase.Idle;

    /// <summary>Feeds the contacts present at <paramref name="time"/> (seconds) and appends resulting events.</summary>
    public void Update(double time, ReadOnlySpan<TouchPoint> touches, List<GestureEvent> output)
    {
        int count = touches.Length;
        switch (_phase)
        {
            case Phase.Idle:
                if (count == 1) BeginPending(time, touches[0]);
                else if (count >= 2) BeginPinch(touches);
                break;

            case Phase.Pending:
                if (count == 0)
                {
                    output.Add(new GesturePointerMove(_startX, _startY));
                    output.Add(new GestureButton(MouseButtons.Left, true, _startX, _startY));
                    output.Add(new GestureButton(MouseButtons.Left, false, _startX, _startY));
                    _phase = Phase.Idle;
                }
                else if (count >= 2) BeginPinch(touches);
                else if (touches[0].Id != _id) BeginPending(time, touches[0]);
                else if (Distance(touches[0].X - _startX, touches[0].Y - _startY) > Slop)
                {
                    output.Add(new GesturePointerMove(_startX, _startY));
                    output.Add(new GestureButton(MouseButtons.Left, true, _startX, _startY));
                    Move(touches[0], output);
                    _phase = Phase.Dragging;
                }
                else if (time - _startTime >= LongPressSeconds)
                {
                    output.Add(new GesturePointerMove(_startX, _startY));
                    output.Add(new GestureButton(MouseButtons.Right, true, _startX, _startY));
                    output.Add(new GestureButton(MouseButtons.Right, false, _startX, _startY));
                    _phase = Phase.LongPressed;
                }
                break;

            case Phase.Dragging:
                if (count == 1 && touches[0].Id == _id)
                {
                    if (touches[0].X != _lastX || touches[0].Y != _lastY) Move(touches[0], output);
                    break;
                }
                output.Add(new GestureButton(MouseButtons.Left, false, _lastX, _lastY));
                if (count >= 2) BeginPinch(touches);
                else _phase = count == 0 ? Phase.Idle : Phase.Ignoring;
                break;

            case Phase.LongPressed:
                if (count == 0) _phase = Phase.Idle;
                else if (count >= 2) BeginPinch(touches);
                break;

            case Phase.Pinching:
                if (count < 2)
                {
                    _phase = count == 0 ? Phase.Idle : Phase.Ignoring;
                    break;
                }
                double d = Distance(touches[1].X - touches[0].X, touches[1].Y - touches[0].Y);
                if (_pinchDistance > 0 && d > 0 && Math.Abs(d / _pinchDistance - 1) >= MinZoomStep)
                {
                    output.Add(new GestureZoom(d / _pinchDistance, (touches[0].X + touches[1].X) / 2, (touches[0].Y + touches[1].Y) / 2));
                    _pinchDistance = d;
                }
                else if (_pinchDistance <= 0) _pinchDistance = d;
                break;

            case Phase.Ignoring:
                if (count == 0) _phase = Phase.Idle;
                else if (count >= 2) BeginPinch(touches);
                break;
        }
    }

    /// <summary>Drops any gesture in progress without emitting events.</summary>
    public void Reset() => _phase = Phase.Idle;

    private void BeginPending(double time, TouchPoint t)
    {
        _phase = Phase.Pending;
        _id = t.Id;
        _startX = _lastX = t.X;
        _startY = _lastY = t.Y;
        _startTime = time;
    }

    private void BeginPinch(ReadOnlySpan<TouchPoint> t)
    {
        _phase = Phase.Pinching;
        _pinchDistance = Distance(t[1].X - t[0].X, t[1].Y - t[0].Y);
    }

    private void Move(TouchPoint t, List<GestureEvent> output)
    {
        _lastX = t.X;
        _lastY = t.Y;
        output.Add(new GesturePointerMove(t.X, t.Y));
    }

    private static double Distance(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);
}
