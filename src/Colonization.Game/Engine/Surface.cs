using Colonization.Formats.Graphics;
using Colonization.Game.Engine.Rendering;

namespace Colonization.Game.Engine;

/// <summary>
/// Indexed-colour drawing surface (the Amiga screen is 320×200, 5 bitplanes / 32 colours).
/// All game rendering goes through surfaces; the host converts the screen surface with
/// <see cref="Palette"/> to RGBA each frame. Index <see cref="IndexedImage.Transparent"/> is never
/// written to the screen (it is the "skip" index for blits).
/// </summary>
public sealed class Surface
{
    public const int ScreenWidth = 320, ScreenHeight = 200;

    public IndexedImage Image { get; }
    public int Width => Image.Width;
    public int Height => Image.Height;

    /// <summary>Current clip rectangle (inclusive-exclusive), in the coordinates of the active view.</summary>
    public Rect Clip
    {
        get => _clip.Offset(-_ox, -_oy);
        set => _clip = _view.HasValue ? value.Offset(_ox, _oy).Intersect(_view.Value) : value;
    }

    private Rect _clip;
    // Widescreen: a 320×200 view inside a wider screen (see BeginView). Primitives take view coordinates and
    // translate them, so the recorder and the pixels always see physical screen coordinates.
    private int _ox, _oy;
    private Rect? _view;

    public Surface(int width = ScreenWidth, int height = ScreenHeight)
    {
        Image = new IndexedImage(width, height);
        _clip = new Rect(0, 0, width, height);
    }

    public Surface(IndexedImage image)
    {
        Image = image;
        _clip = new Rect(0, 0, image.Width, image.Height);
    }

    /// <summary>The active view rectangle in physical coordinates (the whole surface when no view is active).</summary>
    public Rect View => _view ?? Bounds;

    /// <summary>
    /// Widescreen: until the scope is disposed, drawing goes to the <paramref name="view"/> rectangle of this surface
    /// as if it were a surface of its own — coordinates are relative to its top-left corner and nothing is drawn
    /// outside it (the clip is reset to the view). Used to centre a 320×200 screen on a wider one.
    /// </summary>
    public ViewScope BeginView(Rect view)
    {
        var scope = new ViewScope(this, _ox, _oy, _view, _clip);
        view = view.Intersect(Bounds);
        _ox = view.X;
        _oy = view.Y;
        _view = view;
        _clip = view;
        return scope;
    }

    public readonly struct ViewScope : IDisposable
    {
        private readonly Surface? _s;
        private readonly int _ox, _oy;
        private readonly Rect? _view;
        private readonly Rect _clip;

        internal ViewScope(Surface s, int ox, int oy, Rect? view, Rect clip) => (_s, _ox, _oy, _view, _clip) = (s, ox, oy, view, clip);

        public void Dispose()
        {
            if (_s == null) return;
            (_s._ox, _s._oy, _s._view, _s._clip) = (_ox, _oy, _view, _clip);
        }
    }

    // ---- draw-list recording (Enhanced mode, docs/ENHANCED.md section B) -------------------------------------

    [ThreadStatic] private static int t_recordingScope;
    private int _suppress;

    internal SurfaceRecorder? Recorder { get; set; }

    /// <summary>True while this surface records a draw list.</summary>
    public bool IsRecording => Recorder != null;

    /// <summary>Starts recording the draw list that reproduces this surface's content (the current pixels become its base).</summary>
    public void EnableRecording() => Recorder ??= new SurfaceRecorder(this);

    public void DisableRecording() => Recorder = null;

    /// <summary>
    /// The draw list reproducing the current content. With <paramref name="repair"/> it is replayed and any pixel it
    /// does not reproduce (a write that bypassed the primitives) is appended as a raw patch, so the list is always exact.
    /// </summary>
    public DrawList? CaptureDrawList(bool repair = true) => Recorder?.Capture(repair);

    /// <summary>
    /// While a scope is open on this thread, every surface drawn to starts recording too (offscreen buffers that are
    /// later copied to a recording surface are then flattened into its list instead of becoming raw bitmaps).
    /// </summary>
    public static RecordingScope BeginRecordingScope()
    {
        t_recordingScope++;
        return default;
    }

    public readonly struct RecordingScope : IDisposable
    {
        public void Dispose() => t_recordingScope--;
    }

    /// <summary>Suppresses recording of the low-level writes of a primitive that recorded itself.</summary>
    public readonly struct Suppression : IDisposable
    {
        private readonly Surface? _s;
        internal Suppression(Surface s) { _s = s; s._suppress++; }
        public void Dispose() { if (_s != null) _s._suppress--; }
    }

