namespace Hemisphere.Plugin.Services;

/// <summary>Arguments of <see cref="IBattle.PreBattleFrame"/> and <see cref="IBattle.PostBattleFrame"/>.</summary>
/// <param name="Flag">First argument of the game's battle frame function. Meaning not mapped yet.</param>
/// <param name="StepTime">Second argument (a float the game stores in the training module). Meaning not mapped yet.</param>
public readonly record struct BattleFrameUpdate(bool Flag, float StepTime);

/// <summary>Battle events: around each simulated battle frame.</summary>
/// <remarks>All events are raised on the game thread. An exception thrown by a handler is logged and does not reach
/// other plugins or the game.</remarks>
public interface IBattle : IHemisphereService
{
    
    /// <summary>Raised before each simulated battle frame (Battle_UpdateFrame).</summary>
    /// <remarks>Not raised while the battle is paused. Rollback may re-simulate frames, so this can fire more
    /// than once per engine frame.</remarks>
    event Action<BattleFrameUpdate>? PreBattleFrame;

    /// <summary>Raised after each simulated battle frame, when the frame's results can be read.</summary>
    event Action<BattleFrameUpdate>? PostBattleFrame;
}