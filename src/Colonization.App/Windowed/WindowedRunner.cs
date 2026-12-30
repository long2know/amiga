using System.Numerics;
using Colonization.App.Hosting;
using Colonization.App.Input;
using Colonization.App.Rendering;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Audio;
using Colonization.Game.Engine.Presentation;
using Raylib_cs;

namespace Colonization.App.Windowed;

/// <summary>Raylib window: renders the indexed screen as a scaled texture, feeds input, streams audio.</summary>
public sealed class WindowedRunner
{
    public const string Title = "Sid Meier's Colonization";
    private const int AudioBufferFrames = 2048;
    private const int MaxTicksPerFrame = 5;

    private readonly GameSession _game;
    private readonly Mixer _mixer;
    private readonly HostOptions _options;
    private readonly EnhancedFrameRenderer? _enhanced;

    public WindowedRunner(GameSession game, Mixer mixer, HostOptions options, EnhancedFrameRenderer? enhanced = null)
    {
        _enhanced = enhanced;
        _game = game;
        _mixer = mixer;
        _options = options;
    }

    public void Run()
    {
        Raylib.SetTraceLogLevel(TraceLogLevel.Warning);
        var flags = ConfigFlags.ResizableWindow | ConfigFlags.VSyncHint;
        if (_options.HighDpi) flags |= ConfigFlags.HighDpiWindow;
        Raylib.SetConfigFlags(flags);
        var (initialW, initialH) = _options.WindowSize ?? Viewport.WindowSizeFor(_options.Scale, _options.Aspect);
        Raylib.InitWindow(initialW, initialH, Title);
        Raylib.SetWindowMinSize(Surface.ScreenWidth / 2, Surface.ScreenHeight / 2);
        Raylib.SetExitKey(KeyboardKey.Null);
        Raylib.SetTargetFPS(60);
        if (_options.Fullscreen) Raylib.ToggleBorderlessWindowed();

        var texture = CreateScreenTexture(_game.Screen.Width);
        var rgba = new byte[_game.Screen.Width * Surface.ScreenHeight * 4];
        var presenter = new SharpBilinearPresenter();
        var backdrop = new BackdropPresenter();
        var hdPresenter = _enhanced != null ? new EnhancedPresenter(_enhanced, _options.HdScale) : null;
        var filterSetting = _options.Filter;
        FilterPipeline? filter = CreateFilter(filterSetting);
        var viewportOptions = _options.ViewportOptions;
        // Enhanced renders at the window's native resolution: an integer scale gains nothing, so Auto fills the window.
        if (hdPresenter != null && viewportOptions.Scaling == ScalingPolicy.Auto) viewportOptions = viewportOptions with { Scaling = ScalingPolicy.Fit };
        // Widescreen: Auto fills the window exactly (no bars); an explicit --scaling integer still applies.
        if (_options.UseWidescreen) viewportOptions = viewportOptions with { FillWindow = true };

        AudioStream? stream = null;
        var audioBuf = new short[AudioBufferFrames * 2];
        if (!_options.NoAudio)
        {
            Raylib.InitAudioDevice();
            if (Raylib.IsAudioDeviceReady())
            {
                Raylib.SetAudioStreamBufferSizeDefault(AudioBufferFrames);
                stream = Raylib.LoadAudioStream((uint)_mixer.SampleRate, 16, 2);
                Raylib.PlayAudioStream(stream.Value);
            }
            else Console.Error.WriteLine("Audio device unavailable; continuing without sound.");
        }

        var input = new RaylibInput();
        var frame = new InputFrame();
        double accumulator = 0;
        int frames = 0;
        bool cursorHidden = false;
        // Run one tick before the first frame so the screen has content.
        _game.Tick(frame);

        while (!Raylib.WindowShouldClose() && !_game.QuitRequested)
        {
            // Viewport math is done in physical (framebuffer) pixels; Raylib's drawing and pointer
            // coordinates are logical, scaled by the HiDPI factor.
            int renderW = Raylib.GetRenderWidth(), renderH = Raylib.GetRenderHeight();
            int screenW = Raylib.GetScreenWidth(), screenH = Raylib.GetScreenHeight();
            var dpi = new Vector2(screenW > 0 ? renderW / (float)screenW : 1, screenH > 0 ? renderH / (float)screenH : 1);
            var actions = _game.ShowActionBar ? _game.Actions : [];
            var choices = _game.ShowActionBar ? _game.Choices : null;
            if (_options.UseWidescreen)
            {
                // Widescreen: the logical screen widens with the window (above the action bar, if shown).
                int barH = actions.Count > 0 ? ActionBarLayout.BarHeight(renderW, renderH) : 0;
                int width = _options.ScreenWidth > 0 ? _options.ScreenWidth
                    : Viewport.WideGameWidth(renderW, Math.Max(1, renderH - barH), _options.Aspect);
                if (width != _game.Screen.Width) _game.Host.Resize(width);
                if (viewportOptions.GameWidth != _game.Screen.Width) viewportOptions = viewportOptions with { GameWidth = _game.Screen.Width };
            }
            var layout = ActionBarLayout.Compute(renderW, renderH, actions.Count, viewportOptions, choices, _game.ChoiceScroll);
            var viewport = layout.Viewport;
            var shortcuts = input.Poll(frame, layout, dpi, Raylib.GetTime(), _options.MouseAsTouch, out int activated);
            if (activated >= 0 && activated < actions.Count) _game.Activate(actions[activated]);
            else if (activated >= 0 && layout.Choices is { } panel && choices != null)
                ActivateChoice(choices, panel, panel.Targets[activated - actions.Count]);
            if (shortcuts.HasFlag(HostShortcuts.ToggleFullscreen)) Raylib.ToggleBorderlessWindowed();
            if (shortcuts.HasFlag(HostShortcuts.ToggleMute)) _mixer.Muted = !_mixer.Muted;
            if (shortcuts.HasFlag(HostShortcuts.CycleFilter))
            {
                filter?.Dispose();
                filterSetting = FilterPresets.Next(filterSetting);
                filter = CreateFilter(filterSetting);
                Console.Error.WriteLine($"Filter: {(filter?.Setting ?? FilterSetting.None)}");
            }
            var mouse = Raylib.GetMousePosition() * dpi;
            bool onScreen = Raylib.IsCursorOnScreen() && viewport.Contains(mouse.X, mouse.Y);
            if (onScreen != cursorHidden)
            {
                if (onScreen) Raylib.HideCursor(); else Raylib.ShowCursor();
                cursorHidden = onScreen;
            }

            accumulator += Raylib.GetFrameTime();
            int ticks = 0;
            while (accumulator >= 1.0 / Clock.TicksPerSecond && ticks < MaxTicksPerFrame && !_game.QuitRequested)
            {
                _game.Tick(frame);
                accumulator -= 1.0 / Clock.TicksPerSecond;
                ticks++;
            }
            if (ticks == MaxTicksPerFrame) accumulator = 0;

            if (stream is { } s)
                while (Raylib.IsAudioStreamProcessed(s))
                {
                    _mixer.Render(audioBuf);
                    Raylib.UpdateAudioStream<short>(s, audioBuf, AudioBufferFrames);
                }

            var dest = new Rectangle(viewport.Dest.X, viewport.Dest.Y, viewport.Dest.Width, viewport.Dest.Height);
            if (texture.Width != _game.Screen.Width)
            {
                Raylib.UnloadTexture(texture);
                texture = CreateScreenTexture(_game.Screen.Width);
                rgba = new byte[_game.Screen.Width * Surface.ScreenHeight * 4];
            }
            var backdropView = _game.Host.Backdrop;
            if (hdPresenter != null)
            {
                hdPresenter.Prepare(viewport, _game.Screen.Width);
                if (backdropView != null)
                {
                    // The backdrop blurs the centre's edges from the 1× frame (the screen still draws its pixels).
                    FrameConverter.ToRgba(_game.Screen, _game.Palette, rgba);
                    Raylib.UpdateTexture<byte>(texture, rgba);
                }
            }
            else
            {
                FrameConverter.ToRgba(_game.Screen, _game.Palette, rgba);
                Raylib.UpdateTexture<byte>(texture, rgba);
                if (filter != null) filter.Prepare(texture, dest);
                else presenter.Prepare(texture, viewport);
            }
            backdrop.Prepare(texture, backdropView);
            Raylib.BeginDrawing();
            Raylib.ClearBackground(Color.Black);
            if (hdPresenter != null) hdPresenter.Draw(viewport, dpi);
            else if (filter != null) filter.Draw(texture, dest, dpi);
            else presenter.Draw(texture, viewport, dpi);
            backdrop.Draw(viewport, dpi);
            if (actions.Count > 0) ActionBarRenderer.Draw(layout, actions, input.PressedButton, dpi);
            if (layout.Choices != null && choices != null)
                ActionBarRenderer.DrawChoices(layout.Choices, choices, input.PressedButton - actions.Count, dpi);
            Raylib.EndDrawing();
            frames++;

            if (shortcuts.HasFlag(HostShortcuts.Screenshot)) Raylib.TakeScreenshot($"colonization-{DateTime.Now:yyyyMMdd-HHmmss}.png");
            if (_options.ExitAfterFrames > 0 && frames >= _options.ExitAfterFrames)
            {
                if (_options.WindowScreenshot != null) SaveScreenshot(_options.WindowScreenshot);
                break;
            }
        }

        if (stream is { } st) Raylib.UnloadAudioStream(st);
        if (Raylib.IsAudioDeviceReady()) Raylib.CloseAudioDevice();
        presenter.Dispose();
        backdrop.Dispose();
        hdPresenter?.Dispose();
        filter?.Dispose();
        Raylib.UnloadTexture(texture);
        Raylib.CloseWindow();
    }

