using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using Colonization.Formats.Graphics;
using Colonization.Web.Protocol;

namespace Colonization.Web.Sessions;

/// <summary>
/// One WebSocket attached to a session. The game loop only ever posts to it without blocking (bounded
/// audio queue dropping the oldest packet, a wake-up signal, latest-frame snapshot in the session); a
/// single sender task encodes and writes. Frames are diffed against what this client last received and
/// skipped while <see cref="WebHostSettings.MaxFramesInFlight"/> frames are unacknowledged, so a slow link
/// gets fewer, newer frames instead of a growing backlog.
/// </summary>
public sealed class SessionConnection
{
    private static readonly JsonSerializerOptions Json = JsonSerializerOptions.Web;

    private readonly WebSocket _socket;
    private readonly WebHostSettings _settings;
    private readonly TimeProvider _time;
    private readonly FrameEncoder _frames;
    private readonly AudioEncoder _audio;
    private readonly Channel<short[]> _audioQueue;
    private readonly ConcurrentQueue<string> _control = new();
    private readonly Channel<bool> _wake = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });
    private long _lastFrameVersion = -1;
    private long _lastDrawListVersion = -1;
    private DrawListEncoder? _drawLists;
    private volatile bool _wantDrawLists;
    private volatile bool _displayChanged;
    private bool _sendingDrawLists;
    private uint _acked;
    private long _lastAckMs;
    private volatile bool _keyframeRequested;
    private (WebSocketCloseStatus Status, string Reason)? _closeRequest;

    public SessionConnection(WebSocket socket, WebHostSettings settings, FrameEncoding encoding, AudioCodec codec, bool audioEnabled = true, TimeProvider? time = null)
    {
        AudioEnabled = audioEnabled;
        _socket = socket;
        _settings = settings;
        _time = time ?? TimeProvider.System;
        _frames = new FrameEncoder(encoding);
        _audio = new AudioEncoder(codec, settings.AudioSampleRate);
        _audioQueue = Channel.CreateBounded<short[]>(
            new BoundedChannelOptions(Math.Max(1, settings.AudioQueuePackets)) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            _ => Interlocked.Increment(ref _audioDropped));
        _lastAckMs = NowMs;
    }

    private long _framesSent, _framesDeferred, _audioSent, _audioDropped, _bytesSent;
    public long FramesSent => Interlocked.Read(ref _framesSent);
    public long FramesDeferred => Interlocked.Read(ref _framesDeferred);
    public long AudioPacketsSent => Interlocked.Read(ref _audioSent);
    public long AudioPacketsDropped => Interlocked.Read(ref _audioDropped);
    public long BytesSent => Interlocked.Read(ref _bytesSent);
    private long _drawListsSent, _drawListBytes;
    public long DrawListsSent => Interlocked.Read(ref _drawListsSent);
    public long DrawListBytes => Interlocked.Read(ref _drawListBytes);
    /// <summary>Whether the client asked for draw lists (Enhanced display mode).</summary>
    public bool DrawListsRequested => _wantDrawLists;
    public FrameEncoding FrameEncoding => _frames.Encoding;
    public AudioCodec AudioCodec => _audio.Codec;
    public bool CloseRequested => _closeRequest != null;

    private long NowMs => (long)_time.GetElapsedTime(0).TotalMilliseconds;

    public void Wake() => _wake.Writer.TryWrite(true);

    public bool AudioEnabled { get; }

    public void EnqueueAudio(short[] interleaved)
    {
        if (AudioEnabled) _audioQueue.Writer.TryWrite(interleaved);
    }

    public void EnqueueControl(object message)
    {
        _control.Enqueue(JsonSerializer.Serialize(message, Json));
        Wake();
    }

    /// <summary>Asks the sender to flush control messages and close the socket.</summary>
    public void Close(WebSocketCloseStatus status, string reason)
    {
        _closeRequest ??= (status, reason);
        Wake();
    }

    public void OnAck(uint seq)
    {
        if ((int)(seq - _acked) > 0) _acked = seq;
        Interlocked.Exchange(ref _lastAckMs, NowMs);
        Wake();
    }

    public void RequestKeyframe()
    {
        _keyframeRequested = true;
        Wake();
    }

    /// <summary>The client switched display mode (DISPLAY): draw lists (Enhanced) or indexed frames.</summary>
    public void SetDisplay(bool drawLists)
    {
        _wantDrawLists = drawLists;
        _displayChanged = true;
        Wake();
    }

    public async Task RunSenderAsync(GameSession session, CancellationToken ct)
    {
        var pixels = new byte[FrameEncoder.Width * FrameEncoder.Height];
        int width;
        var palette = new Rgb[Palette.Size];
        while (await _wake.Reader.WaitToReadAsync(ct))
        {
            _wake.Reader.TryRead(out _);
            while (_control.TryDequeue(out string? text))
                await SendAsync(Encoding.UTF8.GetBytes(text), WebSocketMessageType.Text, ct);
            if (_closeRequest is { } close)
            {
                if (_socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
                    await _socket.CloseOutputAsync(close.Status, close.Reason, ct);
                return;
            }
            while (_audioQueue.Reader.TryRead(out short[]? pcm))
            {
                await SendAsync(_audio.Encode(pcm), WebSocketMessageType.Binary, ct);
                Interlocked.Increment(ref _audioSent);
            }
            if (_displayChanged)
            {
                _displayChanged = false;
                // Draw lists start from scratch; pixel frames resume with a keyframe. The ack window restarts.
                _drawLists = null;
                _keyframeRequested = true;
                _lastDrawListVersion = -1;
                Interlocked.Exchange(ref _lastAckMs, NowMs);
            }
            bool drawLists = _wantDrawLists && session.PublishesDrawLists;
            if (drawLists != _sendingDrawLists)
            {
                _sendingDrawLists = drawLists;
                _acked = drawLists ? _drawLists?.Sequence ?? 0 : _frames.Sequence;
                if (!drawLists) _keyframeRequested = true;
            }
            if (drawLists)
            {
                await SendDrawListAsync(session, ct);
                continue;
            }
            if (session.FrameVersion == _lastFrameVersion && !_keyframeRequested) continue;
            long now = NowMs;
            bool stale = now - Interlocked.Read(ref _lastAckMs) > 1000;
            if (_frames.Sequence - _acked >= (uint)_settings.MaxFramesInFlight && !stale)
            {
                Interlocked.Increment(ref _framesDeferred);
                continue; // woken again by the next ack
            }
            if (stale) Interlocked.Exchange(ref _lastAckMs, now); // acks lost/unsupported: trickle one frame per second
            if (_keyframeRequested)
            {
                _keyframeRequested = false;
                _frames.Reset();
            }
            _lastFrameVersion = session.CopyFrame(ref pixels, palette, out width);
            if (_frames.Encode(pixels, width, palette) is { } msg)
            {
                await SendAsync(msg, WebSocketMessageType.Binary, ct);
                Interlocked.Increment(ref _framesSent);
            }
        }
    }

    private async Task SendDrawListAsync(GameSession session, CancellationToken ct)
    {
        _drawLists ??= new DrawListEncoder(session.BakedPalette);
        if (_keyframeRequested)
        {
            _keyframeRequested = false;
            _drawLists.Reset();
            _lastDrawListVersion = -1;
        }
        if (session.DrawListVersion == _lastDrawListVersion) return;
        long now = NowMs;
        bool stale = now - Interlocked.Read(ref _lastAckMs) > 1000;
        if (_drawLists.Sequence - _acked >= (uint)_settings.MaxFramesInFlight && !stale)
        {
            Interlocked.Increment(ref _framesDeferred);
            return;
        }
        if (stale) Interlocked.Exchange(ref _lastAckMs, now);
        var (list, version) = session.LatestDrawList();
        if (list == null) return;
        _lastDrawListVersion = version;
        var msg = _drawLists.Encode(list);
        await SendAsync(msg, WebSocketMessageType.Binary, ct);
        Interlocked.Increment(ref _drawListsSent);
        Interlocked.Add(ref _drawListBytes, msg.Length);
    }

    private async Task SendAsync(byte[] data, WebSocketMessageType type, CancellationToken ct)
    {
        await _socket.SendAsync(data, type, true, ct);
        Interlocked.Add(ref _bytesSent, data.Length);
    }
}
