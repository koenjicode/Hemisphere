using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hemisphere.Host.Logging;

namespace Hemisphere.Host.Plugins;

/// <summary>
/// The saved keys of one plugin folder, shared by all plugin classes in it. Loaded on first use and written on every
/// change. Thread-safe.
/// </summary>
internal sealed class PluginKeyStore(string path)
{
    // One set of options per store, not a static one: System.Text.Json caches metadata for every type it
    // serializes, and a shared cache holding a plugin's types would keep the plugin in memory after it unloads.
    private readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        IncludeFields = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
    };

    private readonly Lock _gate = new();
    private Dictionary<string, JsonElement>? _loaded;

    /// <summary>Only use while holding <see cref="_gate"/>.</summary>
    private Dictionary<string, JsonElement> Keys => _loaded ??= Load();

    public void Set<T>(string key, T value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentNullException.ThrowIfNull(value);

        // A snapshot: changing the object later does not change the key.
        var element = JsonSerializer.SerializeToElement(value, Json);
        lock (_gate)
        {
            if (Keys.TryGetValue(key, out var current) && JsonElement.DeepEquals(current, element))
            {
                return;
            }

            Keys[key] = element;
            Save();
        }
    }

    public bool TryGet<T>(string key, [MaybeNullWhen(false)] out T value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        value = default;
        JsonElement element;
        lock (_gate)
        {
            if (!Keys.TryGetValue(key, out element))
            {
                return false;
            }
        }

        try
        {
            value = element.Deserialize<T>(Json);
            return value is not null;
        }
        catch (JsonException ex)
        {
            Logger.Warning($"Key '{key}' in {path} is not a {typeof(T).Name}: {ex.Message}");
            return false;
        }
    }

    public bool Has(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_gate)
        {
            return Keys.ContainsKey(key);
        }
    }

    public bool Clear(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        lock (_gate)
        {
            if (!Keys.Remove(key))
            {
                return false;
            }

            Save();
            return true;
        }
    }

    public void ClearAll()
    {
        lock (_gate)
        {
            if (Keys.Count == 0)
            {
                return;
            }

            Keys.Clear();
            Save();
        }
    }

    private Dictionary<string, JsonElement> Load()
    {
        try
        {
            if (File.Exists(path))
            {
                return JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(File.ReadAllText(path), Json) ?? [];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Logger.Error($"Could not read {path}; starting without saved keys. The old file is kept as {Path.GetFileName(path)}.bad.", ex);
            try
            {
                File.Copy(path, path + ".bad", overwrite: true);
            }
            catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException)
            {
                Logger.Error($"Could not keep a copy of {path}.", copyError);
            }
        }

        return [];
    }

    private void Save()
    {
        try
        {
            // Written next to the real file first, so a crash halfway cannot lose the saved keys.
            var temporary = path + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(Keys, Json));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Error($"Could not save {path}; the last change is lost when the game closes.", ex);
        }
    }
}
