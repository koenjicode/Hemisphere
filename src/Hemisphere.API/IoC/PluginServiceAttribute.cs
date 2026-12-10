using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace Hemisphere.IoC;

/// <summary>
/// Asks Hemisphere to fill this property with a service before <see cref="IHemispherePlugin.Initialize"/> runs.
/// The property type must be an interface that extends <see cref="IHemisphereService"/> and the property needs a
/// setter (it may be private or <c>init</c>).
/// </summary>
/// <example><code>[PluginService] private IPluginLog Log { get; set; } = null!;</code></example>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class PluginServiceAttribute : Attribute;