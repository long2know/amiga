using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine.Rendering;

/// <summary>Kinds of recorded drawing operations (one per <see cref="Surface"/> primitive).</summary>
public enum DrawOp : byte
{
    /// <summary>Solid rectangle (X,Y,W,H) in <see cref="DrawCommand.Color"/>.</summary>
    Fill = 1,
    /// <summary><see cref="Surface.Blit"/>: image at (X,Y), index 32 skipped, optional remap; <see cref="DrawCommand.Div"/> &gt; 1 is the
    /// nearest-neighbour reduction of <see cref="Surface.BlitReduced"/> (W×H output pixels, source (u·Div, v·Div)).</summary>
    Image = 2,
    /// <summary><see cref="Surface.BlitSolid"/>: the image's opaque pixels in one colour.</summary>
    Solid = 3,
    /// <summary><see cref="BitmapFont.Draw"/>: a text run with its top-left at (X,Y).</summary>
    Text = 4,
    /// <summary><see cref="Surface.Line"/>: Bresenham line (X,Y)–(X2,Y2).</summary>
    Line = 5,
    /// <summary>Individual <see cref="Surface.SetPixel"/> writes (<see cref="DrawCommand.Points"/>).</summary>
    Pixels = 6,
    /// <summary><see cref="Surface.FillTiled"/>: rectangle (X,Y,W,H) tiled with the image from origin (X2,Y2), index 32 skipped.</summary>
    Tiled = 7,
    /// <summary><see cref="Surface.XorRect"/>: rectangle (X,Y,W,H) with every index XOR <see cref="DrawCommand.Color"/>.</summary>
    Xor = 8,
    /// <summary>Opaque copy (every index including 32) of the image's rectangle (X2,Y2,W,H) to (X,Y).</summary>
    Copy = 9,
    /// <summary><see cref="Surface.BlitMagnified"/>: the nested list <see cref="DrawCommand.Sub"/> sampled nearest-neighbour into (X,Y,W,H).</summary>
    Magnify = 10,
}

/// <summary>
/// One recorded drawing operation in the coordinates of its surface. <see cref="Clip"/> is the effective clip
/// (already intersected with the surface bounds); replaying the command with that clip reproduces the primitive.
/// Commands are immutable once recorded.
/// </summary>
public sealed record DrawCommand
{
    public DrawOp Op { get; init; }
    public Rect Clip { get; init; }
    public int X { get; init; }
    public int Y { get; init; }
    public int W { get; init; }
    public int H { get; init; }
    public int X2 { get; init; }
    public int Y2 { get; init; }
    public byte Color { get; init; }
    public int Div { get; init; } = 1;
    public IndexedImage? Image { get; init; }
    /// <summary>32-entry index translation for <see cref="DrawOp.Image"/> (null = identity).</summary>
    public byte[]? Remap { get; init; }
    public BitmapFont? Font { get; init; }
    public string? Text { get; init; }
    /// <summary><see cref="DrawOp.Pixels"/>: packed <c>x | y &lt;&lt; 12 | colour &lt;&lt; 24</c>, relative to (X,Y).</summary>
    public int[]? Points { get; init; }
    public DrawList? Sub { get; init; }

    /// <summary>Pack identity of <see cref="Image"/>, or null for raw (untagged) bitmaps.</summary>
    public AssetTag? Tag => Image == null ? null : AssetTags.Get(Image);

    /// <summary>Superset of the pixels the command can write (inside <see cref="Clip"/>).</summary>
    public Rect Bounds => Clip.Intersect(Op switch
    {
        DrawOp.Fill or DrawOp.Tiled or DrawOp.Xor or DrawOp.Copy or DrawOp.Magnify => new Rect(X, Y, W, H),
        DrawOp.Image when Div > 1 => new Rect(X, Y, W, H),
        DrawOp.Image or DrawOp.Solid => new Rect(X, Y, Image!.Width, Image.Height),
        DrawOp.Text => TextBounds(),
        DrawOp.Line => new Rect(Math.Min(X, X2), Math.Min(Y, Y2), Math.Abs(X2 - X) + 1, Math.Abs(Y2 - Y) + 1),
        _ => Clip,
    });

    private Rect TextBounds()
    {
        var (min, max) = Font!.Extent(Text);
        return new Rect(X + min, Y, max - min, Font.Height);
    }

    /// <summary>The command moved by (dx,dy) with its clip further limited to <paramref name="clip"/> (target coordinates).</summary>
    public DrawCommand Translate(int dx, int dy, Rect clip)
    {
        var c = new Rect(Clip.X + dx, Clip.Y + dy, Clip.W, Clip.H).Intersect(clip);
        return this with
        {
            Clip = c, X = X + dx, Y = Y + dy,
            X2 = Op is DrawOp.Line or DrawOp.Tiled ? X2 + dx : X2,
            Y2 = Op is DrawOp.Line or DrawOp.Tiled ? Y2 + dy : Y2,
        };
    }
}

/// <summary>
/// The ordered draw list that reproduces the content of a surface (one frame of the screen): replaying
/// <see cref="Commands"/> in order onto any surface of the same size gives exactly the recorded pixels
/// (the first command always covers the whole surface).
/// </summary>
public sealed class DrawList
{
    public DrawList(int width, int height, DrawCommand[] commands)
    {
        Width = width;
        Height = height;
        Commands = commands;
    }

    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<DrawCommand> Commands { get; }
    /// <summary>Palette the frame is shown with (set by the host; null for nested lists).</summary>
    public Palette? Palette { get; set; }
    /// <summary>Pixels that the recorded commands did not reproduce and that were appended as a raw patch
    /// (always 0 when every write went through recorded primitives).</summary>
    public int RepairedPixels { get; init; }
}
