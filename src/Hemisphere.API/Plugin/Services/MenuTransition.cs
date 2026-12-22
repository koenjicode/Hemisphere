namespace Hemisphere.Plugin.Services;

/// <summary>How a menu gets out of the way of what was chosen in it.</summary>
public enum MenuTransition
{
    /// <summary>
    /// The game's wipe. On the main menu: the full-screen fade the game plays for its own entries (and for Tekken Shop
    /// on the bottom bar), and the fade back once the menu has focus again. On other menus: the menu fades out the way it
    /// does for the game's own sub screens, and back in afterwards.
    /// </summary>
    Wipe,

    /// <summary>No transition: the menu stays on screen.</summary>
    None,
}
