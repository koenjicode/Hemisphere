using Hemisphere.Data;
using Hemisphere.Menus;

namespace Hemisphere.Plugin.Services;

/// <summary>The controller buttons of the game's menus. Battle input is separate and not covered here.</summary>
/// <remarks>The screen that has focus sees the same presses, so pick a button it doesn't already use.
/// <see cref="INavBarEntry.IsShown"/> tells you when your own prompt is on the navigation bar.</remarks>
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
