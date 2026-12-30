using System.Numerics;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Presentation;
using Raylib_cs;

namespace Colonization.App.Windowed;

/// <summary>
/// Widescreen: smooth side areas beside a centred 320-wide screen (<see cref="SceneHost.Backdrop"/>), drawn over the
/// frame's own 1× dithered backdrop — the centre's edge columns mirrored outwards, Gaussian-blurred on the GPU and
/// darkened towards the window edge. Same look as the web client's js/backdrop.js.
/// </summary>
internal sealed class BackdropPresenter : IDisposable
{
    private const int WorkScale = 2;       // work pixels per game pixel
    private const float Sigma = 9f * WorkScale;

    private const string BlurShader = """
        #version 330
        in vec2 fragTexCoord;
        in vec4 fragColor;
        uniform sampler2D texture0;
        uniform vec2 texelStep;
        uniform float sigma;
        out vec4 finalColor;
        void main() {
            int r = int(ceil(sigma * 3.0));
            vec3 sum = vec3(0.0);
            float total = 0.0;
            for (int i = -r; i <= r; i++) {
                float w = exp(-float(i * i) / (2.0 * sigma * sigma));
                sum += texture(texture0, fragTexCoord + texelStep * float(i)).rgb * w;
                total += w;
            }
            finalColor = vec4(sum / total, 1.0);
        }
        """;

    private Shader? _shader;
    private int _stepLoc, _sigmaLoc;
    private bool _failed;
    private readonly Side _left = new(), _right = new();
    private Rect? _view;
    private int _screenWidth;

    private sealed class Side
    {
        public RenderTexture2D? A, B;
        public int W;
    }

    /// <summary>Blurs the side areas from <paramref name="screen"/> (the 1× frame, W×200; call before BeginDrawing).
    /// <paramref name="view"/> null: nothing to draw.</summary>
    public void Prepare(Texture2D screen, Rect? view)
    {
        _view = view;
        _screenWidth = screen.Width;
        if (view is not { } v || _failed) return;
        if (_shader == null)
        {
            var shader = Raylib.LoadShaderFromMemory(null, BlurShader);
            if (!Raylib.IsShaderValid(shader))
            {
                Console.Error.WriteLine("Widescreen backdrop shader unavailable; showing the frame's own backdrop.");
                _failed = true;
                _view = null;
                return;
            }
            _shader = shader;
            _stepLoc = Raylib.GetShaderLocation(shader, "texelStep");
            _sigmaLoc = Raylib.GetShaderLocation(shader, "sigma");
        }
        Blur(screen, _left, v.X, new Rectangle(v.X, 0, -v.X, Surface.ScreenHeight));
        int rw = screen.Width - v.Right;
        Blur(screen, _right, rw, new Rectangle(v.Right - rw, 0, -rw, Surface.ScreenHeight));
    }

    private void Blur(Texture2D screen, Side side, int width, Rectangle source)
    {
        if (width <= 0) return;
        int w = width * WorkScale, h = Surface.ScreenHeight * WorkScale;
        if (side.A == null || side.W != w)
        {
            Release(side);
            side.A = Target(w, h);
            side.B = Target(w, h);
            side.W = w;
        }
        var a = side.A.Value;
        var b = side.B!.Value;
        var full = new Rectangle(0, 0, w, h);
        // Mirrored centre columns (a negative source width flips them), the seam column on the inner edge.
        Raylib.BeginTextureMode(a);
        Raylib.DrawTexturePro(screen, source, full, Vector2.Zero, 0, Color.White);
        Raylib.EndTextureMode();
        var shader = _shader!.Value;
        Raylib.SetShaderValue(shader, _sigmaLoc, Sigma, ShaderUniformDataType.Float);
        Pass(shader, a, b, new Vector2(1f / w, 0), full);
        Pass(shader, b, a, new Vector2(0, 1f / h), full);
    }

    private void Pass(Shader shader, RenderTexture2D from, RenderTexture2D to, Vector2 step, Rectangle full)
    {
        Raylib.SetShaderValue(shader, _stepLoc, step, ShaderUniformDataType.Vec2);
        Raylib.BeginTextureMode(to);
        Raylib.BeginShaderMode(shader);
        // Render textures are stored bottom-up: a negative source height keeps every pass upright.
        Raylib.DrawTexturePro(from.Texture, new Rectangle(0, 0, full.Width, -full.Height), full, Vector2.Zero, 0, Color.White);
        Raylib.EndShaderMode();
        Raylib.EndTextureMode();
    }

    private static RenderTexture2D Target(int w, int h)
    {
        var rt = Raylib.LoadRenderTexture(w, h);
        Raylib.SetTextureFilter(rt.Texture, TextureFilter.Bilinear);
        Raylib.SetTextureWrap(rt.Texture, TextureWrap.Clamp);
        return rt;
    }

    /// <summary>Draws the blurred sides into the viewport's side areas (inside BeginDrawing, after the frame).</summary>
    public void Draw(Viewport viewport, Vector2 dpi)
    {
        if (_view is not { } v || _failed || viewport.Dest.IsEmpty || _screenWidth <= 0) return;
        var d = viewport.Dest;
        double perGame = d.Width / (double)_screenWidth;
        float left = (float)Math.Round(v.X * perGame), right = (float)Math.Round(v.Right * perGame);
        DrawSide(_left, d.X, d.Y, left, d.Height, dpi, outerLeft: true);
        DrawSide(_right, d.X + right, d.Y, d.Width - right, d.Height, dpi, outerLeft: false);
    }

    private static void DrawSide(Side side, float x, float y, float w, float h, Vector2 dpi, bool outerLeft)
    {
        if (side.A is not { } a || w <= 0) return;
        var dest = new Rectangle(x / dpi.X, y / dpi.Y, w / dpi.X, h / dpi.Y);
        Raylib.DrawTexturePro(a.Texture, new Rectangle(0, 0, a.Texture.Width, -a.Texture.Height), dest, Vector2.Zero, 0, Color.White);
        // Darken, more towards the window edge (vignette).
        var inner = new Color(0, 0, 0, 107);
        var outer = new Color(0, 0, 0, 184);
        Raylib.DrawRectangleGradientH((int)Math.Floor(dest.X), (int)Math.Floor(dest.Y), (int)Math.Ceiling(dest.Width), (int)Math.Ceiling(dest.Height),
            outerLeft ? outer : inner, outerLeft ? inner : outer);
    }

    private static void Release(Side side)
    {
        if (side.A is { } a) Raylib.UnloadRenderTexture(a);
        if (side.B is { } b) Raylib.UnloadRenderTexture(b);
        side.A = side.B = null;
    }

    public void Dispose()
    {
        Release(_left);
        Release(_right);
        if (_shader is { } s) Raylib.UnloadShader(s);
        _shader = null;
    }
}
