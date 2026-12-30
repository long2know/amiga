using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Rendering;

namespace Colonization.Web.Protocol;

/// <summary>
/// Encodes per-frame draw lists for the Enhanced display mode (DRAWLIST, docs/WEB.md). Stateful per connection:
/// asset definitions (indexed pixels + key of each image, baked palettes, bitmap fonts) are sent once and then
/// referenced by id; the command stream is delta-coded against the previous list (runs of unchanged commands become
/// a single REUSE record); the body is zlib-compressed. Raw (untagged) images are evicted beyond
/// <see cref="RawBudget"/> bytes with FREE records so client memory stays bounded.
/// </summary>
public sealed class DrawListEncoder
{
    public const byte DefImage = 1, DefPalette = 2, DefFont = 3;
    public const byte RecordReuse = 0xFF;
    public const byte FlagReset = 1, FlagPalette = 2;
    public const int RawBudget = 4 << 20;

    private readonly Func<string, Palette?> _bakedPalette;
    private readonly Dictionary<IndexedImage, int> _tagged = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<ulong, RawEntry> _raw = [];
    private readonly Dictionary<BitmapFont, int> _fonts = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Palette, int> _palettes = new(ReferenceEqualityComparer.Instance);
    private readonly List<int> _free = [];
    private List<byte[]> _previous = [];
    private Dictionary<ulong, List<int>> _previousIndex = [];
    private readonly Rgb[] _lastPalette = new Rgb[Palette.Size];
    private bool _reset = true;
    private int _nextImage = 1, _nextFont = 1, _nextPalette;
    private long _rawBytes;
    private long _frame;

    private sealed class RawEntry(int id, int size)
    {
        public readonly int Id = id, Size = size;
        public long LastUsed;
    }

    public DrawListEncoder(Func<string, Palette?> bakedPalette) => _bakedPalette = bakedPalette;

    public uint Sequence { get; private set; }
    /// <summary>Bytes of the last message before compression (statistics).</summary>
    public int LastRawSize { get; private set; }

    /// <summary>Forgets everything the client has: the next message carries the reset flag and all definitions.</summary>
    public void Reset()
    {
        _tagged.Clear(); _raw.Clear(); _fonts.Clear(); _palettes.Clear(); _free.Clear();
        _previous = []; _previousIndex = [];
        _rawBytes = 0; _nextImage = 1; _nextFont = 1; _nextPalette = 0;
        _reset = true;
    }

