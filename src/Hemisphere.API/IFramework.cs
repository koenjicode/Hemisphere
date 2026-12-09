namespace Hemisphere;

/// <summary>Arguments of <see cref="IFramework.Update"/>.</summary>
/// <param name="FrameCount">Engine frames since Hemisphere started.</param>
/// <param name="DeltaTime">Wall-clock time since the previous engine frame.</param>
public readonly record struct FrameworkUpdate(ulong FrameCount, TimeSpan DeltaTime);

/// <summary>Arguments of <see cref="IFramework.BattleFrame"/>.</summary>
/// <param name="Flag">First argument of the game's battle frame function. Meaning not mapped yet.</param>
/// <param name="StepTime">Second argument (a float the game stores in the training module). Meaning not mapped yet.</param>
public readonly record struct BattleFrameUpdate(bool Flag, float StepTime);

/// <summary>Game loop events and game-thread dispatch.</summary>
/// <remarks>
/// All events are raised on the game thread. An exception thrown by a handler is logged and does not reach
/// other plugins or the game.
/// </remarks>
public interface IFramework : IHemisphereService
{
    /// <summary>Raised once per engine frame (FEngineLoop::Tick), before the engine runs the frame.
    /// Fires in menus, loading screens and battles.</summary>
    event Action<FrameworkUpdate>? Update;

    /// <summary>Raised before each simulated battle frame (Battle_UpdateFrame).</summary>
    /// <remarks>Not raised while the battle is paused. Rollback may re-simulate frames, so this can fire more
    /// than once per engine frame.</remarks>
    event Action<BattleFrameUpdate>? BattleFrame;

    /// <summary>Raised after each simulated battle frame, when the frame's results can be read.</summary>
    event Action<BattleFrameUpdate>? BattleFrameEnd;

    /// <summary>True when called from the game thread.</summary>
    bool IsGameThread { get; }

    /// <summary>Runs <paramref name="action"/> on the game thread at the start of the next engine frame,
    /// or immediately if already on the game thread.</summary>
    Task RunOnGameThread(Action action);

    /// <summary>Runs <paramref name="func"/> on the game thread and returns its result.</summary>
    Task<T> RunOnGameThread<T>(Func<T> func);
}
