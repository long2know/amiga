using Colonization.Game.Engine.Rendering;
using Colonization.App.Hosting;
using Colonization.App.Input;
using Colonization.Formats.Audio;
using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Presentation;
using Colonization.Game.Engine.Audio;

namespace Colonization.App.Headless;

/// <summary>
/// Runs the game loop without a window: deterministic 50 Hz ticks, scripted input, PNG screenshots
/// of the 320×200 (or widescreen W×200) screen, and audio mixed at the real rate (optionally saved as WAV).
/// </summary>
public sealed class HeadlessRunner
{
    private readonly GameSession _game;
    private readonly Mixer _mixer;
    private readonly string _shotDir;
    private readonly InputFrame _input = new();
    private readonly short[] _audioTick;
    private readonly List<short>? _audio;
    private readonly TouchInput _touch = new();
    private readonly List<TouchPoint> _contacts = [];
    private int _shotCounter;

    public int TickCount { get; private set; }
    /// <summary>Enhanced mode: every screenshot also gets an HD twin (<c>name-hd.png</c>).</summary>
    public Rendering.EnhancedFrameRenderer? Enhanced { get; init; }
    public List<string> Screenshots { get; } = [];

    public HeadlessRunner(GameSession game, Mixer mixer, string? screenshotDir, bool captureAudio)
    {
        _game = game;
        _mixer = mixer;
        _shotDir = screenshotDir ?? Directory.GetCurrentDirectory();
        Directory.CreateDirectory(_shotDir);
        _audioTick = new short[mixer.SampleRate / Clock.TicksPerSecond * 2];
        if (captureAudio) _audio = [];
    }

    public short[] CapturedAudio => _audio?.ToArray() ?? [];

    public void Step()
    {
        if (_game.QuitRequested) return;
        if (_contacts.Count > 0 || _touch.IsActive)
            _touch.Update(TickCount / (double)Clock.TicksPerSecond, _contacts.ToArray(), _input);
        _game.Tick(_input);
        _mixer.Render(_audioTick);
        _audio?.AddRange(_audioTick);
        TickCount++;
    }

    public void Run(int ticks)
    {
        for (int i = 0; i < ticks && !_game.QuitRequested; i++) Step();
    }

