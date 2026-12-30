namespace Hemisphere.Plugin;

/// <summary>
/// Holds back the plugin's <see cref="HemispherePlugin.OnLoad"/> (or <see cref="IHemispherePlugin.Initialize"/>) until the game has reached
/// <see cref="State"/>, so the plugin does not need to poll for it. With more than one of these, it waits for
/// all of them at once.
/// </summary>
/// <remarks>
/// <para>The plugin is still created and its services filled when Hemisphere loads plugins, so mistakes there show at
/// start-up. OnLoad then runs on the game thread, on the first frame where every state holds, or at once when they
/// already do.</para>
/// <para>A plugin whose state never comes (for example <see cref="GameState.LoggedIn"/> when playing offline) is still
/// disposed when it unloads. <see cref="HemispherePlugin.OnUnload"/> doesn't run then, but the
/// <see cref="IDisposable.Dispose"/> of an <see cref="IHemispherePlugin"/> does, without Initialize having run.</para>
/// </remarks>
/// <example><code>[LoadWhen(GameState.MainMenuReached)]
/// public sealed class MyPlugin : HemispherePlugin { ... }</code></example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class LoadWhenAttribute(GameState state) : Attribute
{
    /// <summary>The state the game must have reached.</summary>
    public GameState State { get; } = state;
}
