using Hemisphere.Menus;

namespace Hemisphere.Plugin.Services;

/// <summary>Adds button prompts to the navigation bar along the bottom of the screen (the game's "button help").</summary>
/// <remarks>
/// The bar is shared by every screen, and each screen fills it with its own prompts whenever its state changes.
/// Plugin entries are added after the game's own each time the game redraws the bar, on every screen where the
/// entry's <see cref="NavBarEntryOptions.ShowWhen"/> check passes. Changes to an entry show the next time the game
/// redraws the bar.
/// <para>
/// The bar only draws: to act on the button, read it through <see cref="IPadState"/> while
/// <see cref="INavBarEntry.IsShown"/> is true. Entries are removed when disposed or when the plugin unloads.
/// </para>
/// </remarks>
public interface INavBar : IHemisphereService
{
    /// <summary>Adds a prompt to the navigation bar.</summary>
    INavBarEntry AddEntry(NavBarEntryOptions options);
}
