using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine.Rendering;

/// <summary>
/// Replays a <see cref="DrawList"/> at 1× with the original assets through the same <see cref="Surface"/> primitives.
/// The result must equal the recorded surface pixel for pixel (the draw-list verifier).
/// </summary>
public static class DrawListReplayer
{
    public static IndexedImage Replay(DrawList list)
    {
        var s = new Surface(list.Width, list.Height);
        Replay(list, s);
        return s.Image;
    }

    public static void Replay(DrawList list, Surface target)
    {
        foreach (var c in list.Commands) Apply(target, c);
    }

    /// <summary>Executes one command on <paramref name="t"/> (never recorded on <paramref name="t"/> itself).</summary>
    public static void Apply(Surface t, DrawCommand c)
    {
        var saved = t.Clip;
        t.Clip = c.Clip;
        using (new Surface.Suppression(t))
        {
            switch (c.Op)
            {
                case DrawOp.Fill: t.FillRect(c.X, c.Y, c.W, c.H, c.Color); break;
                case DrawOp.Image when c.Div > 1: t.BlitReduced(c.Image!, c.X, c.Y, c.Div, c.W, c.H); break;
                case DrawOp.Image: t.Blit(c.Image!, c.X, c.Y, c.Remap); break;
                case DrawOp.Solid: t.BlitSolid(c.Image!, c.X, c.Y, c.Color); break;
                case DrawOp.Text: c.Font!.Draw(t, c.Text, c.X, c.Y, c.Color); break;
                case DrawOp.Line: t.Line(c.X, c.Y, c.X2, c.Y2, c.Color); break;
                case DrawOp.Pixels:
                    foreach (int p in c.Points!) t.SetPixel(c.X + (p & 0xFFF), c.Y + (p >> 12 & 0xFFF), (byte)(p >>> 24));
                    break;
                case DrawOp.Tiled: t.FillTiled(c.Image!, c.X, c.Y, c.W, c.H, c.X2, c.Y2); break;
                case DrawOp.Xor: t.XorRect(c.X, c.Y, c.W, c.H, c.Color); break;
                case DrawOp.Copy:
                {
                    var r = c.Clip.Intersect(new Rect(c.X, c.Y, c.W, c.H));
                    var img = c.Image!;
                    for (int y = r.Y; y < r.Bottom; y++)
                        Array.Copy(img.Pixels, (c.Y2 + y - c.Y) * img.Width + c.X2 + r.X - c.X, t.Image.Pixels, y * t.Width + r.X, r.W);
                    break;
                }
                case DrawOp.Magnify:
                {
                    var sub = new Surface(c.Sub!.Width, c.Sub.Height);
                    Replay(c.Sub, sub);
                    t.BlitMagnified(sub, new Rect(c.X, c.Y, c.W, c.H));
                    break;
                }
            }
        }
        t.Clip = saved;
    }
}
