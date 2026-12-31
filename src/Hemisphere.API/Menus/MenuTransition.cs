namespace Hemisphere.Menus;

/// <summary>How a menu gets out of the way of what was chosen in it.</summary>
public enum MenuTransition
{
    /// <summary>The game's wipe. On the main menu this is the full-screen fade of the game's own entries, and the fade back.
    /// Other menus fade out and back in, as for the game's own sub screens.</summary>
    Wipe,

    /// <summary>No wipe: the menu stays on screen. When a plugin screen opens over the main menu this way, only the
    /// description text fades out while its widget loads, and back in once the screen has closed.</summary>
    None,
}
