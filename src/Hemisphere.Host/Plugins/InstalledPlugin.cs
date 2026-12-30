namespace Hemisphere.Host.Plugins;

/// <summary>A plugin folder, loaded or not, for the plugin list. See <see cref="PluginManager.GetInstalled"/>.</summary>
/// <param name="Folder">The folder's name, which is also the plugin's assembly name.</param>
/// <param name="Name">The name to show.</param>
/// <param name="Manifest">What the plugin says about itself.</param>
/// <param name="IconPath">Its <c>icon.png</c>, or null when it has none.</param>
internal sealed record InstalledPlugin(string Folder, string Name, PluginManifest Manifest, string? IconPath);

/// <summary>Why an enabled plugin is not running.</summary>
/// <param name="Summary">A few words, for its card in the plugin list.</param>
/// <param name="Reason">A sentence, for its options.</param>
internal sealed record PluginProblem(string Summary, string Reason)
{
    public static PluginProblem Failed { get; } = new("Failed to load", "It failed to load. Hemisphere.log says why.");

    /// <summary>What to tell the player about an exception from loading or starting a plugin.</summary>
    public static PluginProblem From(Exception exception)
    {
        for (var ex = exception; ex is not null; ex = ex.InnerException)
        {
            if (IsApiMismatch(ex))
            {
                return new("Needs an update", "It was made for a different version of Hemisphere and needs an update.");
            }
        }

        return Failed;
    }

    /// <summary>Whether the plugin uses a type or member that this Hemisphere doesn't have.</summary>
    private static bool IsApiMismatch(Exception ex) => ex switch
    {
        System.Reflection.ReflectionTypeLoadException types => types.LoaderExceptions.Any(static e => e is not null && IsApiMismatch(e)),
        TypeLoadException or MissingMemberException =>
            ex.Message.Contains("Hemisphere.", StringComparison.Ordinal) || ex.Message.Contains("PolarisStructs", StringComparison.Ordinal),
        _ => false,
    };
}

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
