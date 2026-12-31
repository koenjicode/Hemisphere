using Hemisphere.Data;
using Hemisphere.GameModes;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Match;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// <see cref="ModeContext.ApplyExtraProperty"/>: hands a moveset extra property to the game's own handler, the way the game
/// does outside movesets (a property on the stack, the other arguments zero). Calls are queued and run at the start of the next
/// battle frame, inside the game's battle update (<see cref="global::Hemisphere.Host.Framework.Battle.HostPreBattleFrame"/>), so a call made while the
/// game is paused waits for the unpause. Effects and sounds started outside the update looked to be dropped in game. Damage and healing only store a pending value on the fighter, which the next player
/// update applies with the game's own bookkeeping, so health and "damage taken" stay consistent.
/// </summary>
internal sealed unsafe partial class GameFlowHooks
{
    // MatchSettings.MatchType of an online match (set at the end of the online setup, +5D37630). Practice is 1.
    private const int OnlineMatchKind = 4;

    // The handler's switch needs bit 15; IDs are 16-bit in movesets.
    private const int FirstPropertyId = 0x8000;
    private const int LastPropertyId = 0xFFFF;

    private readonly Queue<(ModeSession Session, BattlePlayer Player, int Id, int Value, IPluginLog Log)> _pendingProperties = new();
    private bool _propertyFrameHooked;
    private ModeSession? _warnedOnline;

    /// <summary>Queues a property for a session's battle. False when it was refused. Game thread only.</summary>
    public bool ApplyExtraProperty(ModeSession session, BattlePlayer player, int propertyId, int value, IPluginLog log)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(propertyId, FirstPropertyId);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(propertyId, LastPropertyId);

        if (session != _session || session.Current is not ModeStep.Battle)
        {
            log.Warning($"Extra property 0x{propertyId:X} was not applied: no battle of this mode is running.");
            return false;
        }

        if (IsOnline())
        {
            if (_warnedOnline != session)
            {
                _warnedOnline = session;
                log.Warning("Extra properties are not applied in online matches.");
            }

            return false;
        }

        if (ExtraProperty.Addresses.Apply.Value == 0)
        {
            log.Warning("Extra properties are not available on this game version.");
            return false;
        }

        if (player.Address == 0)
        {
            log.Warning($"Extra property 0x{propertyId:X} was not applied: {player} is not in the battle.");
            return false;
        }

        if (!_propertyFrameHooked)
        {
            _propertyFrameHooked = true;
            global::Hemisphere.Host.Framework.Battle.HostPreBattleFrame += RunPendingProperties;
        }

        _pendingProperties.Enqueue((session, player, propertyId, value, log));
        return true;
    }

    /// <summary>Runs the queued properties, at the start of a battle frame. Drops those whose battle ended or that would now run
    /// online. Never throws.</summary>
    private void RunPendingProperties()
    {
        while (_pendingProperties.TryDequeue(out var call))
        {
            try
            {
                if (call.Session != _session || call.Session.Current is not ModeStep.Battle || IsOnline())
                {
                    continue;
                }

                var fighter = (Player*)call.Player.Address;
                if (fighter == null)
                {
                    continue;
                }

                var property = new ExtraProperty { Id = (uint)call.Id, Value = call.Value };
                ExtraProperty.Apply(fighter, &property, false, false, null, false);
            }
            catch (Exception ex)
            {
                call.Log.Error($"Extra property 0x{call.Id:X} failed.", ex);
            }
        }
    }

    /// <summary>Whether the player is in an online match, by Hemisphere's tracking or by the match's own type.</summary>
    internal bool IsOnline()
    {
        if (Online.Match != OnlineMatchType.None || Online.IsSpectating)
        {
            return true;
        }

        var settings = MatchSettings.Instance();
        return settings != null && settings->MatchType == OnlineMatchKind;
    }
}
