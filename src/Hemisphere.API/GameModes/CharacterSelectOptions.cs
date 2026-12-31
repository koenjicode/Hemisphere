using Hemisphere.Data;
using Hemisphere.Plugin.Services;

namespace Hemisphere.GameModes;

/// <summary>How <see cref="IGame.OpenCharacterSelect"/> leaves the main menu and which mode it starts.</summary>
public sealed class CharacterSelectOptions
{
    /// <summary>The mode to start; it opens its character select.</summary>
    public GameMode Mode { get; init; } = GameMode.Versus;

    /// <summary>Who plays each side. In Versus, only Player vs CPU shows side select before character select.</summary>
    public VersusType Type { get; init; } = VersusType.PlayerVsCpu;

    /// <summary>Whether the main menu shows the Assist Setting prompt before leaving. Null does what the game does: Versus
    /// Player vs Player and Player vs CPU show it, CPU vs CPU and Practice don't.</summary>
    /// <remarks>The game skips the prompt once the player has dealt with it.</remarks>
    public bool? ShowAssistSetting { get; init; }

    /// <summary>Skips side select in Versus Player vs CPU and puts the player on <see cref="PreferredSide"/>. Going back from
    /// character select then returns to the main menu. Ignored for every other mode and type.</summary>
    public bool DisableSideSelect { get; init; }

    /// <summary>The side the player takes when <see cref="DisableSideSelect"/> skips side select; the CPU takes the
    /// other. Ignored otherwise.</summary>
    public PlayerSide PreferredSide { get; init; } = PlayerSide.P1;
}
