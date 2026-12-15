using System.Text;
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

    public GameOptionSettings Game
    {
        get
        {
            if (!TryReadTournament(out var tournament))
            {
                _log.Warning("The player's Tournament Settings are not available on this game version.");
            }

            var save = Save();
            if (save == null)
            {
                return new GameOptionSettings { Tournament = tournament };
            }

            return new GameOptionSettings
            {
                Versus = Rules(save->VersusRounds, save->VersusRoundTime),
                TekkenBall = Rules(save->TekkenBallRounds, save->TekkenBallRoundTime),
                GhostBattle = Rules(save->GhostBattleRounds, save->GhostBattleRoundTime),
                ControllerVibration = save->ControllerVibration,
                CrossPlatformPlay = save->CrossPlatformPlay,
                Rollback = save->RollbackSetting switch
                {
                    1 => RollbackSetting.PrioritizeFluidity,
                    2 => RollbackSetting.PrioritizeResponse,
                    _ => RollbackSetting.Standard,
                },
                Tournament = tournament,
            };
        }
    }

    public SoundSettings Sound
    {
        get
        {
            var save = Save();
            return save == null
                ? new SoundSettings()
                : new SoundSettings
                {
                    Master = save->MasterVolume,
                    Bgm = save->BgmVolume,
                    Sfx = save->SfxVolume,
                    Voice = save->VoiceVolume,
                    Environmental = save->EnvironmentVolume,
                    Subtitles = save->Subtitles != 0,
                };
        }
    }

    public CameraSettings Camera
    {
        get
        {
            var save = Save();
            return save == null
                ? new CameraSettings()
                : new CameraSettings
                {
                    InvertVertical = save->CameraInvertVertical,
                    InvertHorizontal = save->CameraInvertHorizontal,
                    Speed = save->CameraSpeed,
                    TrackingSpeed = save->CameraTrackingSpeed,
                    AutomaticTracking = save->CameraAutoTracking,
                    MouseControls = save->CameraMouseType == 1 ? MouseCameraControls.TypeB : MouseCameraControls.TypeA,
                };
        }
    }

    public ProfileSettings Player
    {
        get
        {
            var save = Save();
            if (save == null)
            {
                return new ProfileSettings();
            }

            var name = new ReadOnlySpan<byte>(save->PlayerName, SaveData.PlayerNameSize);
            var end = name.IndexOf((byte)0);
            return new ProfileSettings
            {
                Name = Encoding.UTF8.GetString(end < 0 ? name : name[..end]),
                HideFriendsFollowingAndRivals = save->HideRelationshipInfo,
            };
        }
    }

    private SaveData* Save()
    {
        if (SaveData.Addresses.Instance.Value == 0)
        {
            _log.Warning("The player's settings are not available on this game version.");
            return null;
        }

        return SaveData.Instance();
    }

    // The screen offers 30, 40, 60, 80 and 99 seconds, and 0 for no limit.
    private static MatchRules Rules(int rounds, int seconds) =>
        new() { Rounds = rounds, RoundTime = seconds <= 0 ? null : TimeSpan.FromSeconds(seconds) };

    /// <summary>False when the game version is not supported; the settings are all off then.</summary>
    public static bool TryReadTournament(out TournamentSettings settings)
    {
        settings = new TournamentSettings();
        if (SaveData.Addresses.Instance.Value == 0 || TournamentOptions.Addresses.GetFixedRules.Value == 0
            || TournamentOptions.Addresses.GetPauseMenu.Value == 0 || TournamentOptions.Addresses.GetConfirmRematch.Value == 0
            || TournamentOptions.Addresses.GetHideWinStreak.Value == 0
            || TournamentOptions.Addresses.GetDisableIntroSkip.Value == 0
            || TournamentOptions.Addresses.GetRandomStageRematch.Value == 0
            || TournamentOptions.Addresses.GetVSync.Value == 0 || TournamentOptions.Addresses.GetHideButtonHelp.Value == 0
            || TournamentOptions.Addresses.GetHideVersionInfo.Value == 0)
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
            VSync = (options->GetVSync() & 1) != 0,
            HideButtonHelp = (options->GetHideButtonHelp() & 1) != 0,
            HideVersionInfo = (options->GetHideVersionInfo() & 1) != 0,
        };
        return true;
    }
}
