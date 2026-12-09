using System.Reflection;
using System.Runtime.Loader;

namespace Hemisphere.Host.Plugins;

/// <summary>
/// One load context per plugin, so each plugin can ship its own versions of its dependencies.
/// Hemisphere.API always comes from the host, so plugin and host agree on the interface types.
/// </summary>
internal sealed class PluginLoadContext(string pluginPath, bool collectible)
    : AssemblyLoadContext(Path.GetFileNameWithoutExtension(pluginPath), collectible)
{
    // hostfxr loads Hemisphere.Host into its own isolated context, not the default one, so falling back to the
    // default context would not find the API. Hand out the host's loaded assemblies directly instead.
    private static readonly Dictionary<string, Assembly> SharedAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        [typeof(IHemispherePlugin).Assembly.GetName().Name!] = typeof(IHemispherePlugin).Assembly,
    };

    private readonly AssemblyDependencyResolver _resolver = new(pluginPath);

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (assemblyName.Name is not null && SharedAssemblies.TryGetValue(assemblyName.Name, out var shared))
        {
            return shared;
        }

        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    protected override nint LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? 0 : LoadUnmanagedDllFromPath(path);
    }
}
