using Hemisphere.IoC;

namespace Hemisphere.Plugin.Services;

/// <summary>Marks an interface as a service Hemisphere provides to plugins. Only these can be requested with a
/// <see cref="PluginServiceAttribute"/> property or a plugin constructor parameter.</summary>
/// <remarks>Most services belong to one plugin. Hemisphere disposes them when it unloads, which removes the plugin's hooks and
/// handlers.</remarks>
public interface IHemisphereService;
