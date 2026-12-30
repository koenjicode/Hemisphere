using System.Numerics;
using Hemisphere.Plugin.Services;
using Hemisphere.Utility;

namespace Hemisphere.UI;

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
