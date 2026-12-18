using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IGameFlow"/>, over the host-wide <see cref="GameFlowHooks"/>.</summary>
[ScopedService(typeof(IGameFlow))]
internal sealed class GameFlow : IGameFlow, IDisposable
{
    private readonly GameFlowHooks _hooks;
    private readonly IPluginLog _log;
    private readonly ScopedEvent<GameScreen> _screenChanged;
    private readonly ScopedEvent<OnlineState> _onlineStateChanged;

    [ServiceConstructor]
    public GameFlow(GameFlowHooks hooks, IPluginLog log)
    {
        _hooks = hooks;
        _log = log;
        _screenChanged = new(h => hooks.ScreenChanged += h, h => hooks.ScreenChanged -= h, nameof(ScreenChanged), log);
        _onlineStateChanged = new(
            h => hooks.OnlineStateChanged += h, h => hooks.OnlineStateChanged -= h, nameof(OnlineStateChanged), log);
    }

    public int CurrentMode => _hooks.CurrentMode;

    public GameScreen CurrentScreen => _hooks.CurrentScreen;

    public event Action<GameScreen>? ScreenChanged
    {
        add => _screenChanged.Add(value);
        remove => _screenChanged.Remove(value);
    }

    public OnlineMatchType OnlineMatch => _hooks.Online.Match;

    public bool IsSpectating => _hooks.Online.IsSpectating;

    public event Action<OnlineState>? OnlineStateChanged
    {
        add => _onlineStateChanged.Add(value);
        remove => _onlineStateChanged.Remove(value);
    }

    public Task<bool> OpenCharacterSelect(CharacterSelectOptions? options = null) =>
        _hooks.OpenCharacterSelect(options ?? new CharacterSelectOptions(), _log);

    public Task<bool> CreateBattle(BattleOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return _hooks.CreateBattle(options, _log);
    }

    public void Dispose()
    {
        _screenChanged.Dispose();
        _onlineStateChanged.Dispose();
    }
}
