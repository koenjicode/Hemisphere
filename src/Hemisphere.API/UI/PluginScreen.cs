using Hemisphere.Data;
using Hemisphere.Menus;
using Hemisphere.Plugin.Services;

namespace Hemisphere.UI;

/// <summary>What every <see cref="PluginScreen{TResult}"/> has, whatever it gives back. Derive from that one.</summary>
public abstract class PluginScreen
{
    private protected PluginScreen()
    {
    }

    /// <summary>The path of the widget's Blueprint class, such as
    /// <c>/Game/UI/Widget/JukeBox/WBP_UI_JukeBox.WBP_UI_JukeBox_C</c>. One of the game's now; a plugin's own once plugins can
    /// bring their own assets.</summary>
    public abstract string WidgetClass { get; }

    /// <summary>Where the widget goes among the others on screen: higher is on top. The game uses 255 for its screens that
    /// cover others.</summary>
    public virtual int ZOrder => 0x100;

    /// <summary>
    /// How the menu that asked makes room. <see cref="MenuTransition.Wipe"/> (the default) covers it before the widget
    /// comes in and uncovers it after the widget has gone, before the menu gets the buttons back: on the main menu with
    /// the game's full-screen wipe (an entry's own wipe, when it already played one, is waited for rather than played
    /// again) while the menu, its description and the navigation bar fade out, on an Options page, the Practice menu or the
    /// battle pause menu by fading that menu out and back in.
    /// <see cref="MenuTransition.None"/> shows the widget over the menu, for small screens that sit on top of it.
    /// </summary>
    public virtual MenuTransition Transition => MenuTransition.Wipe;

    /// <summary>The game's navigation bar preset to show while the screen is open, such as <c>juke_box_mylist_bgm</c>. Null
    /// shows select and back.</summary>
    /// <remarks>Plugin entries from <see cref="INavBar"/> are added to it as on any other screen.</remarks>
    public virtual string? NavBarPreset => null;

    /// <summary>The animation of the widget that brings it in, by its name in the widget's Blueprint, or a function of the
    /// widget without parameters that plays it. Null (the default) plays nothing, for a widget that plays its own entrance from
    /// its <c>Event Construct</c>.</summary>
    /// <remarks>The screen gets no buttons until it has ended. It also plays when the screen comes back after another one it
    /// showed.</remarks>
    public virtual string? OpenAnimation => null;

    /// <summary>The animation that takes the widget out, or a function that plays it, as for <see cref="OpenAnimation"/>. Null
    /// (the default) plays nothing: the widget just goes.</summary>
    /// <remarks>With <see cref="OpenAnimation"/> set too, it also plays when the screen makes room for another one it shows.</remarks>
    public virtual string? CloseAnimation => null;

    /// <summary>Whether the widget goes out by playing <see cref="OpenAnimation"/> backwards, in place of
    /// <see cref="CloseAnimation"/>. False unless overridden.</summary>
    /// <remarks>Only for an animation: a function can't be played backwards.</remarks>
    public virtual bool ClosesInReverse => false;
}

/// <summary>
/// A screen of a plugin: a widget that <see cref="IWidgets.Show{TResult}"/> puts on top of the menu that asked for it, which
/// takes the menu buttons until it closes. The menu then carries on where it was.
/// </summary>
/// <typeparam name="TResult">What the screen gives back when it closes. Use <see cref="bool"/> or <see cref="object"/> for a
/// screen that gives nothing.</typeparam>
/// <remarks>
/// <para>
/// Hemisphere loads <see cref="PluginScreen.WidgetClass"/>, creates the widget and adds it to the screen, then calls
/// <see cref="OnOpenAsync"/> once, <see cref="OnBack"/>, <see cref="OnExit"/>, <see cref="OnDecide"/> and <see cref="OnUpdate"/>
/// until the screen calls <see cref="ScreenContext{TResult}.Close"/>, and <see cref="OnCloseAsync"/> once. Then it takes the
/// widget away and gives the menu its buttons back. Everything runs on the game thread, out of the game's menu code, one step
/// per frame.
/// </para>
/// <para>
/// A screen with sub menus or panels in its widget opens them with <see cref="ScreenContext{TResult}.PushLevel"/>. The back
/// button then closes the last one, and only leaves the screen when none is open. A right click counts as the back button.
/// While a modal is open, the game's or Hemisphere's, the screen gets no buttons.
/// </para>
/// <para>
/// A screen can show another one of the same plugin with <see cref="IWidgets.Show{TResult}"/>. It is hidden and gets no calls
/// until that one has closed, then comes back as it was. The other screen finds it in
/// <see cref="ScreenContext{TResult}.Previous"/>.
/// </para>
/// <para>
/// It works from any menu handler of a plugin: an Options row or plugin page button, a Practice menu entry, a main menu entry.
/// The game's own widgets don't fill themselves: the game's code for that screen does it, by calling the widget's Blueprint
/// functions. A screen that reuses one calls them itself through <see cref="IWidget.Call"/>.
/// </para>
/// <para>
/// When the game deletes the widget (it leaves the screen, a level loads) or the plugin unloads, the screen ends at once:
/// <see cref="OnCloseAsync"/> is not called then, and the task gives the default result.
/// </para>
/// </remarks>
/// <example><code>
/// sealed class HelloScreen : PluginScreen&lt;bool&gt;
/// {
///     public override string WidgetClass => "/Game/UI/Widget/.../WBP_Example.WBP_Example_C";
///
///     public override void OnDecide(ScreenContext&lt;bool&gt; screen)
///     {
///         screen.PlaySound(MenuSound.Decide);
///         screen.Close(true);
///     }
/// }
///
/// // In an Options button:
/// OnTriggeredAsync = () => Widgets.Show(new HelloScreen()),
/// </code></example>
public abstract class PluginScreen<TResult> : PluginScreen
{
    /// <summary>Called once the widget is on screen and before the first <see cref="OnUpdate"/>. The screen gets no buttons until
    /// it completes. Plays <see cref="PluginScreen.OpenAnimation"/> and waits for it, unless overridden: fill the widget first,
    /// then call this one.</summary>
    public virtual Task OnOpenAsync(ScreenContext<TResult> screen) => Play(screen, OpenAnimation);

