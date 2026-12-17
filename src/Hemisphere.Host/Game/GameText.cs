using System.Runtime.InteropServices;
using Hemisphere.Data;
using Hemisphere.Host.Logging;
using Hemisphere.Host.Memory;
using Hemisphere.Plugin.Services;

namespace Hemisphere.Host.Framework;

/// <summary>The game's own text by key, in its current language, for <see cref="Hemisphere.Helper.HemisphereText.Game"/>.
/// Answers are kept until the language changes.</summary>
internal static unsafe class GameText
{
    private const string MissingPrefix = "[[>>>>> ERROR: ";

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, string?> Cache = new(StringComparer.Ordinal);
    private static GameLanguage _cacheLanguage = GameLanguage.Unknown;
    private static delegate* unmanaged<nint, FString*, FString*, FString*> _findString;
    private static delegate* unmanaged<void*, void> _free;
    private static nint* _manager;

    /// <summary>Finds the game's text functions; without them every game text shows its fallback.</summary>
    internal static void Install(GameAddresses addresses)
    {
        if (!addresses.TryGet(GameAddress.TextFindString, out var findString)
            || !addresses.TryGet(GameAddress.TextManager, out var manager)
            || !addresses.TryGet(GameAddress.MemoryFree, out var free))
        {
            Logger.Warning("No game text lookup: HemisphereText.Game text will show its fallback.");
            return;
        }

        _free = (delegate* unmanaged<void*, void>)free;
        _manager = (nint*)manager;
        _findString = (delegate* unmanaged<nint, FString*, FString*, FString*>)findString;
    }

    /// <summary>The game's text for <paramref name="key"/>; null when there is none, or none yet.</summary>
    internal static string? Find(string key)
    {
        var language = Game.CurrentLanguage;
        lock (Gate)
        {
            if (language != _cacheLanguage)
            {
                Cache.Clear();
                _cacheLanguage = language;
            }

            if (Cache.TryGetValue(key, out var cached))
            {
                return cached;
            }
        }

        if (_findString == null || *_manager == 0 || language == GameLanguage.Unknown)
        {
            return null; // the game cannot answer yet: show the fallback without caching it
        }

        string? value;
        try
        {
            value = LookUp(key);
        }
        catch (Exception ex)
        {
            Logger.Error($"Looking up game text '{key}' failed.", ex);
            value = null;
        }

        lock (Gate)
        {
            if (_cacheLanguage == language)
            {
                Cache[key] = value;
            }
        }

        if (value is null)
        {
            Logger.Warning($"The game has no text for '{key}'.");
        }

        return value;
    }

    /// <summary>Asks the game for the text of <paramref name="key"/>; null when it has none.</summary>
    private static string? LookUp(string key)
    {
        fixed (char* data = key)
        {
            // Text_FindString copies the key, so it can point at the managed string.
            var source = new FString { Data = data, Num = key.Length + 1, Max = key.Length + 1 };
            FString result = default;
            _findString(0, &result, &source);
            try
            {
                var text = result.Data == null || result.Num <= 1 ? "" : new string(result.Data, 0, result.Num - 1);
                return text.StartsWith(MissingPrefix, StringComparison.Ordinal) ? null : text;
            }
            finally
            {
                _free(result.Data);
            }
        }
    }

    /// <summary>UE's FString: a TArray of UTF-16 characters, Num counting the terminator.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct FString
    {
        public char* Data;
        public int Num;
        public int Max;
    }
}
