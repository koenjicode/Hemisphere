using Hemisphere.Hooking;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.IoC;
using Hemisphere.Host.Plugins;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Memory;

/// <summary>One plugin's <see cref="IGameMemory"/>, over the host's scanner and address table. Disposing it disables every hook
/// the plugin created.</summary>
[ScopedService(typeof(IGameMemory))]
internal sealed class GameMemory : IGameMemory, IDisposable, IOwnedReport
{
    private readonly SigScanner _scanner;
    private readonly GameAddresses _addresses;
    private readonly List<IDisposable> _hooks = [];
    private readonly Lock _gate = new();
    private bool _disposed;
    private int _stillEnabled; // hooks still enabled after Dispose; should stay 0

    [ServiceConstructor]
    public GameMemory(SigScanner scanner, GameAddresses addresses)
    {
        _scanner = scanner;
        _addresses = addresses;
    }

    public IReadOnlyCollection<string> AddressNames => _addresses.Names;

    public nint ModuleBase => _scanner.ModuleBase;

    public nint ModuleSize => _scanner.ModuleSize;

    public nint GetAddress(string name) => _addresses[name];

    public bool TryGetAddress(string name, out nint address) => _addresses.TryGet(name, out address);

    public nint Scan(string pattern) => _scanner.Scan(pattern);

    public bool TryScan(string pattern, out nint address) => _scanner.TryScan(pattern, out address);

    public nint ResolveRelative(nint instruction, int operandOffset, int instructionLength) =>
        _scanner.ResolveRelative(instruction, operandOffset, instructionLength);

    public void Report(OwnedReport report)
    {
        lock (_gate)
        {
            report.Add("hook", _disposed ? _stillEnabled : _hooks.Count);
        }
    }

    public IHook<TDelegate> Hook<TDelegate>(nint address, TDelegate detour) where TDelegate : Delegate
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

    public IHook<TDelegate> Hook<TDelegate>(string addressName, TDelegate detour) where TDelegate : Delegate =>
        Hook(_addresses[addressName], detour);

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
