using Hemisphere.Host.Plugins;
using System.Diagnostics.CodeAnalysis;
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
    private readonly PluginKeyStore keys;

    [ServiceConstructor]
    public PluginInterface(PluginIdentity identity, PluginServiceScope scope)
    {
        InternalName = identity.InternalName;
        GetPluginDirectory = identity.Directory;
        this.scope = scope;
        keys = identity.Keys;
    }

    public string InternalName { get; }

    public string GetPluginDirectory { get; }

    public void SetKey<T>(string key, T value) where T : notnull => keys.Set(key, value);

    public T GetKey<T>(string key, T fallback) where T : notnull =>
        keys.TryGet<T>(key, out var value) ? value : fallback;

    public bool TryGetKey<T>(string key, [MaybeNullWhen(false)] out T value) where T : notnull =>
        keys.TryGet(key, out value);

    public bool HasKey(string key) => keys.Has(key);

    public bool ClearKey(string key) => keys.Clear(key);

    public void ClearKeys() => keys.ClearAll();

    /// <summary>Returns the plugin's instance of <paramref name="serviceType"/>, or null when it is not a Hemisphere
    /// service (an interface extending <see cref="IHemisphereService"/>) or not one this version provides.</summary>
    public object? GetService(Type serviceType) => scope.TryGet(serviceType);

    public void RemoveAll()
    {
        foreach (var service in scope.OwnedServices.OfType<IPluginCleanup>())
        {
            try
            {
                service.CleanUp();
            }
            catch (Exception ex)
            {
                Logging.Logger.Error($"{InternalName}: RemoveAll could not clean up {service.GetType().Name}.", ex);
            }
        }
    }
}
