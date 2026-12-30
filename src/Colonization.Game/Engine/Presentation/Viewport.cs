namespace Colonization.Game.Engine.Presentation;

/// <summary>How the game's pixels are shaped on the display.</summary>
public enum AspectMode
{
    /// <summary>Square pixels (320×200 shown as 16:10).</summary>
    Square,
    /// <summary>4:3 display aspect as on a monitor: pixels 1.2× taller than wide (320×200 → 320×240).</summary>
    Display43,
    /// <summary>Fill the whole window, ignoring aspect.</summary>
    Stretch,
}

/// <summary>Which scaling the host may choose.</summary>
public enum ScalingPolicy
{
    /// <summary>Integer scale when it fills the window well (<see cref="ViewportOptions.MinIntegerFill"/>), else sharp-bilinear fit.</summary>
    Auto,
    /// <summary>Largest whole-number scale that fits (falls back to fit when the window is smaller than 1×).</summary>
    Integer,
    /// <summary>Always fill the window as far as the aspect allows (sharp-bilinear unless the fit is whole-numbered).</summary>
    Fit,
}

/// <summary>How the host must draw the frame.</summary>
public enum ScaleMode
{
    /// <summary>Whole-number scale on both axes: draw with nearest-neighbour filtering.</summary>
    Integer,
    /// <summary>
    /// Fractional scale: nearest-neighbour prescale by (<see cref="Viewport.PrescaleX"/>, <see cref="Viewport.PrescaleY"/>)
    /// into an intermediate texture, then bilinear to <see cref="Viewport.Dest"/> — pixels stay crisp
    /// and only their edges are blended.
    /// </summary>
    SharpBilinear,
}

public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;
    public int Bottom => Y + Height;
    public bool IsEmpty => Width <= 0 || Height <= 0;
    public bool Contains(double x, double y) => x >= X && y >= Y && x < Right && y < Bottom;
}

public sealed record ViewportOptions
{
    public AspectMode Aspect { get; init; } = AspectMode.Square;
    public ScalingPolicy Scaling { get; init; } = ScalingPolicy.Auto;
    /// <summary>Auto picks integer scaling only if it reaches this fraction of the best-fit size (linear).</summary>
    public double MinIntegerFill { get; init; } = 0.85;
    /// <summary>Logical game width (320, or wider in the widescreen layout; see <see cref="WideScreen"/>).</summary>
    public int GameWidth { get; init; } = Surface.ScreenWidth;
    /// <summary>
    /// Widescreen fill: <see cref="ScalingPolicy.Auto"/> resolves to a fit, and an axis left short of the window by
    /// less than one game pixel (the rounding of the widescreen width) is stretched to the window, so there are no bars.
    /// </summary>
    public bool FillWindow { get; init; }

    public static ViewportOptions Default { get; } = new();
}

/// <summary>
/// Placement of the game framebuffer (320×200, or W×200 in the widescreen layout) inside a host window, in physical (framebuffer) pixels,
/// and mapping between window and game coordinates. Host-agnostic: the desktop (Raylib) and web hosts
/// share it. Hosts with HiDPI scaling convert logical pointer coordinates to physical pixels first.
/// </summary>
public sealed record Viewport
{
    private const double Epsilon = 1e-9;

    public int WindowWidth { get; init; }
    public int WindowHeight { get; init; }
    public int GameWidth { get; init; }
    public int GameHeight { get; init; }
    /// <summary>Where the frame goes (centred, letterboxed), in window pixels.</summary>
    public PixelRect Dest { get; init; }
    public ScaleMode Mode { get; init; }
    /// <summary>Whole-number nearest-neighbour prescale factors (equal to the scale in <see cref="ScaleMode.Integer"/>).</summary>
    public int PrescaleX { get; init; } = 1;
    public int PrescaleY { get; init; } = 1;

    public double ScaleX => GameWidth == 0 ? 0 : Dest.Width / (double)GameWidth;
    public double ScaleY => GameHeight == 0 ? 0 : Dest.Height / (double)GameHeight;

    /// <summary>Display height/width of one game pixel.</summary>
    public static double PixelAspect(AspectMode aspect) => aspect == AspectMode.Display43 ? 1.2 : 1.0;

    /// <summary>Height of the frame at 1× on the display (200, or 240 for 4:3).</summary>
    public static int DisplayHeight(int gameHeight, AspectMode aspect) =>
        aspect == AspectMode.Display43 ? (int)Math.Round(gameHeight * 1.2) : gameHeight;

    /// <summary>Window size showing the game at <paramref name="scale"/>× with the given aspect.</summary>
    public static (int Width, int Height) WindowSizeFor(int scale, AspectMode aspect,
        int gameWidth = Surface.ScreenWidth, int gameHeight = Surface.ScreenHeight) =>
        (gameWidth * scale, DisplayHeight(gameHeight, aspect) * scale);

