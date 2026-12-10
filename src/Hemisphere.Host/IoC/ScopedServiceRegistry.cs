using System.Reflection;
using Hemisphere.Host.Plugins;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.IoC;

/// <summary>
/// Builds each plugin's <see cref="PluginServiceScope"/> from the host classes marked <see cref="ScopedServiceAttribute"/>.
/// At start-up it finds them, reads the dependencies from their <see cref="ServiceConstructorAttribute"/> constructors and
/// works out an order in which every dependency is created before it is needed. Missing dependencies and cycles are
/// reported then, not when the first plugin loads.
/// </summary>
internal sealed class ScopedServiceRegistry
{
    private readonly Dictionary<Type, object> _globals = [];
    private readonly List<Registration> _order;

    private sealed record Registration(Type ServiceType, Type Implementation, ConstructorInfo Constructor);

    /// <param name="globals">Host-wide objects scoped services may depend on (the engine framework, the scanner,
    /// the address table). Each is available by its own type and by every interface it implements; the ones that
    /// are Hemisphere services are also given to every plugin as shared services.</param>
    public ScopedServiceRegistry(params object[] globals)
    {
        foreach (var global in globals)
        {
            _globals[global.GetType()] = global;
            foreach (var type in global.GetType().GetInterfaces())
            {
                _globals.TryAdd(type, global);
            }
        }

        _order = Sort(Discover());
    }

    /// <summary>The scoped service types, in creation order.</summary>
    public IEnumerable<Type> ServiceTypes => _order.Select(static r => r.ServiceType);

    /// <summary>Creates one plugin's scope: its own instance of every scoped service, plus the shared ones.</summary>
    public PluginServiceScope CreateScope(PluginIdentity identity)
    {
        var scope = new PluginServiceScope(identity.TypeName);
        try
        {
            var created = new Dictionary<Type, object>
            {
                [typeof(PluginIdentity)] = identity,
                [typeof(PluginServiceScope)] = scope,
            };

            foreach (var registration in _order)
            {
                var arguments = registration.Constructor.GetParameters()
                    .Select(p => created.TryGetValue(p.ParameterType, out var value) ? value : _globals[p.ParameterType])
                    .ToArray();
                var instance = registration.Constructor.Invoke(arguments);
                created[registration.ServiceType] = instance;
                scope.AddScoped(registration.ServiceType, instance);
            }

            foreach (var (type, instance) in _globals)
            {
                if (type.IsInterface && typeof(IHemisphereService).IsAssignableFrom(type) && type != typeof(IHemisphereService))
                {
                    scope.AddShared(type, instance);
                }
            }

            return scope;
        }
        catch
        {
            scope.Dispose();
            throw;
        }
    }

    private static List<Registration> Discover()
    {
        var registrations = new List<Registration>();
        foreach (var type in typeof(ScopedServiceRegistry).Assembly.GetTypes())
        {
            if (type.GetCustomAttribute<ScopedServiceAttribute>() is not { } attribute)
            {
                continue;
            }

            if (!attribute.ServiceType.IsAssignableFrom(type))
            {
                throw new InvalidOperationException($"{type.Name} is marked as {attribute.ServiceType.Name} but does not implement it.");
            }

            var constructors = type.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
                .Where(static c => c.IsDefined(typeof(ServiceConstructorAttribute)))
                .ToArray();
            if (constructors.Length != 1)
            {
                throw new InvalidOperationException(
                    $"{type.Name} needs exactly one constructor marked [ServiceConstructor]; it has {constructors.Length}.");
            }

            registrations.Add(new Registration(attribute.ServiceType, type, constructors[0]));
        }

        return registrations;
    }

    /// <summary>Orders the registrations so each comes after the scoped services its constructor needs.</summary>
    private List<Registration> Sort(List<Registration> registrations)
    {
        var byService = new Dictionary<Type, Registration>();
        foreach (var registration in registrations)
        {
            if (!byService.TryAdd(registration.ServiceType, registration))
            {
                throw new InvalidOperationException(
                    $"{registration.ServiceType.Name} is provided by both {byService[registration.ServiceType].Implementation.Name} " +
                    $"and {registration.Implementation.Name}.");
            }
        }

        var ordered = new List<Registration>();
        var state = new Dictionary<Type, bool>(); // false: being visited, true: done

        void Visit(Registration registration, string path)
        {
            if (state.TryGetValue(registration.ServiceType, out var done))
            {
                if (!done)
                {
                    throw new InvalidOperationException($"Scoped services depend on each other in a cycle: {path}.");
                }

                return;
            }

            state[registration.ServiceType] = false;
            foreach (var parameter in registration.Constructor.GetParameters())
            {
                var type = parameter.ParameterType;
                if (byService.TryGetValue(type, out var dependency))
                {
                    Visit(dependency, $"{path} -> {dependency.Implementation.Name}");
                }
                else if (type != typeof(PluginIdentity) && type != typeof(PluginServiceScope) && !_globals.ContainsKey(type))
                {
                    throw new InvalidOperationException(
                        $"{registration.Implementation.Name} needs {type.Name}, which is neither a scoped service nor a host-wide object.");
                }
            }

            state[registration.ServiceType] = true;
            ordered.Add(registration);
        }

        // Sorted by name first so the order is the same on every run.
        foreach (var registration in registrations.OrderBy(static r => r.Implementation.Name, StringComparer.Ordinal))
        {
            Visit(registration, registration.Implementation.Name);
        }

        return ordered;
    }
}
