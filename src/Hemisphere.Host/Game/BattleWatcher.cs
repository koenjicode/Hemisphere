using Hemisphere.Data;
using PolarisStructs.Tekken.Battle;

namespace Hemisphere.Host.Framework;

/// <summary>Turns the state after each simulated frame into <see cref="Battle"/>'s start, end, intro, round and K.O. events,
/// each raised once despite rollback. Game thread only.</summary>
internal static unsafe class BattleWatcher
{
    // Rollback goes back fewer frames than this; a new intro or round starts at frame 1.
    private const int RollbackFrames = 30;

    /// <summary>The fighters the events pass. Set once at start-up; no events run before that.</summary>
    public static BattlePlayers? Fighters { get; set; }

    /// <summary>Tells whether a battle is on screen and online. Set once at start-up.</summary>
    public static BattleState? State { get; set; }

    /// <summary>The pause to end with the battle. Set once at start-up.</summary>
    public static BattlePause? Pause { get; set; }

    private static readonly BattleTracker Tracker = new();
    private static readonly RoundTracker Rounds = new();
    private static GameScreen _screen;

    private static readonly bool[] Introduced = new bool[2];
    private static readonly bool[] KnockedOut = new bool[2];
    private static readonly float[] Healths = new float[2];
    private static int _mode = -1;
    private static int _frame;

    /// <summary>Health of a player when it was last fighting, in percent of its max.</summary>
    public static float GetHealth(int player) => Healths[player];

    public static void Update()
    {
        var battle = BattleModule.Instance();
        var players = PlayerManager.Instance();
        if (battle == null || players == null || Fighters == null)
        {
            return;
        }

        var previousMode = _mode;
        var isRestarted = battle->FrameNumber < _frame - RollbackFrames;
        _mode = battle->BattleMode;
        _frame = battle->FrameNumber;

        if (State is { IsBattleScreen: true } state)
        {
            Raise(Tracker.Update(new BattleTracker.Frame(_mode, _frame, battle->Round, battle->WinnerSide, state.IsOnline)));
        }

        var round = Rounds.Update(_mode, _frame, battle->Round);
        if (round.IsStarted)
        {
            Array.Clear(KnockedOut);
            Battle.RaiseRoundStarted(battle->Round);
        }

        if (round.IsFightStarted)
        {
            Battle.RaiseRoundFightStarted(battle->Round);
        }

        var intro = BattleModule.GetIntroPlayer(battle, players->GetPlayer(0));
        if (intro >= 0)
        {
            UpdateIntro(intro, previousMode, isRestarted);
            return;
        }

        if (_mode is BattleModule.ModeFighting or BattleModule.ModePractice)
        {
            for (var i = 0; i < Healths.Length; i++)
            {
                var player = players->GetPlayer(i);
                if (player != null)
                {
                    var max = player->MaxHealth.FixedValue;
                    Healths[i] = max <= 0 ? 0 : Math.Clamp(player->Health.FixedValue / max * 100, 0, 100);
                }
            }
        }

        // Not when rollback went back into the round before: its K.O. has been raised.
        if (_mode != BattleModule.ModeRoundCall && battle->Round == Rounds.Round && battle->IsRoundDecided)
        {
            UpdateKo(players);
        }
    }

    /// <summary>Called when the game opens another screen: a battle that was still running has been left.</summary>
    public static void OnScreenChanged(GameScreen screen)
    {
        var previous = _screen;
        _screen = screen;

        // A battle can start on the loading screen, so going from there to the battle does not end it.
        if (previous == GameScreen.Battle || screen is not (GameScreen.Battle or GameScreen.Loading))
        {
            Raise(Tracker.Leave());
            Rounds.Reset();
            Fighters?.ForgetMoves();
            Pause?.ReleaseAll();
        }
    }

    private static void Raise(BattleTracker.Changes changes)
    {
        if (changes.Ended is { } ended)
        {
            Pause?.ReleaseAll();
            Battle.RaiseBattleEnded(new BattleEndedEvent(
                ended.WinnerSide is { } side ? Fighters!.Get(side) : null, ended.IsFinished));
        }

        if (changes.IsStarted)
        {
            Rounds.Reset();
            Fighters!.ForgetMoves();
            Pause?.ReleaseAll();
            Battle.RaiseBattleStarted();
        }
    }

    private static void UpdateIntro(int player, int previousMode, bool isRestarted)
    {
        // The other intro, or the round call when rollback goes back over its start, belongs to the same match.
        var isSameMatch = previousMode == _mode
            ? !isRestarted
            : previousMode is BattleModule.ModeIntroPlayer0 or BattleModule.ModeIntroPlayer1 or BattleModule.ModeSingleIntro
                or BattleModule.ModeRoundCall;
        if (!isSameMatch)
        {
            Array.Clear(Introduced);
        }

        if (!Introduced[player])
        {
            Introduced[player] = true;
            Battle.RaisePlayerIntroStarted(Fighters!.Get(player)!);
        }
    }

    private static void UpdateKo(PlayerManager* players)
    {
        for (var i = 0; i < KnockedOut.Length; i++)
        {
            var player = players->GetPlayer(i);
            if (!KnockedOut[i] && player != null && player->Health.FixedValue <= 0)
            {
                KnockedOut[i] = true;
                Battle.RaiseKo(Fighters!.Get(i)!);
            }
        }
    }
}
