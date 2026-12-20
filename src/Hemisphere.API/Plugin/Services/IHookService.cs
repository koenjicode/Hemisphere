namespace Hemisphere.Plugin.Services;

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

/// <summary>Creates hooks owned by the calling plugin. Hooks start disabled; call <see cref="IHook{TDelegate}.Enable"/>.
/// They are disabled automatically when the plugin unloads.</summary>
public interface IHookService : IHemisphereService
{
    IHook<TDelegate> Create<TDelegate>(nint address, TDelegate detour) where TDelegate : Delegate;

    /// <summary>Hooks a named address from <see cref="IGameAddresses"/>.</summary>
    IHook<TDelegate> Create<TDelegate>(string addressName, TDelegate detour) where TDelegate : Delegate;

    /// <summary>Disables and drops every hook this plugin created. New hooks can be created afterwards.</summary>
    void DisposeAll();
}
