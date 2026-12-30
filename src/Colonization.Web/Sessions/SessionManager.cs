using System.Collections.Concurrent;

namespace Colonization.Web.Sessions;

public sealed record AcquireResult(GameSession? Session, bool Resumed, string? Error, string? Message);

/// <summary>
/// Owns all sessions: create or resume by token, enforce <see cref="WebHostSettings.MaxSessions"/> (evicting the
/// longest-disconnected session first), and sweep idle/inactive/ended sessions.
/// </summary>
public sealed class SessionManager : IAsyncDisposable
{
    private readonly ConcurrentDictionary<string, GameSession> _sessions = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private readonly IGameFactory _factory;
    private readonly WebHostSettings _settings;
    private readonly ILoggerFactory _loggers;
    private readonly ILogger _log;
    private readonly TimeProvider _time;
    private readonly SaveStore? _saves;

    public SessionManager(IGameFactory factory, WebHostSettings settings, ILoggerFactory loggers, TimeProvider time, SaveStore? saves = null)
    {
        _saves = saves;
        _factory = factory;
        _settings = settings;
        _loggers = loggers;
        _log = loggers.CreateLogger<SessionManager>();
        _time = time;
    }

    public ICollection<GameSession> Sessions => _sessions.Values;

    /// <summary>Resumes the session for <paramref name="token"/> or creates a new one; a new game of a client that
    /// presents a valid <paramref name="clientId"/> uses that browser's persistent save folder.</summary>
    public AcquireResult Acquire(string? token, bool touchClient = false, bool start = true, string? clientId = null)
    {
        lock (_lock)
        {
            if (!string.IsNullOrEmpty(token) && _sessions.TryGetValue(token, out var existing) && !existing.IsEnded)
                return new AcquireResult(existing, true, null, null);

            if (_sessions.Count >= _settings.MaxSessions)
            {
                var victim = _sessions.Values.Where(s => !s.IsConnected).OrderBy(s => s.DisconnectedAt).FirstOrDefault();
                if (victim == null)
                    return new AcquireResult(null, false, "server_full", "All game slots are in use. Please try again later.");
                _log.LogInformation("Evicting disconnected session {Id} for a new player", victim.Id);
                Remove(victim, "evicted");
            }

            IGameInstance game;
            string? saveDirectory = null;
            try
            {
                if (_saves != null && SaveStore.IsValidClientId(clientId)) saveDirectory = _saves.ClientDirectory(clientId!);
                game = _factory.Create(_settings.AudioSampleRate, saveDirectory);
            }
            catch (Exception ex)
            {
                _log.LogError(ex, "Cannot create a game");
                return new AcquireResult(null, false, "unavailable", "The game cannot be started on the server.");
            }
            var session = new GameSession(game, _settings, _loggers.CreateLogger<GameSession>(), _time, touchClient)
            {
                SaveDirectory = saveDirectory,
            };
            session.Ended += s => Remove(s, null);
            _sessions[session.Token] = session;
            if (start) session.Start();
            _log.LogInformation("Session {Id} created ({Count}/{Max})", session.Id, _sessions.Count, _settings.MaxSessions);
            return new AcquireResult(session, false, null, null);
        }
    }

    public GameSession? Find(string token) => _sessions.TryGetValue(token, out var s) ? s : null;

    /// <summary>Removes sessions that ended, stayed disconnected past the idle timeout, or saw no input for too long.</summary>
    public int Sweep()
    {
        var now = _time.GetUtcNow();
        int removed = 0;
        foreach (var s in _sessions.Values)
        {
            string? reason = s.IsEnded ? s.EndReason ?? "ended"
                : !s.IsConnected && now - s.DisconnectedAt > _settings.IdleTimeout ? "idle"
                : s.IsConnected && now - s.LastInputAt > _settings.InactivityTimeout ? "inactive"
                : null;
            if (reason == null) continue;
            Remove(s, reason);
            removed++;
        }
        return removed;
    }

    private void Remove(GameSession session, string? reason)
    {
        if (!_sessions.TryRemove(new KeyValuePair<string, GameSession>(session.Token, session))) return;
        if (reason != null) session.End(reason);
        _ = Task.Run(async () =>
        {
            try { await session.DisposeAsync(); }
            catch (Exception ex) { _log.LogWarning(ex, "Disposing session {Id}", session.Id); }
        });
    }

    /// <summary>Server shutdown: tells every client to reconnect (they get a new session once the server is back;
    /// games persist through the browsers' save folders).</summary>
    public void Shutdown()
    {
        foreach (var s in _sessions.Values) s.End("restart");
    }

    /// <summary>Deletes expired save folders (never those of live sessions).</summary>
    public int PruneSaves() =>
        _saves?.Prune(_sessions.Values.Select(s => s.SaveDirectory).OfType<string>()) ?? 0;

    public async ValueTask DisposeAsync()
    {
        var all = _sessions.Values.ToArray();
        _sessions.Clear();
        foreach (var s in all) await s.DisposeAsync();
    }
}

/// <summary>Periodically sweeps idle sessions.</summary>
public sealed class SessionSweeper(SessionManager manager, WebHostSettings settings) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(settings.CleanupInterval);
        var nextPrune = DateTime.UtcNow;
        try
        {
            do
            {
                manager.Sweep();
                if (DateTime.UtcNow < nextPrune) continue;
                nextPrune = DateTime.UtcNow.AddHours(1);
                try { manager.PruneSaves(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            } while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
        }
    }
}