    public byte[] Encode(DrawList list)
    {
        _frame++;
        var defs = new MemoryStream();
        var defsW = new BinaryWriter(defs);
        int defCount = 0;
        var chunks = new List<byte[]>(list.Commands.Count);
        foreach (var c in list.Commands) chunks.Add(Command(c, defsW, ref defCount));

        var body = new MemoryStream();
        var w = new BinaryWriter(body);
        bool sendPalette = _reset || list.Palette != null && !list.Palette.Colors.AsSpan().SequenceEqual(_lastPalette);
        if (sendPalette && list.Palette != null)
        {
            foreach (var c in list.Palette.Colors) { w.Write(c.R); w.Write(c.G); w.Write(c.B); }
            list.Palette.Colors.CopyTo(_lastPalette, 0);
        }
        else sendPalette = false;
        w.Write((ushort)list.Width);
        w.Write((ushort)list.Height);
        w.Write((ushort)defCount);
        defs.WriteTo(body);
        Evict();
        w.Write((ushort)_free.Count);
        foreach (int id in _free) w.Write((ushort)id);
        _free.Clear();

        // Delta: runs of commands identical to a run of the previous list become REUSE(start, count).
        var records = new MemoryStream();
        int nRecords = 0;
        Span<byte> b = stackalloc byte[4];
        for (int i = 0; i < chunks.Count;)
        {
            int bestStart = -1, bestLen = 0;
            if (_previousIndex.TryGetValue(Hash(chunks[i]), out var starts))
                foreach (int j in starts)
                {
                    int k = 0;
                    while (i + k < chunks.Count && j + k < _previous.Count && chunks[i + k].AsSpan().SequenceEqual(_previous[j + k])) k++;
                    if (k > bestLen) { bestLen = k; bestStart = j; }
                    if (k > 64) break;
                }
            if (bestLen > 0 && bestStart <= ushort.MaxValue && (bestLen > 1 || chunks[i].Length > 5))
            {
                bestLen = Math.Min(bestLen, ushort.MaxValue);
                records.WriteByte(RecordReuse);
                BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)bestStart);
                BinaryPrimitives.WriteUInt16LittleEndian(b[2..], (ushort)bestLen);
                records.Write(b);
                i += bestLen;
            }
            else records.Write(chunks[i++]);
            nRecords++;
        }
        w.Write((ushort)nRecords);
        records.WriteTo(body);

        _previous = chunks;
        _previousIndex = [];
        for (int i = 0; i < chunks.Count; i++)
        {
            ulong h = Hash(chunks[i]);
            if (!_previousIndex.TryGetValue(h, out var l)) _previousIndex[h] = l = [];
            if (l.Count < 8) l.Add(i);
        }

        LastRawSize = (int)body.Length;
        var msg = new MemoryStream();
        msg.WriteByte(WireProtocol.DrawList);
        msg.WriteByte((byte)((_reset ? FlagReset : 0) | (sendPalette ? FlagPalette : 0)));
        Span<byte> seq = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(seq, ++Sequence);
        msg.Write(seq);
        using (var z = new ZLibStream(msg, CompressionLevel.Fastest, leaveOpen: true)) body.WriteTo(z);
        _reset = false;
        return msg.ToArray();
    }

    private void Evict()
    {
        if (_rawBytes <= RawBudget) return;
        foreach (var (key, e) in _raw.OrderBy(kv => kv.Value.LastUsed).ToList())
        {
            if (_rawBytes <= RawBudget / 2 || e.LastUsed == _frame) break;
            _raw.Remove(key);
            _rawBytes -= e.Size;
            _free.Add(e.Id);
        }
    }

    private int ImageId(IndexedImage img, BinaryWriter defs, ref int defCount)
    {
        var tag = AssetTags.Get(img);
        if (tag != null)
        {
            if (_tagged.TryGetValue(img, out int id)) return id;
            int pal = PaletteId(_bakedPalette(tag.SourceFile), defs, ref defCount);
            id = _tagged[img] = NewImageId();
            WriteImageDef(defs, id, tag.Key, pal, img);
            defCount++;
            return id;
        }
        ulong h = Hash(img.Pixels, (uint)img.Width << 16 | (uint)img.Height);
        if (_raw.TryGetValue(h, out var e))
        {
            e.LastUsed = _frame;
            return e.Id;
        }
        var ne = _raw[h] = new RawEntry(NewImageId(), img.Pixels.Length) { LastUsed = _frame };
        _rawBytes += ne.Size;
        // Untagged: key "" (sharp), or "~smooth" for generated smooth images (AssetTags.MarkSmooth).
        WriteImageDef(defs, ne.Id, AssetTags.IsSmooth(img) ? "~smooth" : "", 255, img);
        defCount++;
        return ne.Id;
    }

    private int NewImageId()
    {
        // Ids freed by eviction are reused (u16 space).
        if (_nextImage < ushort.MaxValue) return _nextImage++;
        var used = _tagged.Values.Concat(_raw.Values.Select(r => r.Id)).ToHashSet();
        for (int i = 1; i < ushort.MaxValue; i++) if (!used.Contains(i)) return i;
        throw new InvalidOperationException("Out of draw-list image ids.");
    }

    private static void WriteImageDef(BinaryWriter w, int id, string key, int pal, IndexedImage img)
    {
        w.Write(DefImage);
        w.Write((ushort)id);
        WriteString(w, key);
        w.Write((byte)pal);
        w.Write((ushort)img.Width);
        w.Write((ushort)img.Height);
        w.Write(img.Pixels);
    }

    private int PaletteId(Palette? p, BinaryWriter defs, ref int defCount)
    {
        if (p == null) return 255;
        if (_palettes.TryGetValue(p, out int id)) return id;
        if (_nextPalette >= 255) return 255;
        id = _palettes[p] = _nextPalette++;
        defs.Write(DefPalette);
        defs.Write((byte)id);
        foreach (var c in p.Colors) { defs.Write(c.R); defs.Write(c.G); defs.Write(c.B); }
        defCount++;
        return id;
    }

    private int FontId(BitmapFont f, BinaryWriter w, ref int defCount)
    {
        if (_fonts.TryGetValue(f, out int id)) return id;
        id = _fonts[f] = _nextFont++;
        int lo = f.Source.LoChar, hi = f.Source.HiChar;
        w.Write(DefFont);
        w.Write((ushort)id);
        WriteString(w, f.Key);
        w.Write((byte)f.Height);
        w.Write((byte)f.Baseline);
        w.Write((byte)lo);
        w.Write((byte)hi);
        // Glyphs lo..hi then the missing-character glyph: advance, left offset, width, rows of 0/1 bytes.
        for (int c = lo; c <= hi + 1; c++)
        {
            char ch = c <= hi ? (char)c : '\uFFFF';
            var on = new List<(int X, int Y)>();
            f.Rasterize(ch.ToString(), 0, 0, (x, y) => on.Add((x, y)));
            int x0 = on.Count == 0 ? 0 : on.Min(p => p.X), x1 = on.Count == 0 ? 0 : on.Max(p => p.X) + 1;
            w.Write((sbyte)f.Advance(ch));
            w.Write((sbyte)x0);
            w.Write((byte)(x1 - x0));
            var rows = new byte[(x1 - x0) * f.Height];
            foreach (var (x, y) in on)
                if (y >= 0 && y < f.Height) rows[y * (x1 - x0) + x - x0] = 1;
            w.Write(rows);
        }
        defCount++;
        return id;
    }

    private static void WriteString(BinaryWriter w, string s)
    {
        var b = Encoding.UTF8.GetBytes(s);
        w.Write((byte)Math.Min(b.Length, 255));
        w.Write(b, 0, Math.Min(b.Length, 255));
    }

    private byte[] Command(DrawCommand c, BinaryWriter defs, ref int defCount)
    {
        var ms = new MemoryStream(24);
        var w = new BinaryWriter(ms);
        WriteCommand(w, c, defs, ref defCount);
        return ms.ToArray();
    }

    private void WriteCommand(BinaryWriter w, DrawCommand c, BinaryWriter defs, ref int defCount)
    {
        w.Write((byte)c.Op);
        S(w, c.Clip.X, c.Clip.Y, c.Clip.W, c.Clip.H);
        switch (c.Op)
        {
            case DrawOp.Fill: S(w, c.X, c.Y, c.W, c.H); w.Write(c.Color); break;
            case DrawOp.Image:
                w.Write((ushort)ImageId(c.Image!, defs, ref defCount));
                S(w, c.X, c.Y);
                w.Write((byte)c.Div);
                if (c.Div > 1) S(w, c.W, c.H);
                w.Write(c.Remap != null);
                if (c.Remap != null) w.Write(c.Remap, 0, 32);
                break;
            case DrawOp.Solid: w.Write((ushort)ImageId(c.Image!, defs, ref defCount)); S(w, c.X, c.Y); w.Write(c.Color); break;
            case DrawOp.Text:
            {
                w.Write((ushort)FontId(c.Font!, defs, ref defCount));
                S(w, c.X, c.Y);
                w.Write(c.Color);
                string t = c.Text ?? "";
                w.Write((ushort)t.Length);
                foreach (char ch in t) w.Write((byte)(ch < 256 ? ch : '?'));
                break;
            }
            case DrawOp.Line: S(w, c.X, c.Y, c.X2, c.Y2); w.Write(c.Color); break;
            case DrawOp.Pixels:
                S(w, c.X, c.Y);
                w.Write((ushort)c.Points!.Length);
                foreach (int p in c.Points) w.Write(p);
                break;
            case DrawOp.Tiled: w.Write((ushort)ImageId(c.Image!, defs, ref defCount)); S(w, c.X, c.Y, c.W, c.H, c.X2, c.Y2); break;
            case DrawOp.Xor: S(w, c.X, c.Y, c.W, c.H); w.Write(c.Color); break;
            case DrawOp.Copy: w.Write((ushort)ImageId(c.Image!, defs, ref defCount)); S(w, c.X, c.Y, c.W, c.H, c.X2, c.Y2); break;
            case DrawOp.Magnify:
            {
                var sub = c.Sub!;
                S(w, c.X, c.Y, c.W, c.H);
                w.Write((ushort)sub.Width);
                w.Write((ushort)sub.Height);
                w.Write((ushort)sub.Commands.Count);
                foreach (var sc in sub.Commands) WriteCommand(w, sc, defs, ref defCount);
                break;
            }
            default: throw new InvalidOperationException($"Unknown draw op {c.Op}.");
        }
    }

    private static void S(BinaryWriter w, params ReadOnlySpan<int> v)
    {
        foreach (int x in v) w.Write((short)x);
    }

    private static ulong Hash(ReadOnlySpan<byte> data, ulong seed = 0)
    {
        ulong h = 14695981039346656037UL ^ seed;
        foreach (byte b in data) h = (h ^ b) * 1099511628211UL;
        return h;
    }
}
