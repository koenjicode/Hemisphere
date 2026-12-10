using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Battle events. The static side is host-wide: the battle frame hook calls <see cref="OnPreBattleFrame"/> and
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

    [ServiceConstructor]
    public Battle(IPluginLog log)
    {
        _preBattleFrame = new(h => PreBattleFrameHandlers += h, h => PreBattleFrameHandlers -= h, nameof(PreBattleFrame), log);
        _postBattleFrame = new(h => PostBattleFrameHandlers += h, h => PostBattleFrameHandlers -= h, nameof(PostBattleFrame), log);
    }

    /// <summary>Every plugin's pre-frame handlers, already wrapped against exceptions.</summary>
    private static event Action<BattleFrameUpdate>? PreBattleFrameHandlers;

    /// <summary>Every plugin's post-frame handlers, already wrapped against exceptions.</summary>
    private static event Action<BattleFrameUpdate>? PostBattleFrameHandlers;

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

    /// <summary>Called by the battle frame hook before the game simulates the frame.</summary>
    public static void OnPreBattleFrame(BattleFrameUpdate update) => PreBattleFrameHandlers?.Invoke(update);

    /// <summary>Called by the battle frame hook after the game simulated the frame.</summary>
    public static void OnPostBattleFrame(BattleFrameUpdate update) => PostBattleFrameHandlers?.Invoke(update);

    public void Dispose()
    {
        _preBattleFrame.Dispose();
        _postBattleFrame.Dispose();
    }
}
