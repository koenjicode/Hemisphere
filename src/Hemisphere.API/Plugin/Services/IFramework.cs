namespace Hemisphere.Plugin.Services;

/// <summary>Arguments of <see cref="IFramework.Update"/>.</summary>
/// <param name="FrameCount">Engine frames since Hemisphere started.</param>
/// <param name="DeltaTime">Wall-clock time since the previous engine frame.</param>
public readonly record struct FrameworkUpdate(ulong FrameCount, TimeSpan DeltaTime);

/// <summary>Game loop events and game-thread dispatch.</summary>
/// <remarks>
/// All events are raised on the game thread. An exception thrown by a handler is logged and does not reach
/// other plugins or the game.
/// </remarks>
public interface IFramework : IHemisphereService
{
    /// <summary>Removes every handler this plugin added to this service's events. The events keep working, so handlers
    /// can be added again afterwards.</summary>
    void UnbindAll();

    /// <summary>Raised once per engine frame (FEngineLoop::Tick), before the engine runs the frame.
    /// Fires in menus, loading screens and battles.</summary>
    event Action<FrameworkUpdate>? Update;

    /// <summary>True when called from the game thread.</summary>
    bool IsGameThread { get; }

    /// <summary>Runs <paramref name="action"/> on the game thread at the start of the next engine frame,
    /// or immediately if already on the game thread.</summary>
    Task RunOnGameThread(Action action);

    /// <summary>Runs <paramref name="func"/> on the game thread and returns its result.</summary>
    Task<T> RunOnGameThread<T>(Func<T> func);

    /// <summary>Runs <paramref name="action"/> on a later engine frame, never inline.</summary>
    /// <param name="action">Work to run on the game thread.</param>
    /// <param name="delay">Minimum wall-clock time to wait first.</param>
    /// <param name="delayTicks">Engine frames to skip first: 0 runs on the next frame, 1 on the one after.</param>
    /// <param name="cancellationToken">Cancels the work if it has not run yet. Pending work is also cancelled
    /// when the plugin unloads.</param>
    /// <remarks>When both delays are given, the work runs once both have passed.</remarks>
    Task RunOnTick(Action action, TimeSpan delay = default, int delayTicks = 0, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="RunOnTick(Action, TimeSpan, int, CancellationToken)"/>
    Task<T> RunOnTick<T>(Func<T> func, TimeSpan delay = default, int delayTicks = 0, CancellationToken cancellationToken = default);

    /// <summary>Starts async work on the game thread and keeps it there: every <c>await</c> inside
    /// <paramref name="func"/> resumes on the game thread: on the same frame when the awaited Hemisphere task
    /// (<see cref="RunOnTick(Action, TimeSpan, int, CancellationToken)"/>, <see cref="DelayTicks"/>) completes, otherwise
    /// at the start of the next frame.</summary>
    /// <remarks>Starts inline when called on the game thread. <paramref name="cancellationToken"/> only stops
    /// the work from starting; pass it into your own awaits to stop it part way.</remarks>
    Task Run(Func<Task> func, CancellationToken cancellationToken = default);

    /// <inheritdoc cref="Run(Func{Task}, CancellationToken)"/>
    Task<T> Run<T>(Func<Task<T>> func, CancellationToken cancellationToken = default);

    /// <summary>Completes after <paramref name="ticks"/> engine frames, on the game thread. Inside
    /// <see cref="Run(Func{Task}, CancellationToken)"/>, <c>await DelayTicks(1)</c> continues on the next frame.</summary>
    /// <remarks>0 or less completes immediately.</remarks>
    Task DelayTicks(int ticks, CancellationToken cancellationToken = default);
}
