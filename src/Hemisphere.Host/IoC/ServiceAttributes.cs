using Hemisphere.Host.Plugins;

namespace Hemisphere.Host.IoC;

/// <summary>
/// Marks a host class as a per-plugin service: <see cref="ScopedServiceRegistry"/> creates one instance for each
/// plugin and registers it as <see cref="ServiceType"/>. If the class is <see cref="IDisposable"/>, it is disposed when
/// that plugin unloads.
/// </summary>
/// <param name="serviceType">The interface plugins ask for, such as <c>IPluginLog</c>.</param>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
internal sealed class ScopedServiceAttribute(Type serviceType) : Attribute
{
    public Type ServiceType { get; } = serviceType;
}

/// <summary>
/// The constructor <see cref="ScopedServiceRegistry"/> calls. Its parameters are the service's dependencies: other
/// scoped services (created first), the plugin's <see cref="PluginIdentity"/> or <see cref="Plugins.PluginServiceScope"/>,
/// or host-wide objects given to the registry.
/// </summary>
[AttributeUsage(AttributeTargets.Constructor, Inherited = false)]
internal sealed class ServiceConstructorAttribute : Attribute;

/// <summary>Who a scope is for.</summary>
/// <param name="InternalName">The plugin's folder and assembly name.</param>
/// <param name="DisplayName">The name from its project file, or <paramref name="InternalName"/> without one.</param>
/// <param name="TypeName">The plugin class's name, used to tag its log.</param>
/// <param name="Directory">The plugin's folder.</param>
/// <param name="Keys">The folder's saved keys, shared by every plugin class in it.</param>
internal sealed record PluginIdentity(string InternalName, string DisplayName, string TypeName, string Directory, PluginKeyStore Keys);
