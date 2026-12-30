using System.Numerics;
using Hemisphere.Helper;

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

/// <summary>A widget of the game, or a part of one, from <see cref="IWidgets"/>. Use it on the game thread.</summary>
/// <remarks>The game deletes widgets when a screen closes. After that <see cref="IsValid"/> is false, changes do nothing and the
/// rest is empty. Two of these are equal when they stand for the same widget.</remarks>
public interface IWidget : IEquatable<IWidget>
{
    /// <summary>Whether the game still has the widget.</summary>
    bool IsValid { get; }

    /// <summary>The widget's own name, such as <c>CanvasMenu</c>.</summary>
    string Name { get; }

    /// <summary>What kind of widget it is, such as <c>CanvasPanel</c>, or the name of its Blueprint with <c>_C</c>.</summary>
    string TypeName { get; }

    /// <summary>The widget this one is in, or null for one that is in no other.</summary>
    IWidget? Parent { get; }

    /// <summary>The widgets right inside this one, in order. Empty for one that can't hold others.</summary>
    IReadOnlyList<IWidget> Children { get; }

    /// <summary>The size the widget needs for what is in it, in the units of the game's layout, which is usually made for a screen
    /// of 3840 x 2160. Zero until it has been drawn once.</summary>
    Vector2 Size { get; }

    /// <summary>Whether and how the widget shows.</summary>
    WidgetVisibility Visibility { get; set; }

    /// <summary>How far the widget is moved from where the game put it, in the same units as <see cref="Size"/>: positive X is
    /// right, positive Y is down. Everything in it moves along, and nothing around it does.</summary>
    /// <remarks>When one of the game's animations moves the same widget, the animation wins. Move its <see cref="Parent"/>
    /// then.</remarks>
    Vector2 Offset { get; set; }

    /// <summary>Puts back the visibility and position the game had given it, also when another plugin changed them.</summary>
    void Reset();

    /// <summary>The widget with this name in this one, at any depth. The closest one when there are several.</summary>
    /// <param name="name">Its <see cref="Name"/>.</param>
    /// <returns>The part, or null when there is none.</returns>
    IWidget? FindPart(string name);

    /// <summary>Shows a picture in this widget, which has to be an <c>Image</c>, in place of the one it has. Its tint stays, so a
    /// dark one darkens the picture too.</summary>
    /// <param name="image">A PNG of the plugin or a texture of the game.</param>
    /// <param name="matchSize">Whether the widget asks for the picture's own size. That only shows where its place in the layout
    /// follows its content, not in a canvas slot with a fixed size. False keeps the size it was made with.</param>
    /// <returns>False when the picture can't be loaded, which is logged, or the widget was deleted. The widget keeps the picture it
    /// had then.</returns>
    /// <remarks>The game waits while the picture loads, each time this is called, so set pictures when a screen opens and not every
    /// frame. Call it from a screen's own methods, as for <see cref="IWidgets.Create"/>: in a menu's handlers the game can't
    /// load its textures. The picture stays until the game deletes the widget, also when the plugin unloads.</remarks>
    /// <exception cref="InvalidOperationException">Not on the game thread, or the widget is not an <c>Image</c>.</exception>
    bool SetImage(HemisphereImage image, bool matchSize = false);

    /// <summary>Calls one of the widget's functions by name, such as a Blueprint event or function, or one of Unreal's
    /// (<c>SetVisibility</c>, <c>PlayAnimation</c> and so on).</summary>
    /// <param name="function">The function's name.</param>
    /// <param name="arguments">Its parameters in order, without its return value. Hemisphere converts them to what the function
    /// takes: <see cref="bool"/>, whole numbers (also for an enum), <see cref="float"/> and <see cref="double"/>,
    /// <see cref="string"/> (for a string, a name or a text), an <see cref="IWidget"/> or null (for an object), or a
    /// <see cref="byte"/> array of the parameter's exact size for anything else, such as a struct. Missing ones are zero.</param>
    /// <exception cref="InvalidOperationException">The widget has no such function, or a parameter can't be converted. Nothing
    /// was called then.</exception>
    void Call(string function, params object?[] arguments);

    /// <summary>Calls one of the widget's functions by name and gives its return value. See <see cref="Call"/>.</summary>
    /// <typeparam name="T"><see cref="bool"/>, a whole number type, <see cref="float"/>, <see cref="double"/>,
    /// <see cref="string"/> (for a string, a name or a text), <see cref="IWidget"/>, or <see cref="byte"/>[] for the raw
    /// value.</typeparam>
    /// <exception cref="InvalidOperationException">The widget has no such function, it returns nothing, or its value can't be
    /// converted to <typeparamref name="T"/>.</exception>
    T Call<T>(string function, params object?[] arguments);

    /// <summary>Reads one of the widget's variables, such as one of its Blueprint. Types as for <see cref="Call{T}"/>.</summary>
    /// <exception cref="InvalidOperationException">The widget has no such variable, or it can't be converted.</exception>
    T Get<T>(string property);

    /// <summary>Changes one of the widget's variables. Types as for <see cref="Call"/>. This only changes the value: a widget
    /// that shows it usually needs one of its functions called to show the new one.</summary>
    /// <exception cref="InvalidOperationException">The widget has no such variable, or the value can't be converted.</exception>
    void Set<T>(string property, T value);
}

/// <summary>Whether and how a widget shows. The values are Unreal's.</summary>
public enum WidgetVisibility : byte
{
    /// <summary>Shown, and takes mouse clicks.</summary>
    Visible = 0,

    /// <summary>Not shown, and takes up no space: what is next to it moves up.</summary>
    Collapsed = 1,

    /// <summary>Not shown, but keeps its space.</summary>
    Hidden = 2,

    /// <summary>Shown, but the mouse goes through it and everything in it.</summary>
    HitTestInvisible = 3,

    /// <summary>Shown, but the mouse goes through it. What is in it can still be clicked.</summary>
    SelfHitTestInvisible = 4,
}
