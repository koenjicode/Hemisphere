using Hemisphere.Host.Plugins;
﻿using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IGameFlow"/>, over the host-wide <see cref="GameFlowHooks"/>.</summary>
[ScopedService(typeof(IGameFlow))]
internal sealed class GameFlow : IGameFlow, IDisposable, IPluginCleanup
{
    /// <summary>The plugin's own ScreenChanged and OnlineStateChanged handlers; the [ScreenOpened]/[ScreenClosed]
    /// connection Hemisphere made stays.</summary>
    public void UnbindAll()
    {
        _screenChanged.Clear();
        _onlineStateChanged.Clear();
    }

    void IPluginCleanup.CleanUp() => UnbindAll();

    private readonly GameFlowHooks _hooks;
    private readonly IPluginLog _log;
    private readonly ScopedEvent<GameScreen> _screenChanged;
    private readonly ScopedEvent<OnlineState> _onlineStateChanged;
    private readonly ScopedEvent<GameScreen> _screenMethods;

    [ServiceConstructor]
    public GameFlow(GameFlowHooks hooks, IPluginLog log)
    {
        _hooks = hooks;
        _log = log;
        _screenChanged = new(h => hooks.ScreenChanged += h, h => hooks.ScreenChanged -= h, nameof(ScreenChanged), log);
        _screenMethods = new(h => hooks.ScreenChanged += h, h => hooks.ScreenChanged -= h, "screen method", log);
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

    /// <summary>Hemisphere's own handler that calls the plugin's [ScreenOpened]/[ScreenClosed] methods; not removed by
    /// <see cref="UnbindAll"/>.</summary>
    internal void AddScreenMethods(Action<GameScreen> handler) => _screenMethods.Add(handler);

    public void Dispose()
    {
        _screenChanged.Dispose();
        _onlineStateChanged.Dispose();
        _screenMethods.Dispose();
    }
}
