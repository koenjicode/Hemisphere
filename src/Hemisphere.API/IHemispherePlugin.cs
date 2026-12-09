namespace Hemisphere;

/// <summary>
/// Entry point of a plugin. Hemisphere creates one instance of each public, non-abstract class that implements
/// this interface (it needs a public parameterless constructor), calls <see cref="Initialize"/> on the game
/// thread, and calls <see cref="IDisposable.Dispose"/> when the plugin is unloaded.
/// </summary>
/// <remarks>
/// Everything a plugin registers through <see cref="IPluginContext"/> (frame handlers, hooks) belongs to that
/// plugin and is removed automatically when it unloads, even if <c>Dispose</c> forgets to.
/// </remarks>
public interface IHemispherePlugin : IDisposable
{
    /// <summary>Display name used in logs.</summary>
    string Name { get; }

    /// <summary>Called once after construction, on the game thread, with this plugin's services.</summary>
    void Initialize(IPluginContext context);
}
