using Hemisphere.Host.IoC;
using Hemisphere.Plugin.Services;
using PolarisStructs.Tekken.Data;

namespace Hemisphere.Host.Framework;

/// <summary>One plugin's <see cref="IPlayerSettings"/>, over the game's save data.</summary>
[ScopedService(typeof(IPlayerSettings))]
internal sealed unsafe class PlayerSettings : IPlayerSettings
{
    private readonly IPluginLog _log;

    [ServiceConstructor]
    public PlayerSettings(IPluginLog log)
    {
        _log = log;
    }

    public TournamentSettings Tournament
    {
        get
        {
            if (TryReadTournament(out var settings))
            {
                return settings;
            }

            _log.Warning("The player's Tournament Settings are not available on this game version.");
            return settings;
        }
    }

    /// <summary>False when the game version is not supported; the settings are all off then.</summary>
    public static bool TryReadTournament(out TournamentSettings settings)
    {
        settings = new TournamentSettings();
        if (SaveData.Addresses.Instance.Value == 0 || TournamentOptions.Addresses.GetFixedRules.Value == 0
            || TournamentOptions.Addresses.GetPauseMenu.Value == 0 || TournamentOptions.Addresses.GetConfirmRematch.Value == 0
            || TournamentOptions.Addresses.GetHideWinStreak.Value == 0
            || TournamentOptions.Addresses.GetDisableIntroSkip.Value == 0
            || TournamentOptions.Addresses.GetRandomStageRematch.Value == 0)
        {
            return false;
        }

        var save = SaveData.Instance();
        if (save == null || !save->TournamentEnabled)
        {
            return true;
        }

        // The game masks these the same way.
        var options = &save->Tournament;
        settings = new TournamentSettings
        {
            IsEnabled = true,
            FixedRules = (options->GetFixedRules() & 1) != 0,
            PauseMenu = (options->GetPauseMenu() & 3) switch
            {
                1 => PauseMenuType.Disabled,
                2 => PauseMenuType.Hold,
                _ => PauseMenuType.Enabled,
            },
            ConfirmRematch = (options->GetConfirmRematch() & 1) != 0,
            HideWinStreak = (options->GetHideWinStreak() & 1) != 0,
            DisableIntroAndOutroSkipping = (options->GetDisableIntroSkip() & 1) != 0,
            RandomStageRematch = (options->GetRandomStageRematch() & 1) != 0,
        };
        return true;
    }
}
