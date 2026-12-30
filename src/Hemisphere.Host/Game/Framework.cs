using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Owns the game-thread side of Hemisphere: the work queue and the list of frame handlers of every plugin.
/// The engine hooks call <see cref="OnEngineTick"/> and the battle methods; plugins see it through
/// <see cref="PluginFramework"/>.
/// <para>
/// The game also runs code on fibers of its own, on the game thread but on other stacks. .NET doesn't know those stacks, so
/// anything that checks how much stack is left (records, Regex, JSON and more) throws there. Work only runs straight away
/// on the game thread's own stack (<see cref="IsOnGameStack"/>); inside a fiber it waits for the next frame.
/// </para>
/// </summary>
internal sealed unsafe partial class Framework
{
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private TimeSpan _lastTick;
    private ulong _frameCount;
    private readonly List<Scheduled> _scheduled = [];
    private readonly Lock _scheduledGate = new();
    private readonly GameThreadContext _context;
    private volatile int _gameThreadId;

    // The game thread's own stack, noted on the first engine tick.
    private nuint _stackLow;
    private nuint _stackHigh;

    public Framework() => _context = new GameThreadContext(this);

    /// <summary>Work waiting for a frame number and a time.</summary>
    private sealed record Scheduled(ulong DueFrame, TimeSpan DueTime, Action Run);

    /// <summary>True once the engine tick hook has run at least once.</summary>
    public bool HasGameThread => _gameThreadId != 0;

    public bool IsGameThread => Environment.CurrentManagedThreadId == _gameThreadId;

    /// <summary>On the game thread and on its own stack, not on one of the game's fibers.</summary>
    public bool IsOnGameStack
    {
        get
        {
            if (!IsGameThread)
            {
                return false;
            }

            byte here;
            var address = (nuint)(&here);
            return address >= _stackLow && address < _stackHigh;
        }
    }

    /// <summary>Every plugin's frame handlers, each wrapped by its plugin's <see cref="ScopedEvent{T}"/> so
    /// exceptions are already handled.</summary>
    public event Action<FrameworkUpdate>? Update;

    public Task RunOnGameThread(Action action) =>
        RunOnGameThread(() =>
        {
            action();
            return true;
        });

