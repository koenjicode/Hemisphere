namespace Hemisphere.Plugin.Services;

/// <summary>What the player chose in the game's own options.</summary>
/// <remarks>Read live from the game, so a change counts at once. Before the game has loaded its save data, everything has the
/// value the game starts with.</remarks>
public interface IPlayerSettings : IHemisphereService
{
    /// <summary>The player's Tournament Settings. A match of a custom game mode only follows them with
    /// <see cref="BattleSetup.TournamentModeEnabled"/>; this always has what the player chose.</summary>
    TournamentSettings Tournament { get; }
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
