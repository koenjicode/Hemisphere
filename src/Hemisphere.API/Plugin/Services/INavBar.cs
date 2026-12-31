using Hemisphere.Menus;

namespace Hemisphere.Plugin.Services;

/// <summary>Adds button prompts to the navigation bar along the bottom of the screen.</summary>
/// <remarks>
/// Every screen shares the bar and fills it with its own prompts. Plugin entries come after those, on every screen where
/// <see cref="NavBarEntryOptions.ShowWhen"/> passes, and changes show the next time the game redraws the bar. They are removed
/// when disposed or when the plugin unloads.
/// <para>The bar only draws: to act on the button, read it through <see cref="IPadState"/> while
/// <see cref="INavBarEntry.IsShown"/> is true.</para>
/// </remarks>
public interface INavBar : IHemisphereService
{
    /// <summary>Adds a prompt to the navigation bar.</summary>
    INavBarEntry AddEntry(NavBarEntryOptions options);
}
