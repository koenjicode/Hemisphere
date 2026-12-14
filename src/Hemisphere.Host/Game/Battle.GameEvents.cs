using Hemisphere.Data;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

// The events Hooking.BattleEventHooks passes on from the game, set up like the ones in Battle.cs.
internal sealed partial class Battle
{
    private readonly ScopedEvent<HitEvent> _hit;
    private readonly ScopedEvent<GuardEvent> _guard;
    private readonly ScopedEvent<WallHitEvent> _wallHit;
    private readonly ScopedEvent<WallBreakEvent> _wallBreak;
    private readonly ScopedEvent<BattlePlayer?> _timeUp;
    private readonly ScopedEvent<RageChangedEvent> _rageChanged;
    private readonly ScopedEvent<BattlePlayer> _rageArtStarted;
    private readonly ScopedEvent<BattlePlayer> _rageArtEnded;
    private readonly ScopedEvent<HeatStartedEvent> _heatStarted;
    private readonly ScopedEvent<HeatEndedEvent> _heatEnded;

    private static event Action<HitEvent>? HitHandlers;
    private static event Action<GuardEvent>? GuardHandlers;
    private static event Action<WallHitEvent>? WallHitHandlers;
    private static event Action<WallBreakEvent>? WallBreakHandlers;
    private static event Action<BattlePlayer?>? TimeUpHandlers;
    private static event Action<RageChangedEvent>? RageChangedHandlers;
    private static event Action<BattlePlayer>? RageArtStartedHandlers;
    private static event Action<BattlePlayer>? RageArtEndedHandlers;
    private static event Action<HeatStartedEvent>? HeatStartedHandlers;
    private static event Action<HeatEndedEvent>? HeatEndedHandlers;

    public event Action<HitEvent>? OnHit
    {
        add => _hit.Add(value);
        remove => _hit.Remove(value);
    }

    public event Action<GuardEvent>? OnGuard
    {
        add => _guard.Add(value);
        remove => _guard.Remove(value);
    }

    public event Action<WallHitEvent>? OnWallHit
    {
        add => _wallHit.Add(value);
        remove => _wallHit.Remove(value);
    }

    public event Action<WallBreakEvent>? OnWallBreak
    {
        add => _wallBreak.Add(value);
        remove => _wallBreak.Remove(value);
    }

    public event Action<BattlePlayer?>? OnTimeUp
    {
        add => _timeUp.Add(value);
        remove => _timeUp.Remove(value);
    }

    public event Action<RageChangedEvent>? OnRageChanged
    {
        add => _rageChanged.Add(value);
        remove => _rageChanged.Remove(value);
    }

    public event Action<BattlePlayer>? OnRageArtStarted
    {
        add => _rageArtStarted.Add(value);
        remove => _rageArtStarted.Remove(value);
    }

    public event Action<BattlePlayer>? OnRageArtEnded
    {
        add => _rageArtEnded.Add(value);
        remove => _rageArtEnded.Remove(value);
    }

    public event Action<HeatStartedEvent>? OnHeatStarted
    {
        add => _heatStarted.Add(value);
        remove => _heatStarted.Remove(value);
    }

    public event Action<HeatEndedEvent>? OnHeatEnded
    {
        add => _heatEnded.Add(value);
        remove => _heatEnded.Remove(value);
    }

    public static void RaiseHit(HitEvent args) => HitHandlers?.Invoke(args);

    public static void RaiseGuard(GuardEvent args) => GuardHandlers?.Invoke(args);

    public static void RaiseWallHit(WallHitEvent args) => WallHitHandlers?.Invoke(args);

    public static void RaiseWallBreak(WallBreakEvent args) => WallBreakHandlers?.Invoke(args);

    public static void RaiseTimeUp(BattlePlayer? winner) => TimeUpHandlers?.Invoke(winner);

    public static void RaiseRageChanged(RageChangedEvent args) => RageChangedHandlers?.Invoke(args);

    public static void RaiseRageArtStarted(BattlePlayer player) => RageArtStartedHandlers?.Invoke(player);

    public static void RaiseRageArtEnded(BattlePlayer player) => RageArtEndedHandlers?.Invoke(player);

    public static void RaiseHeatStarted(HeatStartedEvent args) => HeatStartedHandlers?.Invoke(args);

    public static void RaiseHeatEnded(HeatEndedEvent args) => HeatEndedHandlers?.Invoke(args);

    private void DisposeGameEvents()
    {
        _hit.Dispose();
        _guard.Dispose();
        _wallHit.Dispose();
        _wallBreak.Dispose();
        _timeUp.Dispose();
        _rageChanged.Dispose();
        _rageArtStarted.Dispose();
        _rageArtEnded.Dispose();
        _heatStarted.Dispose();
        _heatEnded.Dispose();
    }
}
