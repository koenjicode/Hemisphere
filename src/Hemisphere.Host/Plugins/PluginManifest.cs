using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Hemisphere.Host.Logging;

namespace Hemisphere.Host.Plugins;

/// <summary>
/// What a plugin says about itself without being loaded: <c>&lt;Name&gt;.json</c> next to <c>&lt;Name&gt;.dll</c>, which the
/// plugin SDK writes from the project file on every build. Every part of it may be missing.
/// </summary>
internal sealed record PluginManifest
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNameCaseInsensitive = true,
        AllowTrailingCommas = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>The <c>HemisphereApiLevel</c> this Hemisphere was built with (sdk/.../Hemisphere.ApiLevel.props).</summary>
    public static int CurrentApiLevel { get; } = int.Parse(
        typeof(PluginManifest).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .First(static a => a.Key == "HemisphereApiLevel").Value!, CultureInfo.InvariantCulture);

    public string? Name { get; init; }

    public string? Author { get; init; }

    /// <summary>One short line about the plugin.</summary>
    public string? Punchline { get; init; }

    public string? Description { get; init; }

    public string? Version { get; init; }

    public string? RepoUrl { get; init; }

    public IReadOnlyList<string>? Tags { get; init; }

    /// <summary>The level of Hemisphere.API the plugin was built against; 0 when it doesn't say.</summary>
    public int ApiLevel { get; init; }

    /// <summary>Why this Hemisphere can't load the plugin, or null when it can.</summary>
    public PluginProblem? Incompatibility =>
        ApiLevel == 0 || ApiLevel == CurrentApiLevel ? null
        : ApiLevel > CurrentApiLevel ? new("Needs a newer Hemisphere", "It needs a newer version of Hemisphere.")
        : new("Needs an update", "It was made for an older version of Hemisphere and needs an update.");

    /// <summary>Reads a manifest. An empty one when the file is missing or can't be read.</summary>
    public static PluginManifest Read(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<PluginManifest>(File.ReadAllText(path), Json) ?? new PluginManifest();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Logger.Warning($"Could not read {path}: {ex.Message}");
        }

        return new PluginManifest();
    }
}
