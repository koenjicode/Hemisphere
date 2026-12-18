using Hemisphere.Data;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Battle;
using PolarisStructs.Tekken.Match;

namespace Hemisphere.Host.Hooking;

/// <summary>
/// <see cref="ModeContext.ApplyExtraProperty"/>: hands a moveset extra property to the game's own handler, the way the game
/// does outside movesets (a property on the stack, the other arguments zero). No hook: the handler runs inline on the game
/// thread, between battle frames. Damage and healing only store a pending value on the fighter, which the next player
/// update applies with the game's own bookkeeping, so health and "damage taken" stay consistent.
/// </summary>
internal sealed unsafe partial class GameFlowHooks
{
    // MatchSettings.MatchType of an online match.
    private const int OnlineMatchKind = 1;

    // The handler's switch needs bit 15; IDs are 16-bit in movesets.
    private const int FirstPropertyId = 0x8000;
    private const int LastPropertyId = 0xFFFF;

    private ModeSession? _warnedOnline;

    /// <summary>Fires a property for a session's battle. False when it was not handed to the game. Game thread only.</summary>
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

        var fighter = (Player*)player.Address;
        if (fighter == null)
        {
            log.Warning($"Extra property 0x{propertyId:X} was not applied: {player} is not in the battle.");
            return false;
        }

        var property = new ExtraProperty { Id = (uint)propertyId, Value = value };
        ExtraProperty.Apply(fighter, &property, false, false, null, false);
        return true;
    }

    /// <summary>Whether the player is in an online match, by Hemisphere's tracking or by the match's own type.</summary>
    private bool IsOnline()
    {
        if (Online.Match != OnlineMatchType.None || Online.IsSpectating)
        {
            return true;
        }

        var settings = MatchSettings.Instance();
        return settings != null && settings->MatchType == OnlineMatchKind;
    }
}
