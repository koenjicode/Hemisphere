namespace Hemisphere.Plugin;

/// <summary>
/// Holds back the plugin's <see cref="IHemispherePlugin.Initialize"/> until the game has reached
/// <see cref="State"/>, so the plugin does not need to poll for it. With more than one of these, Initialize waits for
/// all of them at once.
/// </summary>
/// <remarks>
/// <para>The plugin is still created and its services filled when Hemisphere loads plugins, so mistakes there show at
/// start-up. Initialize then runs on the game thread, on the first frame where every state holds, or at once when they
/// already do.</para>
/// <para>A plugin whose state never comes (for example <see cref="GameState.LoggedIn"/> when playing offline) is still
/// disposed when it unloads, without Initialize having run, so <see cref="IDisposable.Dispose"/> must cope with
/// that.</para>
/// </remarks>
/// <example><code>[LoadWhen(GameState.MainMenuReached)]
/// public sealed class MyPlugin : IHemispherePlugin { ... }</code></example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class LoadWhenAttribute(GameState state) : Attribute
{
    /// <summary>The state the game must have reached.</summary>
    public GameState State { get; } = state;
}
