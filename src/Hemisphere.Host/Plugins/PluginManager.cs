using System.Reflection;
using Hemisphere.Host.Framework;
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
internal sealed class PluginManager(string pluginsDirectory, ScopedServiceRegistry services, GameStates states)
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
        // Waiting plugins start from here, on the game thread, on the frame their states are reached.
        states.Changed += StartWaiting;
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

        var waiting = _plugins.Count(static p => p.State == PluginState.Waiting);
        Logger.Info($"{_plugins.Count} plugin(s) loaded" + (waiting > 0 ? $", {waiting} waiting for a game state." : "."));
    }

    public void UnloadAll()
    {
        states.Changed -= StartWaiting;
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

            IHemispherePlugin? instance = null;
            try
            {
                var required = type.GetCustomAttributes<LoadWhenAttribute>(inherit: true)
                    .Select(static a => a.State)
                    .Distinct()
                    .ToArray();
                foreach (var state in required.Where(static s => !Enum.IsDefined(s)))
                {
                    throw new InvalidOperationException($"[LoadWhen] names {state}, which is not a game state.");
                }

                var screenMethods = ScreenMethod.Find(type);
                instance = (IHemispherePlugin)scope.CreateInstance(type);
                var plugin = new LoadedPlugin(instance, scope, loadContext, type, name, required, screenMethods);
                _plugins.Add(plugin);
                if (plugin.IsReady(states))
                {
                    Start(plugin);
                }
                else
                {
                    plugin.State = PluginState.Waiting;
                    Logger.Info($"Plugin {type.FullName} from plugins/{name} is waiting for " +
                                $"{string.Join(" and ", required.Where(s => !states.HasReached(s)))} before it initialises.");
                }
            }
            catch (Exception ex)
            {
                // Constructors are called through reflection; report the plugin's own exception.
                var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
                Logger.Error($"Plugin {type.FullName} failed to load; it is disabled.", cause);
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

    /// <summary>Starts every waiting plugin whose states now hold, in load order.</summary>
    private void StartWaiting()
    {
        foreach (var plugin in _plugins.ToArray())
        {
            if (plugin.State == PluginState.Waiting && plugin.IsReady(states))
            {
                Start(plugin);
            }
        }
    }

    /// <summary>Initialises the plugin and connects its screen methods. On failure it is disposed and dropped.</summary>
    private void Start(LoadedPlugin plugin)
    {
        try
        {
            var pluginInterface = (IHemispherePluginInterface)plugin.Scope.Get(typeof(IHemispherePluginInterface), "Hemisphere");
            plugin.Instance.Initialize(pluginInterface);
            plugin.ConnectScreenMethods();
            plugin.State = PluginState.Running;
            Logger.Info($"Loaded plugin '{plugin.Instance.Name}' ({plugin.Type.FullName}) from plugins/{plugin.Folder}" +
                        (plugin.Required.Length > 0 ? $" once {string.Join(" and ", plugin.Required)}." : "."));
        }
        catch (Exception ex)
        {
            var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            Logger.Error($"Plugin {plugin.Type.FullName} failed to initialise; it is disabled.", cause);
            plugin.State = PluginState.Failed;
            _plugins.Remove(plugin);
            SafeDispose(plugin.Instance, plugin.Scope);
        }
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

    internal sealed class LoadedPlugin(
        IHemispherePlugin instance,
        PluginServiceScope scope,
        PluginLoadContext loadContext,
        Type type,
        string folder,
        GameState[] required,
        IReadOnlyList<ScreenMethod> screenMethods)
    {
        public IHemispherePlugin Instance { get; } = instance;

        public PluginServiceScope Scope { get; } = scope;

        public PluginLoadContext LoadContext { get; } = loadContext;

        public Type Type { get; } = type;

        public string Folder { get; } = folder;

        /// <summary>The states from the plugin's <see cref="LoadWhenAttribute"/>s.</summary>
        public GameState[] Required { get; } = required;

        /// <summary>Logged where it changes: waiting, loaded (running), failed and unloaded.</summary>
        public PluginState State { get; set; } = PluginState.Loading;

        public bool IsReady(GameStates states) => Required.All(states.HasReached);

        /// <summary>Calls the plugin's <see cref="ScreenOpenedAttribute"/> and <see cref="ScreenClosedAttribute"/>
        /// methods from its own <see cref="IGameFlow.ScreenChanged"/>, so they are removed with the plugin.</summary>
        public void ConnectScreenMethods()
        {
            if (screenMethods.Count == 0)
            {
                return;
            }

            var flow = (IGameFlow)Scope.Get(typeof(IGameFlow), "screen methods");
            var log = (IPluginLog)Scope.Get(typeof(IPluginLog), "screen methods");
            var last = flow.CurrentScreen;
            flow.ScreenChanged += screen =>
            {
                var previous = last;
                last = screen;
                if (previous == screen)
                {
                    return;
                }

                foreach (var method in screenMethods)
                {
                    if (!method.Opened && method.Screen == previous)
                    {
                        method.Invoke(Instance, previous, log);
                    }
                }

                foreach (var method in screenMethods)
                {
                    if (method.Opened && method.Screen == screen)
                    {
                        method.Invoke(Instance, screen, log);
                    }
                }
            };

            foreach (var method in screenMethods)
            {
                if (method.Opened && method.Screen == last)
                {
                    method.Invoke(Instance, last, log);
                }
            }
        }

        public void Unload()
        {
            var name = State == PluginState.Running ? Instance.Name : Type.FullName;
            SafeDispose(Instance, Scope);
            State = PluginState.Unloaded;
            Logger.Info($"Unloaded plugin '{name}'.");
        }
    }
}
