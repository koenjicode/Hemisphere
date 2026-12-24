namespace Hemisphere.Host.Plugins;

/// <summary>A plugin folder, loaded or not, for the plugin list. See <see cref="PluginManager.GetInstalled"/>.</summary>
/// <param name="Folder">The folder's name, which is also the plugin's assembly name.</param>
/// <param name="Name">The name to show.</param>
/// <param name="Manifest">What the plugin says about itself.</param>
/// <param name="IconPath">Its <c>icon.png</c>, or null when it has none.</param>
internal sealed record InstalledPlugin(string Folder, string Name, PluginManifest Manifest, string? IconPath);

/// <summary>What the player sees of a plugin's state.</summary>
internal enum PluginStatus
{
    Enabled,
    Disabled,

    /// <summary>Enabled, and waiting for the game states of its <c>[LoadWhen]</c>.</summary>
    Waiting,

    /// <summary>Turned on or off, but not applied yet: changes wait while an online match runs.</summary>
    Pending,

    /// <summary>Enabled, but it didn't load.</summary>
    Failed,
}
