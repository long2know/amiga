using Colonization.App.Rendering;
using System.Globalization;
using Colonization.Game.Engine.Presentation;

namespace Colonization.App;

public sealed class HostOptions
{
    public string? DataPath { get; set; }
    public bool Headless { get; set; }
    public string? ScriptPath { get; set; }
    /// <summary>Directory standing for COLONIZATIONSAVES: (saves, Hall of Fame).</summary>
    public string? SaveDirectory { get; set; }

    /// <summary>The save directory to use: <see cref="SaveDirectory"/>, else the user's application-data folder.</summary>
    public string SavePath => SaveDirectory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.Create) is { Length: > 0 } d
            ? d : Environment.CurrentDirectory, "Colonization", "Saves");
    public string? ScreenshotDir { get; set; }
    /// <summary>Headless: ticks to run when there is no script.</summary>
    public int Frames { get; set; } = 100;
    /// <summary>Headless: write the mixed audio to this WAV file.</summary>
    public string? AudioOut { get; set; }
    public int Scale { get; set; } = 3;
    public AspectMode Aspect { get; set; } = AspectMode.Square;
    public ScalingPolicy Scaling { get; set; } = ScalingPolicy.Auto;
    public bool HighDpi { get; set; } = true;
    /// <summary>Treat the left mouse button as a touch contact (touchscreens that report as a mouse).</summary>
    public bool MouseAsTouch { get; set; }
    /// <summary>No physical keyboard: InputState.HasKeyboard is false and the action bar is shown.</summary>
    public bool NoKeyboard { get; set; }
    /// <summary>Game{LANG}.txt popup section shown over the first scene (UI testing).</summary>
    public string? Popup { get; set; }
    public PopupKind PopupType { get; set; }

    /// <summary>Whether the game is told a keyboard is present (no for --touch / --no-keyboard).</summary>
    public bool HasKeyboard => !MouseAsTouch && !NoKeyboard;
    public bool Fullscreen { get; set; }
    public bool NoAudio { get; set; }
    public bool Mute { get; set; }
    public float Volume { get; set; } = 1f;
    public float MusicVolume { get; set; } = 1f;
    public float EffectsVolume { get; set; } = 1f;
    public (int Width, int Height)? WindowSize { get; set; }
    public ViewportOptions ViewportOptions => new() { Aspect = Aspect, Scaling = Scaling };
    /// <summary>Widescreen layout (the logical screen widens to the window; null = on with a filter or Enhanced).</summary>
    public bool? Widescreen { get; set; }
    /// <summary>Fixed logical screen width (320–480; 0 = from the window in the widescreen layout).</summary>
    public int ScreenWidth { get; set; }
    /// <summary>Whether the widescreen layout is used: <see cref="Widescreen"/>, else on in Filtered/Enhanced and off
    /// for the original pixels (which stay the exact 320×200 screen).</summary>
    public bool UseWidescreen => ScreenWidth > 0 ? ScreenWidth > Colonization.Game.Engine.Surface.ScreenWidth
        : Widescreen ?? (Enhanced || !Filter.IsNone);
    /// <summary>Windowed smoke test: exit after this many rendered frames (0 = run until closed).</summary>
    public int ExitAfterFrames { get; set; }
    /// <summary>Windowed: save a Raylib screenshot here just before exiting via <see cref="ExitAfterFrames"/>.</summary>
    public string? WindowScreenshot { get; set; }
    public bool ShowHelp { get; set; }
    /// <summary>Windowed: real-time pixel-art filter (cycle with F11); <see cref="FilterSetting.None"/> = original.</summary>
    public FilterSetting Filter { get; set; } = FilterSetting.None;
    /// <summary>Enhanced (HD) display mode: draw lists rendered with the HD pack (docs/ENHANCED.md B).</summary>
    public bool Enhanced { get; set; }
    /// <summary>HD pack directory ("off" = none); default: <c>COLONIZATION_HDPACK</c> / <c>enhanced-pack/</c> next to the data.</summary>
    public string? HdPackPath { get; set; }
    /// <summary>HD output scale, may be fractional (headless: the scale of the HD screenshots, 0 = the pack's scale or 4;
    /// windowed: an upper limit, 0 = the window's device-pixel resolution).</summary>
    public double HdScale { get; set; }
    /// <summary>Write the test HD pack (nearest-neighbour upscales + marked entries) to this directory and exit.</summary>
    public string? MakeTestPack { get; set; }

    public const string Usage = """
        Sid Meier's Colonization (Amiga) — .NET port

        Usage: Colonization.App [options] [data-path]

          data-path / --data <path>   Colonization_v1.1_AGA_0452.lha or extracted ColonizationAGA folder
                                      (default: $COLONIZATION_DATA, else searched upwards from the
                                      executable and current directory)
          --saves <dir>               save-game folder (COLONIZATIONSAVES:; default: the user's
                                      application-data folder/Colonization/Saves)
        Window:
          --scale <n>                 initial window scale (default 3)
          --aspect square|4:3|stretch pixel aspect (default square)
          --scaling auto|integer|fit  auto: whole multiples when they fill the window well, else
                                      aspect-correct fit with sharp-bilinear filtering (default)
          --no-integer-scaling        same as --scaling fit
          --no-hidpi                  ignore the monitor's content scale
          --touch                     treat the (emulated) mouse as touch: tap = click, long-press =
                                      right click, drag; real multi-touch is always recognised.
                                      Implies --no-keyboard
          --no-keyboard               tell the game there is no keyboard and show the on-screen action
                                      bar (the scene's context actions + Menu)
          --fullscreen                start fullscreen (toggle with Alt+Enter)
          --widescreen / --classic    layout: the screen widens to the window's aspect (up to 480×200;
                                      the map shows more, other screens stay centred) / the original
                                      320×200. Default: widescreen with --filter or --enhanced, else
                                      classic. Headless: widescreen needs --window-size or --screen-width
          --screen-width <320-480>    fixed logical screen width (implies the widescreen layout)
          --filter <name>             pixel-art filter (cycle with F11): none (default, original
                                      pixels), xbrz[:2-6], scalefx, omniscale, crt, smooth;
                                      append +crt to an upscaler for scanlines (e.g. xbrz+crt)
          --enhanced                  Enhanced (HD) mode: the HD pack's art, HD text and crisp lines
                                      (falls back to upscaled original assets; also headless:
                                      screenshots get an HD "-hd.png" twin)
          --hdpack <dir|off>          HD pack directory (default: $COLONIZATION_HDPACK, else
                                      enhanced-pack/ next to the game data)
          --hd-scale <s>              HD scale, may be fractional (headless screenshots; default: the
                                      pack's scale) / maximum scale in a window (default: native
                                      resolution, e.g. 4.8 for a 1536-px-wide viewport)
        Audio:
          --no-audio                  do not open an audio device
          --mute                      start muted (toggle with Ctrl+M)
          --volume <0-100>            master volume
          --music-volume <0-100>      music volume
          --sfx-volume <0-100>        sound-effect volume
        Testing:
          --headless                  run without a window (50 ticks per simulated second)
          --script <file>             scripted input for --headless (see docs/HOST.md)
          --screenshot-dir <dir>      where headless screenshots go (default: current directory)
          --frames <n>                headless without script: ticks to run, then screenshot (default 100)
          --audio-out <file.wav>      headless: write the mixed audio
          --popup <SECTION>           open a GameENG.txt popup over the main menu (e.g. DOS)
          --text-popup <SECTION>      ... as a text-input popup (e.g. LANDHO)
          --number-popup <SECTION>    ... as a number-input popup (e.g. HOWMUCH1)
          --window-size <W>x<H>       windowed: initial window size in pixels (overrides --scale)
          --exit-after <frames>       windowed: quit after n frames
          --window-screenshot <file>  windowed: Raylib TakeScreenshot before --exit-after quits
          --make-test-pack <dir>      write the test HD pack (4× nearest + marked entries) and exit
        """;

    public static HostOptions Parse(IReadOnlyList<string> args)
    {
        var o = new HostOptions();
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Count ? args[++i] : throw new ArgumentException($"Missing value for {a}.");
            int NextInt(int min) => int.TryParse(Next(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v >= min
                ? v : throw new ArgumentException($"{a} expects an integer >= {min}.");
            float NextPercent() => int.TryParse(Next(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) && v is >= 0 and <= 100
                ? v / 100f : throw new ArgumentException($"{a} expects 0-100.");
            switch (a)
            {
                case "-h" or "--help" or "-?": o.ShowHelp = true; break;
                case "--data": o.DataPath = Next(); break;
                case "--headless": o.Headless = true; break;
                case "--saves": o.SaveDirectory = Next(); break;
                case "--script": o.ScriptPath = Next(); break;
                case "--screenshot-dir": o.ScreenshotDir = Next(); break;
                case "--frames": o.Frames = NextInt(1); break;
                case "--audio-out": o.AudioOut = Next(); break;
                case "--scale": o.Scale = NextInt(1); break;
                case "--filter": o.Filter = FilterSetting.Parse(Next()); break;
                case "--enhanced": o.Enhanced = true; break;
                case "--hdpack": o.HdPackPath = Next(); o.Enhanced = true; break;
                case "--hd-scale":
                    o.HdScale = double.TryParse(Next(), NumberStyles.Float, CultureInfo.InvariantCulture, out double hs) && hs is >= 0.25 and <= 64
                        ? hs : throw new ArgumentException($"{a} expects a number from 0.25 to 64.");
                    break;
                case "--make-test-pack": o.MakeTestPack = Next(); break;
                case "--aspect":
                    o.Aspect = Next().ToLowerInvariant() switch
                    {
                        "square" or "1:1" => AspectMode.Square,
                        "4:3" or "43" or "display" => AspectMode.Display43,
                        "stretch" => AspectMode.Stretch,
                        var v => throw new ArgumentException($"Unknown aspect '{v}'."),
                    };
                    break;
                case "--scaling":
                    o.Scaling = Next().ToLowerInvariant() switch
                    {
                        "auto" => ScalingPolicy.Auto,
                        "integer" => ScalingPolicy.Integer,
                        "fit" or "smooth" => ScalingPolicy.Fit,
                        var v => throw new ArgumentException($"Unknown scaling '{v}'."),
                    };
                    break;
                case "--no-integer-scaling": o.Scaling = ScalingPolicy.Fit; break;
                case "--no-hidpi": o.HighDpi = false; break;
                case "--touch": o.MouseAsTouch = true; break;
                case "--no-keyboard": o.NoKeyboard = true; break;
                case "--popup": o.Popup = Next(); o.PopupType = PopupKind.Choice; break;
                case "--text-popup": o.Popup = Next(); o.PopupType = PopupKind.Text; break;
                case "--number-popup": o.Popup = Next(); o.PopupType = PopupKind.Number; break;
                case "--fullscreen": o.Fullscreen = true; break;
                case "--widescreen": o.Widescreen = true; break;
                case "--classic" or "--no-widescreen": o.Widescreen = false; break;
                case "--screen-width":
                    o.ScreenWidth = NextInt(Colonization.Game.Engine.Surface.ScreenWidth);
                    if (o.ScreenWidth > Colonization.Game.Engine.WideScreen.MaxWidth)
                        throw new ArgumentException($"--screen-width expects 320-{Colonization.Game.Engine.WideScreen.MaxWidth}.");
                    break;
                case "--no-audio": o.NoAudio = true; break;
                case "--mute": o.Mute = true; break;
                case "--volume": o.Volume = NextPercent(); break;
                case "--music-volume": o.MusicVolume = NextPercent(); break;
                case "--sfx-volume": o.EffectsVolume = NextPercent(); break;
                case "--window-size":
                    var parts = Next().ToLowerInvariant().Split('x');
                    if (parts.Length != 2 || !int.TryParse(parts[0], out int ww) || !int.TryParse(parts[1], out int wh) || ww < 1 || wh < 1)
                        throw new ArgumentException("--window-size expects WIDTHxHEIGHT.");
                    o.WindowSize = (ww, wh);
                    break;
                case "--exit-after": o.ExitAfterFrames = NextInt(1); break;
                case "--window-screenshot": o.WindowScreenshot = Next(); break;
                default:
                    if (a.StartsWith('-') || o.DataPath != null) throw new ArgumentException($"Unknown argument '{a}'.");
                    o.DataPath = a;
                    break;
            }
        }
        if (o.ScriptPath != null && !o.Headless) throw new ArgumentException("--script requires --headless.");
        return o;
    }
}

public enum PopupKind { Choice, Text, Number }