    /// <summary>
    /// Widescreen: the logical game width that fills a <paramref name="windowWidth"/>×<paramref name="windowHeight"/>
    /// area at the given pixel aspect (<see cref="WideScreen.WidthFor"/> of the area's aspect in game rows).
    /// </summary>
    public static int WideGameWidth(int windowWidth, int windowHeight, AspectMode aspect) =>
        aspect == AspectMode.Stretch ? WideScreen.WidthFor(windowWidth, windowHeight)
            : WideScreen.WidthFor(windowWidth, windowHeight * (double)Surface.ScreenHeight / DisplayHeight(Surface.ScreenHeight, aspect));

    /// <summary>Places a <paramref name="gameWidth"/>×<paramref name="gameHeight"/> frame (width 0 = the options'
    /// <see cref="ViewportOptions.GameWidth"/>) in the window.</summary>
    public static Viewport Compute(int windowWidth, int windowHeight, ViewportOptions? options = null,
        int gameWidth = 0, int gameHeight = Surface.ScreenHeight)
    {
        options ??= ViewportOptions.Default;
        if (gameWidth <= 0) gameWidth = options.GameWidth;
        int ww = Math.Max(0, windowWidth), wh = Math.Max(0, windowHeight);
        if (ww == 0 || wh == 0)
            return new Viewport { WindowWidth = ww, WindowHeight = wh, GameWidth = gameWidth, GameHeight = gameHeight, Mode = ScaleMode.Integer };

        if (options.Aspect == AspectMode.Stretch) return Make(ww, wh, gameWidth, gameHeight, ww, wh);

        int displayH = DisplayHeight(gameHeight, options.Aspect);
        double fit = Math.Min(ww / (double)gameWidth, wh / (double)displayH);
        int n = (int)Math.Floor(fit + Epsilon);
        bool integralY = n >= 1 && n * displayH % gameHeight == 0;

        bool useInteger = options.Scaling switch
        {
            ScalingPolicy.Integer => n >= 1,
            ScalingPolicy.Auto => !options.FillWindow && n >= 1 && integralY && n / fit >= options.MinIntegerFill - Epsilon,
            _ => false,
        };
        int w, h;
        if (useInteger)
        {
            w = gameWidth * n;
            h = displayH * n;
        }
        else
        {
            w = Math.Min(ww, (int)Math.Round(gameWidth * fit));
            h = Math.Min(wh, (int)Math.Round(displayH * fit));
            if (options.FillWindow)
            {
                if (ww - w < fit) w = ww;
                if (wh - h < fit * displayH / gameHeight) h = wh;
            }
        }
        return Make(ww, wh, gameWidth, gameHeight, w, h);
    }

    private static Viewport Make(int ww, int wh, int gw, int gh, int w, int h)
    {
        bool integer = w % gw == 0 && h % gh == 0 && w >= gw && h >= gh;
        int px = Math.Max(1, (w + gw - 1) / gw), py = Math.Max(1, (h + gh - 1) / gh);
        return new Viewport
        {
            WindowWidth = ww,
            WindowHeight = wh,
            GameWidth = gw,
            GameHeight = gh,
            Dest = new PixelRect((ww - w) / 2, (wh - h) / 2, w, h),
            Mode = integer ? ScaleMode.Integer : ScaleMode.SharpBilinear,
            PrescaleX = px,
            PrescaleY = py,
        };
    }

    /// <summary>True if the window point lies on the game frame (not on the letterbox bars).</summary>
    public bool Contains(double windowX, double windowY) => Dest.Contains(windowX, windowY);

    /// <summary>Window pixel → game coordinate (unclamped, fractional).</summary>
    public (double X, double Y) WindowToGame(double windowX, double windowY) =>
        Dest.IsEmpty ? (0, 0) : ((windowX - Dest.X) / ScaleX, (windowY - Dest.Y) / ScaleY);

    /// <summary>Window pixel → game pixel, clamped to the frame (pointer positions).</summary>
    public (int X, int Y) WindowToGamePixel(double windowX, double windowY)
    {
        var (x, y) = WindowToGame(windowX, windowY);
        return (Math.Clamp((int)Math.Floor(x), 0, Math.Max(0, GameWidth - 1)),
                Math.Clamp((int)Math.Floor(y), 0, Math.Max(0, GameHeight - 1)));
    }

    /// <summary>Game coordinate → window pixel (top-left of a game pixel for whole-number input).</summary>
    public (double X, double Y) GameToWindow(double gameX, double gameY) =>
        (Dest.X + gameX * ScaleX, Dest.Y + gameY * ScaleY);
}
