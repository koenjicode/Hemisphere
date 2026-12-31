using Hemisphere.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Plugin;

/// <summary>The bare entry point of a plugin, for a class that can't be made from <see cref="HemispherePlugin"/>. Most plugins
/// should start from that one.</summary>
/// <remarks>
/// <para>Hemisphere creates one instance of each public, non-abstract class that implements this interface, and fills its
/// services: <see cref="PluginServiceAttribute"/> properties and parameters of the public constructor. Asking for a type that
/// is not an <see cref="IHemisphereService"/> disables the plugin with an error naming the type.</para>
/// <para>It then calls <see cref="Initialize"/>, and <see cref="IDisposable.Dispose"/> when the plugin unloads. What the plugin
/// registered through its services is removed for it, so <c>Dispose</c> only cleans up what the plugin made on its own:
/// threads, timers, native objects, and direct changes to the game.</para>
/// </remarks>
public interface IHemispherePlugin : IDisposable
{
    /// <summary>Display name used in logs.</summary>
    string Name { get; }

    /// <summary>Called once on the game thread, after the services are filled: on the first engine tick, or later when the
    /// class has <see cref="LoadWhenAttribute"/>s.</summary>
    /// <param name="pluginInterface">The plugin's name and folder.</param>
    void Initialize(IHemispherePluginInterface pluginInterface);
}
