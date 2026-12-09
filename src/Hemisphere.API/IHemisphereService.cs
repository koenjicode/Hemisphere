namespace Hemisphere;

/// <summary>
/// Marks an interface as a service Hemisphere provides to plugins. Only interfaces that extend this marker can be
/// requested, through a plugin constructor parameter, a <see cref="PluginServiceAttribute"/> property or
/// <see cref="IPluginContext.GetService{T}"/>. Asking for any other type fails straight away with a clear error.
/// </summary>
/// <remarks>
/// Most services are scoped to one plugin: its <see cref="IPluginLog"/> is tagged with the plugin's name, and the
/// hooks and event handlers it registers through <see cref="IHookService"/> and <see cref="IFramework"/> belong to
/// it. Hemisphere disposes a plugin's scoped services when the plugin unloads, which removes those hooks and handlers
/// even if the plugin's own <c>Dispose</c> forgets to.
/// </remarks>
public interface IHemisphereService;

/// <summary>
/// Asks Hemisphere to fill this property with a service before <see cref="IHemispherePlugin.Initialize"/> runs.
/// The property type must be an interface that extends <see cref="IHemisphereService"/> and the property needs a
/// setter (it may be private or <c>init</c>).
/// </summary>
/// <example><code>[PluginService] private IPluginLog Log { get; set; } = null!;</code></example>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class PluginServiceAttribute : Attribute;
