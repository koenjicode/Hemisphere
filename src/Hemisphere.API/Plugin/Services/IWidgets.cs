using System.Numerics;
using Hemisphere.UI;

namespace Hemisphere.Plugin.Services;

/// <summary>Finds the game's widgets, the pieces its menus and HUD are made of, to hide, move or change them.</summary>
/// <example><code>
/// if (Widgets.Find("WBP_UI_Result_S3")?.FindPart("CanvasMenu") is { } menu)
/// {
///     menu.Offset = new Vector2(0, -100); // up
///     menu.Visibility = WidgetVisibility.Hidden;
///     menu.Reset(); // back to how the game had it
/// }
/// </code></example>
/// <remarks>Use it on the game thread. Finding something is slow, so do it when a screen opens and not every frame. The game
/// makes its widgets anew when a screen opens again, so make your changes again too. They are undone when the plugin
/// unloads.</remarks>
public interface IWidgets : IHemisphereService
{
    /// <summary>The widget with this name, such as <c>WBP_UI_Result_S3</c>. One that is on screen goes first.</summary>
    /// <param name="name">The name of its Blueprint, with or without <c>_C</c>, or of the widget itself.</param>
    /// <returns>The widget, or null when the game has none now.</returns>
    /// <exception cref="InvalidOperationException">Not on the game thread, or widgets are not available on this game
    /// version.</exception>
    IWidget? Find(string name);

    /// <summary>Every widget with this name, the ones on screen first.</summary>
    /// <param name="name">The name of its Blueprint, with or without <c>_C</c>, or of the widget itself.</param>
    /// <exception cref="InvalidOperationException">Not on the game thread, or the widgets are not available on this game
    /// version.</exception>
    IReadOnlyList<IWidget> FindAll(string name);

    /// <summary>Writes a widget and everything in it to the log, to find the names of its parts.</summary>
    /// <exception cref="InvalidOperationException">Not on the game thread, or widgets are not available on this game
    /// version.</exception>
    void LogTree(IWidget widget);

    /// <summary>Makes a new widget of a Blueprint, to put in a widget of a <see cref="PluginScreen{TResult}"/>. Add it to a
    /// panel in the same frame, or the game may delete it:
    /// <code>
    /// var tab = Widgets.Create("/Game/UI/Widget/.../WBP_Example.WBP_Example_C");
    /// screen.Widget.Get&lt;IWidget&gt;("Tabs")?.Call("AddChildToHorizontalBox", tab);
    /// </code></summary>
    /// <param name="widgetClass">The path of its class, as for <see cref="PluginScreen.WidgetClass"/>.</param>
    /// <returns>The widget. It goes away with the widget it was added to.</returns>
    /// <remarks>Call it from a screen's own methods, such as <see cref="PluginScreen{TResult}.OnOpenAsync"/>: in a menu's
    /// handlers the game can't load assets. The first time, the game waits until the class is loaded.</remarks>
    /// <exception cref="InvalidOperationException">Not on the game thread, there is no such class, or widgets are not
    /// available on this game version.</exception>
    IWidget Create(string widgetClass);

    /// <summary>Shows a plugin's screen on top of the menu that asked, until it closes. From an open screen of the same
    /// plugin, it takes that one's place meanwhile.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="cancellation">Ends the screen at once, as when the game leaves the screen.</param>
    /// <returns>What the screen gave to <see cref="ScreenContext{TResult}.Close"/>, or the default when it ended without
    /// closing. Loading errors come through the task.</returns>
    /// <exception cref="InvalidOperationException">Not on the game thread, a list or a screen of another plugin is open, the
    /// open screen is closing or already shows another one, or screens are not available on this game version.</exception>
    Task<TResult?> Show<TResult>(PluginScreen<TResult> screen, CancellationToken cancellation = default);
}
