using Hemisphere.Data;
using Hemisphere.Menus;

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
