using Hemisphere.Data;
using Hemisphere.GameModes;

namespace Hemisphere.Plugin.Services;

/// <summary>The running battle: its mode, round, time and fighters, and events for its frames and the steps of a
/// match.</summary>
/// <remarks>All events are raised on the game thread; an exception in a handler is logged. A <see cref="BattlePlayer"/> in an
/// event is live, so read what you need in the handler. From <see cref="HitLanded"/> on, events come straight from the game: it
/// is not checked yet whether online rollback can raise one twice.</remarks>
public interface IBattle : IHemisphereService
{
    /// <summary>The mode the battle is in. Null outside battle. A custom game mode counts as the mode it is based on. Use it
    /// on the game thread.</summary>
    GameMode? GameMode { get; }

    /// <summary>Whether the battle is an online match, or someone else's match you are watching. False outside battle, and in
    /// Practice while you wait for a match. Use it on the game thread.</summary>
    /// <remarks>Check it before you change anything about the fighters: online, both games have to stay the same.</remarks>
    bool IsOnline { get; }

    /// <summary>The battle state is paused.</summary>
    bool IsPaused { get; }

    /// <summary>Pauses the battle for your plugin, or ends its pause. Use it on the game thread.</summary>
    /// <example><code>
    /// Battle.SetPaused(true);
    /// await Modal.ShowMessage("Paused!");
    /// Battle.SetPaused(false);
    /// </code></example>
    /// <remarks>False only ends your own plugin's pause: the battle goes on once no menu and no other plugin pauses it. The
    /// player can't open the pause menu or the Practice menu while the battle is paused, so always end it again. It also ends
    /// with the battle, and when your plugin unloads. To pause for as long as a modal is open, use
    /// <see cref="UI.ModalChoiceOptions.PausesGame"/>.</remarks>
    /// <returns>False when the battle can't be paused: outside battle, in online matches, and while spectating.</returns>
    bool SetPaused(bool paused);

    /// <summary>The stage the battle is on, as in <see cref="IGameData.Stages"/>. Null outside battle, and when the stage is
    /// not in that list. Use it on the game thread.</summary>
    Stage? Stage { get; }

    /// <summary>The round being fought, from 1. 0 outside battle, and before the first round is set up. Use it on the game
    /// thread.</summary>
    int CurrentRound { get; }

    /// <summary>How many rounds a player has to win to take the match, as in <see cref="BattleOptions.RoundCount"/>. 0 when
    /// rounds don't count, as in Practice, and outside battle. Use it on the game thread.</summary>
    int RoundCount { get; }

    /// <summary>The time left in the round, to 1/60 second. It stands still while the fighters can't move. Null when the round
    /// has no time limit, and outside battle. Use it on the game thread.</summary>
    TimeSpan? Time { get; }

    /// <summary>The fighter you control. Null outside battle and when the CPU plays your side. Use it on the game
    /// thread.</summary>
    /// <remarks>With two players on one machine this is always 1P. In a replay or while spectating it can be the fighter whose
    /// side the match is shown from.</remarks>
    BattlePlayer? LocalPlayer { get; }

    /// <summary>Both fighters, by player index: 0 is the left side (1P), 1 the right side (2P). Always has two entries,
    /// which are null outside battle. Use it on the game thread.</summary>
    IReadOnlyList<BattlePlayer?> Players { get; }

    /// <summary>Raised before each simulated battle frame. Online rollback can simulate the same frame more than
    /// once.</summary>
    event Action<BattleFrameUpdate>? PreBattleFrame;

    /// <summary>Raised after each simulated battle frame, when the frame's results can be read.</summary>
    event Action<BattleFrameUpdate>? PostBattleFrame;
    
    /// <summary>Raised when a battle starts, on its first frame and before the intros. <see cref="Players"/> and
    /// <see cref="Stage"/> are ready.</summary>
    /// <remarks>Also raised for a rematch, a restart and Practice. Every start is followed by one
    /// <see cref="BattleEnded"/>.</remarks>
    event Action? BattleStarted;

    /// <summary>Raised when a fighter has won the last round, or when the battle is left before that.</summary>
    /// <remarks>After a finished battle the fighters can still be read in the handler; after one that was left they are gone.
    /// In an online match it comes half a second late, because rollback can still take the last hit back.</remarks>
    event Action<BattleEndedEvent>? BattleEnded;

    // TODO: Move these Binds into the BattlePlayer itself so binds can be isolated to the player.

    /// <summary>Raised when a fighter starts its intro, with that fighter. Once per fighter and match; not raised when
    /// the game skips the intros, as it does for a rematch.</summary>
    event Action<BattlePlayer>? PlayerIntroStarted;

    /// <summary>Raised when a round is set up, with the round number, from 1: the fighters are back in their places with full
    /// health, and can't move until "Fight" (<see cref="RoundFightStarted"/>).</summary>
    /// <remarks>The first round starts after the intros. In Practice it is raised once, when the battle starts.</remarks>
    event Action<int>? RoundStarted;

    /// <summary>Raised when the fighters can move ("Fight"), with the round number, from 1.</summary>
    /// <remarks>Practice has no "Fight", so there it is raised right after <see cref="RoundStarted"/>.</remarks>
    event Action<int>? RoundFightStarted;

    /// <summary>Raised when a fighter is knocked out, with the one who lost. A double K.O. raises it for
    /// both; running out of time does not raise it.</summary>
    event Action<BattlePlayer>? KnockedOut;

    // The events below come straight from the game's own battle events (its EventDispatcherObject), just before the game's
    // effects and stage react to them.

    /// <summary>Raised when an attack hits.</summary>
    event Action<HitEvent>? HitLanded;

    /// <summary>Raised when an attack is blocked.</summary>
    event Action<GuardEvent>? HitGuarded;

    /// <summary>Raised when a fighter hits a wall.</summary>
    event Action<WallHitEvent>? WallHit;

    /// <summary>Raised when a wall breaks.</summary>
    event Action<WallBreakEvent>? WallBroken;

    /// <summary>Raised when the round runs out of time, with the winner, or null when it is a draw.</summary>
    event Action<BattlePlayer?>? TimeUp;

    /// <summary>Raised when a fighter enters or leaves Rage.</summary>
    event Action<RageChangedEvent>? RageChanged;

    /// <summary>Raised when a fighter starts a Rage Art, with that fighter.</summary>
    event Action<BattlePlayer>? RageArtStarted;

    /// <summary>Raised when a Rage Art is over, with the fighter who did it.</summary>
    event Action<BattlePlayer>? RageArtEnded;

    /// <summary>Raised when a fighter enters Heat.</summary>
    event Action<HeatStartedEvent>? HeatStarted;

    /// <summary>Raised when a fighter's Heat is over.</summary>
    event Action<HeatEndedEvent>? HeatEnded;
}
