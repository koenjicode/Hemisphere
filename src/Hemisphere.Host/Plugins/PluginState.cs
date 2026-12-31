namespace Hemisphere.Host.Plugins;

internal enum PluginState
{
    Loading,

    /// <summary>Created, waiting for the game states of its [LoadWhen] before Initialize runs.</summary>
    Waiting,

    Running,

    /// <summary>Failed to initialise; disposed and dropped.</summary>
    Failed,

    Unloaded,
}