    /// <summary>Called when the screen has gone up a level, by the back button or <see cref="ScreenContext{TResult}.GoBack"/>: the
    /// level from <see cref="ScreenContext{TResult}.PushLevel"/> is closed already. Plays the cancel sound, unless
    /// overridden.</summary>
    /// <remarks>Not called with no level open (<see cref="OnExit"/> is), nor for a press that a modal took.</remarks>
    public virtual void OnBack(ScreenContext<TResult> screen) => screen.PlaySound(MenuSound.Cancel);

    /// <summary>Called when the player goes back with no level open, to leave the screen. Plays the cancel sound and closes the
    /// screen with the default result, unless overridden: to close with a result, or to ask first and stay open.</summary>
    /// <remarks>Comes before that frame's <see cref="OnUpdate"/>, which is left out when this closes the screen.</remarks>
    public virtual void OnExit(ScreenContext<TResult> screen)
    {
        screen.PlaySound(MenuSound.Cancel);
        screen.Close();
    }

    /// <summary>Called when the player presses the button that selects (<see cref="ScreenContext{TResult}.Decide"/>). Does
    /// nothing unless overridden, not even a sound: only the screen knows whether what is selected can be used.</summary>
    /// <remarks>Comes before that frame's <see cref="OnUpdate"/>. When both buttons are pressed in one frame, only
    /// the back button counts.</remarks>
    public virtual void OnDecide(ScreenContext<TResult> screen)
    {
    }

    /// <summary>Called every frame while the screen is open, with that frame's buttons in
    /// <see cref="ScreenContext{TResult}.Pad"/>: move the cursor, handle other buttons. The back and select buttons have
    /// calls of their own.</summary>
    /// <remarks>While a modal is open this still runs, with no buttons. While another screen is open on top it doesn't. An
    /// exception closes the screen, as from the calls for the buttons; it is logged.</remarks>
    public virtual void OnUpdate(ScreenContext<TResult> screen)
    {
    }

    /// <summary>Called once after <see cref="ScreenContext{TResult}.Close"/>, while the widget is still on screen. The widget goes
    /// when it completes, and the menu or the previous screen comes back after that. Plays
    /// <see cref="PluginScreen.CloseAnimation"/> (or <see cref="PluginScreen.OpenAnimation"/> backwards, with
    /// <see cref="PluginScreen.ClosesInReverse"/>) and waits for it, unless overridden.</summary>
    public virtual Task OnCloseAsync(ScreenContext<TResult> screen) =>
        ClosesInReverse && !string.IsNullOrEmpty(OpenAnimation)
            ? screen.PlayAnimationReversed(OpenAnimation)
            : Play(screen, CloseAnimation);

    private static Task Play(ScreenContext<TResult> screen, string? animation) =>
        string.IsNullOrEmpty(animation) ? Task.CompletedTask : screen.PlayAnimation(animation);
}

/// <summary>An open <see cref="PluginScreen{TResult}"/>, given to its calls. Game thread only.</summary>
public abstract class ScreenContext<TResult>
{
    /// <summary>The widget Hemisphere created for the screen.</summary>
    public abstract IWidget Widget { get; }

    /// <summary>The menu buttons this frame. The menu below gets none while the screen is open.</summary>
    public abstract PadInput Pad { get; }

