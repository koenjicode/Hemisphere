using Hemisphere.Data;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Plugin;

/// <summary>
/// Calls this method of the plugin class each time the game opens <see cref="Screen"/>, as
/// <see cref="IGame.ScreenChanged"/> reports it. Also called once right after
/// <see cref="IHemispherePlugin.Initialize"/> when that screen is already open.
/// </summary>
/// <remarks>
/// The method can be public or not, and takes no parameters or one <see cref="GameScreen"/> (the screen). Its return
/// value is ignored. Calls start after Initialize, run on the game thread, and stop when the plugin unloads; an exception
/// is logged against the plugin. A method with other parameters disables the plugin with an error naming it.
/// </remarks>
/// <example><code>[ScreenOpened(GameScreen.MainMenu)]
/// private void OnMainMenu() { ... }</code></example>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ScreenOpenedAttribute(GameScreen screen) : Attribute
{
    /// <summary>The screen.</summary>
    public GameScreen Screen { get; } = screen;
}

/// <summary>
/// Calls this method of the plugin class each time the game leaves <see cref="Screen"/> for another screen, as
/// <see cref="IGame.ScreenChanged"/> reports it.
/// </summary>
/// <remarks>The method rules are those of <see cref="ScreenOpenedAttribute"/>; a <see cref="GameScreen"/> parameter
/// gets the screen that was left.</remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ScreenClosedAttribute(GameScreen screen) : Attribute
{
    /// <summary>The screen.</summary>
    public GameScreen Screen { get; } = screen;
}
