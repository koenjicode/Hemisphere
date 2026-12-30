using Hemisphere.Hooking;
using Reloaded.Hooks;

namespace Hemisphere.Host.Hooking;

/// <summary>Wraps a Reloaded.Hooks hook. Keeps the detour delegate alive for as long as the hook exists.</summary>
internal interface IHookState
{
    bool IsEnabled { get; }
}

internal sealed class Hook<TDelegate> : IHook<TDelegate>, IHookState where TDelegate : Delegate
{
    private readonly Reloaded.Hooks.Definitions.IHook<TDelegate> _hook;

    // Referenced so the GC cannot collect the delegate while native code may still call it.
    private readonly TDelegate _detour;
    private bool _disposed;

    public Hook(nint address, TDelegate detour)
    {
        _detour = detour;
        Address = address;
        _hook = ReloadedHooks.Instance.CreateHook(_detour, (long)address);
    }

    public nint Address { get; }

    public TDelegate Original => _hook.OriginalFunction;

    public bool IsEnabled => _hook.IsHookActivated && _hook.IsHookEnabled;

    public void Enable()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_hook.IsHookActivated)
        {
            _hook.Activate();
        }
        else
        {
            _hook.Enable();
        }
    }

    public void Disable()
    {
        if (_hook.IsHookActivated)
        {
            _hook.Disable();
        }
    }

    /// <summary>Disables the hook. The patched jump stays in the game code but routes straight to the original
    /// function (Reloaded.Hooks cannot remove a hook).</summary>
    public void Dispose()
    {
        if (!_disposed)
        {
            Disable();
            _disposed = true;
        }
    }
}
