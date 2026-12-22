using Hemisphere.Host.Hooking;
using Hemisphere.Host.Logging;
using PolarisStructs.Unreal.CoreUObject;

namespace Hemisphere.Host.Framework;

/// <summary>
/// The main menu's full-screen wipe over its 3D scene; the menu's own widgets are <see cref="MainMenuFade"/>'s. The main menu
/// stage's <c>BP_SequenceControl</c> actor listens to <c>PolarisMenuEventSubsystem</c> and fades its post process in
/// (<c>MenuFade</c>, a timeline that raises <c>requestFadeBlendWeight</c>) when the menu widget broadcasts a chosen item (every
/// item but music) or bottom bar button (Tekken Shop only), and fades it out again on <c>OnMenuInputFocus(false)</c>, which the
/// menu widget's <c>OnFocusReturned</c> broadcasts. The game calls that when the menu gets focus back after an action that did
/// not leave the menu; plugin entries never leave it, so Hemisphere makes that call itself (<see cref="Uncover"/>).
/// Game thread only.
/// </summary>
/// <param name="framework">For waiting.</param>
/// <param name="controller">The main menu controller while the main menu is open; 0 otherwise.</param>
internal sealed class MainMenuWipe(Framework framework, Func<nint> controller)
{
    private const string ListenerClass = "BP_SequenceControl_C";
    private const string FadeTimeline = "Timeline_0"; // drives requestFadeBlendWeight
    private const string CameraTimeline = "Timeline"; // reversed when the menu gets its focus back
    private const int FocusReturnedSlot = 0x100; // main menu controller vtable: calls the menu widget's OnFocusReturned
    private const int WaitFrames = 90;

    private nint _listener;
    private int _listenerIndex = -1;

    /// <summary>Who plays the way back: the entry that wiped, or <see cref="MainMenuFade"/> once a plugin screen has taken the
    /// wipe over. Null when nothing is covered.</summary>
    private object? _owner;

    /// <summary>Notes a wipe the game started for a chosen item.</summary>
    public void MarkCovered(object owner) => _owner = owner;

    /// <summary>Takes over the wipe there already is, or plays one as the game does for Tekken Shop. False when the main
    /// menu's stage is not there.</summary>
    public unsafe bool Cover(object owner)
    {
        if (_owner is null)
        {
            var listener = FindListener();
            if (listener == null)
            {
                return false;
            }

            UnrealReflection.Call(listener, "MenuFade", [], null);
        }

        _owner = owner;
        return true;
    }

    /// <summary>Stops a wipe that has just started, before it shows: the timeline stops and the fade goes back to none.
    /// For a chosen item that must not wipe. Safe in the menu's fiber.</summary>
    public unsafe void Cancel()
    {
        _owner = null;
        try
        {
            var listener = FindListener();
            if (listener != null)
            {
                var timeline = GetTimeline(listener, FadeTimeline);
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
    }

    /// <summary>Forgets the wipe: the game takes it over (its own messages give the menu its focus back), or a new main menu
    /// is built.</summary>
    public void Forget() => _owner = null;

    /// <summary>Waits until the wipe has covered the scene.</summary>
    public Task WaitCovered() => framework.WaitWhile(() => IsPlaying(FadeTimeline), WaitFrames, "the main menu's wipe");

    /// <summary>Plays the game's way back from the wipe: the menu's focus comes back, which fades the scene in again.
    /// Does nothing when the wipe isn't <paramref name="owner"/>'s (any more) or the main menu has gone. Doesn't throw.</summary>
    public async Task Uncover(object owner)
    {
        if (_owner != owner)
        {
            return;
        }

        _owner = null;
        var menu = controller();
        if (menu == 0)
        {
            return;
        }

        try
        {
            MainMenuHooks.CallSlot(menu, FocusReturnedSlot);
        }
        catch (Exception ex)
        {
            Logger.Warning($"Main menu: giving the menu its focus back failed: {ex.Message}");
            return;
        }

        // The fade itself drops at once; the rest of the way back is the stage's camera timeline.
        await framework.DelayTicks(2, CancellationToken.None);
        await framework.WaitWhile(() => IsPlaying(CameraTimeline), WaitFrames, "the main menu's way back from the wipe");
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
                Forget(); // the entry started a mode: the game's own exit takes the menu from here, as for its own items
                return;
            }

            while (overlay.IsOpen && _owner == entry)
            {
                await framework.DelayTicks(1, CancellationToken.None);
            }

            await Uncover(entry);
        }
        catch (Exception ex)
        {
            Logger.Error("Main menu: fading the menu back in failed.", ex);
        }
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

    private static unsafe UObject* GetTimeline(UObject* listener, string name) =>
        (UObject*)(nint)UnrealReflection.Get(listener, name, typeof(nint))!;

    private unsafe bool IsPlaying(string name)
    {
        var listener = FindListener();
        var timeline = listener == null ? null : GetTimeline(listener, name);
        return timeline != null && (bool)UnrealReflection.Call(timeline, "IsPlaying", [], typeof(bool))!;
    }
}
