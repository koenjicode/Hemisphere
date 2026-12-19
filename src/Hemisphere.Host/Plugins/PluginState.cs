namespace Hemisphere.Host.Plugins;

/// <summary>Where a plugin is in its life.</summary>
internal enum PluginState
{
    /// <summary>Being loaded: its assembly, services and instance are being created.</summary>
    Loading,

    /// <summary>Created, waiting for the game states of its [LoadWhen] before Initialize runs.</summary>
    Waiting,

    /// <summary>Initialised and running.</summary>
    Running,

    /// <summary>Failed to initialise; disposed and dropped.</summary>
    Failed,

    /// <summary>Unloaded.</summary>
    Unloaded,
}
