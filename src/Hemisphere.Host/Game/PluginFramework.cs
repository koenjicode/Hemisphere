using Hemisphere.Host.Plugins;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IFramework"/>. Handler exceptions are logged against the plugin and swallowed
/// so they never reach the game or other plugins.</summary>
[ScopedService(typeof(IFramework))]
internal sealed class PluginFramework : IFramework, IDisposable, IPluginCleanup
{
    public void UnbindAll() => ScopedEvents.ClearAll(this);

    void IPluginCleanup.CleanUp() => UnbindAll();

    private readonly Framework core;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly ScopedEvent<FrameworkUpdate> _update;

    [ServiceConstructor]
    public PluginFramework(Framework core, IPluginLog log)
    {
        this.core = core;
        _update = new(h => core.Update += h, h => core.Update -= h, nameof(Update), log);
    }

    /// <summary>Explicit accessors, as in Dalamud's scoped framework: the plugin's handlers are wrapped and tracked
    /// by <see cref="ScopedEvent{T}"/>, so disposing removes them.</summary>
    public event Action<FrameworkUpdate>? Update
    {
        add => _update.Add(value);
        remove => _update.Remove(value);
    }

    public bool IsGameThread => core.IsGameThread;

    public Task RunOnGameThread(Action action) => core.RunOnGameThread(action);

    public Task<T> RunOnGameThread<T>(Func<T> func) => core.RunOnGameThread(func);

    public Task RunOnTick(Action action, TimeSpan delay = default, int delayTicks = 0, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);
        return RunOnTick(() =>
        {
            action();
            return true;
        }, delay, delayTicks, cancellationToken);
    }

    public Task<T> RunOnTick<T>(Func<T> func, TimeSpan delay = default, int delayTicks = 0, CancellationToken cancellationToken = default) =>
        WithLifetime(cancellationToken, token => core.RunOnTick(func, delay, delayTicks, token));

    public Task Run(Func<Task> func, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(func);
        return Run(async () =>
        {
            await func();
            return true;
        }, cancellationToken);
    }

    public Task<T> Run<T>(Func<Task<T>> func, CancellationToken cancellationToken = default) =>
        WithLifetime(cancellationToken, token => core.Run(func, token));

    public Task DelayTicks(int ticks, CancellationToken cancellationToken = default) =>
        WithLifetime(cancellationToken, token => core.DelayTicks(ticks, token));

    /// <summary>Runs <paramref name="start"/> with a token that is also cancelled when this plugin unloads, so
    /// pending work of an unloaded plugin never runs.</summary>
    private TTask WithLifetime<TTask>(CancellationToken cancellationToken, Func<CancellationToken, TTask> start)
        where TTask : Task
    {
        if (!cancellationToken.CanBeCanceled)
        {
            return start(_lifetime.Token);
        }

        var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _lifetime.Token);
        var task = start(linked.Token);
        task.ContinueWith(static (_, state) => ((CancellationTokenSource)state!).Dispose(), linked,
            CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        return task;
    }

    public void Dispose()
    {
        // Cancels this plugin's pending RunOnTick, Run and DelayTicks work.
        if (!_lifetime.IsCancellationRequested)
        {
            _lifetime.Cancel();
        }

        _update.Dispose();
    }
}
