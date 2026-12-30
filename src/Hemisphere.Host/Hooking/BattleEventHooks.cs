using System.Diagnostics.CodeAnalysis;
using Hemisphere.Data;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Unreal.Core;
using Reloaded.Hooks.Definitions.X64;

namespace Hemisphere.Host.Hooking;

/// <summary>Passes the game's own battle events on to <see cref="IBattle"/>. The game fires every Blueprint event through one
/// function, which is hooked here; an event belongs to the battle when its delegate lies inside the world's
/// <see cref="EventDispatcherObject"/>. Events nothing in the game listens to are seen too.</summary>
internal sealed unsafe class BattleEventHooks(Framework.Framework framework, BattlePlayers players)
{
    [Function(CallingConventions.Microsoft)]
    public delegate void BroadcastDelegate(nint multicastDelegate, nint parameters);

    private Hook<BroadcastDelegate>? _broadcast;

    // The dispatcher as of the last engine tick. A new world has its own, long before its first battle event.
    private nint _dispatcher;
    private nint _vtable;
    private bool _warnedThread;
    private readonly HashSet<string> _warnedIds = [];

    public void Install()
    {
        var broadcast = FMulticastScriptDelegate.Addresses.Broadcast.Value;
        if (broadcast == 0 || EventDispatcherObject.Addresses.Instance.Value == 0)
        {
            Logger.Warning("No battle event hook: the events of IBattle from HitLanded on will not run.");
            return;
        }

        framework.Update += _ => UpdateDispatcher();
        _broadcast = new Hook<BroadcastDelegate>((nint)broadcast, OnBroadcast);
        _broadcast.Enable();
        Logger.Info("Battle event hook installed.");
    }

    private void UpdateDispatcher()
    {
        var dispatcher = (nint)EventDispatcherObject.Instance();
        if (dispatcher == _dispatcher)
        {
            return;
        }

        _vtable = dispatcher == 0 ? 0 : *(nint*)dispatcher;
        _dispatcher = dispatcher;
    }

    // Runs for every Blueprint event in the game, so anything else has to get through quickly.
    private void OnBroadcast(nint multicastDelegate, nint parameters)
    {
        var offset = multicastDelegate - _dispatcher;
        if (offset is > 0 and < EventDispatcherObject.StructSize && _dispatcher != 0 && parameters != 0)
        {
            try
            {
                OnBattleEvent((int)offset, parameters);
            }
            catch (Exception ex)
            {
                // Never let an exception unwind into the engine.
                Logger.Error("Battle event dispatch failed.", ex);
            }
        }

        _broadcast!.Original(multicastDelegate, parameters);
    }

    private void OnBattleEvent(int offset, nint address)
    {
        // Freed since the last tick, and the memory is something else now.
        if (*(nint*)_dispatcher != _vtable)
        {
            return;
        }

        if (!framework.IsGameThread)
        {
            if (!_warnedThread)
            {
                _warnedThread = true;
                Logger.Warning("The game fired a battle event outside the game thread. Such events are not passed on.");
            }

            return;
        }

        switch (offset)
        {
            case EventDispatcherObject.OnHitOffset:
                var hit = (EventOnHitParam*)address;
                if (TryGetPlayer(hit->DamageCauser, "HitLanded", out var attacker) && TryGetPlayer(hit->HitPlayerId, "HitLanded", out var defender))
                {
                    Battle.RaiseHit(new HitEvent(attacker, defender, hit->Damage, hit->Position.ToVector3(), hit->HitDirectionNormal.ToVector3()));
                }

                break;
            case EventDispatcherObject.OnGuardOffset:
                var guard = (EventOnGuardParam*)address;
                if (TryGetPlayer(guard->DamageCauser, "HitGuarded", out var blocked))
                {
                    Battle.RaiseGuard(new GuardEvent(blocked, guard->Damage, guard->Position.ToVector3(), guard->HitDirectionNormal.ToVector3()));
                }

                break;
            case EventDispatcherObject.OnWallHitOffset:
                var wallHit = (EventOnWallHitParam*)address;
                if (TryGetPlayer(wallHit->PlayerId, "WallHit", out var wallHitPlayer))
                {
                    Battle.RaiseWallHit(new WallHitEvent(wallHitPlayer, wallHit->Damage, wallHit->Position.ToVector3(), wallHit->Direction.ToVector3()));
                }

                break;
            case EventDispatcherObject.OnWallBreakOffset:
                var wallBreak = (EventOnWallBreakParam*)address;
                if (TryGetPlayer(wallBreak->PlayerId, "WallBroken", out var wallBreakPlayer))
                {
                    Battle.RaiseWallBreak(new WallBreakEvent(wallBreakPlayer, wallBreak->WallAttribute, wallBreak->Position.ToVector3(),
                        wallBreak->Direction.ToVector3()));
                }

                break;
            case EventDispatcherObject.OnTimeUpOffset:
                var timeUp = (EventOnTimeUpParam*)address;
                if (timeUp->IsMatchDraw)
                {
                    Battle.RaiseTimeUp(null);
                }
                else if (TryGetPlayer(timeUp->WinningPlayerId, "TimeUp", out var winner))
                {
                    Battle.RaiseTimeUp(winner);
                }

                break;
            case EventDispatcherObject.OnRageStateChangedOffset:
                var rage = (EventOnRageStateChangedParam*)address;
                if (TryGetPlayer(rage->PlayerId, "RageChanged", out var ragePlayer))
                {
                    Battle.RaiseRageChanged(new RageChangedEvent(ragePlayer, rage->IsRage, rage->IsZone, rage->IsResume));
                }

                break;
            case EventDispatcherObject.OnRageArtsBeginOffset:
                if (TryGetPlayer(((EventOnRageArtsBeginParam*)address)->PlayerId, "RageArtStarted", out var starting))
                {
                    Battle.RaiseRageArtStarted(starting);
                }

                break;
            case EventDispatcherObject.OnRageArtsEndOffset:
                if (TryGetPlayer(((EventOnRageArtsEndParam*)address)->PlayerId, "RageArtEnded", out var ending))
                {
                    Battle.RaiseRageArtEnded(ending);
                }

                break;
            case EventDispatcherObject.OnZoneBeginOffset:
                var heat = (EventOnZoneBeginParam*)address;
                if (TryGetPlayer(heat->PlayerId, "HeatStarted", out var heatPlayer))
                {
                    Battle.RaiseHeatStarted(new HeatStartedEvent(heatPlayer, (HeatType)heat->Type, heat->Position.ToVector3()));
                }

                break;
            case EventDispatcherObject.OnZoneEndOffset:
                var heatEnd = (EventOnZoneEndParam*)address;
                if (TryGetPlayer(heatEnd->PlayerId, "HeatEnded", out var heatEndPlayer))
                {
                    Battle.RaiseHeatEnded(new HeatEndedEvent(heatEndPlayer, heatEnd->IsDoingZone, heatEnd->IsRage));
                }

                break;
        }
    }

    /// <summary>The fighter with the player number the game gives an event. Any number but 0 and 1 is logged once per event and
    /// the event is not passed on, since nobody has seen the game use one.</summary>
    private bool TryGetPlayer(int id, string eventName, [NotNullWhen(true)] out BattlePlayer? player)
    {
        player = players.Get(id);
        if (player is null && _warnedIds.Add(eventName))
        {
            Logger.Warning($"{eventName}: the game gave player number {id}, which is neither fighter. The event is not passed on.");
        }

        return player is not null;
    }
}
