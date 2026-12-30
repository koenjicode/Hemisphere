using System.Reflection;
using Hemisphere.Data;
using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Plugins;

/// <summary>A plugin method marked <see cref="ScreenOpenedAttribute"/> or <see cref="ScreenClosedAttribute"/>.</summary>
internal sealed class ScreenMethod
{
    private readonly MethodInfo _method;
    private readonly bool _takesScreen;

    private ScreenMethod(MethodInfo method, GameScreen screen, bool opened)
    {
        _method = method;
        Screen = screen;
        Opened = opened;
        _takesScreen = method.GetParameters().Length == 1;
    }

    public GameScreen Screen { get; }

    /// <summary>True for <see cref="ScreenOpenedAttribute"/>, false for <see cref="ScreenClosedAttribute"/>.</summary>
    public bool Opened { get; }

    /// <summary>Finds the marked methods of <paramref name="pluginType"/> and its base classes, or throws naming a
    /// method whose signature can't be called.</summary>
    public static IReadOnlyList<ScreenMethod> Find(Type pluginType)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public |
                                   BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        var found = new List<ScreenMethod>();
        for (var type = pluginType; type is not null && type != typeof(object); type = type.BaseType)
        {
            foreach (var method in type.GetMethods(flags))
            {
                var opened = method.GetCustomAttributes<ScreenOpenedAttribute>(inherit: false).ToArray();
                var closed = method.GetCustomAttributes<ScreenClosedAttribute>(inherit: false).ToArray();
                if (opened.Length == 0 && closed.Length == 0)
                {
                    continue;
                }

                var parameters = method.GetParameters();
                if (method.ContainsGenericParameters
                    || parameters.Length > 1
                    || (parameters.Length == 1 && parameters[0].ParameterType != typeof(GameScreen)))
                {
                    throw new InvalidOperationException(
                        $"Screen method {type.Name}.{method.Name} must take no parameters or one GameScreen.");
                }

                found.AddRange(opened.Select(a => new ScreenMethod(method, a.Screen, opened: true)));
                found.AddRange(closed.Select(a => new ScreenMethod(method, a.Screen, opened: false)));
            }
        }

        return found;
    }

    /// <summary>Calls the method; an exception is logged against the plugin.</summary>
    public void Invoke(object instance, GameScreen screen, IPluginLog log)
    {
        try
        {
            _method.Invoke(_method.IsStatic ? null : instance, _takesScreen ? [screen] : null);
        }
        catch (Exception ex)
        {
            var cause = ex is TargetInvocationException { InnerException: { } inner } ? inner : ex;
            log.Error($"Screen method {_method.Name} ({(Opened ? "opened" : "closed")} {Screen}) threw.", cause);
        }
    }
}
