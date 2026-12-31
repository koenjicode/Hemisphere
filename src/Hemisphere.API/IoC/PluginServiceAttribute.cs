using Hemisphere.Plugin;
using Hemisphere.Plugin.Services;

namespace Hemisphere.IoC;

/// <summary>Asks Hemisphere to fill this property with a service before <see cref="HemispherePlugin.OnLoad"/> (or
/// <see cref="IHemispherePlugin.Initialize"/>) runs. <see cref="HemispherePlugin"/> already has the common services; use this
/// for the others, such as <see cref="IGameMemory"/>.</summary>
/// <remarks>The type must be an interface that extends <see cref="IHemisphereService"/>. The property needs a setter, which may
/// be private or <c>init</c>, and can be static.</remarks>
/// <example><code>[PluginService] private IGameMemory Memory { get; set; } = null!;</code></example>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class PluginServiceAttribute : Attribute;