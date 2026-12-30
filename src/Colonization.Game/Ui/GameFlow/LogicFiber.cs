using System.Runtime.ExceptionServices;

namespace Colonization.Game.Ui.GameFlow;

/// <summary>
/// Runs game logic as a coroutine on a dedicated thread so that a question asked deep inside the logic
/// (<see cref="Logic.Game.IGameDecisions"/>) can wait for the player's answer without blocking the host loop.
/// Only one side runs at a time: <see cref="Start"/> and <see cref="Resume"/> block the caller (the UI thread)
/// until the job finishes or calls <see cref="Suspend"/>; the UI then shows the request and later resumes the
/// job with the answer. Exceptions of the job are rethrown on the UI thread.
/// </summary>
public sealed class LogicFiber : IDisposable
{
    private readonly SemaphoreSlim _toFiber = new(0, 1);
    private readonly SemaphoreSlim _toUi = new(0, 1);
    private readonly Thread _thread;
    private Action? _job;
    private object? _answer;
    private ExceptionDispatchInfo? _error;
    private bool _disposed;

    public LogicFiber()
    {
        _thread = new Thread(Loop) { IsBackground = true, Name = "Colonization logic" };
        _thread.Start();
    }

    /// <summary>A job has been started and has not finished yet (it may be suspended).</summary>
    public bool Busy { get; private set; }

    /// <summary>The request the suspended job waits on; null when the job is not suspended.</summary>
    public object? Pending { get; private set; }

    /// <summary>True when called from the job (inside <see cref="Start"/>/<see cref="Resume"/>).</summary>
    public bool OnFiber => Thread.CurrentThread == _thread;

    /// <summary>Starts <paramref name="job"/> and waits until it finishes or suspends.</summary>
    public void Start(Action job)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Busy) throw new InvalidOperationException("A logic job is already running.");
        Busy = true;
        _job = job;
        Switch();
    }

    /// <summary>Continues the suspended job with <paramref name="answer"/>.</summary>
    public void Resume(object? answer)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Pending == null) throw new InvalidOperationException("The logic job is not waiting.");
        Pending = null;
        _answer = answer;
        Switch();
    }

    /// <summary>Called by the job: hands <paramref name="request"/> to the UI and waits for the answer.</summary>
    public object? Suspend(object request)
    {
        if (!OnFiber) throw new InvalidOperationException("Suspend must be called from the logic job.");
        Pending = request;
        _toUi.Release();
        _toFiber.Wait();
        if (_disposed) throw new OperationCanceledException("The game was closed.");
        return _answer;
    }

    private void Switch()
    {
        _toFiber.Release();
        _toUi.Wait();
        var error = _error;
        _error = null;
        error?.Throw();
    }

    private void Loop()
    {
        while (true)
        {
            _toFiber.Wait();
            if (_disposed) return;
            try
            {
                _job?.Invoke();
            }
            catch (OperationCanceledException) when (_disposed)
            {
                return;
            }
            catch (Exception e)
            {
                _error = ExceptionDispatchInfo.Capture(e);
            }
            _job = null;
            Pending = null;
            Busy = false;
            _toUi.Release();
        }
    }

    /// <summary>Abandons a suspended job (it unwinds with <see cref="OperationCanceledException"/>) and ends the thread.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _toFiber.Release();
    }
}
