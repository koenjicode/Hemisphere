using Hemisphere.Data;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IBattle"/>. The static side is host-wide: the battle frame hook calls
/// <see cref="OnPreBattleFrame"/> and <see cref="OnPostBattleFrame"/>, which raise every plugin's handlers. Events go through
/// <see cref="ScopedEvent{T}"/>.</summary>
[ScopedService(typeof(IBattle))]
internal sealed partial class Battle : IBattle, IDisposable
{

    private readonly ScopedEvent<BattleFrameUpdate> _preBattleFrame;
    private readonly ScopedEvent<BattleFrameUpdate> _postBattleFrame;
    private readonly ScopedEvent _battleStarted;
    private readonly ScopedEvent<BattleEndedEvent> _battleEnded;
    private readonly ScopedEvent<BattlePlayer> _playerIntroStarted;
    private readonly ScopedEvent<int> _roundStarted;
    private readonly ScopedEvent<int> _roundFightStarted;
    private readonly ScopedEvent<BattlePlayer> _ko;
    private readonly BattleState _state;
    private readonly BattlePlayers _players;
    private readonly BattlePause _pause;
    private readonly Framework _framework;
    private readonly IPluginLog _log;

    [ServiceConstructor]
    public Battle(IPluginLog log, BattleState state, BattlePlayers players, BattlePause pause, Framework framework)
    {
        _log = log;
        _pause = pause;
        _framework = framework;
        _state = state;
        _players = players;
        _preBattleFrame = new(h => PreBattleFrameHandlers += h, h => PreBattleFrameHandlers -= h, nameof(PreBattleFrame), log);
        _postBattleFrame = new(h => PostBattleFrameHandlers += h, h => PostBattleFrameHandlers -= h, nameof(PostBattleFrame), log);
        _battleStarted = new(h => BattleStartedHandlers += h, h => BattleStartedHandlers -= h, nameof(BattleStarted), log);
        _battleEnded = new(h => BattleEndedHandlers += h, h => BattleEndedHandlers -= h, nameof(BattleEnded), log);
        _playerIntroStarted = new(h => PlayerIntroStartedHandlers += h, h => PlayerIntroStartedHandlers -= h, nameof(PlayerIntroStarted), log);
        _roundStarted = new(h => RoundStartedHandlers += h, h => RoundStartedHandlers -= h, nameof(RoundStarted), log);
        _roundFightStarted = new(h => RoundFightStartedHandlers += h, h => RoundFightStartedHandlers -= h, nameof(RoundFightStarted), log);
        _ko = new(h => KoHandlers += h, h => KoHandlers -= h, nameof(KnockedOut), log);
        _hit = new(h => HitHandlers += h, h => HitHandlers -= h, nameof(HitLanded), log);
        _guard = new(h => GuardHandlers += h, h => GuardHandlers -= h, nameof(HitGuarded), log);
        _wallHit = new(h => WallHitHandlers += h, h => WallHitHandlers -= h, nameof(WallHit), log);
        _wallBreak = new(h => WallBreakHandlers += h, h => WallBreakHandlers -= h, nameof(WallBroken), log);
        _timeUp = new(h => TimeUpHandlers += h, h => TimeUpHandlers -= h, nameof(TimeUp), log);
        _rageChanged = new(h => RageChangedHandlers += h, h => RageChangedHandlers -= h, nameof(RageChanged), log);
        _rageArtStarted = new(h => RageArtStartedHandlers += h, h => RageArtStartedHandlers -= h, nameof(RageArtStarted), log);
        _rageArtEnded = new(h => RageArtEndedHandlers += h, h => RageArtEndedHandlers -= h, nameof(RageArtEnded), log);
        _heatStarted = new(h => HeatStartedHandlers += h, h => HeatStartedHandlers -= h, nameof(HeatStarted), log);
        _heatEnded = new(h => HeatEndedHandlers += h, h => HeatEndedHandlers -= h, nameof(HeatEnded), log);
    }

    private static event Action<BattleFrameUpdate>? PreBattleFrameHandlers;

    private static event Action<BattleFrameUpdate>? PostBattleFrameHandlers;

