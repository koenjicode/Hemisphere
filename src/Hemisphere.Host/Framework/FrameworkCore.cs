using System.Collections.Concurrent;
using System.Diagnostics;
using Hemisphere.Host.Logging;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Owns the game-thread side of Hemisphere: the work queue and the list of frame handlers of every plugin.
/// The engine hooks call <see cref="OnEngineTick"/> and the battle methods; plugins see it through
/// <see cref="PluginFramework"/>.
/// </summary>
internal sealed class FrameworkCore
{
    private readonly ConcurrentQueue<Action> _queue = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly List<PluginFramework> _subscribers = [];
    private readonly Lock _subscribersGate = new();
    private PluginFramework[] _snapshot = [];
    private TimeSpan _lastTick;
    private ulong _frameCount;
    private volatile int _gameThreadId;

    /// <summary>True once the engine tick hook has run at least once.</summary>
    public bool HasGameThread => _gameThreadId != 0;

    public bool IsGameThread => Environment.CurrentManagedThreadId == _gameThreadId;

    public void Add(PluginFramework framework)
    {
        lock (_subscribersGate)
        {
            _subscribers.Add(framework);
            _snapshot = [.. _subscribers];
        }
    }

    public void Remove(PluginFramework framework)
    {
        lock (_subscribersGate)
        {
            _subscribers.Remove(framework);
            _snapshot = [.. _subscribers];
        }
    }

    public Task RunOnGameThread(Action action) =>
        RunOnGameThread(() =>
        {
            action();
            return true;
        });

    public Task<T> RunOnGameThread<T>(Func<T> func)
    {
        if (IsGameThread)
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
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        return completion.Task;
    }

    /// <summary>Called by the FEngineLoop::Tick hook, before the engine frame.</summary>
    public void OnEngineTick()
    {
        if (_gameThreadId == 0)
        {
            _gameThreadId = Environment.CurrentManagedThreadId;
            Logger.Info($"First engine tick; game thread is managed thread {_gameThreadId}.");
        }

        // Only drain what was queued before this frame, so work that re-queues itself cannot stall the game.
        for (var pending = _queue.Count; pending > 0 && _queue.TryDequeue(out var work); pending--)
        {
            work();
        }

        var now = _clock.Elapsed;
        var update = new FrameworkUpdate(++_frameCount, _frameCount == 1 ? TimeSpan.Zero : now - _lastTick);
        _lastTick = now;

        foreach (var subscriber in _snapshot)
        {
            subscriber.RaiseUpdate(update);
        }
    }

    public void OnBattleFrame(BattleFrameUpdate update)
    {
        foreach (var subscriber in _snapshot)
        {
            subscriber.RaiseBattleFrame(update);
        }
    }

    public void OnBattleFrameEnd(BattleFrameUpdate update)
    {
        foreach (var subscriber in _snapshot)
        {
            subscriber.RaiseBattleFrameEnd(update);
        }
    }
}
