using System.Text.Json;
using Hemisphere.Host.Logging;

namespace Hemisphere.Host.Plugins;

/// <summary>The plugin folders the player turned off, kept between starts in <c>Hemisphere/disabled-plugins.json</c>. That is
/// outside the plugins' own folders, so updating or reinstalling a plugin doesn't turn it on again. Game thread only.</summary>
internal sealed class DisabledPlugins(string path)
{
    private readonly HashSet<string> _names = Read(path);

    public bool Contains(string name) => _names.Contains(name);

    public void Set(string name, bool isDisabled)
    {
        if (!(isDisabled ? _names.Add(name) : _names.Remove(name)))
        {
            return;
        }

        try
        {
            // Through a second file, so a crash while writing can't lose the list.
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(_names.Order(StringComparer.OrdinalIgnoreCase)));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warning($"Could not save {path}, so the change is lost when the game closes: {ex.Message}");
        }
    }

    private static HashSet<string> Read(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                var names = JsonSerializer.Deserialize<string?[]>(File.ReadAllText(path)) ?? [];
                return new HashSet<string>(names.OfType<string>(), StringComparer.OrdinalIgnoreCase);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Logger.Warning($"Could not read {path}, so every plugin is enabled: {ex.Message}");
        }

        return new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }
}