    private SurfaceRecorder? Rec
    {
        get
        {
            if (_suppress > 0) return null;
            if (Recorder == null && t_recordingScope > 0) Recorder = new SurfaceRecorder(this);
            return Recorder;
        }
    }

    private Rect Bounds => new(0, 0, Width, Height);
    private Rect EffectiveClip => _clip.Intersect(Bounds);

    /// <summary>Records a text run (<see cref="BitmapFont.Draw"/>); the returned scope suppresses its per-pixel writes.</summary>
    public Suppression RecordText(BitmapFont font, ReadOnlySpan<char> text, int x, int y, byte color)
    {
        x += _ox; y += _oy;
        Rec?.Add(new DrawCommand { Op = DrawOp.Text, Clip = EffectiveClip, Font = font, Text = text.ToString(), X = x, Y = y, Color = color });
        return new Suppression(this);
    }

    // ---- primitives ---------------------------------------------------------------------------------------

    public void Clear(byte color)
    {
        if (_view is { } v)
        {
            using var _ = BeginView(Bounds);
            FillRect(v.X, v.Y, v.W, v.H, color);
            return;
        }
        Rec?.Reset(new DrawCommand { Op = DrawOp.Fill, Clip = Bounds, X = 0, Y = 0, W = Width, H = Height, Color = color });
        Array.Fill(Image.Pixels, color);
    }

    public void SetPixel(int x, int y, byte color)
    {
        x += _ox; y += _oy;
        if (color == IndexedImage.Transparent || !_clip.Contains(x, y)) return;
        Rec?.AddPixel(x, y, color);
        Image.Pixels[y * Width + x] = color;
    }

    public byte GetPixel(int x, int y) => Image.Pixels[(y + _oy) * Width + x + _ox];

    public void FillRect(int x, int y, int w, int h, byte color)
    {
        x += _ox; y += _oy;
        Rec?.Add(new DrawCommand { Op = DrawOp.Fill, Clip = EffectiveClip, X = x, Y = y, W = w, H = h, Color = color });
        var r = _clip.Intersect(new Rect(x, y, w, h));
        for (int yy = r.Y; yy < r.Bottom; yy++) Array.Fill(Image.Pixels, color, yy * Width + r.X, r.W);
    }

    public void HLine(int x, int y, int w, byte color) => FillRect(x, y, w, 1, color);
    public void VLine(int x, int y, int h, byte color) => FillRect(x, y, 1, h, color);

    public void DrawRect(int x, int y, int w, int h, byte color)
    {
        HLine(x, y, w, color); HLine(x, y + h - 1, w, color);
        VLine(x, y, h, color); VLine(x + w - 1, y, h, color);
    }

    /// <summary>Bresenham line (graphics.library Move/Draw equivalent).</summary>
    public void Line(int x0, int y0, int x1, int y1, byte color)
    {
        Rec?.Add(new DrawCommand { Op = DrawOp.Line, Clip = EffectiveClip, X = x0 + _ox, Y = y0 + _oy, X2 = x1 + _ox, Y2 = y1 + _oy, Color = color });
        using var _ = new Suppression(this);
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1, err = dx + dy;
        while (true)
        {
            SetPixel(x0, y0, color);
            if (x0 == x1 && y0 == y1) break;
            int e2 = 2 * err;
            if (e2 >= dy) { err += dy; x0 += sx; }
            if (e2 <= dx) { err += dx; y0 += sy; }
        }
    }

    /// <summary>Draws an image; transparent pixels are skipped. Optional remap translates indices (colour substitution).</summary>
    public void Blit(IndexedImage src, int dx, int dy, ReadOnlySpan<byte> remap = default)
    {
        dx += _ox; dy += _oy;
        Rec?.Add(new DrawCommand
        {
            Op = DrawOp.Image, Clip = EffectiveClip, Image = SurfaceRecorder.Stable(src), X = dx, Y = dy,
            Remap = SurfaceRecorder.CopyRemap(remap),
        });
        var r = _clip.Intersect(new Rect(dx, dy, src.Width, src.Height));
        for (int y = r.Y; y < r.Bottom; y++)
        {
            int so = (y - dy) * src.Width - dx, d = y * Width;
            for (int x = r.X; x < r.Right; x++)
            {
                byte p = src.Pixels[so + x];
                if (p == IndexedImage.Transparent) continue;
                Image.Pixels[d + x] = remap.IsEmpty ? p : remap[p];
            }
        }
    }

