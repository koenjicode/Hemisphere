namespace Hemisphere.Plugin.Services;

/// <summary>Arguments of <see cref="IBattle.PreBattleFrame"/> and <see cref="IBattle.PostBattleFrame"/>.</summary>
/// <param name="Flag">First argument of the game's battle frame function. Meaning not mapped yet.</param>
/// <param name="StepTime">Second argument (a float the game stores in the training module). Meaning not mapped yet.</param>
public readonly record struct BattleFrameUpdate(bool Flag, float StepTime);

/// <summary>Battle events: around each simulated battle frame, and at the steps of a match.</summary>
/// <remarks>All events are raised on the game thread. An exception thrown by a handler is logged and does not reach
/// other plugins or the game. A player index is 0 for the left side (1P) and 1 for the right side (2P).</remarks>
public interface IBattle : IHemisphereService
{
    
    /// <summary>
    ///  Raised before each simulated battle frame (Battle_UpdateFrame). Rollback may re-simulate this multiple times.
    /// </summary>
    event Action<BattleFrameUpdate>? PreBattleFrame;

    /// <summary>Raised after each simulated battle frame, when the frame's results can be read.</summary>
    event Action<BattleFrameUpdate>? PostBattleFrame;

    /// <summary>Raised when a fighter starts its intro, with the player index. Once per fighter and match; not raised when
    /// the game skips the intros, as it does for a rematch.</summary>
    event Action<int>? OnPlayerIntroStarted;

    /// <summary>Raised when the fighters can move ("Fight"), with the round number, from 1.</summary>
    event Action<int>? OnRoundStarted;

    /// <summary>Raised when a fighter is knocked out, with the player index of the one who lost. A double K.O. raises it for
    /// both; running out of time does not raise it.</summary>
    event Action<int>? OnKo;
}