    private void ActivateChoice(ChoiceList list, ChoicePanelLayout panel, ChoiceTarget target)
    {
        switch (target.Kind)
        {
            case ChoiceTargetKind.Item: _game.ActivateChoice(target.Item); break;
            case ChoiceTargetKind.ScrollUp: _game.ChoiceScroll = panel.Scrolled(-1, list.Items.Count); break;
            case ChoiceTargetKind.ScrollDown: _game.ChoiceScroll = panel.Scrolled(1, list.Items.Count); break;
            case ChoiceTargetKind.Less: _game.Activate(list.Less!); break;
            case ChoiceTargetKind.More: _game.Activate(list.More!); break;
        }
    }

    /// <summary>
    /// Raylib's TakeScreenshot writes the file name (directory stripped) into the working directory,
    /// so the result is moved to the requested path afterwards.
    /// </summary>
    private static Texture2D CreateScreenTexture(int width)
    {
        var image = Raylib.GenImageColor(width, Surface.ScreenHeight, Color.Black);
        var texture = Raylib.LoadTextureFromImage(image);
        Raylib.UnloadImage(image);
        Raylib.SetTextureFilter(texture, TextureFilter.Point);
        return texture;
    }

    /// <summary>The filter's shader pipeline, or null (original pixels) for none or when its shaders fail.</summary>
    private static FilterPipeline? CreateFilter(FilterSetting setting)
    {
        if (setting.IsNone) return null;
        try { return FilterPipeline.Create(setting); }
        catch (Exception e)
        {
            Console.Error.WriteLine($"Filter {setting} unavailable ({e.Message}); showing the original pixels.");
            return null;
        }
    }

    private static void SaveScreenshot(string path)
    {
        string full = Path.GetFullPath(path);
        string name = Path.GetFileName(full);
        string written = Path.Combine(Directory.GetCurrentDirectory(), name);
        Raylib.TakeScreenshot(name);
        if (!File.Exists(written)) throw new IOException($"Raylib did not write the screenshot {written}.");
        if (!string.Equals(written, full, StringComparison.Ordinal))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.Move(written, full, overwrite: true);
        }
        Console.WriteLine($"Screenshot: {full}");
    }
}
