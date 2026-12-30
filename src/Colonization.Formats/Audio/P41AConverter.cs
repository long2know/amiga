// P41A -> ProTracker conversion adapted from libxmp ProWizard "p40.c":
//   Copyright (C) 1997 Asle / ReDoX, (C) 2007 Claudio Matsuoka, modified 2021/2023 by Alice Rowan.
//   MIT licence: Permission is hereby granted, free of charge, to any person obtaining a copy of this
//   software ... THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND.
using System.Text;
using Colonization.Formats.IO;

namespace Colonization.Formats.Audio;

public sealed record P41ASample(int Address, int LengthBytes, int LoopAddress, int LoopLengthWords, int FineTune, int Volume);

/// <summary>
/// "The Player 4.1A" packed module (all Col*.mod files; the replay routine is Snd.bin).
/// <code>
/// "P41A" u8 realPatterns u8 positions u8 samples u8 0
/// u32 trackDataOffset, trackTableOffset, sampleDataOffset   (relative to byte 4)
/// samples × { u32 addr; u16 lenWords; u32 loopAddr; u16 loopLenWords; u8 0; u8 volume; u16 finetune×74 }
/// track table: positions × 4 × u16 (track offsets in track data)
/// track data: 4-byte events {note*2|smpHi, smpLo&lt;&lt;4|fx, param, skip/repeat} with 0x80 back-references
/// </code>
/// </summary>
public static class P41AConverter
{
    private static readonly int[] Periods =
    [
        0,
        856, 808, 762, 720, 678, 640, 604, 570, 538, 508, 480, 453,
        428, 404, 381, 360, 339, 320, 302, 285, 269, 254, 240, 226,
        214, 202, 190, 180, 170, 160, 151, 143, 135, 127, 120, 113,
    ];

    public static bool IsP41A(ReadOnlySpan<byte> d) => d.Length > 20 && d[..4].SequenceEqual("P41A"u8);

    /// <summary>Converts to a standard 4-channel 31-sample "M.K." ProTracker module.</summary>
    public static byte[] ToProTracker(ReadOnlySpan<byte> d, string title = "")
    {
        if (!IsP41A(d)) throw new InvalidDataException("Not a P41A module.");
        int len = d[5], nsmp = d[6];
        if (len >= 128 || nsmp > 31) throw new InvalidDataException("Invalid P41A header.");
        int trkdat = (int)BigEndian.U32(d, 8) + 4;
        int trktab = (int)BigEndian.U32(d, 12) + 4;
        int smpofs = (int)BigEndian.U32(d, 16) + 4;

        var samples = new P41ASample[nsmp];
        int p = 20;
        for (int i = 0; i < nsmp; i++, p += 16)
        {
            samples[i] = new P41ASample(
                Address: (int)BigEndian.U32(d, p),
                LengthBytes: BigEndian.U16(d, p + 4) * 2,
                LoopAddress: (int)BigEndian.U32(d, p + 6),
                LoopLengthWords: BigEndian.U16(d, p + 10),
                Volume: d[p + 13],
                FineTune: BigEndian.I16(d, p + 14) / 74);
        }

        using var o = new MemoryStream();
        var t = new byte[20];
        Encoding.ASCII.GetBytes(title.Length > 20 ? title[..20] : title).CopyTo(t, 0);
        o.Write(t);
        for (int i = 0; i < 31; i++)
        {
            o.Write(new byte[22]);
            if (i < nsmp)
            {
                var s = samples[i];
                BigEndian.Write16(o, s.LengthBytes / 2);
                o.WriteByte((byte)(s.FineTune & 0x0F));
                o.WriteByte((byte)s.Volume);
                BigEndian.Write16(o, (s.LoopAddress - s.Address) / 2);
                BigEndian.Write16(o, Math.Max(1, s.LoopLengthWords));
            }
            else
            {
                o.Write([0, 0, 0, 0, 0, 0, 0, 1]);
            }
        }
        o.WriteByte((byte)len);
        o.WriteByte(0x7F);
        for (int i = 0; i < 128; i++) o.WriteByte((byte)(i < len ? i : 0));
        o.Write("M.K."u8);

        // Each position has its own 4 tracks, so each position becomes one pattern.
        var pattern = new byte[1024];
        for (int pos = 0; pos < len; pos++)
        {
            Array.Clear(pattern);
            for (int ch = 0; ch < 4; ch++)
            {
                int addr = BigEndian.U16(d, trktab + (pos * 4 + ch) * 2) + trkdat;
                DecodeTrack(d, addr, trkdat, pattern, ch);
            }
            o.Write(pattern);
        }
        foreach (var s in samples)
        {
            int start = smpofs + s.Address;
            int n = Math.Clamp(d.Length - start, 0, s.LengthBytes);
            o.Write(d.Slice(start, n));
            if (n < s.LengthBytes) o.Write(new byte[s.LengthBytes - n]);
        }
        return o.ToArray();
    }

    private static void DecodeTrack(ReadOnlySpan<byte> d, int addr, int trkdat, byte[] pattern, int ch)
    {
        int rp = addr;
        for (int k = 0; k < 64; k++)
        {
            byte c1 = d[rp], c2 = d[rp + 1], c3 = d[rp + 2], c4 = d[rp + 3];
            rp += 4;
            if (c1 != 0x80)
            {
                k = Emit(pattern, ch, k, c1, c2, c3, c4);
                continue;
            }
            // Back-reference: replay (c2 + 1) events from trackData + (c3<<8 | c4).
            int bp = (c3 << 8) + c4 + trkdat;
            for (int c = 0; c <= c2 && k < 64; c++)
            {
                byte e1 = d[bp], e2 = d[bp + 1], e3 = d[bp + 2], e4 = d[bp + 3];
                bp += 4;
                k = Emit(pattern, ch, k, e1, e2, e3, e4) + 1;
            }
            k--;
        }
    }

    // Writes the event at row k; c4 1..127 skips that many empty rows, >=128 repeats the event (256-c4) times.
    private static int Emit(byte[] pattern, int ch, int k, byte c1, byte c2, byte c3, byte c4)
    {
        SetEvent(pattern, ch, k, c1, c2, c3);
        if (c4 > 0 && c4 < 0x80) k += c4;
        if (c4 > 0x7F)
        {
            k++;
            for (int l = 256; l > c4 && k < 64; l--, k++) SetEvent(pattern, ch, k, c1, c2, c3);
            k--;
        }
        return k;
    }

    private static void SetEvent(byte[] pattern, int ch, int row, byte c1, byte c2, byte c3)
    {
        if (row >= 64) return;
        int note = (c1 & 0x7F) / 2;
        if (note >= Periods.Length) { c1 = c2 = c3 = 0; note = 0; }
        int period = Periods[note];
        int x = row * 16 + ch * 4;
        pattern[x] = (byte)(((c1 << 4) & 0x10) | (period >> 8));
        pattern[x + 1] = (byte)period;
        int fx = c2 & 0x0F;
        if (fx == 0x08) c2 -= 0x08; // The Player uses 8xx internally; ProTracker 8xx (pan) is dropped.
        pattern[x + 2] = c2;
        if (fx is 0x05 or 0x06 or 0x0A) c3 = c3 > 0x7F ? (byte)((c3 << 4) & 0xF0) : c3; // signed slide -> up nibble
        pattern[x + 3] = c3;
    }
}
