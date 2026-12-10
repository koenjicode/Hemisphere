using Hemisphere.Host.IoC;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Plugins;

/// <summary>One plugin's <see cref="IHemispherePluginInterface"/>. As an <see cref="IServiceProvider"/> it hands out
/// the plugin's own services from its <see cref="PluginServiceScope"/>.</summary>
[ScopedService(typeof(IHemispherePluginInterface))]
internal sealed class PluginInterface : IHemispherePluginInterface
{
    private readonly PluginServiceScope scope;

    [ServiceConstructor]
    public PluginInterface(PluginIdentity identity, PluginServiceScope scope)
    {
        InternalName = identity.InternalName;
        GetPluginDirectory = identity.Directory;
        this.scope = scope;
    }

    public string InternalName { get; }

    public string GetPluginDirectory { get; }

    /// <summary>Returns the plugin's instance of <paramref name="serviceType"/>, or null when it is not a Hemisphere
    /// service (an interface extending <see cref="IHemisphereService"/>) or not one this version provides.</summary>
    public object? GetService(Type serviceType) => scope.TryGet(serviceType);
}
