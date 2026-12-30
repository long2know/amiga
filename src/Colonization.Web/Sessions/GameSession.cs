using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net.WebSockets;
using System.Security.Cryptography;
using Colonization.Formats.Graphics;
using Colonization.Game.Engine;
using Colonization.Game.Engine.Rendering;
using Colonization.Web.Protocol;

namespace Colonization.Web.Sessions;

/// <summary>
/// One player's game: runs the 50 Hz loop on the server, applies the client's input to the game's
/// <see cref="InputState"/>, publishes the latest screen snapshot and streams the mixer output. The game is
/// paused (no ticks) while no client is attached; a client reconnecting with the session token resumes it.
/// </summary>
public sealed class GameSession : IAsyncDisposable
{
    public const int TicksPerSecond = Clock.TicksPerSecond;
    private const int MaxPendingInput = 512;
    private const int MaxKeysPerTick = 4;
    private const int InputLogSize = 64;

    private readonly IGameInstance _game;
    private readonly WebHostSettings _settings;
    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly InputState _input = new();
    private readonly Lock _inputLock = new();
    private readonly List<ClientInput> _pending = [];
    private readonly Lock _frameLock = new();
    private byte[] _frame = new byte[Surface.ScreenWidth * Surface.ScreenHeight];
    private int _frameWidth = Surface.ScreenWidth;
    private volatile int _requestedWidth = Surface.ScreenWidth;
    private readonly Rgb[] _framePalette = new Rgb[Palette.Size];
    private readonly ConcurrentQueue<string> _inputLog = new();
    private readonly CancellationTokenSource _cts = new();
    private SessionConnection? _connection;
    private Task? _loop;
    private long _frameVersion;
    private volatile bool _wantDrawLists;
    private DrawList? _drawList;
    private long _drawListVersion;
    private readonly ConcurrentDictionary<string, Palette?> _bakedPalettes = new(StringComparer.OrdinalIgnoreCase);
    private long _ticks;
    private int _ended;

    public GameSession(IGameInstance game, WebHostSettings settings, ILogger log, TimeProvider? time = null, bool touchClient = false)
    {
        _game = game;
        _settings = settings;
        _log = log;
        _time = time ?? TimeProvider.System;
        Token = NewSecret(24);
        Id = NewSecret(6);
        CreatedAt = LastInputAt = DisconnectedAt = _time.GetUtcNow();
        _input.HasKeyboard = !touchClient;
    }

    /// <summary>Public identifier (logs, debug endpoint).</summary>
    public string Id { get; }
    /// <summary>Secret the client presents to resume this session.</summary>
    public string Token { get; }
    public DateTimeOffset CreatedAt { get; }
    /// <summary>The browser's persistent save folder; null when the session uses a temporary one.</summary>
    public string? SaveDirectory { get; init; }
    public DateTimeOffset LastInputAt { get; private set; }
    public DateTimeOffset DisconnectedAt { get; private set; }
    public SessionConnection? Connection => Volatile.Read(ref _connection);
    public bool IsConnected => Connection != null;
    public long Ticks => Interlocked.Read(ref _ticks);
    public long FrameVersion => Interlocked.Read(ref _frameVersion);
    public TextInputRequest? TextInput { get; private set; }
    public IReadOnlyList<ContextAction> ContextActions { get; private set; } = [];
    /// <summary>The published choice list and its id (bumped on every change; CHOICE messages must match it).</summary>
    public ChoiceList? Choices { get; private set; }
    public uint ChoicesId { get; private set; }
    public bool IsEnded => Volatile.Read(ref _ended) != 0;
    public string? EndReason { get; private set; }
    public IReadOnlyCollection<string> RecentInput => _inputLog.ToArray();

    /// <summary>Raised once when the game ends (quit, error, inactivity).</summary>
    public event Action<GameSession>? Ended;

    public void Start() => _loop ??= Task.Run(() => RunAsync(_cts.Token));

    /// <summary>Attaches a client; a previously attached one is closed ("replaced").</summary>
    public void Attach(SessionConnection connection)
    {
        var old = Interlocked.Exchange(ref _connection, connection);
        old?.Close(WebSocketCloseStatus.PolicyViolation, "replaced");
        _wantDrawLists = false; // a new client asks again (DISPLAY) if it renders Enhanced
        LastInputAt = _time.GetUtcNow();
        connection.EnqueueControl(ActionsMessage(ContextActions, Choices, ChoicesId));
        connection.EnqueueControl(TextInputMessage(TextInput));
        connection.EnqueueControl(ScreenMessage(_game.Screen.Width));
        connection.EnqueueControl(BackdropMessage(_backdrop));
    }

    public void Detach(SessionConnection connection)
    {
        if (Interlocked.CompareExchange(ref _connection, null, connection) == connection) DisconnectedAt = _time.GetUtcNow();
    }

