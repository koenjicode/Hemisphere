namespace Hemisphere;

/// <summary>The services Hemisphere gives one plugin. Each plugin gets its own instance.</summary>
public interface IPluginContext
{
    /// <summary>Folder the plugin was loaded from (for config and data files).</summary>
    string PluginDirectory { get; }

    /// <summary>Log that writes to Hemisphere.log, prefixed with the plugin name.</summary>
    IPluginLog Log { get; }

    /// <summary>Per-frame events and game-thread dispatch.</summary>
    IFramework Framework { get; }

    /// <summary>Function hooks owned by this plugin.</summary>
    IHookService Hooks { get; }

    /// <summary>Pattern scanning over the game executable.</summary>
    ISigScanner Scanner { get; }

    /// <summary>Named game addresses resolved by Hemisphere, so plugins do not hard-code offsets.</summary>
    IGameAddresses Addresses { get; }
}
