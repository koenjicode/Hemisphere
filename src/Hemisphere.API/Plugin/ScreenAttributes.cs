using Hemisphere.Data;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Plugin;

/// <summary>Calls this method of the plugin class each time the game opens <see cref="Screen"/>, and once right after
/// <see cref="HemispherePlugin.OnLoad"/> when that screen is already open.</summary>
/// <remarks>The method can be private, and takes no parameters or one <see cref="GameScreen"/>. Other parameters disable the
/// plugin with an error naming the method. Runs on the game thread; an exception is logged.</remarks>
/// <example><code>[ScreenOpened(GameScreen.MainMenu)]
/// private void ShowNews() { ... }</code></example>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ScreenOpenedAttribute(GameScreen screen) : Attribute
{
    /// <summary>The screen.</summary>
    public GameScreen Screen { get; } = screen;
}

/// <summary>Calls this method of the plugin class each time the game leaves <see cref="Screen"/> for another screen.</summary>
/// <remarks>The method rules are those of <see cref="ScreenOpenedAttribute"/>; a <see cref="GameScreen"/> parameter gets the
/// screen that was left.</remarks>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public sealed class ScreenClosedAttribute(GameScreen screen) : Attribute
{
    /// <summary>The screen.</summary>
    public GameScreen Screen { get; } = screen;
}
