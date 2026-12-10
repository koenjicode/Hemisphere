using Hemisphere.IoC;

namespace Hemisphere.Plugin;

/// <summary>
/// The plugin's own side of Hemisphere: who it is and where it lives. Game services (log, framework, hooks,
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
}
