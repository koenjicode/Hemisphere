using Hemisphere.IoC;

namespace Hemisphere.Plugin.Services;

/// <summary>
/// Marks an interface as a service Hemisphere provides to plugins. Only interfaces that extend this marker can be
/// requested, through a <see cref="PluginServiceAttribute"/> property or a plugin constructor parameter. Asking for any other type fails straight away with a clear error.
/// </summary>
/// <remarks>
/// Most services are scoped to one plugin: its <see cref="IPluginLog"/> is tagged with the plugin's name, and the
/// hooks and event handlers it registers through <see cref="IHookService"/> and <see cref="IFramework"/> belong to
/// it. Hemisphere disposes a plugin's scoped services when the plugin unloads, which removes those hooks and handlers
/// even if the plugin's own <c>Dispose</c> forgets to.
/// </remarks>
public interface IHemisphereService;
