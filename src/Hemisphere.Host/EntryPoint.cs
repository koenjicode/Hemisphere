using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Hemisphere.Host.Framework;
using Hemisphere.Host.Hooking;
using Hemisphere.Host.Interop;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Host.Plugins;

namespace Hemisphere.Host;

/// <summary>Called once by the native bootstrap (native/Bootstrap/src/DotNetHost.cpp) on its own thread.</summary>
public static class EntryPoint
{
    private static FrameworkCore? _framework;
    private static EngineHooks? _engineHooks;
    private static PluginManager? _plugins;

    /// <returns>0 on success. Any other value makes the bootstrap log a failure; the game keeps running.</returns>
    [UnmanagedCallersOnly]
    public static unsafe int Initialize(BootstrapArgs* args)
    {
        try
        {
            if (args == null || args->StructSize != sizeof(BootstrapArgs))
            {
                return 2; // bootstrap and host were built from different versions
            }

            Start(new string(args->HemisphereDirectory), args->GameModuleBase, checked((nint)args->GameModuleSize));
            return 0;
        }
        catch (Exception ex)
        {
            try
            {
                Logger.Error("Hemisphere failed to start.", ex);
            }
            catch
            {
                // Nothing left to report to.
            }

            return 1;
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Start(string hemisphereDirectory, nint moduleBase, nint moduleSize)
    {
        Logger.Open(Path.Combine(hemisphereDirectory, "Hemisphere.log"));
        Logger.Info($"Hemisphere {typeof(EntryPoint).Assembly.GetName().Version} on .NET {Environment.Version}.");
        Logger.Info($"Game module at 0x{moduleBase:X}, size 0x{moduleSize:X}.");

        var scanner = new SigScanner(moduleBase, moduleSize);
        var addresses = new GameAddresses();
        addresses.ResolveAll(scanner, Logger.Info, Logger.Warning);

        _framework = new FrameworkCore();
        _engineHooks = new EngineHooks(_framework, addresses);
        _engineHooks.Install();

        _plugins = new PluginManager(Path.Combine(hemisphereDirectory, "plugins"), _framework, scanner, addresses);

        // Plugins initialise on the game thread so they can touch game state straight away. Without the tick
        // hook (unknown game version) there is no game thread to wait for, so load them here instead.
        if (_engineHooks.TickInstalled)
        {
            Logger.Info("Plugins will load on the first engine tick.");
            _ = _framework.RunOnGameThread(_plugins.LoadAll);
        }
        else
        {
            Logger.Warning("Loading plugins on the bootstrap thread because the engine tick hook is missing.");
            _plugins.LoadAll();
        }
    }
}
