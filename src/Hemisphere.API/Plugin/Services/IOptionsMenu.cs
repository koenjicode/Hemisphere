using Hemisphere.Menus;
using Hemisphere.Utility;

namespace Hemisphere.Plugin.Services;

/// <summary>Adds rows to the pages of the game's Options menu, hides the game's own rows, and adds pages to the top Options
/// list.</summary>
/// <remarks>
/// Pages and rows are known by their text keys: <see cref="OptionPageKey"/> and <see cref="OptionRowKey"/> name the common
/// ones. A page key means every version the game has of that page.
/// <para>Rows show the next time the page opens. A row shows <see cref="IOptionRow.Value"/> and reports changes through its
/// handler; the plugin saves them itself. Restore Default Settings also resets the plugin's rows on that page.</para>
/// <para>Rows are removed when disposed or when the plugin unloads.</para>
/// </remarks>
public interface IOptionsMenu : IHemisphereService
{
    /// <summary>A page of the Options menu, by the text key of its title.</summary>
    /// <param name="titleKey">An <see cref="OptionPageKey"/>, or the title's text key from the game's text tables.</param>
    IOptionPage Page(string titleKey);

    /// <summary>Adds an entry to the top Options list that opens a page of the plugin. The page looks like the game's settings
    /// pages and takes the same rows.</summary>
    /// <remarks>The entry shows the next time the list opens. It is removed, and an open page closes, when the page is
    /// disposed or the plugin unloads. Plugin pages are used with the pad or keyboard.</remarks>
    IOptionPluginPage AddPage(OptionPageOptions options);

    /// <summary>Adds the plugin's settings page, which opens when the player chooses Plugin Settings on the Hemisphere Plugins
    /// page. It is the same kind of page as <see cref="AddPage"/> makes, without an entry in the Options list.</summary>
    /// <param name="title">The page's title, usually the plugin's name.</param>
    /// <remarks>It only opens when Hemisphere Plugins was opened from Options. From the Practice menu, Plugin Settings uses
    /// <see cref="IHemispherePluginInterface.OpenSettings"/>, and is left out when that is not set.</remarks>
    /// <exception cref="InvalidOperationException">The plugin already has one.</exception>
    IOptionPluginPage AddSettingsPage(HemisphereText title);
}
