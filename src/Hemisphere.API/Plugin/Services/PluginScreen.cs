namespace Hemisphere.Plugin.Services;

/// <summary>
/// A screen of a plugin: a widget that <see cref="IWidgets.Show{TResult}"/> puts on top of the menu that asked for it, which
/// takes the menu buttons until it closes. The menu then carries on where it was.
/// </summary>
/// <typeparam name="TResult">What the screen gives back when it closes. Use <see cref="bool"/> or <see cref="object"/> for a
/// screen that gives nothing.</typeparam>
/// <remarks>
/// <para>
/// Hemisphere loads <see cref="WidgetClass"/>, creates the widget and adds it to the screen, then calls
/// <see cref="OnOpenAsync"/> once, <see cref="OnBack"/>, <see cref="OnDecide"/> and <see cref="OnUpdate"/> until the screen calls
/// <see cref="ScreenContext{TResult}.Close"/>, and <see cref="OnCloseAsync"/> once. Then it takes the widget away and gives the
/// menu its buttons back. Everything runs on the game thread, out of the game's menu code, one step per frame.
/// </para>
/// <para>
/// A widget of your own plays its entrance animation from its <c>Event Construct</c>, and its closing animation in a function
/// named <c>PlayAnimOut</c> (<see cref="CloseFunction"/>), which Hemisphere calls and waits for.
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
/// OnPressed = () => Widgets.Show(new HelloScreen()),
/// </code></example>
public abstract class PluginScreen<TResult>
{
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
    /// shows the one of Hemisphere's Options pages (select and back).</summary>
    /// <remarks>Plugin entries from <see cref="INavBar"/> are added to it as on any other screen.</remarks>
    public virtual string? NavBarPreset => null;

    /// <summary>The widget function that plays its closing animation, called without arguments when the screen closes. A
    /// widget without it just goes. Null calls nothing.</summary>
    public virtual string? CloseFunction => "PlayAnimOut";

    /// <summary>Called once the widget is on screen and before the first <see cref="OnUpdate"/>: fill it, or wait for its
    /// opening animation. The widget takes no buttons until it completes.</summary>
    public virtual Task OnOpenAsync(ScreenContext<TResult> screen) => Task.CompletedTask;

    /// <summary>Called when the player presses the button that goes back (<see cref="ScreenContext{TResult}.Back"/>). Plays the
    /// cancel sound and closes the screen with the default result, unless overridden: to leave a sub page first, or to close
    /// with a result.</summary>
    /// <remarks>Comes before that frame's <see cref="OnUpdate"/>, which is left out when this closes the screen.</remarks>
    public virtual void OnBack(ScreenContext<TResult> screen)
    {
        screen.PlaySound(MenuSound.Cancel);
        screen.Close();
    }

    /// <summary>Called when the player presses the button that selects (<see cref="ScreenContext{TResult}.Decide"/>). Does
    /// nothing unless overridden, not even a sound: only the screen knows whether what is selected can be used.</summary>
    /// <remarks>Comes before that frame's <see cref="OnUpdate"/>. When both buttons are pressed in one frame, only
    /// <see cref="OnBack"/> is called.</remarks>
    public virtual void OnDecide(ScreenContext<TResult> screen)
    {
    }

    /// <summary>Called every frame while the screen is open, with that frame's buttons in
    /// <see cref="ScreenContext{TResult}.Pad"/>: move the cursor, handle other buttons. The back and select buttons have
    /// <see cref="OnBack"/> and <see cref="OnDecide"/>.</summary>
    /// <remarks>An exception closes the screen, as from those two; it is logged.</remarks>
    public virtual void OnUpdate(ScreenContext<TResult> screen)
    {
    }

    /// <summary>Called once after <see cref="ScreenContext{TResult}.Close"/>, while the widget is still on screen. The widget goes
    /// when it completes, and the menu comes back after that. Calls <see cref="CloseFunction"/> and waits for the widget's
    /// animations to end, unless overridden.</summary>
    public virtual Task OnCloseAsync(ScreenContext<TResult> screen) =>
        CloseFunction is { Length: > 0 } function ? screen.PlayAnimation(function) : Task.CompletedTask;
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

    /// <summary>Plays one of the menu sounds.</summary>
    public abstract void PlaySound(MenuSound sound);

    /// <summary>Shows another of the game's navigation bar presets instead of the current one. It goes when the screen
    /// closes.</summary>
    public abstract void ShowNavBar(string preset);

    /// <summary>Calls a function of the widget that plays an animation, and waits until none of the widget's animations is
    /// playing.</summary>
    /// <remarks>A looping animation never ends: stop it in the same function, or this waits for the full
    /// <paramref name="maxFrames"/>. Animations of widgets inside this one are not waited for.</remarks>
    /// <param name="function">The function's name. It is called without arguments.</param>
    /// <param name="maxFrames">How long to wait at most. 180 frames is three seconds.</param>
    /// <returns>True when the animations ended; false when the widget has no such function, the time ran out or the screen is
    /// ending.</returns>
    public abstract Task<bool> PlayAnimation(string function, int maxFrames = 180);

    /// <summary>Waits for the next frame.</summary>
    public abstract Task NextFrame();

    /// <summary>Waits until <paramref name="isDone"/> is true, checking once a frame, such as for an animation to end.</summary>
    /// <param name="isDone">Checked on the game thread.</param>
    /// <param name="maxFrames">How long to wait at most. 180 frames is three seconds.</param>
    /// <returns>True when it became true, false when the time ran out or the screen is ending.</returns>
    public abstract Task<bool> WaitUntil(Func<bool> isDone, int maxFrames = 180);
}

/// <summary>Sounds of the game's menus, for <see cref="ScreenContext{TResult}.PlaySound"/>.</summary>
public enum MenuSound
{
    /// <summary>The cursor moves.</summary>
    Move = 0x111,

    /// <summary>Something is chosen.</summary>
    Decide = 0x110,

    /// <summary>Going back.</summary>
    Cancel = 0xEF,

    /// <summary>What was chosen can't be used.</summary>
    NotAvailable = 0x2AB0,
}
