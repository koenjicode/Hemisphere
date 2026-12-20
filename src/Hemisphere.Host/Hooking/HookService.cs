using Hemisphere.Plugin.Services;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Plugins;
using Reloaded.Hooks;

namespace Hemisphere.Host.Hooking;

/// <summary>One plugin's hooks. Disposing the service disables every hook the plugin created.</summary>
[ScopedService(typeof(IHookService))]
internal sealed class HookService : IHookService, IDisposable, IOwnedReport, IPluginCleanup
{
    void IPluginCleanup.CleanUp() => DisposeAll();

    private readonly IGameAddresses addresses;

    [ServiceConstructor]
    public HookService(IGameAddresses addresses) => this.addresses = addresses;

    private readonly List<IDisposable> _hooks = [];
    private readonly Lock _gate = new();
    private bool _disposed;
    private int _stillEnabled; // hooks still enabled after Dispose; should stay 0

    public void Report(OwnedReport report)
    {
        lock (_gate)
        {
            report.Add("hook", _disposed ? _stillEnabled : _hooks.Count);
        }
    }

    public IHook<TDelegate> Create<TDelegate>(nint address, TDelegate detour) where TDelegate : Delegate
    {
        ArgumentNullException.ThrowIfNull(detour);
        if (address == 0)
        {
            throw new ArgumentException("Address is null.", nameof(address));
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var hook = new Hook<TDelegate>(address, detour);
            _hooks.Add(hook);
            return hook;
        }
    }

    public IHook<TDelegate> Create<TDelegate>(string addressName, TDelegate detour) where TDelegate : Delegate =>
        Create(addresses[addressName], detour);

    public void DisposeAll()
    {
        lock (_gate)
        {
            foreach (var hook in _hooks)
            {
                hook.Dispose();
            }

            _hooks.Clear();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            foreach (var hook in _hooks)
            {
                hook.Dispose();
                if (hook is IHookState { IsEnabled: true })
                {
                    _stillEnabled++;
                }
            }

            _hooks.Clear();
        }
    }
}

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
