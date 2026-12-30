using Hemisphere.IoC;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Plugin;

/// <summary>
/// The bare entry point of a plugin, for a class that can't be made from <see cref="HemispherePlugin"/>. Most plugins should start
/// from that one: it has the services ready and methods to override. Hemisphere creates one instance of each public, non-abstract class that implements
/// this interface, fills its services, calls <see cref="Initialize"/> on the game thread, and calls
/// <see cref="IDisposable.Dispose"/> when the plugin is unloaded. A plugin that needs the game further along (its texts
/// loaded, the main menu, an online login) marks its class with <see cref="LoadWhenAttribute"/>, and Initialize runs once
/// the game gets there.
/// </summary>
/// <remarks>
/// <para>Services (interfaces that extend <see cref="IHemisphereService"/>) reach a plugin through
/// <see cref="PluginServiceAttribute"/> properties, filled after the constructor (static ones before it) and before
/// <see cref="Initialize"/>.
/// Parameters of the public constructor are filled the same way. Asking for a type that is not a Hemisphere service
/// disables the plugin with an error naming the type.</para>
/// <para>Everything a plugin registers through its services (hooks, event handlers, menu entries, option rows, widget
/// changes) belongs to that plugin and is removed automatically when it unloads, right after <c>Dispose</c>. So
/// <c>Dispose</c> only needs to clean up what the plugin made on its own: threads, timers, native objects, and anything it
/// changed in the game directly. A plugin that only uses Hemisphere's services can leave it empty.</para>
/// </remarks>
public interface IHemispherePlugin : IDisposable
{
    /// <summary>Display name used in logs.</summary>
    string Name { get; }

    /// <summary>Called once after construction and service injection, on the game thread: on the first engine tick, or
    /// later when the class has <see cref="LoadWhenAttribute"/>s.</summary>
    /// <param name="pluginInterface">The plugin's name and folder.</param>
    void Initialize(IHemispherePluginInterface pluginInterface);
}
