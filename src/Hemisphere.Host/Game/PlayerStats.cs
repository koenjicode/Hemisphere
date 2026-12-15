using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IPlayerStats"/>.</summary>
[ScopedService(typeof(IPlayerStats))]
internal sealed class PlayerStats : IPlayerStats
{
    private readonly IPluginLog _log;

    [ServiceConstructor]
    public PlayerStats(IPluginLog log)
    {
        _log = log;
    }

    public long FightMoney
    {
        get
        {
            if (PlayerProfile.Addresses.GetFightMoney.Value == 0)
            {
                _log.Warning("The player's Fight Money is not available on this game version.");
                return 0;
            }

            return PlayerProfile.GetFightMoney();
        }
    }
}
