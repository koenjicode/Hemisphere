using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// Makes the main menu go for a plugin screen and come back after it, in the order of the game's own screens (Play Data,
/// +5F67820): <see cref="Hide"/> as when the game leaves the main menu (+5F18B70), <see cref="Show"/> as when it enters it
/// (+5EEE830). The menu widget, the description bar and the navigation bar are done here, the 3D scene behind them by
/// <see cref="MainMenuWipe"/>. One screen at a time (<see cref="GameOverlay"/>). Game thread only.
/// </summary>
/// <param name="framework">For waiting.</param>
/// <param name="wipe">The 3D scene's part.</param>
/// <param name="navBar">The navigation bar.</param>
/// <param name="widgets">Finds the menu widget.</param>
/// <param name="controller">The main menu controller while the main menu is open; 0 otherwise.</param>
/// <param name="descriptionBarVar">Where the game keeps its description bar.</param>
/// <param name="updateDescription">The controller's function that fills the description bar.</param>
/// <param name="updateButtonHelp">The controller's function that fills the navigation bar, and shows it.</param>
internal sealed class MainMenuFade(
    Framework framework, MainMenuWipe wipe, NavBarHooks navBar, WidgetStore widgets, Func<nint> controller,
    nint descriptionBarVar, nint updateDescription, nint updateButtonHelp)
{
    // Main menu controller vtable.
    private const int MenuSetupSlot = 0x70;   // hides and selects the menu widget's buttons
    private const int MenuRefreshSlot = 0x78; // selects them again, once they are all in
    private const int MenuInSlot = 0x90;      // the menu widget's in animation
    private const int MenuOutSlot = 0x98;     // its out animation, as when the game leaves the main menu

    private const int BarShowSlot = 0x08;     // description bar vtable: (bar, show, flag)

    // Main menu controller.
    private const int FocusOffset = 0x8C;     // what the cursor is in: 0 = menu, 1 = bottom bar
    private const int MenuStackOffset = 0xB0; // std::vector<MenuDef*>*: the open list and its sub menus
    private const int MenuCursorOffset = 0x04; // MenuDef: the row the cursor is on

    private const int FadeFrames = 30;    // how long the game itself waits for its fade
    private const int TimeoutFrames = 90;
    private const int RevealFrames = 150; // the menu starts up to 20 entries 0.1 s apart
    private const int SettleFrames = 2;   // lets the rows' animations end before others start on them

    private WidgetStore.Ref? _menu; // set while it is hidden
    private (byte Visibility, float Opacity)? _look; // of the menu widget before it was hidden

    /// <summary>Forgets the menu, when a new one is built.</summary>
    public void Reset()
    {
        _menu = null;
        _look = null;
    }

    /// <summary>Everything goes out together, and the next screen can come once it has: never sooner than with the
    /// game's own screens.</summary>
    /// <returns>Whether the navigation bar went too. Not when there is no menu on screen.</returns>
    public async Task<bool> Hide()
    {
        var gameWait = framework.DelayTicks(FadeFrames, CancellationToken.None);
        var isCovered = wipe.Cover(this); // or takes over the one of the entry that opened the screen
        Reset();
        if (controller() != 0 && widgets.FindShown("WBP_UI_MainMenu") is { } menu)
        {
            _menu = menu;
            Do(menu, "fading the menu out", static (_, controller) => MainMenuHooks.CallSlot(controller, MenuOutSlot));
            ShowDescriptionBar(false);
            var navBarOut = HideNavBar();
            await framework.WaitWhile(() => widgets.IsAnimating(menu), TimeoutFrames, "the main menu's out animation");

            // At once: the animation doesn't hold its last frame, so the menu would show again under the screen.
            Do(menu, "keeping the menu hidden", MakeInvisible);
            await navBarOut;
        }

        Logger.Info($"Main menu: hidden ({(isCovered ? "with" : "without")} wipe, {(_menu is null ? "no menu on screen" : "UI faded")}).");
        if (isCovered)
        {
            await wipe.WaitCovered();
        }

        await gameWait;
        return _menu is not null;
    }

    /// <summary>Brings back what <see cref="Hide"/> took away, and completes once it is all there. The navigation bar has to be
    /// out again by then (<see cref="HideNavBar"/>). Doesn't throw.</summary>
    public async Task Show()
    {
        var ui = _menu is { } menu ? Reveal(menu) : Task.CompletedTask;
        _menu = null;
        await wipe.Uncover(this); // together with the scene
        await ui;
    }

    /// <summary>The menu's buttons come in one by one together with the navigation bar, and the description last.
    /// The cursor stays where it was, in the list, an open sub menu or the bottom bar.</summary>
    private async Task Reveal(WidgetStore.Ref menu)
    {
        // While the menu can't be seen yet: hide the buttons, then draw every row for where the cursor is.
        Do(menu, "hiding the menu's buttons", HideButtons);
        await framework.DelayTicks(SettleFrames, CancellationToken.None);
        Do(menu, "selecting the menu's rows", static (_, controller) => MainMenuHooks.CallSlot(controller, MenuRefreshSlot));
        await framework.DelayTicks(SettleFrames, CancellationToken.None);

        Do(menu, "showing the menu", MakeVisible);
        Do(menu, "showing the navigation bar", (_, controller) => MainMenuHooks.Call(updateButtonHelp, controller));
        Do(menu, "fading the menu in", static (_, controller) => MainMenuHooks.CallSlot(controller, MenuInSlot));
        Do(menu, "playing the sub menu's line", PlaySubMenuLine);
        await framework.DelayTicks(1, CancellationToken.None); // the animation starts
        await framework.WaitWhile(() => widgets.IsAlive(menu) && menu.CallBool("OnIsPlayingInAnimation"), RevealFrames,
            "the main menu's in animation");

        Do(menu, "showing the description", (_, controller) =>
        {
            MainMenuHooks.Call(updateDescription, controller);
            MainMenuHooks.CallSlot(controller, MenuRefreshSlot);
            ShowDescriptionBar(true);
        });
    }

    /// <summary>Fades only the description out or in, for a screen that opens without a wipe. Does nothing when it is that
    /// way already, or outside the main menu. Doesn't throw.</summary>
    public void FadeDescription(bool isShown)
    {
        if (controller() != 0)
        {
            FadeDescriptionBar(isShown);
        }
    }

    /// <summary>As <see cref="FadeDescription"/>, for any menu: the Options pages use the same bar. Doesn't throw.</summary>
    public void FadeDescriptionBar(bool isShown)
    {
        try
        {
            ShowDescriptionBar(isShown);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Fading the description failed: {ex.Message}");
        }
    }

    /// <summary>Fades the navigation bar out and waits for it: until its animation ends, or as long as the game waits when
    /// no animation shows on the widget itself. Doesn't throw.</summary>
    public async Task HideNavBar()
    {
        try
        {
            if (!navBar.SetVisible(false))
            {
                return; // it wasn't on screen
            }

            var wasAnimating = false;
            for (var i = 0; i < TimeoutFrames; i++)
            {
                await framework.DelayTicks(1, CancellationToken.None);
                if (navBar.IsAnimating())
                {
                    wasAnimating = true;
                }
                else if (wasAnimating || i >= FadeFrames)
                {
                    return;
                }
            }
        }
        catch (Exception ex)
        {
            Logger.Warning($"Main menu: fading the navigation bar out failed: {ex.Message}");
        }
    }

    /// <summary>Runs one step on the menu, unless the menu or its controller has gone. Doesn't throw, so the steps after it
    /// still bring the menu back.</summary>
    private void Do(WidgetStore.Ref menu, string what, Action<WidgetStore.Ref, nint> step)
    {
        var current = controller();
        if (current == 0 || !widgets.IsAlive(menu))
        {
            return;
        }

        try
        {
            step(menu, current);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Main menu: {what} failed: {ex.Message}");
        }
    }

    /// <summary>See through rather than hidden, so its animations still run.</summary>
    private unsafe void MakeInvisible(WidgetStore.Ref menu, nint controller)
    {
        _look = ((byte)UnrealReflection.Call(menu.Object, "GetVisibility", [], typeof(byte))!,
            (float)UnrealReflection.Get(menu.Object, "RenderOpacity", typeof(float))!);
        UnrealReflection.Call(menu.Object, "SetRenderOpacity", [0f], null);
        UnrealReflection.Call(menu.Object, "SetVisibility", [(byte)3], null); // HitTestInvisible: no mouse either
    }

    private unsafe void MakeVisible(WidgetStore.Ref menu, nint controller)
    {
        if (_look is { } look)
        {
            _look = null;
            UnrealReflection.Call(menu.Object, "SetVisibility", [look.Visibility], null);
            UnrealReflection.Call(menu.Object, "SetRenderOpacity", [look.Opacity], null);
        }
    }

    /// <summary>
    /// Hides the menu widget's buttons, so its in animation reveals them. That animation makes the lists, tabs and bottom bar
    /// themselves visible at once and expects each button in them to be hidden already, as they are when the game has just
    /// built the menu. The game's setup (vtable +0x70) hides the entries of the list and sub menu on screen and selects the
    /// ones under the cursor; tabs and bottom bar buttons are only hidden where the game creates them, so that is done here.
    /// The widget reveals the lists in its <c>InitedTables</c>, which the setup only adds to: emptied first, or lists from
    /// before are revealed too. Each row also remembers its selection (<c>state</c>) and is only drawn again when that
    /// changes: set back to none, as on a new menu, or the next refresh skips the rows whose look the setup has just reset.
    /// </summary>
    private static unsafe void HideButtons(WidgetStore.Ref menu, nint controller)
    {
        ResetListBehindBottomBar(controller);
        var tabs = GetPart(menu, "WBP_UI_MainMenu_Tab");
        var bottomBar = GetPart(menu, "WBP_UI_MainMenu_Shortcut");
        var lists = GetPart(menu, "WBP_UI_MainMenu_Menu");
        nint[] buttons =
        [
            .. UnrealReflection.GetObjects(tabs, "OrderedTabButtons"),
            .. UnrealReflection.GetObjects(tabs, "OrderedSeparators"),
            .. UnrealReflection.GetObjects(bottomBar, "OrderedButtons"),
        ];
        foreach (var button in buttons)
        {
            UnrealReflection.Call((UObject*)button, "PlayAnimInit", [], null);
        }

        UnrealReflection.ClearObjects(lists, "InitedTables");
        MainMenuHooks.CallSlot(controller, MenuSetupSlot);
        foreach (var list in UnrealReflection.GetObjects(lists, "InitedTables"))
        {
            foreach (var row in UnrealReflection.GetObjects((UObject*)list, "OrderedItems"))
            {
                UnrealReflection.Set((UObject*)row, "state", 0);
            }
        }
    }

    /// <summary>When the cursor is in the bottom bar, the list behind it goes back to its first entry with its sub menu closed,
    /// as when the game comes back to the main menu there.</summary>
    private static unsafe void ResetListBehindBottomBar(nint controller)
    {
        var stack = *(nint**)(controller + MenuStackOffset);
        if (*(int*)(controller + FocusOffset) == 1 && stack != null && stack[1] != stack[0])
        {
            stack[1] = stack[0] + sizeof(nint);
            *(int*)(*(nint*)stack[0] + MenuCursorOffset) = 0;
        }
    }

    /// <summary>Plays the line of an open sub menu growing, as when the sub menu is opened. The game plays it when the line
    /// isn't there yet (<c>is_separator</c>), and here it was already there before the menu went.</summary>
    private static unsafe void PlaySubMenuLine(WidgetStore.Ref menu, nint controller)
    {
        foreach (var list in UnrealReflection.GetObjects(GetPart(menu, "WBP_UI_MainMenu_Menu"), "InitedTables"))
        {
            var table = (UObject*)list;
            if (table->IsA("WBP_UI_MainMenu_Menu_TableSub_C") && (bool)UnrealReflection.Get(table, "is_separator", typeof(bool))!)
            {
                UnrealReflection.Set(table, "is_separator", false);
                UnrealReflection.Call(table, "PlaySeparatorIn", [], null);
            }
        }
    }

    private static unsafe UObject* GetPart(WidgetStore.Ref menu, string name)
    {
        var part = (UObject*)(nint)UnrealReflection.Get(menu.Object, name, typeof(nint))!;
        return part != null ? part : throw new InvalidOperationException($"The menu has no {name}.");
    }

    private unsafe void ShowDescriptionBar(bool isShown)
    {
        var bar = descriptionBarVar == 0 ? 0 : *(nint*)descriptionBarVar;
        if (bar != 0)
        {
            // Plays the bar's Start or End animation, when this changes something (+5EDDB80, +5ECE100). The game's own calls
            // for the main menu set the last argument only when the bar goes.
            ((delegate* unmanaged<nint, byte, byte, void>)(*(nint*)(*(nint*)bar + BarShowSlot)))(
                bar, isShown ? (byte)1 : (byte)0, isShown ? (byte)0 : (byte)1);
        }
    }
}
