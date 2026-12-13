using Hemisphere.Data;

namespace Hemisphere.Plugin.Services;

/// <summary>Arguments of <see cref="IBattle.PreBattleFrame"/> and <see cref="IBattle.PostBattleFrame"/>.</summary>
/// <param name="Flag">First argument of the game's battle frame function. Meaning not mapped yet.</param>
/// <param name="StepTime">Second argument (a float the game stores in the training module). Meaning not mapped yet.</param>
public readonly record struct BattleFrameUpdate(bool Flag, float StepTime);

/// <summary>The running battle: its mode, round, time and fighters, and events around each simulated battle frame and at the steps of a
/// match.</summary>
/// <remarks>All events are raised on the game thread. An exception thrown by a handler is logged and does not reach
/// other plugins or the game. A player index is 0 for the left side (1P) and 1 for the right side (2P).</remarks>
public interface IBattle : IHemisphereService
{
    /// <summary>The mode the battle is in. Null outside battle. A custom game mode counts as the mode it is based on. Use it
    /// on the game thread.</summary>
    GameMode? GameMode { get; }

    /// <summary>The round being fought, from 1. 0 outside battle, and before the first round is set up. Use it on the game
    /// thread.</summary>
    int CurrentRound { get; }

    /// <summary>How many rounds a player has to win to take the match, as in <see cref="BattleOptions.RoundCount"/>. 0 when
    /// rounds don't count, as in Practice, and outside battle. Use it on the game thread.</summary>
    int RoundCount { get; }

    /// <summary>The time left in the round. It stands still while the fighters can't move. Null when the round has no time
    /// limit, and outside battle. Use it on the game thread.</summary>
    /// <remarks>It has a battle frame's precision (1/60 second). The game's own timer shows whole seconds.</remarks>
    TimeSpan? Time { get; }

    /// <summary>The fighter you control. Null outside battle and when the CPU plays your side, as in CPU vs CPU.</summary>
    /// <remarks>With two players on one machine this is always 1P. In a replay or while watching someone else's match it can
    /// be the fighter whose side the match is shown from. Use it on the game thread.</remarks>
    BattlePlayer? LocalPlayer { get; }

    /// <summary>Both fighters, by player index: 0 is the left side (1P), 1 the right side (2P). Always has two entries,
    /// which are null outside battle. Use it on the game thread.</summary>
    IReadOnlyList<BattlePlayer?> Players { get; }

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