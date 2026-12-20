using System.Diagnostics.CodeAnalysis;
using Hemisphere.IoC;

namespace Hemisphere.Plugin;

/// <summary>
/// The plugin's own side of Hemisphere: who it is, where it lives and the keys it saves. Game services (log, framework, hooks,
/// scanner, addresses) are not here; request them with <see cref="PluginServiceAttribute"/> properties.
/// </summary>
/// <remarks>Each plugin gets its own instance. It is passed to <see cref="IHemispherePlugin.Initialize"/> and can
/// also be requested like any other service.</remarks>
public interface IHemispherePluginInterface : IServiceProvider
{
    /// <summary>The plugin's folder name under <c>Hemisphere/plugins</c>, which is also its assembly name.</summary>
    string InternalName { get; }

    /// <summary>Folder the plugin was loaded from (for config and data files).</summary>
    string GetPluginDirectory { get; }

    /// <summary>
    /// Saves a value under a key, replacing the one it had. Keys belong to this plugin, so other plugins can use the same
    /// names, and they are kept between game starts, in <c>keys.json</c> in the plugin's folder.
    /// </summary>
    /// <param name="key">The key's name. Upper and lower case are different keys.</param>
    /// <param name="value">Anything that can be written as JSON: numbers, text, bools, enums, lists, or a class or record
    /// of your own. It is copied, so set the key again after changing an object.</param>
    /// <remarks>Every change is written to disk right away, so don't call this each frame with a changing value.</remarks>
    void SetKey<T>(string key, T value) where T : notnull;

    /// <summary>The value saved under <paramref name="key"/>, or <paramref name="fallback"/> when there is none or it is
    /// not a <typeparamref name="T"/>.</summary>
    T GetKey<T>(string key, T fallback) where T : notnull;

    /// <summary>Gets the value saved under <paramref name="key"/>.</summary>
    /// <returns>False when there is none or it is not a <typeparamref name="T"/>.</returns>
    bool TryGetKey<T>(string key, [MaybeNullWhen(false)] out T value) where T : notnull;

    /// <summary>Whether anything is saved under <paramref name="key"/>.</summary>
    bool HasKey(string key);

    /// <summary>
    /// Removes everything this plugin added to the game through every Hemisphere service, in one call: hooks (disabled and
    /// dropped), event binds, main menu entries and tabs, nav bar buttons, practice menu entries, option rows, hidden game
    /// rows and options pages, and widget changes. The plugin keeps running and every service stays usable, so it can add
    /// things again. Entries, rows and hooks removed this way behave as if the plugin had disposed them.
    /// </summary>
    /// <remarks>Each service also has its own: <c>DisposeAll</c> (hooks), <c>RemoveAll</c> (menus, nav bar, practice
    /// menu, options), <c>ResetAll</c> (widgets) and <c>UnbindAll</c> (events). Hemisphere does all of this itself when
    /// the plugin unloads.</remarks>
    void RemoveAll();

    /// <summary>Removes one key.</summary>
    /// <returns>False when there was no such key.</returns>
    bool ClearKey(string key);

    /// <summary>Removes all of this plugin's keys. Other plugins' keys stay.</summary>
    void ClearKeys();
}