    /// <summary>Runs <paramref name="func"/> now when on the game thread's own stack, otherwise at the start of the next
    /// frame.</summary>
    public Task<T> RunOnGameThread<T>(Func<T> func)
    {
        if (IsOnGameStack)
        {
            try
            {
                return Task.FromResult(func());
            }
            catch (Exception ex)
            {
                return Task.FromException<T>(ex);
            }
        }

        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Enqueue(() =>
        {
            try
            {
                completion.SetResult(func());
            }
            catch (OperationCanceledException ex)
            {
                completion.SetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        return completion.Task;
    }

    /// <summary>Runs <paramref name="func"/> on a later frame; see <see cref="IFramework.RunOnTick{T}"/>.</summary>
    public Task<T> RunOnTick<T>(Func<T> func, TimeSpan delay, int delayTicks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(func);
        ArgumentOutOfRangeException.ThrowIfNegative(delayTicks);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        // Asynchronous continuations: an await inside Run is posted to the game-thread queue (drained again later
        // this frame), and any other awaiter goes to the thread pool instead of running on the game thread.
        var completion = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
        Schedule(1 + (ulong)delayTicks, delay, () =>
        {
            registration.Dispose();
            if (completion.Task.IsCompleted)
            {
                return;
            }

            try
            {
                completion.TrySetResult(func());
            }
            catch (OperationCanceledException ex)
            {
                completion.TrySetCanceled(ex.CancellationToken);
            }
            catch (Exception ex)
            {
                completion.TrySetException(ex);
            }
        });
        return completion.Task;
    }

    public Task DelayTicks(int ticks, CancellationToken cancellationToken) =>
        ticks <= 0
            ? cancellationToken.IsCancellationRequested ? Task.FromCanceled(cancellationToken) : Task.CompletedTask
            : RunOnTick(static () => true, TimeSpan.Zero, ticks - 1, cancellationToken);

    /// <summary>Starts <paramref name="func"/> on the game thread with the game-thread synchronization context, so
    /// its awaits resume on the game thread.</summary>
    public Task<T> Run<T>(Func<Task<T>> func, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(func);
        if (cancellationToken.IsCancellationRequested)
        {
            return Task.FromCanceled<T>(cancellationToken);
        }

        return RunOnGameThread(() => StartWithContext(func)).Unwrap();
    }

    private Task<T> StartWithContext<T>(Func<Task<T>> func)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_context);
        try
        {
            return func();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private void Schedule(ulong ticksFromNow, TimeSpan delay, Action run)
    {
        lock (_scheduledGate)
        {
            // _frameCount is the frame being run (or the last one), so +1 is the next frame.
            _scheduled.Add(new Scheduled(_frameCount + ticksFromNow, _clock.Elapsed + delay, run));
        }
    }

    /// <summary>Called by the FEngineLoop::Tick hook, before the engine frame.</summary>
    public void OnEngineTick()
    {
        if (_gameThreadId == 0)
        {
            GetCurrentThreadStackLimits(out var low, out var high);
            _stackLow = low;
            _stackHigh = high;
            _gameThreadId = Environment.CurrentManagedThreadId;
            Logger.Info($"First engine tick; game thread is managed thread {_gameThreadId}.");
        }

        var now = _clock.Elapsed;
        ulong frame;
        lock (_scheduledGate)
        {
            frame = ++_frameCount;
        }

        var previousContext = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_context);
        try
        {
            DrainQueue();
            RunDueWork(frame, now);

            // Await continuations of the work that just completed (DelayTicks, RunOnTick inside Run) resume this frame.
            DrainQueue();

            var update = new FrameworkUpdate(frame, frame == 1 ? TimeSpan.Zero : now - _lastTick);
            _lastTick = now;

            Update?.Invoke(update);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previousContext);
        }
    }

    /// <summary>Runs only what is queued now, so work that re-queues itself cannot stall the game.</summary>
    private void DrainQueue()
    {
        for (var pending = _queue.Count; pending > 0 && _queue.TryDequeue(out var work); pending--)
        {
            RunGuarded(work);
        }
    }

    private void RunDueWork(ulong frame, TimeSpan now)
    {
        List<Scheduled>? due = null;
        lock (_scheduledGate)
        {
            for (var i = _scheduled.Count - 1; i >= 0; i--)
            {
                var item = _scheduled[i];
                if (item.DueFrame <= frame && item.DueTime <= now)
                {
                    (due ??= []).Add(item);
                    _scheduled.RemoveAt(i);
                }
            }
        }

        if (due is null)
        {
            return;
        }

        // Oldest first.
        for (var i = due.Count - 1; i >= 0; i--)
        {
            RunGuarded(due[i].Run);
        }
    }

    private static void RunGuarded(Action work)
    {
        try
        {
            work();
        }
        catch (Exception ex)
        {
            // Queued work reports its own errors through its Task; this only catches the unexpected.
            Logger.Error("Game-thread work threw.", ex);
        }
    }

    [LibraryImport("kernel32.dll")]
    private static partial void GetCurrentThreadStackLimits(out nuint lowLimit, out nuint highLimit);

    /// <summary>Sends <c>await</c> continuations back to the game thread, through the work queue.</summary>
    private sealed class GameThreadContext(Framework core) : SynchronizationContext
    {
        public override void Post(SendOrPostCallback callback, object? state) => core._queue.Enqueue(() => callback(state));

        public override void Send(SendOrPostCallback callback, object? state)
        {
            if (core.IsGameThread)
            {
                callback(state);
            }
            else
            {
                core.RunOnGameThread(() => callback(state)).GetAwaiter().GetResult();
            }
        }

        public override SynchronizationContext CreateCopy() => this;
    }
}
