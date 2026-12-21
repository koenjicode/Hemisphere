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
/// <see cref="OnOpenAsync"/> once, <see cref="OnUpdate"/> every frame until the screen calls
/// <see cref="ScreenContext{TResult}.Close"/>, and <see cref="OnCloseAsync"/> once. Then it takes the widget away and gives the
/// menu its buttons back. Everything runs on the game thread, out of the game's menu code, one step per frame.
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
///     public override Task OnOpenAsync(ScreenContext&lt;bool&gt; screen)
///     {
///         screen.Widget.Call("PlayAnimIn");
///         return screen.WaitUntil(() => screen.Widget.Call&lt;bool&gt;("HasFinishedAnimIn"));
///     }
///
///     public override void OnUpdate(ScreenContext&lt;bool&gt; screen)
///     {
///         if (screen.IsPressed(screen.Back))
///         {
///             screen.PlaySound(MenuSound.Cancel);
///             screen.Close(false);
///         }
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

    /// <summary>Whether the menu that asked fades out before the screen comes in, and back in once it has gone, as the game
    /// does for its own sub screens: the main menu, Options pages, the Practice menu and the battle pause menu. True by
    /// default; false leaves the menu on screen under it.</summary>
    public virtual bool HideCaller => true;

    /// <summary>The game's navigation bar preset to show while the screen is open, such as <c>juke_box_mylist_bgm</c>. Null
    /// shows the one of Hemisphere's Options pages (select and back).</summary>
    /// <remarks>Plugin entries from <see cref="INavBar"/> are added to it as on any other screen.</remarks>
    public virtual string? NavBarPreset => null;

    /// <summary>Called once the widget is on screen and before the first <see cref="OnUpdate"/>: fill it, play its opening
    /// animation. The widget takes no buttons until it completes.</summary>
    public virtual Task OnOpenAsync(ScreenContext<TResult> screen) => Task.CompletedTask;

    /// <summary>Called every frame while the screen is open, with that frame's buttons in
    /// <see cref="ScreenContext{TResult}.Pad"/>. Call <see cref="ScreenContext{TResult}.Close"/> to close it.</summary>
    /// <remarks>An exception closes the screen; it is logged.</remarks>
    public virtual void OnUpdate(ScreenContext<TResult> screen)
    {
    }

    /// <summary>Called once after <see cref="ScreenContext{TResult}.Close"/>, while the widget is still on screen: play its
    /// closing animation.</summary>
    public virtual Task OnCloseAsync(ScreenContext<TResult> screen) => Task.CompletedTask;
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

    /// <summary>Shows another of the game's navigation bar presets. It goes when the screen closes.</summary>
    public abstract void ShowNavBar(string preset);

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
