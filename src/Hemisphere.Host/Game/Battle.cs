using Hemisphere.Data;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>
/// The battle's state, fighters and events. The static side is host-wide: the battle frame hook calls <see cref="OnPreBattleFrame"/> and
/// <see cref="OnPostBattleFrame"/>, which raise every plugin's handlers. Each instance is one plugin's
/// <see cref="IBattle"/>: its events have explicit <c>add</c> / <c>remove</c> accessors that go through
/// <see cref="ScopedEvent{T}"/>, so handler exceptions stay with the plugin and disposing removes every handler it
/// registered.
/// </summary>
[ScopedService(typeof(IBattle))]
internal sealed class Battle : IBattle, IDisposable
{
    private readonly ScopedEvent<BattleFrameUpdate> _preBattleFrame;
    private readonly ScopedEvent<BattleFrameUpdate> _postBattleFrame;
    private readonly ScopedEvent<int> _playerIntroStarted;
    private readonly ScopedEvent<int> _roundStarted;
    private readonly ScopedEvent<int> _ko;
    private readonly BattleState _state;
    private readonly BattlePlayers _players;

    [ServiceConstructor]
    public Battle(IPluginLog log, Framework framework, GameFlowHooks flow, IGameData gameData)
    {
        _state = new BattleState(framework, flow);
        _players = new BattlePlayers(_state, gameData);
        _preBattleFrame = new(h => PreBattleFrameHandlers += h, h => PreBattleFrameHandlers -= h, nameof(PreBattleFrame), log);
        _postBattleFrame = new(h => PostBattleFrameHandlers += h, h => PostBattleFrameHandlers -= h, nameof(PostBattleFrame), log);
        _playerIntroStarted = new(h => PlayerIntroStartedHandlers += h, h => PlayerIntroStartedHandlers -= h, nameof(OnPlayerIntroStarted), log);
        _roundStarted = new(h => RoundStartedHandlers += h, h => RoundStartedHandlers -= h, nameof(OnRoundStarted), log);
        _ko = new(h => KoHandlers += h, h => KoHandlers -= h, nameof(OnKo), log);
    }

    /// <summary>Every plugin's pre-frame handlers, already wrapped against exceptions.</summary>
    private static event Action<BattleFrameUpdate>? PreBattleFrameHandlers;

    /// <summary>Every plugin's post-frame handlers, already wrapped against exceptions.</summary>
    private static event Action<BattleFrameUpdate>? PostBattleFrameHandlers;

    // The same for the steps of a match.
    private static event Action<int>? PlayerIntroStartedHandlers;
    private static event Action<int>? RoundStartedHandlers;
    private static event Action<int>? KoHandlers;

    public GameMode? GameMode => _state.Mode;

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

    public event Action<int>? OnPlayerIntroStarted
    {
        add => _playerIntroStarted.Add(value);
        remove => _playerIntroStarted.Remove(value);
    }

    public event Action<int>? OnRoundStarted
    {
        add => _roundStarted.Add(value);
        remove => _roundStarted.Remove(value);
    }

    public event Action<int>? OnKo
    {
        add => _ko.Add(value);
        remove => _ko.Remove(value);
    }

    public static void RaisePlayerIntroStarted(int player) => PlayerIntroStartedHandlers?.Invoke(player);

    public static void RaiseRoundStarted(int round) => RoundStartedHandlers?.Invoke(round);

    public static void RaiseKo(int player) => KoHandlers?.Invoke(player);

    /// <summary>Called by the battle frame hook before the game simulates the frame.</summary>
    public static void OnPreBattleFrame(BattleFrameUpdate update) => PreBattleFrameHandlers?.Invoke(update);

    /// <summary>Called by the battle frame hook after the game simulated the frame.</summary>
    public static void OnPostBattleFrame(BattleFrameUpdate update) => PostBattleFrameHandlers?.Invoke(update);

    public void Dispose()
    {
        _preBattleFrame.Dispose();
        _postBattleFrame.Dispose();
        _playerIntroStarted.Dispose();
        _roundStarted.Dispose();
        _ko.Dispose();
    }
}
