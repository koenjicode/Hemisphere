using System.Reflection;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Logging;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Plugins;

/// <summary>
/// Finds plugins in <c>Hemisphere/plugins/&lt;Name&gt;/&lt;Name&gt;.dll</c>, loads each into its own
/// <see cref="PluginLoadContext"/>, and creates and initialises its <see cref="IHemispherePlugin"/> classes, each
/// with its own <see cref="PluginServiceScope"/>.
/// </summary>
internal sealed class PluginManager(string pluginsDirectory, ScopedServiceRegistry services)
{
    /// <summary>
    /// Plugin contexts are not collectible yet: .NET refuses to marshal delegates (which hooks need) for types
    /// in collectible assemblies, and v1 has no hot reload. Revisit together with hot reload.
    /// </summary>
    private const bool CollectibleContexts = false;

    private readonly List<LoadedPlugin> _plugins = [];

    public IReadOnlyList<LoadedPlugin> Plugins => _plugins;

    public void LoadAll()
    {
        Directory.CreateDirectory(pluginsDirectory);
        foreach (var folder in Directory.EnumerateDirectories(pluginsDirectory).Order(StringComparer.OrdinalIgnoreCase))
        {
            var name = Path.GetFileName(folder);
            var assemblyPath = Path.Combine(folder, name + ".dll");
            if (!File.Exists(assemblyPath))
            {
                Logger.Warning($"Skipping plugins/{name}: expected {name}.dll inside it.");
                continue;
            }

            Load(name, folder, assemblyPath);
        }

        Logger.Info($"{_plugins.Count} plugin(s) loaded.");
    }

    public void UnloadAll()
    {
        for (var i = _plugins.Count - 1; i >= 0; i--)
        {
            _plugins[i].Unload();
        }

        _plugins.Clear();
    }

    private void Load(string name, string folder, string assemblyPath)
    {
        PluginLoadContext loadContext;
        Assembly assembly;
        try
        {
            loadContext = new PluginLoadContext(assemblyPath, CollectibleContexts);
            assembly = loadContext.LoadFromAssemblyPath(assemblyPath);
        }
        catch (Exception ex)
        {
            Logger.Error($"Could not load plugins/{name}/{name}.dll.", ex);
            return;
        }

        Type[] types;
        try
        {
            types = assembly.GetExportedTypes()
                .Where(t => t is { IsClass: true, IsAbstract: false } && typeof(IHemispherePlugin).IsAssignableFrom(t))
                .ToArray();
        }
        catch (Exception ex)
        {
            // Usually a plugin built against a different Hemisphere.API.
            Logger.Error($"Could not read types of {name}.dll. Was it built against this Hemisphere version?", ex);
            return;
        }

        if (types.Length == 0)
        {
            Logger.Warning($"{name}.dll has no public class implementing IHemispherePlugin.");
            return;
        }

        var keys = new PluginKeyStore(Path.Combine(folder, "keys.json"));
        foreach (var type in types)
        {
            PluginServiceScope scope;
            try
            {
                scope = services.CreateScope(new PluginIdentity(name, type.Name, folder, keys));
            }
            catch (Exception ex)
            {
                Logger.Error($"Could not create the services of {type.FullName}; it is disabled.", ex);
                continue;
            }

            var pluginInterface = (IHemispherePluginInterface)scope.Get(typeof(IHemispherePluginInterface), "Hemisphere");
            IHemispherePlugin? instance = null;
            try
            {
                instance = (IHemispherePlugin)scope.CreateInstance(type);
                instance.Initialize(pluginInterface);
                var plugin = new LoadedPlugin(instance, scope, loadContext);
                _plugins.Add(plugin);
                Logger.Info($"Loaded plugin '{instance.Name}' ({type.FullName}) from plugins/{name}.");
            }
            catch (Exception ex)
            {
                // Constructors are called through reflection; report the plugin's own exception.
                var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                Logger.Error($"Plugin {type.FullName} failed to initialise; it is disabled.", cause);
                SafeDispose(instance, scope);
            }
        }

        // Backstop for when plugin contexts become collectible: a context that unloads takes its plugins'
        // hooks and handlers with it. Disposing a scope twice is harmless.
        loadContext.Unloading += _ =>
        {
            foreach (var plugin in _plugins.Where(p => p.LoadContext == loadContext))
            {
                plugin.Scope.Dispose();
            }
        };
    }

    private static void SafeDispose(IHemispherePlugin? instance, PluginServiceScope scope)
    {
        try
        {
            instance?.Dispose();
        }
        catch (Exception ex)
        {
            Logger.Error("Plugin Dispose threw.", ex);
        }

        scope.Dispose();
    }

    internal sealed class LoadedPlugin(IHemispherePlugin instance, PluginServiceScope scope, PluginLoadContext loadContext)
    {
        public IHemispherePlugin Instance { get; } = instance;

        public PluginServiceScope Scope { get; } = scope;

        public PluginLoadContext LoadContext { get; } = loadContext;

        public void Unload()
        {
            SafeDispose(Instance, Scope);
            Logger.Info($"Unloaded plugin '{Instance.Name}'.");
        }
    }
}
