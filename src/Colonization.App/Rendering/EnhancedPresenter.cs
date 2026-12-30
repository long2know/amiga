using System.Numerics;
using Colonization.Game.Engine.Presentation;
using Raylib_cs;

namespace Colonization.App.Rendering;

/// <summary>
/// Shows <see cref="EnhancedFrameRenderer"/> output in the Raylib window: the HD frame goes into a texture that is
/// drawn 1:1 into the viewport: the draw list is rendered at the viewport's device-pixel size (fractional scale =
/// viewport width / logical screen width; --hd-scale caps it).
/// </summary>
internal sealed class EnhancedPresenter : IDisposable
{
    private readonly EnhancedFrameRenderer _frames;
    private readonly double _maxScale;
    private Texture2D? _texture;

    public EnhancedPresenter(EnhancedFrameRenderer frames, double maxScale)
    {
        _frames = frames;
        _maxScale = maxScale;
    }

    /// <summary>Re-renders when needed and uploads (call before BeginDrawing).</summary>
    public void Prepare(Viewport viewport, int logicalWidth)
    {
        if (viewport.Dest.IsEmpty || logicalWidth <= 0) return;
        double scale = (double)viewport.Dest.Width / logicalWidth;
        if (_maxScale > 0) scale = Math.Min(scale, _maxScale);
        _frames.SetScale(scale);
        bool changed = _frames.Update();
        if (_texture is { } t && (t.Width != _frames.Width || t.Height != _frames.Height))
        {
            Raylib.UnloadTexture(t);
            _texture = null;
        }
        if (_texture == null)
        {
            var image = Raylib.GenImageColor(_frames.Width, _frames.Height, Color.Black);
            var tex = Raylib.LoadTextureFromImage(image);
            Raylib.UnloadImage(image);
            Raylib.SetTextureFilter(tex, TextureFilter.Bilinear);
            _texture = tex;
            changed = true;
        }
        if (changed && _frames.Width > 0 && _frames.Pixels.Length == _frames.Width * _frames.Height)
            Raylib.UpdateTexture<uint>(_texture.Value, _frames.Pixels);
    }

    public void Draw(Viewport viewport, Vector2 dpi)
    {
        var d = viewport.Dest;
        if (d.IsEmpty || _texture is not { } tex) return;
        var dest = new Rectangle(d.X / dpi.X, d.Y / dpi.Y, d.Width / dpi.X, d.Height / dpi.Y);
        Raylib.DrawTexturePro(tex, new Rectangle(0, 0, tex.Width, tex.Height), dest, Vector2.Zero, 0, Color.White);
    }

    public void Dispose()
    {
        if (_texture is { } t) Raylib.UnloadTexture(t);
        _texture = null;
    }
}