    /// <summary>Queues input for the next tick (called from the socket receive loop).</summary>
    public void Enqueue(ClientInput input)
    {
        switch (input)
        {
            case AckInput a:
                Connection?.OnAck(a.Sequence);
                return;
            case KeyframeRequestInput:
                Connection?.RequestKeyframe();
                return;
            case DisplayInput d:
                _wantDrawLists = d.DrawLists;
                Connection?.SetDisplay(d.DrawLists);
                return;
            case ScreenInput s:
                _requestedWidth = s.Width;
                return;
        }
        LastInputAt = _time.GetUtcNow();
        lock (_inputLock)
        {
            // Coalesce pointer moves so a flood of them cannot crowd out presses.
            if (input is PointerInput { Action: PointerAction.Move } && _pending.Count > 0 && _pending[^1] is PointerInput { Action: PointerAction.Move })
                _pending[^1] = input;
            else if (_pending.Count < MaxPendingInput) _pending.Add(input);
        }
    }

    /// <summary>Logical width of the published frame (320, or wider in a widescreen layout; the height is 200).</summary>
    public int FrameWidth
    {
        get { lock (_frameLock) return _frameWidth; }
    }

    /// <summary>The screen width the client asked for (applied before the next tick).</summary>
    public int RequestedWidth => _requestedWidth;

    /// <summary>Copies the latest published frame into <paramref name="pixels"/> (grown as needed); returns its version.</summary>
    public long CopyFrame(ref byte[] pixels, Span<Rgb> palette, out int width)
    {
        lock (_frameLock)
        {
            width = _frameWidth;
            if (pixels.Length < _frame.Length) pixels = new byte[_frame.Length];
            _frame.CopyTo(pixels, 0);
            _framePalette.CopyTo(palette);
            return _frameVersion;
        }
    }

    /// <summary>Copies the latest published frame; returns its version.</summary>
    public long CopyFrame(Span<byte> pixels, Span<Rgb> palette)
    {
        lock (_frameLock)
        {
            _frame.CopyTo(pixels);
            _framePalette.CopyTo(palette);
            return _frameVersion;
        }
    }

    /// <summary>Whether draw lists are being published (Enhanced display mode requested and supported by the game).</summary>
    public bool PublishesDrawLists => Volatile.Read(ref _drawList) != null && _wantDrawLists;
    public long DrawListVersion => Interlocked.Read(ref _drawListVersion);

    /// <summary>The latest published draw list (immutable) and its version.</summary>
    public (DrawList? List, long Version) LatestDrawList()
    {
        lock (_frameLock) return (_drawList, _drawListVersion);
    }

    /// <summary>The palette an asset file's HD entries are baked with (resolved on the game thread when first drawn).</summary>
    public Palette? BakedPalette(string assetFile) => _bakedPalettes.GetValueOrDefault(assetFile);

    /// <summary>FNV-1a over the published pixels and palette RGB (the browser client computes the same).</summary>
    public uint FrameHash()
    {
        lock (_frameLock)
        {
            uint h = 2166136261;
            foreach (byte b in _frame) h = (h ^ b) * 16777619;
            foreach (var c in _framePalette)
            {
                h = (h ^ c.R) * 16777619;
                h = (h ^ c.G) * 16777619;
                h = (h ^ c.B) * 16777619;
            }
            return h;
        }
    }

    /// <summary>Runs <paramref name="ticks"/> ticks immediately (tests; the session must not be started).</summary>
    internal void StepForTest(int ticks = 1)
    {
        for (int i = 0; i < ticks; i++) Tick();
        Publish();
        if (_game.QuitRequested) End("quit");
    }