    /// <summary>Draws a sprite frame at its own (X,Y) offset relative to (x,y), as the original sprite routines do.</summary>
    public void DrawFrame(SpriteFrame f, int x, int y, ReadOnlySpan<byte> remap = default) => Blit(f.Image, x + f.X, y + f.Y, remap);

    /// <summary>
    /// Nearest-neighbour reduction: the <paramref name="w"/>×<paramref name="h"/> pixels (u,v) at (dx+u, dy+v) take
    /// <c>src[u·div, v·div]</c>; transparent pixels are skipped (the zoomed/half-size sprite blits).
    /// </summary>
    public void BlitReduced(IndexedImage src, int dx, int dy, int div, int w, int h)
    {
        w = Math.Min(w, (src.Width + div - 1) / div);
        h = Math.Min(h, (src.Height + div - 1) / div);
        if (w <= 0 || h <= 0) return;
        dx += _ox; dy += _oy;
        Rec?.Add(new DrawCommand { Op = DrawOp.Image, Clip = EffectiveClip, Image = SurfaceRecorder.Stable(src), X = dx, Y = dy, W = w, H = h, Div = div });
        var r = _clip.Intersect(new Rect(dx, dy, w, h));
        for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++)
            {
                byte p = src.Pixels[(y - dy) * div * src.Width + (x - dx) * div];
                if (p != IndexedImage.Transparent) Image.Pixels[y * Width + x] = p;
            }
    }

    /// <summary>Draws every non-transparent pixel of <paramref name="src"/> in a single colour (shadows, silhouettes).</summary>
    public void BlitSolid(IndexedImage src, int dx, int dy, byte color)
    {
        dx += _ox; dy += _oy;
        Rec?.Add(new DrawCommand { Op = DrawOp.Solid, Clip = EffectiveClip, Image = SurfaceRecorder.Stable(src), X = dx, Y = dy, Color = color });
        var r = _clip.Intersect(new Rect(dx, dy, src.Width, src.Height));
        for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++)
                if (src.Pixels[(y - dy) * src.Width + (x - dx)] != IndexedImage.Transparent) Image.Pixels[y * Width + x] = color;
    }

    /// <summary>Fills a rectangle (clipped) with <paramref name="tile"/> repeated from the surface origin; index 32 is skipped.</summary>
    public void FillTiled(IndexedImage tile, int x, int y, int w, int h) => FillTiled(tile, x, y, w, h, 0, 0);

    /// <summary><see cref="FillTiled(IndexedImage,int,int,int,int)"/> with the tiling origin at (ox,oy).</summary>
    public void FillTiled(IndexedImage tile, int x, int y, int w, int h, int ox, int oy)
    {
        x += _ox; y += _oy; ox += _ox; oy += _oy;
        Rec?.Add(new DrawCommand { Op = DrawOp.Tiled, Clip = EffectiveClip, Image = SurfaceRecorder.Stable(tile), X = x, Y = y, W = w, H = h, X2 = ox, Y2 = oy });
        var r = _clip.Intersect(new Rect(x, y, w, h));
        int tw = tile.Width, th = tile.Height;
        for (int yy = r.Y; yy < r.Bottom; yy++)
        {
            int row = ((yy - oy) % th + th) % th * tw;
            for (int xx = r.X; xx < r.Right; xx++)
            {
                byte p = tile.Pixels[row + ((xx - ox) % tw + tw) % tw];
                if (p != IndexedImage.Transparent) Image.Pixels[yy * Width + xx] = p;
            }
        }
    }

    /// <summary>Complements a rectangle (clipped): every index XOR <paramref name="mask"/> (Intuition COMPLEMENT highlight).</summary>
    public void XorRect(int x, int y, int w, int h, byte mask)
    {
        x += _ox; y += _oy;
        Rec?.Add(new DrawCommand { Op = DrawOp.Xor, Clip = EffectiveClip, X = x, Y = y, W = w, H = h, Color = mask });
        var r = _clip.Intersect(new Rect(x, y, w, h));
        for (int yy = r.Y; yy < r.Bottom; yy++)
            for (int xx = r.X; xx < r.Right; xx++)
            {
                byte p = (byte)(Image.Pixels[yy * Width + xx] ^ mask);
                if (p != IndexedImage.Transparent) Image.Pixels[yy * Width + xx] = p;
            }
    }

    /// <summary>
    /// Nearest-neighbour magnification of the whole <paramref name="src"/> surface into <paramref name="dest"/> (clipped;
    /// pixel (u,v) takes <c>src[u·srcW/destW, v·srcH/destH]</c>, index 32 skipped).
    /// </summary>
    public void BlitMagnified(Surface src, Rect dest)
    {
        if (dest.W <= 0 || dest.H <= 0) return;
        dest = dest.Offset(_ox, _oy);
        var rec = Rec;
        if (rec != null)
            rec.Add(new DrawCommand { Op = DrawOp.Magnify, Clip = EffectiveClip, X = dest.X, Y = dest.Y, W = dest.W, H = dest.H, Sub = src.SnapshotList() });
        var r = _clip.Intersect(dest);
        for (int y = r.Y; y < r.Bottom; y++)
            for (int x = r.X; x < r.Right; x++)
            {
                byte p = src.Image.Pixels[(y - dest.Y) * src.Height / dest.H * src.Width + (x - dest.X) * src.Width / dest.W];
                if (p != IndexedImage.Transparent) Image.Pixels[y * Width + x] = p;
            }
    }

    /// <summary>Opaque copy (all indices, clip ignored) of <paramref name="src"/>'s rectangle to (dx,dy).</summary>
    public void CopyImage(IndexedImage src, Rect srcRect, int dx, int dy)
    {
        var (s, d) = CopyRects(src.Width, src.Height, srcRect, dx, dy);
        if (d.W <= 0 || d.H <= 0) return;
        Rec?.Add(SurfaceRecorder.RawCopy(src, s, d));
        for (int y = 0; y < d.H; y++) Array.Copy(src.Pixels, (s.Y + y) * src.Width + s.X, Image.Pixels, (d.Y + y) * Width + d.X, d.W);
    }

    /// <summary>Opaque copy (clip ignored) of another surface's rectangle to (dx,dy).</summary>
    public void CopyRect(Surface src, Rect srcRect, int dx, int dy)
    {
        var (s, d) = CopyRects(src.Width, src.Height, srcRect, dx, dy);
        if (d.W <= 0 || d.H <= 0) return;
        Rec?.AddSurfaceCopy(src, s, d);
        for (int y = 0; y < d.H; y++) Array.Copy(src.Image.Pixels, (s.Y + y) * src.Width + s.X, Image.Pixels, (d.Y + y) * Width + d.X, d.W);
    }

    private (Rect Src, Rect Dest) CopyRects(int sw, int sh, Rect srcRect, int dx, int dy)
    {
        var s = srcRect.Intersect(new Rect(0, 0, sw, sh));
        dx += s.X - srcRect.X + _ox;
        dy += s.Y - srcRect.Y + _oy;
        var d = new Rect(dx, dy, s.W, s.H).Intersect(View);
        return (new Rect(s.X + d.X - dx, s.Y + d.Y - dy, d.W, d.H), d);
    }

    public void CopyFrom(Surface src)
    {
        if (src.Width == View.W)
        {
            CopyRect(src, new Rect(0, 0, src.Width, Math.Min(src.Height, Height)), 0, 0);
            return;
        }
        int n = Math.Min(src.Image.Pixels.Length, Image.Pixels.Length);
        Array.Copy(src.Image.Pixels, Image.Pixels, n);
        Rec?.AddRawRegion(this, new Rect(0, 0, Width, (n + Width - 1) / Width));
    }

    public Surface Crop(int x, int y, int w, int h)
    {
        x += _ox; y += _oy;
        var s = new Surface(w, h);
        for (int yy = 0; yy < h; yy++) Array.Copy(Image.Pixels, (y + yy) * Width + x, s.Image.Pixels, yy * w, w);
        if (Recorder != null || t_recordingScope > 0)
            s.Recorder = SurfaceRecorder.FromCrop(s, SnapshotList(), x, y);
        return s;
    }

    /// <summary>The list reproducing the current content (raw pixels when this surface does not record).</summary>
    internal DrawList SnapshotList() => Recorder?.Capture(repair: true) ?? SurfaceRecorder.RawList(this);
}

public readonly record struct Rect(int X, int Y, int W, int H)
{
    public int Right => X + W;
    public int Bottom => Y + H;
    public bool IsEmpty => W <= 0 || H <= 0;
    public bool Contains(int x, int y) => x >= X && y >= Y && x < Right && y < Bottom;
    public Rect Offset(int dx, int dy) => new(X + dx, Y + dy, W, H);

    public Rect Intersect(Rect o)
    {
        int x = Math.Max(X, o.X), y = Math.Max(Y, o.Y);
        int r = Math.Min(Right, o.Right), b = Math.Min(Bottom, o.Bottom);
        return r <= x || b <= y ? new Rect(x, y, 0, 0) : new Rect(x, y, r - x, b - y);
    }
}
