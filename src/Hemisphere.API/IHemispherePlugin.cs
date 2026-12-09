namespace Hemisphere;

/// <summary>
/// Entry point of a plugin. Hemisphere creates one instance of each public, non-abstract class that implements
/// this interface, fills its services, calls <see cref="Initialize"/> on the game thread, and calls
/// <see cref="IDisposable.Dispose"/> when the plugin is unloaded.
/// </summary>
/// <remarks>
/// <para>Services (interfaces that extend <see cref="IHemisphereService"/>) reach a plugin three ways: as
/// parameters of its public constructor, as <see cref="PluginServiceAttribute"/> properties (filled after the
/// constructor, before <see cref="Initialize"/>), or from the <see cref="IPluginContext"/> passed to
/// <see cref="Initialize"/>. Asking for a type that is not a Hemisphere service disables the plugin with an error
/// naming the type.</para>
/// <para>Everything a plugin registers through its services (frame handlers, hooks) belongs to that plugin and
/// is removed automatically when it unloads, even if <c>Dispose</c> forgets to.</para>
/// </remarks>
public interface IHemispherePlugin : IDisposable
{
    /// <summary>Display name used in logs.</summary>
    string Name { get; }

    /// <summary>Called once after construction and service injection, on the game thread.</summary>
    void Initialize(IPluginContext context);
}
