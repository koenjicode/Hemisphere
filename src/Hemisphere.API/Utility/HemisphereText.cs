using System.Diagnostics.CodeAnalysis;
using Hemisphere.Data;

namespace Hemisphere.Utility;

/// <summary>Text in one or more languages. Hemisphere picks the game's language each time it shows the text, so the text
/// follows the game when its language changes.</summary>
/// <remarks>A string converts to this as English text. Changes to <see cref="Entries"/> show the next time the game draws
/// the text.</remarks>
public sealed class HemisphereText
{
    public Dictionary<GameLanguage, string> Entries { get; init; } = [];

    /// <summary>The game text key this text shows, such as <c>TEXT_000_UI_COMMON_008</c>; null for plugin text.</summary>
    public string? GameKey { get; private init; }

    private const string ErrorText = "HEMI_TEXT_ERROR";

    private HemisphereText? _fallback;
    private HemisphereText? _format;
    private HemisphereText[]? _arguments;

    public HemisphereText()
    {
    }

    /// <summary>The game's own text for <paramref name="key"/>, in the game's language at the time it shows.</summary>
    /// <param name="key">A game text key, such as <c>TEXT_000_UI_COMMON_008</c> ("OK").</param>
    /// <param name="fallback">Shown when the game has no text for the key; <c>HEMI_TEXT_ERROR</c> when null.</param>
    public static HemisphereText Game(string key, HemisphereText? fallback = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return new HemisphereText { GameKey = key, _fallback = fallback };
    }

    /// <summary>Text built from a format, such as <c>"{0} (Hard)"</c>, filled with other texts. Every part follows
    /// the game's language when it shows.</summary>
    /// <param name="format">A composite format string, as for <see cref="string.Format(string, object?[])"/>; it can
    /// have its own translations.</param>
    /// <param name="arguments">The texts for <c>{0}</c>, <c>{1}</c> and so on.</param>
    public static HemisphereText Format(HemisphereText format, params HemisphereText[] arguments)
    {
        ArgumentNullException.ThrowIfNull(format);
        ArgumentNullException.ThrowIfNull(arguments);
        return new HemisphereText { _format = format, _arguments = arguments };
    }

    /// <summary>The text to show in <paramref name="language"/>; <paramref name="gameText"/> turns a game key into
    /// the game's text, or null when the game has none.</summary>
    internal string Resolve(GameLanguage language, Func<string, string?> gameText) => Resolve(language, gameText, 0);

    private string Resolve(GameLanguage language, Func<string, string?> gameText, int depth)
    {
        if (depth > 16)
        {
            return ErrorText; // a format that contains itself
        }

        if (GameKey is not null)
        {
            return gameText(GameKey) ?? _fallback?.Resolve(language, gameText, depth + 1) ?? ErrorText;
        }

        if (_format is not null)
        {
            var arguments = new object?[_arguments!.Length];
            for (var i = 0; i < arguments.Length; i++)
            {
                arguments[i] = _arguments[i]?.Resolve(language, gameText, depth + 1) ?? "";
            }

            var format = _format.Resolve(language, gameText, depth + 1);
            try
            {
                return string.Format(format, arguments);
            }
            catch (FormatException)
            {
                return ErrorText;
            }
        }

        return Entries.Count == 0 ? "" : GetText(language);
    }

    public HemisphereText(String text)
    {
        ArgumentNullException.ThrowIfNull(text);
        Entries.Add(GameLanguage.English, text);
    }

    [return: NotNullIfNotNull(nameof(text))]
    public static implicit operator HemisphereText?(string? text)
    {
        return text is null ? null : new HemisphereText(text);
    }

    private bool ShouldUpperCaseLabel(GameLanguage inLanguage)
    {
        return inLanguage is GameLanguage.ChineseSimplified or GameLanguage.ChineseTraditional or GameLanguage.Japanese or GameLanguage.Korean or GameLanguage.Thai ;
    }

    private bool HasEnglish()
    {
        return Entries.ContainsKey(GameLanguage.English);
    }

    /// <summary>
    /// Retrieves the stored text for a specified language if available.
    /// </summary>
    /// <param name="language"></param>
    /// <returns></returns>
    /// <exception cref="Exception"></exception>
    public string GetText(GameLanguage language)
    {
        if (Entries.Count <= 0)
        {
            throw new Exception("No entries found.");
        }

        // If the text is found for the supported language, return it.
        // If the text is not found, check if there's english text present.
        // If english text is present, check what language the game was trying to set, if it's a language that should represent english test in upper case, then upper case it.
        // If english text is not found, return Error and log it.

        if (Entries.GetValueOrDefault(language) is { } languageText)
        {
            return languageText;
        }

        if (!HasEnglish()) return ErrorText;
        var englishText = Entries[GameLanguage.English];
        return ShouldUpperCaseLabel(language) ? englishText.ToUpper() : englishText;
    }

    /// <summary>The game key, or the English text, or the first one when there is no English; for logs.</summary>
    public override string ToString() =>
        GameKey ?? _format?.ToString() ?? Entries.GetValueOrDefault(GameLanguage.English) ?? Entries.Values.FirstOrDefault() ?? ErrorText;
}