    /// <summary>The face button that selects, as the player has set it (the game can swap it with <see cref="Back"/>).</summary>
    public abstract PadButtons Decide { get; }

    /// <summary>The face button that goes back.</summary>
    public abstract PadButtons Back { get; }

    /// <summary>The screen this one was shown from, hidden until this one closes. Null when it was shown from a menu, which
    /// then comes back.</summary>
    public abstract PluginScreen? Previous { get; }

    /// <summary>How deep the player is in this screen: 0 at its root, one more for every open level
    /// (<see cref="PushLevel"/>) and for an open modal, the game's or Hemisphere's.</summary>
    /// <remarks>Sub menus that one of the game's own widgets opens inside itself are not known here.</remarks>
    public abstract int Depth { get; }

    /// <summary>True once <see cref="Close"/> was called.</summary>
    public abstract bool IsClosing { get; }

    /// <summary>Cancelled when the screen has to end at once: the game left the screen, deleted the widget, or the plugin
    /// unloads.</summary>
    public abstract CancellationToken Ending { get; }

    /// <summary>Whether one of <paramref name="buttons"/> was pressed this frame.</summary>
    public bool IsPressed(PadButtons buttons) => (Pad.Pressed & buttons) != 0;

    /// <summary>Whether one of <paramref name="buttons"/> was pressed this frame or repeats while held, for moving a
    /// cursor.</summary>
    public bool IsRepeated(PadButtons buttons) => ((Pad.Pressed | Pad.Repeated) & buttons) != 0;

    /// <summary>Closes the screen after this frame: <see cref="PluginScreen{TResult}.OnCloseAsync"/> runs, then the widget goes
    /// and <see cref="IWidgets.Show{TResult}"/> gives <paramref name="result"/>.</summary>
    public abstract void Close(TResult? result = default);

    /// <summary>Opens a level inside this screen, such as a sub menu or panel of its widget. The back button or
    /// <see cref="GoBack"/> closes it again, the last one first.</summary>
    /// <param name="open">Shows it. Called at once.</param>
    /// <param name="close">Hides it. Not called when the whole screen closes with the level open.</param>
    /// <param name="navBar">The game's navigation bar preset to show while it is the last one. Null keeps the current one. Closing
    /// the level brings back what the bar showed before it.</param>
    public abstract void PushLevel(Action open, Action close, string? navBar = null);

    /// <summary>Goes back as the back button does: closes the last level and calls <see cref="PluginScreen{TResult}.OnBack"/>, or
    /// calls <see cref="PluginScreen{TResult}.OnExit"/> when none is open. It doesn't close modals.</summary>
    public abstract void GoBack();

    /// <summary>Plays one of the menu sounds.</summary>
    public abstract void PlaySound(MenuSound sound);

    /// <summary>Shows another of the game's navigation bar presets instead of the current one. It goes when the current level or
    /// the screen closes.</summary>
    public abstract void ShowNavBar(string preset);

    /// <summary>Plays one of the widget's animations and waits until it has ended, or calls a function of the widget that plays
    /// one and waits until none of the widget's animations is playing.</summary>
    /// <remarks>For a function, a looping animation never ends: stop it there, or this waits for the full
    /// <paramref name="maxFrames"/>. Animations of widgets inside this one are not waited for.</remarks>
    /// <param name="name">The animation's name in the widget's Blueprint. Without an animation of that name, the function's, which is
    /// called without arguments.</param>
    /// <param name="maxFrames">How long to wait at most. 180 frames is three seconds.</param>
    /// <returns>True when it ended; false when the widget has neither, the time ran out or the screen is ending.</returns>
    public abstract Task<bool> PlayAnimation(string name, int maxFrames = 180);

    /// <summary>Plays one of the widget's animations from its end to its start, and waits until it has ended. As
    /// <see cref="PlayAnimation"/>, but not for a function.</summary>
    /// <param name="name">The animation's name in the widget's Blueprint.</param>
    /// <param name="maxFrames">How long to wait at most. 180 frames is three seconds.</param>
    /// <returns>True when it ended; false when the widget has no such animation, the time ran out or the screen is ending.</returns>
    public abstract Task<bool> PlayAnimationReversed(string name, int maxFrames = 180);

    /// <summary>Waits for the next frame.</summary>
    public abstract Task NextFrame();

    /// <summary>Waits until <paramref name="isDone"/> is true, checking once a frame, such as for an animation to end.</summary>
    /// <param name="isDone">Checked on the game thread.</param>
    /// <param name="maxFrames">How long to wait at most. 180 frames is three seconds.</param>
    /// <returns>True when it became true, false when the time ran out or the screen is ending.</returns>
    public abstract Task<bool> WaitUntil(Func<bool> isDone, int maxFrames = 180);
}
