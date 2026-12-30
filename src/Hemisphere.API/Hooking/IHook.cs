namespace Hemisphere.Hooking;

/// <summary>A function hook. The detour runs instead of the game function; call <see cref="Original"/> to run
/// the game's code.</summary>
/// <typeparam name="TDelegate">Delegate matching the native function (x64 Microsoft calling convention).
/// Use blittable parameter types: <c>nint</c>, <c>byte</c> instead of <c>bool</c>, <c>float</c>, pointers.</typeparam>
public interface IHook<TDelegate> : IDisposable where TDelegate : Delegate
{
    /// <summary>Address that was hooked.</summary>
    nint Address { get; }

    /// <summary>Calls the original (unhooked) function.</summary>
    TDelegate Original { get; }

    bool IsEnabled { get; }

    void Enable();

    void Disable();
}
