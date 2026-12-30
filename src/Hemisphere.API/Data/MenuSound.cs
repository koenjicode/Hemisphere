using Hemisphere.Plugin.Services;
using Hemisphere.UI;

namespace Hemisphere.Data;

/// <summary>Sounds of the game's menus, for <see cref="IAudio.PlaySound"/> and
/// <see cref="ScreenContext{TResult}.PlaySound"/>.</summary>
public enum MenuSound
{
    /// <summary>The cursor moves.</summary>
    Move = 0x111,

    /// <summary>Something is chosen.</summary>
    Decide = 0x110,

    /// <summary>Going back.</summary>
    Cancel = 0xEF,

    /// <summary>What was chosen can't be used.</summary>
    NotAvailable = 0x2AB0,
}
