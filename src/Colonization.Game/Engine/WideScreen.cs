using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine;

/// <summary>
/// Marks a scene that lays itself out for the whole screen width (<see cref="SceneStack.ScreenWidth"/>), e.g. the map
/// screen in a widescreen layout. Every other scene keeps its 320×200 layout, centred on a wider screen
/// (<see cref="SceneStack.View"/>), with input relative to that view.
/// </summary>
public interface IWideScene;

/// <summary>An opaque 320-wide scene that paints the side areas of a widescreen layout itself.</summary>
public interface IWideBackdrop
{
    /// <summary>Paints <paramref name="left"/> and <paramref name="right"/> (screen coordinates, no view active);
    /// the centred 320×200 view is already drawn.</summary>
    void RenderBackdrop(Surface screen, Rect left, Rect right, Palette palette);
}

/// <summary>
/// Widescreen layout (DEVIATION: the Amiga screen is 320×200). The logical screen stays 200 pixels high and grows
/// wider to match the window: the map screen shows more tiles, every other screen stays centred.
/// </summary>
public static class WideScreen
{
    /// <summary>Widest logical screen (2.4:1).</summary>
    public const int MaxWidth = 480;

    /// <summary>
    /// Logical width for a window of <paramref name="width"/>×<paramref name="height"/> pixels:
    /// <c>clamp(round(200 × aspect), 320, MaxWidth)</c>. Windows narrower than 16:10 (portrait phones) keep 320.
    /// </summary>
    public static int WidthFor(double width, double height)
    {
        if (!(width > 0) || !(height > 0)) return Surface.ScreenWidth;
        double w = Math.Round(Surface.ScreenHeight * width / height);
        return (int)Math.Clamp(w, Surface.ScreenWidth, MaxWidth);
    }

    /// <summary>Clamps a requested logical width to the supported range.</summary>
    public static int Clamp(int width) => Math.Clamp(width, Surface.ScreenWidth, MaxWidth);

    /// <summary>The centred 320×200 view on a screen <paramref name="screenWidth"/> wide.</summary>
    public static Rect CentredView(int screenWidth) =>
        new((screenWidth - Surface.ScreenWidth) / 2, 0, Surface.ScreenWidth, Surface.ScreenHeight);
}

/// <summary>
/// The default backdrop of the side areas beside a centred 320-wide screen: the screen's own edge, mirrored outwards,
/// blurred and darkened (like a video letterbox fill), dithered to the current palette. Cached per edge content.
/// </summary>
public sealed class WideBackdrop
{
    private const int Blur = 5;
    private readonly Side _left = new(), _right = new();

    private sealed class Side
    {
        public long Key;
        public IndexedImage? Image;
    }

    private static readonly int[] Bayer = [0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5];

    public void Render(Surface screen, Rect view, Palette palette)
    {
        var left = new Rect(0, 0, view.X, screen.Height);
        var right = new Rect(view.Right, 0, screen.Width - view.Right, screen.Height);
        Draw(screen, view, left, palette, _left, mirrorLeft: true);
        Draw(screen, view, right, palette, _right, mirrorLeft: false);
    }

    private static void Draw(Surface screen, Rect view, Rect area, Palette palette, Side side, bool mirrorLeft)
    {
        if (area.IsEmpty) return;
        int w = area.W, h = area.H, stride = screen.Width;
        var px = screen.Image.Pixels;
        // Source column for area column x: the edge pixel next to the view, mirrored outwards.
        int Src(int x) => mirrorLeft
            ? view.X + Math.Min(w - 1 - x, view.W - 1)
            : view.Right - 1 - Math.Min(x, view.W - 1);

        long key = 1469598103934665603L ^ w ^ ((long)h << 16) ^ (mirrorLeft ? 1L << 40 : 0);
        int span = Math.Min(w, view.W);
        for (int y = 0; y < h; y++)
        {
            int row = y * stride;
            for (int d = 0; d < span; d++)
            {
                int sx = mirrorLeft ? view.X + d : view.Right - 1 - d;
                key = (key ^ px[row + sx]) * 1099511628211L;
            }
        }
        var colours = palette.Colors;
        for (int i = 0; i < 32; i++) key = (key ^ (colours[i].R | colours[i].G << 8 | colours[i].B << 16)) * 1099511628211L;
        if (side.Image == null || side.Key != key || side.Image.Width != w || side.Image.Height != h)
        {
            side.Key = key;
            side.Image = Build(px, stride, w, h, Src, colours, mirrorLeft);
            Rendering.AssetTags.MarkSmooth(side.Image);
        }
        screen.Blit(side.Image, area.X, area.Y);
    }

    private static IndexedImage Build(byte[] px, int stride, int w, int h, Func<int, int> src,
        IReadOnlyList<Rgb> colours, bool mirrorLeft)
    {
        int ew = w;
        var r = new float[ew * h];
        var g = new float[ew * h];
        var b = new float[ew * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < ew; x++)
            {
                var c = colours[px[y * stride + src(x)] & 31];
                int i = y * ew + x;
                (r[i], g[i], b[i]) = (c.R, c.G, c.B);
            }
        BoxBlur(r, ew, h);
        BoxBlur(g, ew, h);
        BoxBlur(b, ew, h);

        var img = new IndexedImage(w, h);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                // Distance from the view: 0 at the inner edge, 1 at the outer edge.
                float t = w <= 1 ? 0 : (mirrorLeft ? (float)(w - 1 - x) / (w - 1) : (float)x / (w - 1));
                float dim = 0.5f - 0.2f * t;
                float dither = (Bayer[(y & 3) * 4 + (x & 3)] + 0.5f) / 16f - 0.5f;
                int i = y * ew + x;
                img.Pixels[y * w + x] = Nearest(colours, r[i] * dim + dither * 24, g[i] * dim + dither * 24, b[i] * dim + dither * 24);
            }
        return img;
    }

    private static void BoxBlur(float[] v, int w, int h)
    {
        var tmp = new float[v.Length];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float s = 0;
                int n = 0;
                for (int k = -Blur; k <= Blur; k++)
                {
                    int xx = x + k;
                    if (xx < 0 || xx >= w) continue;
                    s += v[y * w + xx];
                    n++;
                }
                tmp[y * w + x] = s / n;
            }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float s = 0;
                int n = 0;
                for (int k = -Blur; k <= Blur; k++)
                {
                    int yy = y + k;
                    if (yy < 0 || yy >= h) continue;
                    s += tmp[yy * w + x];
                    n++;
                }
                v[y * w + x] = s / n;
            }
    }

    private static byte Nearest(IReadOnlyList<Rgb> colours, float r, float g, float b)
    {
        int best = 0;
        float bestD = float.MaxValue;
        for (int i = 0; i < 32 && i < colours.Count; i++)
        {
            var c = colours[i];
            float dr = c.R - r, dg = c.G - g, db = c.B - b;
            float d = dr * dr * 0.3f + dg * dg * 0.59f + db * db * 0.11f;
            if (d < bestD)
            {
                bestD = d;
                best = i;
            }
        }
        return (byte)best;
    }
}
