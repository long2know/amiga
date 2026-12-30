using System.Numerics;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Presentation;
using Raylib_cs;

namespace Colonization.App.Windowed;

/// <summary>
/// Draws the screen texture (320×200, or W×200 in the widescreen layout) into the window according to a <see cref="Viewport"/>:
/// nearest-neighbour for whole-number scales; otherwise sharp-bilinear — a nearest-neighbour prescale
/// by whole factors into a render texture, then bilinear filtering down to the destination, so pixels
/// stay crisp and only their borders are blended.
/// </summary>
internal sealed class SharpBilinearPresenter : IDisposable
{
    private RenderTexture2D? _target;
    private int _px, _py;

    /// <summary>Renders the prescaled image (call before BeginDrawing).</summary>
    public void Prepare(Texture2D screen, Viewport viewport)
    {
        if (viewport.Mode != ScaleMode.SharpBilinear || viewport.Dest.IsEmpty) return;
        int gw = screen.Width, gh = screen.Height;
        if (_target == null || _px != viewport.PrescaleX || _py != viewport.PrescaleY || _target.Value.Texture.Width != gw * viewport.PrescaleX)
        {
            if (_target is { } old) Raylib.UnloadRenderTexture(old);
            _px = viewport.PrescaleX;
            _py = viewport.PrescaleY;
            var rt = Raylib.LoadRenderTexture(gw * _px, gh * _py);
            Raylib.SetTextureFilter(rt.Texture, TextureFilter.Bilinear);
            _target = rt;
        }
        Raylib.BeginTextureMode(_target.Value);
        Raylib.ClearBackground(Color.Black);
        Raylib.DrawTexturePro(screen, Source(screen), new Rectangle(0, 0, gw * _px, gh * _py),
            Vector2.Zero, 0, Color.White);
        Raylib.EndTextureMode();
    }

    /// <summary>Draws into the current frame; <paramref name="dpi"/> converts physical pixels to Raylib's logical units.</summary>
    public void Draw(Texture2D screen, Viewport viewport, Vector2 dpi)
    {
        var d = viewport.Dest;
        if (d.IsEmpty) return;
        var dest = new Rectangle(d.X / dpi.X, d.Y / dpi.Y, d.Width / dpi.X, d.Height / dpi.Y);
        if (viewport.Mode == ScaleMode.Integer || _target == null)
        {
            Raylib.DrawTexturePro(screen, Source(screen), dest, Vector2.Zero, 0, Color.White);
            return;
        }
        var tex = _target.Value.Texture;
        // Render textures are stored bottom-up: flip vertically with a negative source height.
        Raylib.DrawTexturePro(tex, new Rectangle(0, 0, tex.Width, -tex.Height), dest, Vector2.Zero, 0, Color.White);
    }

    private static Rectangle Source(Texture2D screen) => new(0, 0, screen.Width, screen.Height);

    public void Dispose()
    {
        if (_target is { } t) Raylib.UnloadRenderTexture(t);
        _target = null;
    }
}
