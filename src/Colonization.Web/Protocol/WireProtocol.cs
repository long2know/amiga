namespace Colonization.Web.Protocol;

/// <summary>Message type bytes of the binary WebSocket protocol (docs/WEB.md). Little-endian throughout.</summary>
public static class WireProtocol
{
    public const int Version = 1;

    // Server → client (binary).
    public const byte Frame = 0x01;
    public const byte Audio = 0x02;
    /// <summary>Enhanced display mode: one frame as a draw list (<see cref="DrawListEncoder"/>).</summary>
    public const byte DrawList = 0x03;

    // Client → server (binary).
    public const byte Pointer = 0x10;
    public const byte Key = 0x11;
    public const byte Text = 0x12;
    public const byte Zoom = 0x13;
    public const byte Ack = 0x14;
    public const byte KeyframeRequest = 0x15;
    public const byte Scroll = 0x16;
    /// <summary>u16 game key code (<see cref="Colonization.Game.Engine.GameKeys"/>) from an on-screen button.</summary>
    public const byte Action = 0x17;
    /// <summary>u8 index, u32 list id: a choice button of the published <c>choices</c> list.</summary>
    public const byte Choice = 0x18;
    /// <summary>u8 display mode: 0 indexed pixel frames (default), 1 draw lists (Enhanced).</summary>
    public const byte Display = 0x19;
    /// <summary>u16 logical screen width the client wants (widescreen; 320 = classic). The server clamps it to
    /// 320..<see cref="Colonization.Game.Engine.WideScreen.MaxWidth"/> and answers with a <c>screen</c> message.</summary>
    public const byte Screen = 0x1A;

    /// <summary>Largest client message accepted (bytes).</summary>
    public const int MaxClientMessage = 1024;

    // Frame flags.
    public const byte FrameKeyframe = 1;
    public const byte FramePalette = 2;
}

public enum FrameEncoding : byte
{
    Raw = 0,
    /// <summary>Byte RLE: c &lt; 0x80 → c+1 literal bytes follow; c ≥ 0x80 → next byte repeated c−0x80+3 times.</summary>
    Rle = 1,
    /// <summary>zlib stream (RFC 1950), decoded in browsers by DecompressionStream("deflate").</summary>
    Deflate = 2,
}

public enum AudioCodec : byte
{
    Pcm16 = 0,
    ImaAdpcm = 1,
    Silence = 2,
}
