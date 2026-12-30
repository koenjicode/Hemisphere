using Hemisphere.Menus;
using Hemisphere.Utility;

namespace Hemisphere.Plugin.Services;

/// <summary>Adds rows to the pages of the game's Options menu, hides the game's own rows, and adds pages of the plugin's own to
/// the top Options list.</summary>
/// <remarks>
/// Pages and rows are known by their text keys, which do not change with the language: <see cref="OptionPageKey"/> and
/// <see cref="OptionRowKey"/> name the common ones. The game keeps several versions of most pages (by platform, and by
/// where Options was opened from); a page key means all of them.
/// <para>Rows show the next time the page opens. Values live in the plugin: a row shows <see cref="IOptionRow.Value"/>,
/// reports changes through its handler, and the plugin saves them itself. Restore Default Settings on a page also sets the
/// plugin's rows there back to their default value.</para>
/// <para>Rows are removed when disposed or when the plugin unloads.</para>
/// </remarks>
public interface IOptionsMenu : IHemisphereService
{
    /// <summary>A page of the Options menu, by the text key of its title.</summary>
    /// <param name="titleKey">An <see cref="OptionPageKey"/>, or the title's text key from the game's text tables.</param>
    IOptionPage Page(string titleKey);

    /// <summary>Adds an entry to the top Options list (beside Game Option Settings, Player Settings, ...) that opens a page of the
    /// plugin's own. The page looks like the game's settings pages and takes the same rows; Cancel goes back to the list.</summary>
    /// <remarks>The entry shows the next time the list opens, and is removed when the page is disposed or the plugin unloads.
    /// A page that is open then closes. Plugin pages are used with the pad or keyboard.</remarks>
    IOptionPluginPage AddPage(OptionPageOptions options);

    /// <summary>Adds the plugin's settings page, which opens when the player chooses Plugin Settings on the Hemisphere Plugins
    /// page. It is the same kind of page as <see cref="AddPage"/> makes, without an entry in the Options list; Cancel goes back to
    /// Hemisphere Plugins.</summary>
    /// <param name="title">The page's title, usually the plugin's name.</param>
    /// <remarks>These pages need the game's Options menu, so Plugin Settings opens them only when Hemisphere Plugins was opened
    /// from Options. From the Practice menu it opens <see cref="IHemispherePluginInterface.OpenSettings"/> when that is set, and
    /// is left out when it is not.</remarks>
    /// <exception cref="InvalidOperationException">The plugin already has one.</exception>
    IOptionPluginPage AddSettingsPage(HemisphereText title);
}
