using System.Numerics;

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
    /// <summary>Puts back every widget this plugin changed (as the plugin unloading does).</summary>
    void ResetAll();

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
