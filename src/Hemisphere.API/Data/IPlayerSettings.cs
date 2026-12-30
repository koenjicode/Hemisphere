using Hemisphere.GameModes;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Data;

/// <summary>What the player chose in the game's own options, one property for each options screen. From
/// <see cref="IProfile.Settings"/>.</summary>
/// <remarks>Read live from the game, so a change counts at once. Before the game has loaded its save data, everything has the
/// value the game starts with.</remarks>
public interface IPlayerSettings
{
    /// <summary>The Game Options screen, with the Tournament Settings.</summary>
    GameOptionSettings Game { get; }

    /// <summary>The Sound Settings screen.</summary>
    SoundSettings Sound { get; }

    /// <summary>The Camera Settings screen.</summary>
    CameraSettings Camera { get; }

    /// <summary>The Player Settings screen.</summary>
    ProfileSettings Player { get; }
}

/// <summary>The Game Options screen.</summary>
public sealed record GameOptionSettings
{
    /// <summary>"No. of Rounds" and "Round Duration" in Versus.</summary>
    public MatchRules Versus { get; init; } = new();

    /// <summary>The same for Tekken Ball.</summary>
    public MatchRules TekkenBall { get; init; } = new();

    /// <summary>The same for Ghost Battle.</summary>
    public MatchRules GhostBattle { get; init; } = new();

    /// <summary>"Controller Vibration Settings".</summary>
    public bool ControllerVibration { get; init; }

    /// <summary>"Cross-Platform Play".</summary>
    public bool CrossPlatformPlay { get; init; }

    /// <summary>"Rollback Setting".</summary>
    public RollbackSetting Rollback { get; init; }

    /// <summary>The player's Tournament Settings. A match of a custom game mode only follows them with
    /// <see cref="BattleSetup.TournamentModeEnabled"/>; this always has what the player chose.</summary>
    public TournamentSettings Tournament { get; init; } = new();
}

/// <summary>Rounds and round time of a mode.</summary>
public sealed record MatchRules
{
    /// <summary>Rounds to win, 1 to 5.</summary>
    public int Rounds { get; init; } = 3;

    /// <summary>Time of a round: 30, 40, 60, 80 or 99 seconds, or null for no limit.</summary>
    public TimeSpan? RoundTime { get; init; } = TimeSpan.FromSeconds(60);
}

/// <summary>The game's "Rollback Setting".</summary>
public enum RollbackSetting
{
    /// <summary>"Standard".</summary>
    Standard,

    /// <summary>"Prioritize Fluidity".</summary>
    PrioritizeFluidity,

    /// <summary>"Prioritize Response".</summary>
    PrioritizeResponse,
}

/// <summary>The Sound Settings screen. Volumes go from 0 to 10.</summary>
public sealed record SoundSettings
{
    /// <summary>"Master Volume".</summary>
    public int Master { get; init; }

    /// <summary>"BGM Volume".</summary>
    public int Bgm { get; init; }

    /// <summary>"SFX Volume".</summary>
    public int Sfx { get; init; }

    /// <summary>"Voice Volume".</summary>
    public int Voice { get; init; }

    /// <summary>"Environmental Volume".</summary>
    public int Environmental { get; init; }

    /// <summary>"Subtitles".</summary>
    public bool Subtitles { get; init; }
}

/// <summary>The Camera Settings screen.</summary>
public sealed record CameraSettings
{
    /// <summary>"Vertical Camera Controls" is Inverted.</summary>
    public bool InvertVertical { get; init; }

    /// <summary>"Horizontal Camera Controls" is Inverted.</summary>
    public bool InvertHorizontal { get; init; }

    /// <summary>"Camera Speed", 0 to 10.</summary>
    public int Speed { get; init; }

    /// <summary>"Camera Tracking Speed", 0 to 10.</summary>
    public int TrackingSpeed { get; init; }

    /// <summary>"Automatic Camera Tracking".</summary>
    public bool AutomaticTracking { get; init; }

    /// <summary>"Camera Controls (Mouse)".</summary>
    public MouseCameraControls MouseControls { get; init; }
}

/// <summary>The game's "Camera Controls (Mouse)".</summary>
public enum MouseCameraControls
{
    /// <summary>"Type A".</summary>
    TypeA,

    /// <summary>"Type B".</summary>
    TypeB,
}

/// <summary>The Player Settings screen. More of its options follow once their place in the save data is known.</summary>
public sealed record ProfileSettings
{
    /// <summary>The player's name.</summary>
    public string Name { get; init; } = "";

    /// <summary>"Hide Friends, Following and Rivals Information" is Hide.</summary>
    public bool HideFriendsFollowingAndRivals { get; init; }
}

/// <summary>The game's Tournament Settings, with presets filled in. When <see cref="IsEnabled"/> is false, all others are off
/// too.</summary>
public sealed record TournamentSettings
{
    /// <summary>Whether the player has Tournament Settings on.</summary>
    public bool IsEnabled { get; init; }

    /// <summary>"Fixed Rules": 3 rounds to win, 60 seconds each.</summary>
    public bool FixedRules { get; init; }

    /// <summary>"Disable Pause Menu".</summary>
    public PauseMenuType PauseMenu { get; init; }

    /// <summary>"Show Confirmation Pop-Up for Rematches".</summary>
    public bool ConfirmRematch { get; init; }

    /// <summary>"Hide Win Streak".</summary>
    public bool HideWinStreak { get; init; }

    /// <summary>"Disable Intro/Outro Skipping".</summary>
    public bool DisableIntroAndOutroSkipping { get; init; }

    /// <summary>"Rematch with Random Stage".</summary>
    public bool RandomStageRematch { get; init; }

    /// <summary>"V-Sync".</summary>
    public bool VSync { get; init; }

    /// <summary>"Hide Button Help During Matches".</summary>
    public bool HideButtonHelp { get; init; }

    /// <summary>"Hide Version Info In Battle".</summary>
    public bool HideVersionInfo { get; init; }
}

/// <summary>How the player can open the pause menu in a match.</summary>
public enum PauseMenuType
{
    /// <summary>With the pause button.</summary>
    Enabled,

    /// <summary>By holding the pause button for about a second.</summary>
    Hold,

    /// <summary>Not at all.</summary>
    Disabled,
}
