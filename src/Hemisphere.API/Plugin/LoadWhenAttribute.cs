namespace Hemisphere.Plugin;

/// <summary>Holds back the plugin's <see cref="HemispherePlugin.OnLoad"/> (or <see cref="IHemispherePlugin.Initialize"/>) until
/// the game has reached <see cref="State"/>. With more than one of these, it waits for all of them at once.</summary>
/// <remarks>The plugin's constructor and services don't wait. When the state never comes, such as
/// <see cref="GameState.LoggedIn"/> offline, <see cref="HemispherePlugin.OnUnload"/> doesn't run, but the
/// <see cref="IDisposable.Dispose"/> of an <see cref="IHemispherePlugin"/> does.</remarks>
/// <example><code>[LoadWhen(GameState.MainMenuReached)]
/// public sealed class MyPlugin : HemispherePlugin { ... }</code></example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = true)]
public sealed class LoadWhenAttribute(GameState state) : Attribute
{
    /// <summary>The state the game must have reached.</summary>
    public GameState State { get; } = state;
}