    // The same for the steps of a match.
    private static event Action? BattleStartedHandlers;
    private static event Action<BattleEndedEvent>? BattleEndedHandlers;
    private static event Action<BattlePlayer>? PlayerIntroStartedHandlers;
    private static event Action<int>? RoundStartedHandlers;
    private static event Action<int>? RoundFightStartedHandlers;
    private static event Action<BattlePlayer>? KoHandlers;

    public GameMode? GameMode => _state.Mode;

    public bool IsOnline => _state.Mode is not null && _state.IsOnline;

    public bool IsPaused => _state.Mode is not null && _state.IsPaused;

    public bool SetPaused(bool paused)
    {
        if (_framework is { HasGameThread: true, IsGameThread: false })
        {
            throw new InvalidOperationException(
                "A battle can only be paused on the game thread. Use IFramework.RunOnGameThread.");
        }

        if (!paused)
        {
            _pause.Release(this);
            return true;
        }

        if (_pause.Pause(this) is { } problem)
        {
            _log.Warning($"{nameof(SetPaused)} did not pause the battle: {problem}.");
            return false;
        }

        return true;
    }

    public Stage? Stage => _players.Stage;

    public int CurrentRound => _state.CurrentRound;

    public int RoundCount => _state.RoundCount;

    public TimeSpan? Time => _state.Time;

    public BattlePlayer? LocalPlayer => _players.Local;

    public IReadOnlyList<BattlePlayer?> Players => _players;

    public event Action<BattleFrameUpdate>? PreBattleFrame
    {
        add => _preBattleFrame.Add(value);
        remove => _preBattleFrame.Remove(value);
    }

    public event Action<BattleFrameUpdate>? PostBattleFrame
    {
        add => _postBattleFrame.Add(value);
        remove => _postBattleFrame.Remove(value);
    }

    public event Action? BattleStarted
    {
        add => _battleStarted.Add(value);
        remove => _battleStarted.Remove(value);
    }

    public event Action<BattleEndedEvent>? BattleEnded
    {
        add => _battleEnded.Add(value);
        remove => _battleEnded.Remove(value);
    }

    public event Action<BattlePlayer>? PlayerIntroStarted
    {
        add => _playerIntroStarted.Add(value);
        remove => _playerIntroStarted.Remove(value);
    }

    public event Action<int>? RoundStarted
    {
        add => _roundStarted.Add(value);
        remove => _roundStarted.Remove(value);
    }

    public event Action<int>? RoundFightStarted
    {
        add => _roundFightStarted.Add(value);
        remove => _roundFightStarted.Remove(value);
    }

    public event Action<BattlePlayer>? KnockedOut
    {
        add => _ko.Add(value);
        remove => _ko.Remove(value);
    }

    public static void RaiseBattleStarted() => BattleStartedHandlers?.Invoke();

    public static void RaiseBattleEnded(BattleEndedEvent args) => BattleEndedHandlers?.Invoke(args);

    public static void RaisePlayerIntroStarted(BattlePlayer player) => PlayerIntroStartedHandlers?.Invoke(player);

    public static void RaiseRoundStarted(int round) => RoundStartedHandlers?.Invoke(round);

    public static void RaiseRoundFightStarted(int round) => RoundFightStartedHandlers?.Invoke(round);

    public static void RaiseKo(BattlePlayer player) => KoHandlers?.Invoke(player);

    /// <summary>Host work that must run inside the battle update, before plugins' pre-frame handlers. Game thread.</summary>
    public static event Action? HostPreBattleFrame;

    /// <summary>Called by the battle frame hook before the game simulates the frame.</summary>
    public static void OnPreBattleFrame(BattleFrameUpdate update)
    {
        HostPreBattleFrame?.Invoke();
        PreBattleFrameHandlers?.Invoke(update);
    }

    /// <summary>Called by the battle frame hook after the game simulated the frame.</summary>
    public static void OnPostBattleFrame(BattleFrameUpdate update) => PostBattleFrameHandlers?.Invoke(update);

    public void Dispose()
    {
        _ = _framework.RunOnGameThread(() => _pause.Release(this));
        _preBattleFrame.Dispose();
        _postBattleFrame.Dispose();
        _battleStarted.Dispose();
        _battleEnded.Dispose();
        _playerIntroStarted.Dispose();
        _roundStarted.Dispose();
        _roundFightStarted.Dispose();
        _ko.Dispose();
        DisposeGameEvents();
    }
}
