namespace Populous.Game;

public sealed record Sprite(int Width, int Height, uint[] Pixels)
{
    // Scale3x compares palette entries, including transparent zero (distinct from opaque
    // black). Adjacent ground tiles must retain their exact masks or gaps open at seams.
    internal Sprite Scale3x(bool keepMask = false)
    {
        int stride = Width * 3;
        var result = new uint[stride * Height * 3];
        for (int y = 0; y < Height; y++)
        {
            int row = y * Width, above = Math.Max(0, y - 1) * Width, below = Math.Min(Height - 1, y + 1) * Width;
            for (int x = 0; x < Width; x++)
            {
                uint e = Pixels[row + x];
                if (keepMask && e == 0) continue;
                int left = Math.Max(x - 1, 0), right = Math.Min(x + 1, Width - 1);
                uint a = Pixels[above + left], b = Pixels[above + x], c = Pixels[above + right];
                uint d = Pixels[row + left], f = Pixels[row + right];
                uint g = Pixels[below + left], h = Pixels[below + x], i = Pixels[below + right];
                bool edge = b != h && d != f;
                bool nw = edge && d == b && (!keepMask || b != 0);
                bool ne = edge && b == f && (!keepMask || b != 0);
                bool sw = edge && d == h && (!keepMask || h != 0);
                bool se = edge && h == f && (!keepMask || h != 0);
                int p = 3 * (y * stride + x);
                result[p] = nw ? d : e;
                result[p + 1] = (nw && e != c || ne && e != a) ? b : e;
                result[p + 2] = ne ? f : e;
                p += stride;
                result[p] = (nw && e != g || sw && e != a) ? d : e;
                result[p + 1] = e;
                result[p + 2] = (ne && e != i || se && e != c) ? f : e;
                p += stride;
                result[p] = sw ? d : e;
                result[p + 1] = (sw && e != i || se && e != g) ? h : e;
                result[p + 2] = se ? f : e;
            }
        }
        return new Sprite(stride, Height * 3, result);
    }
}

public sealed class Graphics
{
    // RGB4 table at $72f28, expanded to little-endian RGBA.
    private static ReadOnlySpan<uint> GamePalette =>
    [
        0xff000000, 0xff444444, 0xff666666, 0xff888888,
        0xffaaaaaa, 0xffcccccc, 0xff002266, 0xff004488,
        0xff0000aa, 0xff0066aa, 0xff00aaaa, 0xff00aa44,
        0xff008822, 0xff226622, 0xff884422, 0xffcc6622
    ];

    public uint[] Palette { get; } = GamePalette.ToArray();
    public Sprite[] Land { get; }
    public Sprite[] Sprites { get; }
    public Sprite[] Small { get; }
    public Sprite[] Font { get; }
    public Sprite Background { get; }

    public Graphics(byte[] land, byte[] sprites, byte[] small, byte[] font, byte[] background)
    {
        // LAND0..3: 96 bytes of rules, 16 minimap inks, 2-byte sprite set number.
        Land = Frames(land, 114, 70, 32, 24, 4);
        Sprites = Frames(sprites, 0, 147, 16, 16, 2);
        // spr_320.dat stores the left and right halves of each row separately ($6c56c).
        Small = Frames(small, 0, 13, 32, 32, 2);
        Font = Frames(font, 0, 110, 8, 8, 1); // ASCII minus 32
        Background = Screen(background, Palette);
    }

    internal Graphics(Graphics source)
    {
        Land = source.Land.Select((s, n) => s.Scale3x(keepMask: n <= 32 || n is 53 or 66)).ToArray();
        Sprites = source.Sprites.Select((s, n) => s.Scale3x(keepMask: n is 76 or 77)).ToArray();
        Small = source.Small.Select(s => s.Scale3x()).ToArray();
        Font = source.Font.Select(s => s.Scale3x()).ToArray();
        Background = source.Background.Scale3x();
    }

    public static Sprite Title(byte[] load) => Picture(load, 32);
    public static Sprite Portrait(byte[] lord) => Picture(lord, 16);
    public static Sprite Demo(byte[] demo) => Screen(demo, GamePalette);

    public static Sprite[] Mouths(byte[] mouths, byte[] lord)
    {
        // $6cc3e copies four six-byte planes per row. Frame 5 covers the eyes
        // at (128,75); the talking frames cover the mouth at (144,135).
        if (mouths.Length != 5040)
            throw new InvalidDataException("Expected six 48×35 patches in mouths.pic.");
        uint[] palette = ReadPalette(lord, 16);
        var patches = new Sprite[6];
        for (int i = 0; i < patches.Length; i++)
            patches[i] = Decode(mouths.AsSpan(i * 840, 840), 48, 35, 6, false, palette);
        return patches;
    }

    private static Sprite Picture(byte[] data, int colors)
    {
        uint[] palette = ReadPalette(data, colors);
        return Screen(data.AsSpan(0, data.Length - colors * 2), palette);
    }

    private static uint[] ReadPalette(byte[] data, int colors)
    {
        int size = colors == 32 ? 40000 : 32000;
        if (data.Length != size + colors * 2)
            throw new InvalidDataException($"Expected a 320×200 picture with a {colors}-color palette.");
        var palette = new uint[colors];
        var rgb = data.AsSpan(size);
        for (int i = 0; i < colors; i++)
        {
            uint red = (uint)rgb[i * 2] & 15;
            uint green = (uint)rgb[i * 2 + 1] >> 4;
            uint blue = (uint)rgb[i * 2 + 1] & 15;
            palette[i] = 0xff000000 | (red | green << 8 | blue << 16) * 17;
        }
        return palette;
    }

    private static Sprite Screen(ReadOnlySpan<byte> bytes, ReadOnlySpan<uint> palette)
    {
        if (bytes.Length != (palette.Length == 32 ? 40000 : 32000))
            throw new InvalidDataException("Expected a planar 320×200 picture.");
        return Decode(bytes, 320, 200, 8000, false, palette);
    }

    private Sprite[] Frames(byte[] bytes, int offset, int count, int width, int height, int planeBytes)
    {
        int stride = width * height / 8 * 5;
        if (bytes.Length != offset + stride * count)
            throw new InvalidDataException($"Expected {count} masked {width}×{height} frames.");

        var frames = new Sprite[count];
        for (int i = 0; i < count; i++)
            frames[i] = Decode(bytes.AsSpan(offset + i * stride, stride), width, height, planeBytes, true, Palette);
        return frames;
    }

    private static Sprite Decode(ReadOnlySpan<byte> data, int width, int height, int planeBytes, bool masked,
        ReadOnlySpan<uint> palette)
    {
        // Masked blits AND the destination with a keep mask, then OR four color planes.
        // A clear mask and color zero therefore paint opaque black.
        int planes = palette.Length == 32 ? 5 : 4;
        int groupBytes = planeBytes * (planes + (masked ? 1 : 0));
        var pixels = new uint[width * height];
        for (int i = 0; i < pixels.Length; i++)
        {
            int index = i / 8;
            int offset = index / planeBytes * groupBytes + index % planeBytes;
            int bit = 0x80 >> (i % 8);
            if (masked)
            {
                if ((data[offset] & bit) != 0)
                    continue;
                offset += planeBytes;
            }
            int color = 0;
            for (int plane = 0; plane < planes; plane++)
                if ((data[offset + plane * planeBytes] & bit) != 0)
                    color |= 1 << plane;
            pixels[i] = palette[color];
        }
        return new Sprite(width, height, pixels);
    }
}