    private async Task RunAsync(CancellationToken ct)
    {
        int framesPerTick = _settings.AudioSampleRate / TicksPerSecond;
        var audio = new short[framesPerTick * 2 * _settings.AudioPacketTicks];
        int audioTicks = 0;
        const double tickMs = 1000.0 / TicksPerSecond;
        var clock = Stopwatch.StartNew();
        double epoch = 0;
        long done = 0;
        SessionConnection? previous = null;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var conn = Connection;
                if (conn == null)
                {
                    previous = null;
                    await Task.Delay(50, ct);
                    continue;
                }
                if (conn != previous)
                {
                    // (Re)attached: restart the schedule and the audio packet.
                    previous = conn;
                    epoch = clock.Elapsed.TotalMilliseconds;
                    done = 0;
                    audioTicks = 0;
                }
                double now = clock.Elapsed.TotalMilliseconds;
                long due = (long)((now - epoch) / tickMs) - done;
                if (due <= 0)
                {
                    double wait = epoch + (done + 1) * tickMs - now;
                    await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(1, wait)), ct);
                    continue;
                }
                if (due > 10)
                {
                    // Fell far behind (stall, overloaded host): drop the backlog rather than burst.
                    done += due - 1;
                    due = 1;
                }
                for (long i = 0; i < due && !IsEnded; i++)
                {
                    Tick();
                    done++;
                    _game.RenderAudio(audio.AsSpan(audioTicks * framesPerTick * 2, framesPerTick * 2));
                    if (++audioTicks == _settings.AudioPacketTicks)
                    {
                        conn.EnqueueAudio((short[])audio.Clone());
                        audioTicks = 0;
                    }
                }
                Publish();
                conn.Wake();
                if (_game.QuitRequested) End("quit");
                if (IsEnded) break;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Session {Id} crashed", Id);
            End("error");
        }
    }

    private void Tick()
    {
        _input.BeginTick();
        DrainInput();
        // Recording starts before a render: a recorder enabled after it would only hold a raw snapshot of the screen.
        if (_wantDrawLists && !_game.RecordDrawList) _game.RecordDrawList = true;
        ApplyScreenWidth();
        _game.Tick(_input);
        Interlocked.Increment(ref _ticks);
        // Actions before the text request, so a client sees a popup's choices when its keyboard request arrives.
        var actions = _game.ContextActions;
        var choices = _game.Choices;
        bool choicesChanged = !ChoiceList.Same(choices, Choices);
        if (choicesChanged)
        {
            // A new id (stale picks are dropped) unless only the highlighted row moved.
            if (choices == null || Choices == null || !ChoiceList.Same(choices, Choices with { Selected = choices.Selected })) ChoicesId++;
            Choices = choices;
        }
        if (choicesChanged || !actions.SequenceEqual(ContextActions))
        {
            ContextActions = actions.ToArray();
            Connection?.EnqueueControl(ActionsMessage(ContextActions, Choices, ChoicesId));
        }
        var backdrop = _game.Backdrop;
        if (backdrop != _backdrop)
        {
            _backdrop = backdrop;
            Connection?.EnqueueControl(BackdropMessage(backdrop));
        }
        var text = _game.TextInput;
        if (text != TextInput)
        {
            // Only a change of active/numeric/length reaches the client (the game draws the text itself).
            bool notify = text is null != TextInput is null || text != null && (text.Numeric != TextInput!.Numeric || text.MaxLength != TextInput.MaxLength);
            TextInput = text;
            if (notify) Connection?.EnqueueControl(TextInputMessage(text));
        }
    }

    /// <summary>Widescreen: resizes the game screen to the client's requested width and tells the client.</summary>
    private void ApplyScreenWidth()
    {
        int want = _requestedWidth;
        if (want == _game.Screen.Width) return;
        _game.Resize(want);
        int width = _game.Screen.Width;
        if (width == _frameWidth) return;
        Connection?.EnqueueControl(ScreenMessage(width));
    }

    private Rect? _backdrop;

    /// <summary>Widescreen: where the side areas show a generated backdrop, so GPU clients paint it smoothly
    /// (x/width of the centred view; width 0 = none).</summary>
    private static object BackdropMessage(Rect? view) =>
        new { type = "backdrop", x = view?.X ?? 0, width = view?.W ?? 0 };

    private static object ScreenMessage(int width) => new { type = "screen", width, height = Surface.ScreenHeight };

    private void DrainInput()
    {
        lock (_inputLock)
        {
            var pressed = MouseButtons.None;
            int keys = 0, i = 0;
            for (; i < _pending.Count; i++)
            {
                var e = _pending[i];
                // A release of a button pressed in this very tick waits for the next one, so the game sees
                // the press (taps arrive as down+up within milliseconds).
                if (e is PointerInput { Action: PointerAction.Up } up && (pressed & up.Button) != 0) break;
                if (e is KeyInput { Down: true } or ActionInput && keys >= MaxKeysPerTick) break;
                if (e is TextInput && keys > 0) break;
                // A choice refers to the list published after the previous tick: it goes first in its tick so
                // that no key before it can change the list.
                if (e is ChoiceInput && keys > 0) break;
                switch (e)
                {
                    case PointerInput p:
                        if (p.Action == PointerAction.Move) _input.MoveMouse(p.X, p.Y, p.Kind);
                        else
                        {
                            _input.SetPointer(p.X, p.Y, p.Button, p.Action == PointerAction.Down, p.Kind);
                            if (p.Action == PointerAction.Down) pressed |= p.Button;
                        }
                        break;
                    case KeyInput k:
                        _input.Modifiers = k.Modifiers;
                        if (!k.Virtual) _input.HasKeyboard = true;
                        if (k.Down)
                        {
                            int code = KeyMap.ToGameKey(k.Code, k.Key);
                            if (code != 0) _input.PushKey(code);
                            keys++;
                        }
                        break;
                    case TextInput t:
                        _input.PushText(t.Text);
                        keys += t.Text.Length;
                        break;
                    case ActionInput a:
                        _input.PushKey(a.Key);
                        keys++;
                        break;
                    case ChoiceInput c:
                        // A stale list (it changed after the client drew its buttons) drops the pick.
                        if (c.ListId == ChoicesId && Choices != null && c.Index < Choices.Items.Count && Choices.Items[c.Index].Enabled)
                        {
                            _input.PushKey(GameKeys.Choice(c.Index));
                            keys++;
                        }
                        break;
                    case ZoomInput z:
                        _input.AddZoom(z.Steps);
                        break;
                    case ScrollInput s:
                        _input.AddScroll(s.Steps);
                        break;
                }
                Log(e);
            }
            _pending.RemoveRange(0, i);
        }
    }

    /// <summary>False for touch clients until a physical key arrives.</summary>
    public bool HasKeyboard => _input.HasKeyboard;

    private static object TextInputMessage(TextInputRequest? t) =>
        new { type = "textInput", active = t != null, numeric = t?.Numeric ?? false, maxLength = t?.MaxLength ?? 0 };

    private static object ActionsMessage(IReadOnlyList<ContextAction> actions, ChoiceList? choices, uint choicesId) => new
    {
        type = "actions",
        actions = actions.Select(Action),
        choices = choices == null ? null : new
        {
            id = choicesId,
            title = choices.Title,
            selected = choices.Selected,
            items = choices.Items.Select(c => new { label = c.Label, enabled = c.Enabled, @checked = c.Checked }),
            less = choices.Less is { } l ? Action(l) : null,
            more = choices.More is { } m ? Action(m) : null,
        },
    };

    private static object Action(ContextAction a) => new { label = a.Label, key = a.Key };

    private void Log(ClientInput e)
    {
        if (!_settings.EnableDebugEndpoints) return;
        _inputLog.Enqueue($"{Ticks}: {e}");
        while (_inputLog.Count > InputLogSize) _inputLog.TryDequeue(out _);
    }

    private void Publish()
    {
        var pixels = _game.Screen.Image.Pixels;
        int width = _game.Screen.Width;
        var palette = _game.Palette.Colors;
        bool want = _wantDrawLists;
        if (!want && _game.RecordDrawList)
        {
            _game.RecordDrawList = false;
            lock (_frameLock) _drawList = null;
        }
        bool recording = want && _game.RecordDrawList;
        lock (_frameLock)
        {
            bool same = width == _frameWidth && pixels.AsSpan().SequenceEqual(_frame) &&
                        palette.AsSpan().SequenceEqual(_framePalette) && _frameVersion > 0;
            if (same && (!recording || _drawList != null)) return;
            if (!same)
            {
                if (_frame.Length != pixels.Length) _frame = new byte[pixels.Length];
                _frameWidth = width;
                pixels.CopyTo(_frame, 0);
                palette.CopyTo(_framePalette, 0);
                Interlocked.Increment(ref _frameVersion);
            }
        }
        if (!recording) return;
        var list = _game.CaptureDrawList();
        if (list == null) return;
        list.Palette = new Palette(list.Palette?.Name ?? "frame", [.. palette]);
        ResolveBakedPalettes(list);
        lock (_frameLock)
        {
            _drawList = list;
            Interlocked.Increment(ref _drawListVersion);
        }
    }

    private void ResolveBakedPalettes(DrawList list)
    {
        foreach (var c in list.Commands)
        {
            if (c.Tag is { } tag && !_bakedPalettes.ContainsKey(tag.SourceFile))
            {
                Palette? p;
                try { p = _game.AssetPalette(tag.SourceFile); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or KeyNotFoundException) { p = null; }
                _bakedPalettes[tag.SourceFile] = p;
            }
            if (c.Sub != null) ResolveBakedPalettes(c.Sub);
        }
    }

    /// <summary>Ends the session: tells the client, closes its socket, raises <see cref="Ended"/>.</summary>
    public void End(string reason)
    {
        if (Interlocked.Exchange(ref _ended, 1) != 0) return;
        EndReason = reason;
        _log.LogInformation("Session {Id} ended: {Reason}", Id, reason);
        if (Connection is { } c)
        {
            c.EnqueueControl(new { type = "ended", reason });
            // 1012 Service Restart: the client reconnects instead of offering a new game.
            c.Close(reason == "restart" ? (WebSocketCloseStatus)1012 : WebSocketCloseStatus.NormalClosure, reason);
        }
        _cts.Cancel();
        Ended?.Invoke(this);
    }

    public async ValueTask DisposeAsync()
    {
        End("closed");
        if (_loop != null)
            try { await _loop; }
            catch (OperationCanceledException) { }
        _game.Dispose();
        _cts.Dispose();
    }

    private static string NewSecret(int bytes) =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(bytes)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
