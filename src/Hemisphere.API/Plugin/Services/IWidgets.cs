using System.Numerics;
using Hemisphere.UI;

namespace Hemisphere.Plugin.Services;

/// <summary>The game's widgets, the pieces its menus and HUD are made of: finds one, or a part of one, to hide or move
/// it.</summary>
/// <example><code>
/// if (Widgets.Find("WBP_UI_Result_S3")?.FindPart("CanvasMenu") is { } menu)
/// {
///     menu.Offset = new Vector2(0, -100); // up
///     menu.Visibility = WidgetVisibility.Hidden;
///     menu.Reset(); // back to how the game had it
/// }
/// </code></example>
/// <remarks>Use it on the game thread. Finding something searches every object of the game, so do it when a screen opens and
/// not every frame. The game makes its widgets anew when a screen opens again, so changes have to be made again too. A plugin's
/// changes are undone when it unloads.</remarks>
public interface IWidgets : IHemisphereService
{
    /// <summary>The widget with this name, such as <c>WBP_UI_Result_S3</c>. When there are several, one that is on screen goes
    /// first.</summary>
    /// <param name="name">The name of its Blueprint, with or without <c>_C</c>, or of the widget itself.</param>
    /// <returns>The widget, or null when the game has none now.</returns>
    /// <exception cref="InvalidOperationException">Not on the game thread, or the widgets are not available on this game
    /// version.</exception>
    IWidget? Find(string name);

    /// <summary>Every widget with this name, the ones on screen first.</summary>
    /// <param name="name">The name of its Blueprint, with or without <c>_C</c>, or of the widget itself.</param>
    /// <exception cref="InvalidOperationException">Not on the game thread, or the widgets are not available on this game
    /// version.</exception>
    IReadOnlyList<IWidget> FindAll(string name);

    /// <summary>Writes a widget and everything in it to the log, to find the names of its parts. It is slow for a large
    /// widget.</summary>
    /// <exception cref="InvalidOperationException">Not on the game thread, or the widgets are not available on this game
    /// version.</exception>
    void LogTree(IWidget widget);

    /// <summary>Makes a new widget of a Blueprint, to put in a widget of a <see cref="PluginScreen{TResult}"/>. It is on no
    /// screen until it is added to a panel there, which has to happen in the same frame, or the game may delete it:
    /// <code>
    /// var tab = Widgets.Create("/Game/UI/Widget/.../WBP_Example.WBP_Example_C");
    /// screen.Widget.Get&lt;IWidget&gt;("Tabs")?.Call("AddChildToHorizontalBox", tab);
    /// </code></summary>
    /// <param name="widgetClass">The path of its class, as for <see cref="PluginScreen.WidgetClass"/>.</param>
    /// <returns>The widget. It goes away with the widget it was added to.</returns>
    /// <remarks>Call it from a screen's own methods, such as <see cref="PluginScreen{TResult}.OnOpenAsync"/>, and not from a
    /// menu's handlers, where the game can't load assets. The first time, the game waits until the class is loaded.</remarks>
    /// <exception cref="InvalidOperationException">Not on the game thread, there is no such class, or the widgets are not
    /// available on this game version.</exception>
    IWidget Create(string widgetClass);

    /// <summary>Shows a plugin's screen on top of the menu that asked, until it closes. See
    /// <see cref="PluginScreen{TResult}"/>. From an open screen of the same plugin, it takes that one's place until it
    /// closes.</summary>
    /// <param name="screen">The screen.</param>
    /// <param name="cancellation">Ends the screen at once, as when the game leaves the screen.</param>
    /// <returns>What the screen gave to <see cref="ScreenContext{TResult}.Close"/>, or the default when it ended without
    /// closing.</returns>
    /// <exception cref="InvalidOperationException">Not on the game thread, a list or a screen of another plugin is open, the
    /// open screen is closing or already shows another one, the widget class
    /// could not be loaded, or screens are not available on this game version. Loading errors come through the task.</exception>
    Task<TResult?> Show<TResult>(PluginScreen<TResult> screen, CancellationToken cancellation = default);
}
