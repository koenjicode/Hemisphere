using Hemisphere.Host.Framework;
using Hemisphere.Host.Hooking;

namespace Hemisphere.Host.Plugins;

/// <summary>The services of one plugin. Disposing it removes everything the plugin registered.</summary>
internal sealed class PluginContext : IPluginContext, IDisposable
{
    private readonly PluginFramework _framework;
    private readonly HookService _hooks;

    public PluginContext(string directory, IPluginLog log, FrameworkCore core, ISigScanner scanner, IGameAddresses addresses)
    {
        PluginDirectory = directory;
        Log = log;
        Scanner = scanner;
        Addresses = addresses;
        _framework = new PluginFramework(core, log);
        _hooks = new HookService(addresses);
        _framework.Register();
    }

    public string PluginDirectory { get; }

    public IPluginLog Log { get; }

    public IFramework Framework => _framework;

    public IHookService Hooks => _hooks;

    public ISigScanner Scanner { get; }

    public IGameAddresses Addresses { get; }

    public void Dispose()
    {
        _framework.Dispose();
        _hooks.Dispose();
    }
}
