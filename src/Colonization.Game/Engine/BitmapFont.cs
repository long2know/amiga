using Colonization.Formats.Graphics;

namespace Colonization.Game.Engine;

/// <summary>Renders text with an original Amiga diskfont (fonttiny 6/8, fontintr 9).</summary>
public sealed class BitmapFont
{
    private readonly AmigaFont _font;
    private readonly Dictionary<int, AmigaGlyph> _glyphs;
    private readonly AmigaGlyph _missing;

    public BitmapFont(AmigaFont font, string? key = null)
    {
        _font = font;
        Key = key ?? $"font:{Path.GetFileNameWithoutExtension(font.Name)}/{font.YSize}";
        _glyphs = font.Glyphs.Where(g => g.Code >= 0).ToDictionary(g => g.Code);
        _missing = font.Glyphs[^1];
    }

    public string Name => _font.Name;
    /// <summary>HD pack key, e.g. <c>font:fonttiny/8</c>.</summary>
    public string Key { get; }
    public AmigaFont Source => _font;
    public int Height => _font.YSize;
    public int Baseline => _font.Baseline;

    private AmigaGlyph Glyph(char c) => _glyphs.TryGetValue(c, out var g) ? g : _missing;

    /// <summary>Pixel advance of one character (graphics.library TextLength semantics).</summary>
    public int Advance(char c) => _font.Proportional ? Glyph(c).Spacing + Glyph(c).Kerning : _font.XSize;

    public int Measure(ReadOnlySpan<char> text)
    {
        int w = 0;
        foreach (char c in text) w += Advance(c);
        return w;
    }

    /// <summary>Draws text with its top-left at (x,y); returns the x after the last glyph.</summary>
    public int Draw(Surface s, ReadOnlySpan<char> text, int x, int y, byte color)
    {
        using var _ = s.RecordText(this, text, x, y, color);
        foreach (char c in text)
        {
            var g = Glyph(c);
            int gx = x + (_font.Proportional ? g.Kerning : 0);
            for (int row = 0; row < _font.YSize; row++)
                for (int b = 0; b < g.BitWidth; b++)
                    if (_font.Strike[g.BitOffset + b, row] != 0) s.SetPixel(gx + b, y + row, color);
            x += Advance(c);
        }
        return x;
    }

    /// <summary>Calls <paramref name="plot"/> for every pixel <see cref="Draw"/> would set (unclipped).</summary>
    public void Rasterize(ReadOnlySpan<char> text, int x, int y, Action<int, int> plot)
    {
        foreach (char c in text)
        {
            var g = Glyph(c);
            int gx = x + (_font.Proportional ? g.Kerning : 0);
            for (int row = 0; row < _font.YSize; row++)
                for (int b = 0; b < g.BitWidth; b++)
                    if (_font.Strike[g.BitOffset + b, row] != 0) plot(gx + b, y + row);
            x += Advance(c);
        }
    }

    /// <summary>Horizontal extent [min, max) of the pixels <see cref="Draw"/> can touch, relative to x.</summary>
    public (int Min, int Max) Extent(ReadOnlySpan<char> text)
    {
        int x = 0, min = 0, max = 0;
        foreach (char c in text)
        {
            var g = Glyph(c);
            int gx = x + (_font.Proportional ? g.Kerning : 0);
            min = Math.Min(min, gx);
            max = Math.Max(max, gx + g.BitWidth);
            x += Advance(c);
        }
        return (min, Math.Max(max, x));
    }
}