    public string Screenshot(string? name = null)
    {
        name ??= $"shot-{++_shotCounter:D4}";
        if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) name += ".png";
        string path = Path.Combine(_shotDir, name);
        PngWriter.WriteRgba(path, _game.Screen.Width, _game.Screen.Height, FrameConverter.ToRgba(_game.Screen, _game.Palette));
        Screenshots.Add(path);
        if (Enhanced is { } hd)
        {
            hd.Update();
            string hdPath = Path.ChangeExtension(path, null) + "-hd.png";
            PngWriter.WriteRgba(hdPath, hd.Width, hd.Height, System.Runtime.InteropServices.MemoryMarshal.AsBytes(hd.Pixels.AsSpan()).ToArray());
            Screenshots.Add(hdPath);
            if (hd.LastList is { } list)
                File.WriteAllText(Path.ChangeExtension(path, null) + "-hd.txt",
                    hd.LastCoverage!.Describe(50) + "\n\n" + PackCoverage.Dump(list, hd.Pack));
        }
        return path;
    }

    public void Execute(InputScript script)
    {
        foreach (var cmd in script.Commands)
        {
            if (_game.QuitRequested) break;
            switch (cmd)
            {
                case InputScript.Wait w: Run(w.Ticks); break;
                case InputScript.Move m: _input.Add(new MouseMoveEvent(m.X, m.Y)); break;
                case InputScript.Button b:
                    _input.Add(new MouseMoveEvent(b.X, b.Y));
                    if (b.Pressed != false) _input.Add(new MouseButtonEvent(b.Which, true, b.X, b.Y));
                    if (b.Pressed == null) Step();
                    if (b.Pressed != true) _input.Add(new MouseButtonEvent(b.Which, false, b.X, b.Y));
                    break;
                case InputScript.Keys k:
                    if (k.Pressed != false) PressChord(k.Chord, true);
                    if (k.Pressed == null) Step();
                    if (k.Pressed != true) PressChord(k.Chord, false);
                    break;
                case InputScript.Text t:
                    foreach (char c in t.Value) _input.Add(new TextEvent(c));
                    Step();
                    break;
                case InputScript.Touch t: ApplyTouch(t.Action, t.Id, t.X, t.Y); break;
                case InputScript.Tap t:
                    ApplyTouch(InputScript.TouchAction.Down, 0, t.X, t.Y);
                    // A long-press must outlast TouchGestureRecognizer.LongPressSeconds (0.5 s).
                    Run(t.Long ? Clock.TicksPerSecond * 6 / 10 : 1);
                    ApplyTouch(InputScript.TouchAction.Up, 0, 0, 0);
                    Step();
                    break;
                case InputScript.Drag d:
                    ApplyTouch(InputScript.TouchAction.Down, 0, d.X1, d.Y1);
                    Step();
                    for (int i = 1; i <= d.Ticks; i++)
                    {
                        ApplyTouch(InputScript.TouchAction.Move, 0, d.X1 + (d.X2 - d.X1) * i / d.Ticks, d.Y1 + (d.Y2 - d.Y1) * i / d.Ticks);
                        Step();
                    }
                    ApplyTouch(InputScript.TouchAction.Up, 0, 0, 0);
                    Step();
                    break;
                case InputScript.Pinch p:
                    for (int i = 0; i <= p.Ticks; i++)
                    {
                        int half = (p.From + (p.To - p.From) * i / Math.Max(1, p.Ticks)) / 2;
                        var action = i == 0 ? InputScript.TouchAction.Down : InputScript.TouchAction.Move;
                        ApplyTouch(action, 0, p.X - half, p.Y);
                        ApplyTouch(action, 1, p.X + half, p.Y);
                        Step();
                    }
                    ApplyTouch(InputScript.TouchAction.Up, 0, 0, 0);
                    ApplyTouch(InputScript.TouchAction.Up, 1, 0, 0);
                    Step();
                    break;
                case InputScript.Action a:
                    if (!_game.Activate(a.Label))
                        throw new InvalidOperationException(
                            $"line {a.Line}: no action '{a.Label}' (available: {string.Join(", ", _game.Actions.Select(x => x.Label))})");
                    Step();
                    break;
                case InputScript.ChoiceCommand c:
                    bool picked = c.Label.StartsWith('#') && int.TryParse(c.Label[1..], out int n) ? _game.ActivateChoice(n) : _game.ActivateChoice(c.Label);
                    if (!picked)
                        throw new InvalidOperationException(
                            $"line {c.Line}: no choice '{c.Label}' (available: {string.Join(", ", _game.Choices?.Items.Select(x => x.Label) ?? [])})");
                    Step();
                    break;
                case InputScript.Screenshot s: Screenshot(s.Name); break;
                case InputScript.Quit: return;
            }
        }
    }

    private void ApplyTouch(InputScript.TouchAction action, int id, int x, int y)
    {
        int i = _contacts.FindIndex(c => c.Id == id);
        if (action == InputScript.TouchAction.Up)
        {
            if (i >= 0) _contacts.RemoveAt(i);
            return;
        }
        var p = new TouchPoint(id, x + 0.5, y + 0.5);
        if (i >= 0) _contacts[i] = p; else _contacts.Add(p);
    }

    private void PressChord(Key[] chord, bool pressed)
    {
        foreach (var key in pressed ? chord : chord.Reverse())
        {
            _input.Add(new KeyEvent(key, pressed, false, _input.Modifiers));
            // Like the OS, a printable key also types its character (Shift gives upper case).
            if (pressed && GameInputAdapter.ToCharacter(key) is char c and not '\0')
                _input.Add(new TextEvent(_input.Modifiers.HasFlag(KeyModifiers.Shift) ? char.ToUpperInvariant(c) : c));
        }
    }

    public void SaveAudio(string path) => WavWriter.WriteStereo16(path, CapturedAudio, _mixer.SampleRate);
}
