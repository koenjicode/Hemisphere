using Hemisphere.Data;
using Hemisphere.Plugin.Services;

namespace Hemisphere.GameModes;

/// <summary>How <see cref="IGame.OpenCharacterSelect"/> leaves the main menu and which mode it starts.</summary>
public sealed class CharacterSelectOptions
{
    /// <summary>The mode to start; it opens its character select.</summary>
    public GameMode Mode { get; init; } = GameMode.Versus;

    /// <summary>
    /// Who plays each side. Together with <see cref="Mode"/> it picks the game mode the game switches to, and so what
    /// that mode sets up. In Versus, Player vs Player and CPU vs CPU go straight to character select and Player vs
    /// CPU shows side select first.
    /// </summary>
    public VersusType Type { get; init; } = VersusType.PlayerVsCpu;

    /// <summary>
    /// Whether the main menu shows the Assist Setting prompt before leaving (the game skips it once the player has
    /// dealt with it). Null (the default) does what the game's own menu item for this mode and type does: Versus
    /// Player vs Player and Player vs CPU show it, CPU vs CPU and Practice don't.
    /// </summary>
    /// <remarks>This is not the fade to black: that plays on every mode change, from the game's own menu items too.</remarks>
    public bool? ShowAssistSetting { get; init; }

    /// <summary>
    /// Skips side select in Versus Player vs CPU, the only mode and type that shows it: the mode opens character
    /// select first, as Player vs Player does, with the player on <see cref="PreferredSide"/>. Character select then
    /// offers "Return to the Main Menu" in place of "Return to side selection", and going back from it (also after a
    /// match) returns to the main menu. Ignored for every other mode and type.
    /// </summary>
    public bool DisableSideSelect { get; init; }

    /// <summary>The side the player takes when <see cref="DisableSideSelect"/> skips side select; the CPU takes the
    /// other. Ignored otherwise.</summary>
    public PlayerSide PreferredSide { get; init; } = PlayerSide.P1;
}
