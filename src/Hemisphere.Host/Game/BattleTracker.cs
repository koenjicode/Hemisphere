using PolarisStructs.Tekken.Battle;

namespace Hemisphere.Host.Framework;

/// <summary>Works out from the battle's frames when a match starts and ends. Every start gets one end, also when rollback goes back
/// over either of them, the player restarts the match, or it is left.</summary>
internal sealed class BattleTracker
{
    // Rollback goes back fewer frames than this; an intro and a round call start at frame 1.
    private const int RollbackFrames = 30;

    private bool _isRunning;
    private int _foughtRound;
    private int _winner = BattleModule.NoWinner;
    private int _framesDecided;

    /// <summary>What <see cref="BattleModule"/> says after a simulated frame.</summary>
    public readonly record struct Frame(int Mode, int Number, int Round, int Winner, bool IsOnline);

    /// <summary>How a match ended: the side that won, if any, and whether it was fought to the end.</summary>
    public readonly record struct Ending(int? WinnerSide, bool IsFinished);

    /// <summary>What to raise, the end of the last match first.</summary>
    public readonly record struct Changes(Ending? Ended, bool IsStarted);

    public Changes Update(Frame frame)
    {
        Ending? ended = null;
        if (_isRunning && IsNewMatch(frame))
        {
            ended = End();
        }

        // The last match's winner stays there until the game sets up the next one.
        var isStarted = !_isRunning && frame.Winner == BattleModule.NoWinner;
        if (isStarted)
        {
            _isRunning = true;
            _foughtRound = 0;
        }

        if (!_isRunning)
        {
            return new Changes(ended, false);
        }

        if (frame.Mode == BattleModule.ModeFighting)
        {
            _foughtRound = frame.Round;
        }

        _framesDecided = frame.Winner == BattleModule.NoWinner ? 0 : _framesDecided + 1;
        _winner = frame.Winner;
        if (_framesDecided > (frame.IsOnline ? RollbackFrames : 0))
        {
            ended = End();
        }

        return new Changes(ended, isStarted);
    }

    /// <summary>The battle is gone.</summary>
    public Changes Leave() => new(_isRunning ? End() : null, false);

    /// <summary>A round has been fought, and now an intro or a round call starts that isn't the next round's. When rollback goes back
    /// into a round call instead, that is near its end.</summary>
    private bool IsNewMatch(Frame frame) =>
        _foughtRound > 0
        && frame.Winner == BattleModule.NoWinner
        && frame.Number < RollbackFrames
        && frame.Round <= _foughtRound
        && frame.Mode is BattleModule.ModeIntroPlayer0 or BattleModule.ModeIntroPlayer1 or BattleModule.ModeSingleIntro
            or BattleModule.ModeRoundCall;

    private Ending End()
    {
        var isFinished = _winner != BattleModule.NoWinner;
        var ending = new Ending(_winner is 0 or 1 ? _winner : null, isFinished);
        _isRunning = false;
        _foughtRound = 0;
        _winner = BattleModule.NoWinner;
        _framesDecided = 0;
        return ending;
    }
}
