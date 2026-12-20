namespace Hemisphere.Plugin.Services;

/// <summary>
/// The controller buttons the game's menus read: one shared pad state used by every menu screen (main menu, pause,
/// option screens and so on). Battle input is separate and not covered here.
/// </summary>
/// <remarks>
/// <see cref="ButtonsPressed"/> is raised on the game thread. The screen that has focus sees the same presses, so
/// a plugin acting on a button should pick one that screen doesn't already use; <see cref="INavBarEntry.IsShown"/>
/// tells you when your own prompt is on the navigation bar.
/// </remarks>
public interface IPadState : IHemisphereService
{
    /// <summary>Removes every handler this plugin added to this service's events. The events keep working, so handlers
    /// can be added again afterwards.</summary>
    void UnbindAll();

    /// <summary>The buttons as of the latest frame. Empty before the first frame or on unknown game versions.</summary>
    PadInput Current { get; }

    /// <summary>The face button that currently acts as decide (<see cref="PadButtons.FaceBottom"/> or
    /// <see cref="PadButtons.FaceRight"/>), following the game's decide/cancel setting.</summary>
    PadButtons Decide { get; }

    /// <summary>The face button that currently acts as cancel; the other one of the two.</summary>
    PadButtons Cancel { get; }

    /// <summary>Raised on the game thread on each frame where at least one button was pressed. An exception thrown
    /// by a handler is logged and does not reach the game.</summary>
    event Action<PadInput>? ButtonsPressed;
}

/// <summary>One frame of menu button state.</summary>
/// <param name="Held">Buttons held down.</param>
/// <param name="Pressed">Buttons pressed this frame (down now, up last frame).</param>
/// <param name="Repeated">Buttons pressed this frame or auto-repeating while held, as menu cursors move.</param>
public readonly record struct PadInput(PadButtons Held, PadButtons Pressed, PadButtons Repeated)
{
    /// <summary>True when any of <paramref name="buttons"/> was pressed this frame.</summary>
    public bool IsPressed(PadButtons buttons) => (Pressed & buttons) != 0;

    /// <summary>True when all of <paramref name="buttons"/> are held.</summary>
    public bool IsHeld(PadButtons buttons) => buttons != 0 && (Held & buttons) == buttons;
}

/// <summary>Menu pad buttons, named by position (Xbox labels in brackets). Opposite directions never appear
/// together in <see cref="PadInput.Pressed"/> or <see cref="PadInput.Repeated"/>.</summary>
[Flags]
public enum PadButtons : uint
{
    None = 0,
    Up = 1u << 0,
    Down = 1u << 1,
    Left = 1u << 2,
    Right = 1u << 3,
    /// <summary>Right special button, as Unreal's <c>Gamepad_Special_Right</c>: Menu (Xbox), Options (PlayStation),
    /// Start. Not yet confirmed in game.</summary>
    SpecialRight = 1u << 4,
    /// <summary>Left special button, as Unreal's <c>Gamepad_Special_Left</c>: View (Xbox), Touchpad / Share
    /// (PlayStation), Back.</summary>
    SpecialLeft = 1u << 5,
    LeftStickButton = 1u << 6,
    RightStickButton = 1u << 7,
    LeftBumper = 1u << 8,
    RightBumper = 1u << 9,
    /// <summary>Not yet confirmed in game.</summary>
    LeftTrigger = 1u << 10,
    /// <summary>Not yet confirmed in game.</summary>
    RightTrigger = 1u << 11,
    /// <summary>Bottom face button (A). Which of the two lower face buttons decides depends on the game's
    /// decide/cancel setting: use <see cref="IPadState.Decide"/> and <see cref="IPadState.Cancel"/>.</summary>
    FaceBottom = 1u << 12,
    /// <summary>Right face button (B). See <see cref="FaceBottom"/>.</summary>
    FaceRight = 1u << 13,
    /// <summary>Left face button (X). Not yet confirmed in game.</summary>
    FaceLeft = 1u << 14,
    /// <summary>Top face button (Y). Not yet confirmed in game.</summary>
    FaceTop = 1u << 15,
}
