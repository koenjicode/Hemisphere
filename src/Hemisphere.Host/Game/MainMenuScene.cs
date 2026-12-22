using Hemisphere.Host.Logging;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// The main menu's full-screen wipe. The wipe is not the menu widget's: the main menu stage's <c>BP_SequenceControl</c>
/// actor listens to <c>PolarisMenuEventSubsystem</c> and fades its post process in (<c>MenuFade</c>, a timeline that raises
/// <c>requestFadeBlendWeight</c>) when the menu widget broadcasts a chosen item (every item but music) or bottom bar button
/// (Tekken Shop only), and fades it out again on <c>OnMenuInputFocus(false)</c>, which the menu widget's
/// <c>OnFocusReturned</c> broadcasts. The game calls that when the menu gets focus back after an action that did not
/// leave the menu; plugin entries never leave it, so Hemisphere makes that call itself (<see cref="Uncover"/>).
/// The wipe only covers the 3D scene. The UI fade the game plays when it leaves the main menu for a mode is the
/// controller's: the menu widget's out animation (vtable +0x98) and the description bar and button help going out
/// (+0x80). <see cref="HideUi"/> plays the widget and description bar part, <see cref="PluginScreens"/> the button help's, and
/// <see cref="Uncover"/> brings all three back.
/// Game thread only.
/// </summary>
internal sealed class MainMenuScene(
    Framework framework, Func<bool> isOnMainMenu, nint descriptionBarVar, nint updateDescription,
    nint updateButtonHelp)
{
    private const int MenuSetupSlot = 0x70; // main menu controller vtable: hides and selects the menu widget's buttons
    private const int MenuRefreshSlot = 0x78; // selects them again, once they are all in
    private const int MenuInSlot = 0x90;   // the menu widget's in animation
    private const int MenuOutSlot = 0x98;  // the menu widget's out animation, as when the game leaves the main menu
    private const int BarShowSlot = 0x08;  // description bar vtable: (bar, show, instant)

    private const string ListenerClass = "BP_SequenceControl_C";
    private const int FadeTimeline = 0; // Timeline_0: drives requestFadeBlendWeight
    private const int CameraTimeline = 1; // Timeline: reversed when the menu gets its focus back
    private const int FocusReturnedSlot = 0x100; // main menu controller vtable: calls the menu widget's OnFocusReturned
    private const int WaitFrames = 90;
    private const int RevealFrames = 150; // the menu starts up to 20 entries 0.1 s apart

    private nint _menuWidget;
    private int _menuIndex;
    private byte? _heldVisibility;
    private nint _listener;
    private int _listenerIndex = -1;

    /// <summary>The main menu controller while the main menu is open; 0 otherwise. Set by <see cref="Hooking.MainMenuHooks"/>.</summary>
    public nint Controller { get; set; }

    /// <summary>True from <see cref="HideUi"/> until <see cref="Uncover"/> or <see cref="ShowUi"/>.</summary>
    public bool IsUiHidden { get; private set; }

    /// <summary>True from a wipe until <see cref="Uncover"/>.</summary>
    public bool IsCovered { get; private set; }

    /// <summary>Who uncovers: a plugin screen that took the wipe over (<see cref="TakeOver"/>) does it when it closes,
    /// instead of the entry that started it.</summary>
    public object? Owner { get; private set; }

    /// <summary>Marks a wipe the game started for a chosen item.</summary>
    public void MarkCovered(object owner)
    {
        IsCovered = true;
        Owner = owner;
    }

    /// <summary>Hands an existing wipe to <paramref name="owner"/>. False when nothing is covered.</summary>
    public bool TakeOver(object owner)
    {
        if (!IsCovered)
        {
            return false;
        }

        Owner = owner;
        return true;
    }

    /// <summary>Plays the wipe, as the game does for Tekken Shop. False when the main menu's stage is not there.</summary>
    public unsafe bool Cover(object owner)
    {
        var listener = FindListener();
        if (listener == null)
        {
            return false;
        }

        UnrealReflection.Call(listener, "MenuFade", [], null);
        MarkCovered(owner);
        return true;
    }

    /// <summary>Stops a wipe that has just started, before it shows: the timeline stops and the fade goes back to none.
    /// For a chosen item that must not wipe. Safe in the menu's fiber.</summary>
    public unsafe void Cancel()
    {
        try
        {
            var listener = FindListener();
            if (listener != null)
            {
                var timeline = Timeline(listener, FadeTimeline);
                if (timeline != null)
                {
                    UnrealReflection.Call(timeline, "Stop", [], null);
                }

                UnrealReflection.Set(listener, "requestFadeBlendWeight", 0f);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning($"Main menu: stopping the wipe failed: {ex.Message}");
        }

        IsCovered = false;
        Owner = null;
    }

    /// <summary>Plays the game's UI fade for leaving the main menu: the menu widget and the description bar go out. The
    /// caller fades the button help with them (<see cref="Hooking.NavBarHooks.SetVisible"/>). False when there's no main
    /// menu controller.</summary>
    public unsafe bool HideUi(nint menuWidget)
    {
        var controller = Controller;
        if (controller == 0 || IsUiHidden || !isOnMainMenu())
        {
            return false;
        }

        try
        {
            CallSlot(controller, MenuOutSlot);
            var bar = descriptionBarVar == 0 ? 0 : *(nint*)descriptionBarVar;
            if (bar != 0)
            {
                ((delegate* unmanaged<nint, byte, byte, void>)(*(nint*)(*(nint*)bar + BarShowSlot)))(bar, 0, 1);
            }

            IsUiHidden = true;
            _menuWidget = menuWidget;
            _menuIndex = menuWidget == 0 ? 0 : ((UObject*)menuWidget)->InternalIndex;
            _heldVisibility = null;
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warning($"Main menu: fading the menu out failed: {ex.Message}");
            return false;
        }
    }

    /// <summary>Brings back what <see cref="HideUi"/> faded out, in the game's order for entering the main menu (+5EEE830):
    /// the menu widget's buttons are hidden, its in animation reveals them one by one while the button help comes back for
    /// the item under the cursor, and the description bar follows once that has ended. Completes then. Doesn't throw.</summary>
    public async Task ShowUi()
    {
        if (!IsUiHidden)
        {
            return;
        }

        var menu = _menuWidget;
        var index = _menuIndex;
        if (!StartUi())
        {
            return;
        }

        if (menu != 0)
        {
            await framework.DelayTicks(1, CancellationToken.None); // the animation starts
            await WaitWhile(() => IsMenuComingIn(menu, index), RevealFrames);
        }

        ShowDescription();
    }

    /// <summary>The menu widget and the button help. False when the main menu has gone.</summary>
    private unsafe bool StartUi()
    {
        IsUiHidden = false;
        var menu = _menuWidget;
        var held = _heldVisibility;
        _menuWidget = 0;
        _heldVisibility = null;
        var controller = Controller;
        if (controller == 0 || !isOnMainMenu())
        {
            return false;
        }

        try
        {
            if (menu != 0 && WidgetHost.IsAlive((UObject*)menu, _menuIndex))
            {
                HideButtons((UObject*)menu, controller);
                if (held is { } visibility)
                {
                    UnrealReflection.Call((UObject*)menu, "SetVisibility", [visibility], null);
                }
            }

            if (updateButtonHelp != 0)
            {
                ((delegate* unmanaged<nint, void>)updateButtonHelp)(controller); // also makes it visible
            }

            CallSlot(controller, MenuInSlot);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Main menu: fading the menu back in failed: {ex.Message}");
        }

        return true;
    }

    /// <summary>
    /// Hides the menu widget's buttons, so its in animation reveals them. That animation makes the lists, tabs and bottom bar
    /// themselves visible at once and expects each button in them to be hidden already, as they are when the game has just
    /// built the menu. The game's setup (vtable +0x70) hides the entries of the list and sub menu on screen and selects the
    /// ones under the cursor; tabs and bottom bar buttons are only hidden where the game creates them, so that is done here.
    /// The widget reveals the lists in its <c>InitedTables</c>, which the setup only adds to: emptied first, or lists from
    /// before are revealed too. Must run in the same frame as the in animation. Doesn't throw: the menu then shows at once.
    /// </summary>
    private static unsafe void HideButtons(UObject* menu, nint controller)
    {
        try
        {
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
            CallSlot(controller, MenuSetupSlot);
            Logger.Info($"Main menu: hid {buttons.Length} tabs and bottom bar buttons and " +
                $"{UnrealReflection.GetObjects(lists, "InitedTables").Count} lists for the menu's way back in.");
        }
        catch (Exception ex)
        {
            Logger.Warning($"Main menu: hiding the menu's buttons before it comes back failed: {ex.Message}");
        }
    }

    private static unsafe UObject* GetPart(UObject* menu, string name)
    {
        var part = (UObject*)(nint)UnrealReflection.Get(menu, name, typeof(nint))!;
        return part != null ? part : throw new InvalidOperationException($"The menu has no {name}.");
    }

    private unsafe void ShowDescription()
    {
        var controller = Controller;
        if (controller == 0 || IsUiHidden || !isOnMainMenu())
        {
            return;
        }

        try
        {
            if (updateDescription != 0)
            {
                ((delegate* unmanaged<nint, void>)updateDescription)(controller);
            }

            CallSlot(controller, MenuRefreshSlot);
            var bar = descriptionBarVar == 0 ? 0 : *(nint*)descriptionBarVar;
            if (bar != 0)
            {
                ((delegate* unmanaged<nint, byte, byte, void>)(*(nint*)(*(nint*)bar + BarShowSlot)))(bar, 1, 0);
            }
        }
        catch (Exception ex)
        {
            Logger.Warning($"Main menu: showing the description failed: {ex.Message}");
        }
    }

    private static unsafe bool IsMenuComingIn(nint menu, int index) =>
        WidgetHost.IsAlive((UObject*)menu, index)
        && (bool)UnrealReflection.Call((UObject*)menu, "OnIsPlayingInAnimation", [], typeof(bool))!;

    /// <summary>Once the menu widget's out animation has ended, keeps it hidden: the animation doesn't hold its last frame,
    /// so the menu would show again under the screen and snap in before its in animation. Call after waiting for the out
    /// animation; <see cref="ShowUi"/> gives it its visibility back.</summary>
    public unsafe void HoldHidden()
    {
        var menu = _menuWidget;
        if (!IsUiHidden || menu == 0 || _heldVisibility is not null)
        {
            return;
        }

        try
        {
            _heldVisibility = (byte)UnrealReflection.Call((UObject*)menu, "GetVisibility", [], typeof(byte))!;
            UnrealReflection.Call((UObject*)menu, "SetVisibility", [(byte)2], null); // Hidden
        }
        catch (Exception ex)
        {
            Logger.Warning($"Main menu: keeping the menu hidden failed: {ex.Message}");
        }
    }

    /// <summary>Waits until the wipe has covered the screen (its timeline has ended), for at most 90 frames.</summary>
    public Task WaitCovered() => WaitWhile(() => IsPlaying(FadeTimeline));

    /// <summary>Plays the game's way back from the wipe: the menu's focus comes back, which fades the scene in again.
    /// Does nothing when nothing is covered or the main menu has gone.</summary>
    public async Task Uncover()
    {
        if (!IsCovered)
        {
            return;
        }

        IsCovered = false;
        Owner = null;
        var ui = ShowUi(); // comes in together with the scene
        var controller = Controller;
        if (controller == 0 || !isOnMainMenu())
        {
            return;
        }

        try
        {
            ReturnFocus(controller);

            // The fade itself drops at once; the rest of the way back is the stage's camera timeline.
            await framework.DelayTicks(2, CancellationToken.None);
            await WaitWhile(() => IsPlaying(CameraTimeline));
        }
        catch (Exception ex)
        {
            Logger.Warning($"Main menu: giving the menu its focus back failed: {ex.Message}");
        }

        await ui;
    }

    /// <summary>Forgets the wipe, when the game takes it over (its own messages give the menu its focus back). A plugin
    /// screen that hid the UI still brings it back itself.</summary>
    public void Forget()
    {
        IsCovered = false;
        Owner = null;
    }

    /// <summary>Forgets the wipe and the controller, when a main menu is built.</summary>
    public void Reset()
    {
        IsCovered = false;
        Owner = null;
        IsUiHidden = false;
        _menuWidget = 0;
        _heldVisibility = null;
        Controller = 0;
    }

    /// <summary>After a wiped entry's handlers have run: once nothing they opened is still showing, and no plugin screen
    /// took the wipe over, the menu gets its focus back and the scene fades in again.</summary>
    public async void UncoverAfter(object entry, GameOverlay overlay, Func<bool> isLeaving)
    {
        try
        {
            await WaitCovered();
            if (isLeaving())
            {
                // The entry started a mode: the game's own exit takes the menu from here, as for its own items.
                IsCovered = false;
                Owner = null;
                return;
            }

            while (overlay.IsOpen && IsCovered && Owner == entry)
            {
                await framework.DelayTicks(1, CancellationToken.None);
            }

            if (IsCovered && Owner == entry)
            {
                await Uncover();
            }
        }
        catch (Exception ex)
        {
            Logger.Error("Main menu: fading the menu back in failed.", ex);
        }
    }

    private static unsafe void CallSlot(nint controller, int slot) =>
        ((delegate* unmanaged<nint, void>)(*(nint*)(*(nint*)controller + slot)))(controller);

    private static unsafe void ReturnFocus(nint controller)
    {
        var focusReturned = *(delegate* unmanaged<nint, void>*)(*(nint*)controller + FocusReturnedSlot);
        focusReturned(controller);
    }

    private unsafe UObject* FindListener()
    {
        if (_listener != 0 && WidgetHost.IsAlive((UObject*)_listener, _listenerIndex))
        {
            return (UObject*)_listener;
        }

        var found = WidgetHost.FindObject(ListenerClass, isClassName: true);
        _listener = (nint)found;
        _listenerIndex = found == null ? -1 : found->InternalIndex;
        return found;
    }

    /// <summary>The listener's fade timeline (0, <c>Timeline_0</c>) or camera timeline (1, <c>Timeline</c>).</summary>
    private static unsafe UObject* Timeline(UObject* listener, int which) =>
        (UObject*)(nint)UnrealReflection.Get(listener, which == FadeTimeline ? "Timeline_0" : "Timeline", typeof(nint))!;

    private unsafe bool IsPlaying(int which)
    {
        var listener = FindListener();
        var timeline = listener == null ? null : Timeline(listener, which);
        return timeline != null && (bool)UnrealReflection.Call(timeline, "IsPlaying", [], typeof(bool))!;
    }

    private async Task WaitWhile(Func<bool> isBusy, int maxFrames = WaitFrames)
    {
        for (var i = 0; i < maxFrames; i++)
        {
            await framework.DelayTicks(1, CancellationToken.None);
            try
            {
                if (!isBusy())
                {
                    return;
                }
            }
            catch (Exception ex)
            {
                Logger.Warning($"Main menu: stopped waiting for the wipe: {ex.Message}");
                return;
            }
        }
    }
}
