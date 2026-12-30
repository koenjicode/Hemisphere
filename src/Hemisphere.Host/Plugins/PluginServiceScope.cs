using System.Reflection;
using System.Runtime.CompilerServices;
using Hemisphere.Host.Logging;
using Hemisphere.IoC;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Plugins;

/// <summary>
/// The services of one plugin. Only interfaces that extend <see cref="IHemisphereService"/> can be registered or
/// requested. Scoped services belong to this plugin and are disposed with the scope (removing its hooks and frame
/// handlers); shared services (the game data) are only handed out.
/// </summary>
internal sealed class PluginServiceScope(string pluginName) : IDisposable
{
    private readonly Dictionary<Type, object> _services = [];
    private readonly List<IDisposable> _owned = [];
    private readonly Lock _gate = new();
    private bool _disposed;

    /// <summary>Registers a service owned by this plugin; disposed (in reverse order) with the scope.</summary>
    public void AddScoped(Type serviceType, object instance)
    {
        Add(serviceType, instance);
        if (instance is IDisposable disposable)
        {
            _owned.Add(disposable);
        }
    }

    /// <summary><see cref="IServiceProvider"/> semantics: the service, or null when <paramref name="type"/> is not a
    /// service this plugin can have.</summary>
    public object? TryGet(Type type)
    {
        if (!IsServiceType(type))
        {
            return null;
        }

        lock (_gate)
        {
            return _disposed ? null : _services.GetValueOrDefault(type);
        }
    }

    /// <summary>Registers a service shared by all plugins; never disposed by the scope.</summary>
    public void AddShared(Type serviceType, object instance) => Add(serviceType, instance);

    /// <summary>Returns the service for <paramref name="type"/>, or throws a message that names the plugin and type.</summary>
    public object Get(Type type, string requestedBy)
    {
        if (!IsServiceType(type))
        {
            throw new InvalidOperationException(
                $"{pluginName}: {requestedBy} asks for {type.FullName}, which is not a Hemisphere service. " +
                $"Only interfaces that extend {nameof(IHemisphereService)} can be requested.");
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_services.TryGetValue(type, out var service))
            {
                return service;
            }
        }

        throw new InvalidOperationException(
            $"{pluginName}: {requestedBy} asks for {type.FullName}, a service this version of Hemisphere does not provide.");
    }

    /// <summary>
    /// Creates the plugin through its public constructor (every parameter must be a service), then fills its
    /// <see cref="PluginServiceAttribute"/> properties. Static ones, and the services of a <see cref="HemispherePlugin"/>, are
    /// there before the constructor runs.
    /// </summary>
    public object CreateInstance(Type pluginType)
    {
        var constructors = pluginType.GetConstructors();
        if (constructors.Length == 0)
        {
            throw new InvalidOperationException($"{pluginName}: {pluginType.FullName} needs a public constructor.");
        }

        // Prefer the richest constructor, as most dependency injection containers do.
        var constructor = constructors.MaxBy(static c => c.GetParameters().Length)!;
        var arguments = constructor.GetParameters()
            .Select(p => Get(p.ParameterType, $"constructor parameter '{p.Name}'"))
            .ToArray();

        InjectProperties(pluginType, null);
        var instance = RuntimeHelpers.GetUninitializedObject(pluginType);
        if (instance is HemispherePlugin plugin)
        {
            plugin.SetServices(new PluginServices(this));
        }

        constructor.Invoke(instance, arguments);
        InjectProperties(pluginType, instance);
        return instance;
    }

    /// <summary>Fills the properties of <paramref name="instance"/>, or the static ones when it is null.</summary>
    private void InjectProperties(Type pluginType, object? instance)
    {
        var flags = (instance is null ? BindingFlags.Static : BindingFlags.Instance) |
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        for (var type = pluginType; type is not null && type != typeof(object); type = type.BaseType)
        {
            if (instance is null)
            {
                // Its static initializers (= null!) would otherwise run later and clear what is filled in here.
                RuntimeHelpers.RunClassConstructor(type.TypeHandle);
            }

            foreach (var property in type.GetProperties(flags))
            {
                if (property.GetCustomAttribute<PluginServiceAttribute>() is null)
                {
                    continue;
                }

                var setter = property.GetSetMethod(nonPublic: true)
                             ?? throw new InvalidOperationException(
                                 $"{pluginName}: [PluginService] property '{property.Name}' has no setter.");
                setter.Invoke(instance, [Get(property.PropertyType, $"[PluginService] property '{property.Name}'")]);
            }
        }
    }

    private static bool IsServiceType(Type type) =>
        type == typeof(IHemispherePluginInterface) ||
        (type.IsInterface && type != typeof(IHemisphereService) && typeof(IHemisphereService).IsAssignableFrom(type));

    private void Add(Type type, object instance)
    {
        // IHemispherePluginInterface is not an IHemisphereService (it is the plugin's service provider), but plugins
        // can still request it, so IsServiceType accepts it too.
        if (!IsServiceType(type) || !type.IsInstanceOfType(instance))
        {
            throw new ArgumentException($"{instance.GetType().Name} cannot be registered as {type.Name}.", nameof(type));
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _services.Add(type, instance);
        }
    }

    /// <summary>The plugin's own services (not the shared ones), for <see cref="OwnedReport"/>. Empty once disposed.</summary>
    public object[] OwnedServices
    {
        get
        {
            lock (_gate)
            {
                return [.. _owned];
            }
        }
    }

    /// <summary>Disposes the plugin's scoped services, newest first. Safe to call more than once.</summary>
    public void Dispose()
    {
        IDisposable[] owned;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            owned = [.. _owned];
            _owned.Clear();
            _services.Clear();
        }

        for (var i = owned.Length - 1; i >= 0; i--)
        {
            try
            {
                owned[i].Dispose();
            }
            catch (Exception ex)
            {
                Logger.Error($"{pluginName}: disposing {owned[i].GetType().Name} threw.", ex);
            }
        }
    }
}
