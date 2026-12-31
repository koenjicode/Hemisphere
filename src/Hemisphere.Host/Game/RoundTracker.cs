using PolarisStructs.Tekken.Battle;

namespace Hemisphere.Host.Framework;

/// <summary>Works out from the battle's frames when a round starts: on the first frame after the game has set it up, which puts the
/// fighters back in their places and fills their health; and when they can move. Each happens once per round, also when rollback goes
/// back over it.</summary>
internal sealed class RoundTracker
{
    // Rollback goes back fewer frames than this; an intro and a round call start at frame 1.
    private const int RollbackFrames = 30;

    private int _mode = -1;
    private int _number;
    private bool _isFought;

    /// <summary>What to raise, in this order.</summary>
    public readonly record struct Changes(bool IsStarted, bool IsFightStarted);

    /// <summary>The round that started last, or 0 when none has in this match.</summary>
    public int Round { get; private set; }

    /// <summary>Forgets the rounds of the last match.</summary>
    public void Reset()
    {
        Round = 0;
        _isFought = false;
    }

    /// <summary>Called after each simulated frame.</summary>
    public Changes Update(int mode, int number, int round)
    {
        // Restarted from the pause menu before "Fight". Rollback can go back this far too, but only into the round before.
        if (IsBeforeFight(_mode) && IsBeforeFight(mode) && number < _number - RollbackFrames)
        {
            Reset();
        }

        _mode = mode;
        _number = number;

        var isStarted = mode switch
        {
            // The same number again is a restart when that round has been fought. Rollback from "Fight" goes back to the call's end.
            BattleModule.ModeRoundCall => round != Round || (_isFought && number < RollbackFrames),

            // Rounds without a call. A lower number is the round before, which rollback went back to.
            BattleModule.ModeFighting => round > Round,

            // Practice has no calls, and its resets don't start another round.
            BattleModule.ModePractice => Round == 0,
            _ => false,
        };
        if (isStarted)
        {
            Round = round;
            _isFought = false;
        }

        var isFightStarted = !_isFought && round == Round
            && (mode is BattleModule.ModeFighting or BattleModule.ModePractice);
        if (isFightStarted)
        {
            _isFought = true;
        }

        return new Changes(isStarted, isFightStarted);
    }

    private static bool IsBeforeFight(int mode) =>
        mode is BattleModule.ModeIntroPlayer0 or BattleModule.ModeIntroPlayer1 or BattleModule.ModeSingleIntro
            or BattleModule.ModeRoundCall;
}
